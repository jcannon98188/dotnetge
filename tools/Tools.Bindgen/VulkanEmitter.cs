using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace DotNetGE.Tools.Bindgen;

/// <summary>A registry type resolved to C#: its spelling there and its C size and alignment (x64: pointers are eight bytes).</summary>
internal sealed record VkResolved(string CSharp, int Size, int Align);

/// <summary>The Vulkan binding generator (ADR 0007): <c>vk.xml</c> and a config in, blittable C# types, constants and function-pointer calls out.</summary>
public static class VulkanGenerator
{
    /// <summary>Generates the bindings for <paramref name="config"/>, reading the registry through <paramref name="readRegistry"/>.</summary>
    /// <exception cref="BindgenException">The registry or the config asks for something the generator cannot bind.</exception>
    public static GeneratedOutput Generate(VulkanBindgenConfig config, Func<string, string> readRegistry)
    {
        ArgumentNullException.ThrowIfNull(config);
        ArgumentNullException.ThrowIfNull(readRegistry);
        var registry = VkRegistry.Parse(readRegistry(config.Registry), config);
        return new VulkanEmitter(config, registry).Emit();
    }
}

/// <summary>Resolves registry types, walks what the bound commands and listed types need, and writes the C#.</summary>
internal sealed class VulkanEmitter
{
    private static readonly Dictionary<string, (string CSharp, int Size)> Primitives = new(StringComparer.Ordinal)
    {
        ["char"] = ("byte", 1),
        ["int8_t"] = ("sbyte", 1),
        ["uint8_t"] = ("byte", 1),
        ["int16_t"] = ("short", 2),
        ["uint16_t"] = ("ushort", 2),
        ["int"] = ("int", 4),
        ["int32_t"] = ("int", 4),
        ["uint32_t"] = ("uint", 4),
        ["int64_t"] = ("long", 8),
        ["uint64_t"] = ("ulong", 8),
        ["float"] = ("float", 4),
        ["double"] = ("double", 8),
        ["size_t"] = ("nuint", 8),
    };

    private static readonly HashSet<string> FixedElements = new(StringComparer.Ordinal) { "byte", "sbyte", "short", "ushort", "int", "uint", "long", "ulong", "float", "double" };

    private static readonly HashSet<string> Dispatchable = new(StringComparer.Ordinal) { "VkInstance", "VkPhysicalDevice", "VkDevice", "VkQueue", "VkCommandBuffer" };

    private static readonly HashSet<string> Keywords = new(StringComparer.Ordinal)
    {
        "abstract", "as", "base", "bool", "break", "byte", "case", "catch", "char", "checked", "class", "const", "continue", "decimal", "default", "delegate",
        "do", "double", "else", "enum", "event", "explicit", "extern", "false", "finally", "fixed", "float", "for", "foreach", "goto", "if", "implicit", "in",
        "int", "interface", "internal", "is", "lock", "long", "namespace", "new", "null", "object", "operator", "out", "override", "params", "private",
        "protected", "public", "readonly", "ref", "return", "sbyte", "sealed", "short", "sizeof", "stackalloc", "static", "string", "struct", "switch",
        "this", "throw", "true", "try", "typeof", "uint", "ulong", "unchecked", "unsafe", "ushort", "using", "virtual", "void", "volatile", "while",
    };

    private readonly VulkanBindgenConfig _config;
    private readonly VkRegistry _registry;
    private readonly SortedSet<string> _handles = new(StringComparer.Ordinal);
    private readonly SortedSet<string> _enums = new(StringComparer.Ordinal);
    private readonly SortedSet<string> _records = new(StringComparer.Ordinal);
    private readonly SortedDictionary<string, (string Element, int Length)> _inlineArrays = new(StringComparer.Ordinal);
    private readonly Dictionary<string, RecordLayout> _layouts = new(StringComparer.Ordinal);
    private readonly Queue<string> _pending = new();
    private readonly HashSet<string> _layingOut = new(StringComparer.Ordinal);

    private sealed record FieldLayout(VkMember Member, string CSharp, string? FixedElement, int Offset);

    private sealed record RecordLayout(string Name, bool IsUnion, int Size, int Align, List<FieldLayout> Fields);

    public VulkanEmitter(VulkanBindgenConfig config, VkRegistry registry)
    {
        _config = config;
        _registry = registry;
    }

    public GeneratedOutput Emit()
    {
        var commands = Commands();
        foreach (var command in commands)
        {
            Resolve(command.ReturnType, command.ReturnPointers, command.Name);
            foreach (var parameter in command.Params)
            {
                Resolve(parameter.Type, parameter.Pointers, command.Name);
            }
        }

        foreach (var type in _config.Types.Distinct(StringComparer.Ordinal))
        {
            Resolve(type, 0, "the config's types list");
        }

        while (_pending.Count > 0)
        {
            LayoutOf(_pending.Dequeue());
        }

        return new GeneratedOutput(EmitTypes(), EmitConstants(), EmitFunctions(commands), EmitLayout(), "Vulkan");
    }

    private List<VkCommandDef> Commands()
    {
        var commands = new List<VkCommandDef>();
        foreach (var name in _config.Commands.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal))
        {
            if (!_registry.Commands.TryGetValue(name, out var command))
            {
                throw new BindgenException($"The config binds command '{name}', but the registry (for Vulkan) declares no such command.");
            }

            if (command.Owner.Length == 0)
            {
                throw new BindgenException($"The config binds command '{name}', which no feature or extension in the config requires: add the one that does to \"features\" or \"extensions\".");
            }

            commands.Add(command);
        }

        if (commands.All(c => c.Name != "vkGetInstanceProcAddr"))
        {
            throw new BindgenException("The config must bind vkGetInstanceProcAddr: it is how every other command is found.");
        }

        return commands;
    }

    internal static string EscapeName(string name) => Keywords.Contains(name) ? "@" + name : name;

    private VkResolved Resolve(string name, int pointers, string origin)
    {
        var element = Element(name, origin);
        if (pointers == 0)
        {
            return element;
        }

        return new VkResolved((element.CSharp == "void" ? "void" : element.CSharp) + new string('*', pointers), 8, 8);
    }

    private VkResolved Element(string name, string origin)
    {
        name = _registry.Canonical(name);
        if (_config.TypeOverrides.TryGetValue(name, out var overridden))
        {
            return overridden == "void" ? new VkResolved("void", 0, 1) : new VkResolved(overridden, SizeOfPrimitive(overridden), SizeOfPrimitive(overridden));
        }

        if (name == "void")
        {
            return new VkResolved("void", 0, 1);
        }

        if (Primitives.TryGetValue(name, out var primitive))
        {
            return new VkResolved(primitive.CSharp, primitive.Size, primitive.Size);
        }

        if (!_registry.Types.TryGetValue(name, out var definition))
        {
            if (_registry.IsExternal(name))
            {
                throw new BindgenException($"{origin} uses the platform type '{name}', which the registry does not define: map it with typeOverrides in the config.");
            }

            throw new BindgenException($"{origin} uses the type '{name}', which the registry (for Vulkan) does not declare.");
        }

        switch (definition.Category)
        {
            case "basetype":
                return Element(definition.Underlying, origin);
            case "bitmask":
                if (definition.Bits is { } bits && _registry.Enums.ContainsKey(bits))
                {
                    return EnumType(bits);
                }

                return Element(definition.Underlying, origin);
            case "handle":
                if (_handles.Add(name))
                {
                    // handles are leaves
                }

                return new VkResolved(name, 8, 8);
            case "enum":
                return EnumType(name);
            case "funcpointer":
                return new VkResolved("nint", 8, 8);
            default:
                var layout = LayoutOf(name);
                return new VkResolved(name, layout.Size, layout.Align);
        }
    }

    private VkResolved EnumType(string name)
    {
        _enums.Add(name);
        var is64 = _registry.Enums.TryGetValue(name, out var definition) && definition.Is64;
        return new VkResolved(name, is64 ? 8 : 4, is64 ? 8 : 4);
    }

    private static int SizeOfPrimitive(string csharp) =>
        csharp switch
        {
            "byte" or "sbyte" => 1,
            "short" or "ushort" => 2,
            "int" or "uint" or "float" => 4,
            _ => 8,
        };

    private RecordLayout LayoutOf(string name)
    {
        if (_layouts.TryGetValue(name, out var done))
        {
            return done;
        }

        if (!_registry.Types.TryGetValue(name, out var definition) || definition.Category is not ("struct" or "union"))
        {
            throw new BindgenException($"The type '{name}' is not a structure or union of the registry.");
        }

        if (!_layingOut.Add(name))
        {
            throw new BindgenException($"The structure '{name}' contains itself by value.");
        }

        _records.Add(name);
        var isUnion = definition.Category == "union";
        var fields = new List<FieldLayout>();
        var offset = 0;
        var size = 0;
        var align = 1;
        foreach (var member in definition.Members)
        {
            if (member.BitWidth > 0)
            {
                throw new BindgenException($"The member {name}.{member.Name} is a bit-field, which the generator does not bind.");
            }

            var origin = $"The member {name}.{member.Name}";
            var element = Resolve(member.Type, member.Pointers, origin);
            string csharp;
            string? fixedElement = null;
            var fieldSize = element.Size;
            var fieldAlign = element.Align;
            if (member.Arrays.Count > 0)
            {
                if (member.Arrays.Count > 1)
                {
                    throw new BindgenException($"{origin} is a multi-dimensional array, which the generator does not bind.");
                }

                var length = ArrayLength(member.Arrays[0], origin);
                fieldSize = element.Size * length;
                if (FixedElements.Contains(element.CSharp))
                {
                    csharp = element.CSharp + "[" + length.ToString(CultureInfo.InvariantCulture) + "]";
                    fixedElement = element.CSharp;
                }
                else
                {
                    var helper = element.CSharp.Replace("*", "Ptr", StringComparison.Ordinal) + "_Array" + length.ToString(CultureInfo.InvariantCulture);
                    _inlineArrays[helper] = (element.CSharp, length);
                    csharp = helper;
                }
            }
            else
            {
                csharp = element.CSharp;
            }

            if (isUnion)
            {
                fields.Add(new FieldLayout(member, csharp, fixedElement, 0));
                size = Math.Max(size, fieldSize);
            }
            else
            {
                offset = AlignUp(offset, fieldAlign);
                fields.Add(new FieldLayout(member, csharp, fixedElement, offset));
                offset += fieldSize;
                size = offset;
            }

            align = Math.Max(align, fieldAlign);
        }

        var layout = new RecordLayout(name, isUnion, AlignUp(size, align), align, fields);
        _layingOut.Remove(name);
        _layouts[name] = layout;
        return layout;
    }

    private static int AlignUp(int value, int align) => (value + align - 1) / align * align;

    private int ArrayLength(string text, string origin)
    {
        if (int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var number))
        {
            return number;
        }

        if (_registry.Constants.TryGetValue(text, out var constant) && int.TryParse(constant.Source, NumberStyles.Integer, CultureInfo.InvariantCulture, out number))
        {
            return number;
        }

        throw new BindgenException($"{origin} has the array length '{text}', which is neither a number nor an API constant the registry defines.");
    }

    private string Header() =>
        $"// <auto-generated>\n// Generated by tools/Tools.Bindgen from the {_config.Version} registry (vk.xml) named in vulkan.bindgen.json. Do not edit by hand:\n// change the config and run `dotnet run --project tools/Tools.Bindgen -- vulkan`.\n// </auto-generated>\n#nullable enable\n";

    private string EmitTypes()
    {
        var text = new StringBuilder(Header());
        text.Append("\nusing System;\nusing System.Runtime.CompilerServices;\nusing System.Runtime.InteropServices;\n\nnamespace ").Append(_config.Namespace).Append(";\n");
        foreach (var name in _handles)
        {
            var dispatchable = _registry.Types[name].Dispatchable;
            text.Append('\n');
            Text.Lines(text, 0, $"/// <summary>The native <c>{name}</c>, a {(dispatchable ? "dispatchable" : "non-dispatchable")} handle (zero is the null handle).</summary>");
            Text.Lines(text, 0, "[StructLayout(LayoutKind.Sequential)]");
            Text.Lines(text, 0, $"public struct {name}");
            Text.Lines(text, 0, "{");
            Text.Lines(text, 1, dispatchable ? "public nint Handle;" : "public ulong Handle;");
            Text.Lines(text, 0, "}");
        }

        foreach (var name in _enums)
        {
            var definition = _registry.Enums.GetValueOrDefault(name) ?? new VkEnumDef { Name = name };
            text.Append('\n');
            Text.Lines(text, 0, $"/// <summary>The native <c>{name}</c>.</summary>");
            if (definition.IsBitmask)
            {
                Text.Lines(text, 0, "[Flags]");
            }

            var underlying = definition.Is64 ? "ulong" : definition.IsBitmask ? "uint" : "int";
            Text.Lines(text, 0, $"public enum {name} : {underlying}");
            Text.Lines(text, 0, "{");
            var written = new HashSet<string>(StringComparer.Ordinal);
            var values = new Dictionary<string, long>(StringComparer.Ordinal);
            foreach (var value in definition.Values)
            {
                values[value.Name] = value.Value;
            }

            foreach (var value in definition.Values)
            {
                if (written.Add(value.Name))
                {
                    Text.Lines(text, 1, $"{value.Name} = {EnumLiteral(value.Value, definition)},");
                }
            }

            foreach (var (alias, target) in definition.Aliases.OrderBy(a => a.Name, StringComparer.Ordinal))
            {
                var seen = target;
                var hops = 0;
                while (!values.ContainsKey(seen) && definition.Aliases.FirstOrDefault(a => a.Name == seen) is { Target: not null } next && hops++ < 8)
                {
                    seen = next.Target;
                }

                if (values.TryGetValue(seen, out var aliased) && written.Add(alias))
                {
                    Text.Lines(text, 1, $"{alias} = {EnumLiteral(aliased, definition)},");
                }
            }

            Text.Lines(text, 0, "}");
        }

        foreach (var name in _records)
        {
            var layout = _layouts[name];
            text.Append('\n');
            Text.Lines(text, 0, $"/// <summary>The native <c>{name}</c>, a {(layout.IsUnion ? "union" : "struct")} laid out as C lays it out ({layout.Size.ToString(CultureInfo.InvariantCulture)} bytes).</summary>");
            Text.Lines(text, 0, layout.IsUnion ? $"[StructLayout(LayoutKind.Explicit, Size = {layout.Size.ToString(CultureInfo.InvariantCulture)})]" : "[StructLayout(LayoutKind.Sequential)]");
            Text.Lines(text, 0, $"public unsafe struct {name}");
            Text.Lines(text, 0, "{");
            foreach (var field in layout.Fields)
            {
                var prefix = layout.IsUnion ? "[FieldOffset(0)] " : string.Empty;
                if (field.FixedElement is { } element)
                {
                    var length = field.CSharp[(field.CSharp.IndexOf('[', StringComparison.Ordinal) + 1)..^1];
                    Text.Lines(text, 1, $"{prefix}public fixed {element} {EscapeName(field.Member.Name)}[{length}];");
                }
                else
                {
                    Text.Lines(text, 1, $"{prefix}public {field.CSharp} {EscapeName(field.Member.Name)};");
                }
            }

            Text.Lines(text, 0, "}");
        }

        foreach (var (helper, (element, length)) in _inlineArrays)
        {
            text.Append('\n');
            Text.Lines(text, 0, $"/// <summary>{length.ToString(CultureInfo.InvariantCulture)} consecutive <c>{element}</c> values, the C array a structure holds inline.</summary>");
            Text.Lines(text, 0, $"[InlineArray({length.ToString(CultureInfo.InvariantCulture)})]");
            Text.Lines(text, 0, $"public unsafe struct {helper}");
            Text.Lines(text, 0, "{");
            Text.Lines(text, 1, $"private {element} _element0;");
            Text.Lines(text, 0, "}");
        }

        return text.ToString();
    }

    private static string EnumLiteral(long value, VkEnumDef definition)
    {
        if (definition.Is64)
        {
            return unchecked((ulong)value).ToString(CultureInfo.InvariantCulture);
        }

        return definition.IsBitmask ? unchecked((uint)value).ToString(CultureInfo.InvariantCulture) : checked((int)value).ToString(CultureInfo.InvariantCulture);
    }

    private string EmitConstants()
    {
        var text = new StringBuilder(Header());
        text.Append("\nusing System;\n\nnamespace ").Append(_config.Namespace).Append(";\n\n");
        text.Append("public static partial class Vk\n{\n");
        var written = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var wanted in _config.Constants.Distinct(StringComparer.Ordinal))
        {
            var prefix = wanted.EndsWith('*');
            var stem = prefix ? wanted[..^1] : wanted;
            var matches = _registry.Constants.Values.Where(c => prefix ? c.Name.StartsWith(stem, StringComparison.Ordinal) : c.Name == wanted).ToList();
            if (matches.Count == 0)
            {
                throw new BindgenException($"The config binds constant '{wanted}', but the registry (for the configured features and extensions) defines nothing by that name.");
            }

            foreach (var constant in matches)
            {
                written[constant.Name] = ConstantLine(constant);
            }
        }

        foreach (var line in written.Values)
        {
            Text.Lines(text, 1, line);
        }

        text.Append("}\n");
        return text.ToString();
    }

    private static string ConstantLine(VkConstantDef constant)
    {
        if (constant.IsString)
        {
            return $"public static ReadOnlySpan<byte> {constant.Name} => {constant.Source}u8;";
        }

        var type = constant.Type switch
        {
            "uint32_t" => "uint",
            "uint64_t" => "ulong",
            "int32_t" => "int",
            "uint8_t" => "byte",
            "float" => "float",
            _ => throw new BindgenException($"The constant {constant.Name} has the type '{constant.Type}', which the generator does not bind."),
        };
        return $"public const {type} {constant.Name} = {constant.Source};";
    }

    private string EmitFunctions(List<VkCommandDef> commands)
    {
        var signatures = new List<(VkCommandDef Command, string Returns, string[] Parameters, string Pointer, bool Global)>();
        foreach (var command in commands)
        {
            var returns = Resolve(command.ReturnType, command.ReturnPointers, command.Name).CSharp;
            var parameters = command.Params.Select(p => Resolve(p.Type, p.Pointers, command.Name).CSharp).ToArray();
            var pointer = "delegate* unmanaged[Cdecl]<" + string.Join(", ", parameters.Append(returns)) + ">";
            var global = command.Params.Count == 0 || !Dispatchable.Contains(command.Params[0].Type);
            signatures.Add((command, returns, parameters, pointer, global));
        }

        var text = new StringBuilder(Header());
        text.Append("\nusing System;\nusing System.Diagnostics.CodeAnalysis;\nusing System.Text;\n\nnamespace ").Append(_config.Namespace).Append(";\n\n");
        text.Append("public static unsafe partial class Vk\n{\n");
        foreach (var signature in signatures)
        {
            Text.Lines(text, 1, $"private static {signature.Pointer} s_{signature.Command.Name};");
        }

        text.Append('\n');
        Text.Lines(text, 1, "/// <summary>True once <see cref=\"LoadGlobal\"/> has resolved the loader's own commands.</summary>");
        Text.Lines(text, 1, "public static bool IsGlobalLoaded { get; private set; }");
        text.Append('\n');
        Text.Lines(text, 1, "/// <summary>True once <see cref=\"Load(VkInstance)\"/> or <see cref=\"Load(Func{string, nint})\"/> has resolved the instance-level and device-level commands.</summary>");
        Text.Lines(text, 1, "public static bool IsLoaded { get; private set; }");
        text.Append('\n');
        Text.Lines(text, 1, "/// <summary>");
        Text.Lines(text, 1, "/// Resolves <c>vkGetInstanceProcAddr</c> through <paramref name=\"getExport\"/> (the caller loads the Vulkan loader library and passes its export lookup, so these");
        Text.Lines(text, 1, "/// bindings never touch the native loader), then the commands that need no instance. Throws <see cref=\"EntryPointNotFoundException\"/> naming the first one the loader lacks.");
        Text.Lines(text, 1, "/// </summary>");
        Text.Lines(text, 1, "public static void LoadGlobal(Func<string, nint> getExport)");
        Text.Lines(text, 1, "{");
        Text.Lines(text, 2, "ArgumentNullException.ThrowIfNull(getExport);");
        var bootstrap = signatures.First(s => s.Command.Name == "vkGetInstanceProcAddr");
        Text.Lines(text, 2, $"s_vkGetInstanceProcAddr = ({bootstrap.Pointer})Resolve(getExport, \"vkGetInstanceProcAddr\");");
        Text.Lines(text, 2, "Func<string, nint> getGlobal = name => GetInstanceProc(default, name);");
        foreach (var signature in signatures.Where(s => s.Global))
        {
            Text.Lines(text, 2, LoadLine(signature.Command, signature.Pointer, "getGlobal"));
        }

        Text.Lines(text, 2, "IsGlobalLoaded = true;");
        Text.Lines(text, 1, "}");
        text.Append('\n');
        Text.Lines(text, 1, "/// <summary>Resolves every instance-level and device-level command through <c>vkGetInstanceProcAddr</c> for <paramref name=\"instance\"/>. Needs <see cref=\"LoadGlobal\"/> first.</summary>");
        Text.Lines(text, 1, "public static void Load(VkInstance instance) => Load(name => GetInstanceProc(instance, name));");
        text.Append('\n');
        Text.Lines(text, 1, "/// <summary>");
        Text.Lines(text, 1, "/// Resolves every instance-level and device-level command through <paramref name=\"getProcAddress\"/>. A command of a core version the lookup lacks throws");
        Text.Lines(text, 1, "/// <see cref=\"EntryPointNotFoundException\"/> naming it; a command of an extension is left unresolved, and calling it throws <see cref=\"InvalidOperationException\"/>.");
        Text.Lines(text, 1, "/// </summary>");
        Text.Lines(text, 1, "public static void Load(Func<string, nint> getProcAddress)");
        Text.Lines(text, 1, "{");
        Text.Lines(text, 2, "ArgumentNullException.ThrowIfNull(getProcAddress);");
        foreach (var signature in signatures.Where(s => !s.Global && s.Command.Name != "vkGetInstanceProcAddr"))
        {
            Text.Lines(text, 2, LoadLine(signature.Command, signature.Pointer, "getProcAddress"));
        }

        Text.Lines(text, 2, "IsLoaded = true;");
        Text.Lines(text, 1, "}");
        text.Append('\n');
        Text.Lines(text, 1, "private static nint GetInstanceProc(VkInstance instance, string name)");
        Text.Lines(text, 1, "{");
        Text.Lines(text, 2, "var function = s_vkGetInstanceProcAddr;");
        Text.Lines(text, 2, "if (function == null)");
        Text.Lines(text, 2, "{");
        Text.Lines(text, 3, "ThrowNotLoaded(\"vkGetInstanceProcAddr\");");
        Text.Lines(text, 2, "}");
        text.Append('\n');
        Text.Lines(text, 2, "var bytes = Encoding.ASCII.GetBytes(name + \"\\0\");");
        Text.Lines(text, 2, "fixed (byte* pName = bytes)");
        Text.Lines(text, 2, "{");
        Text.Lines(text, 3, "return function(instance, pName);");
        Text.Lines(text, 2, "}");
        Text.Lines(text, 1, "}");
        text.Append('\n');
        Text.Lines(text, 1, "private static nint Resolve(Func<string, nint> getExport, string name)");
        Text.Lines(text, 1, "{");
        Text.Lines(text, 2, "var address = getExport(name);");
        Text.Lines(text, 2, "return address != 0 ? address : throw new EntryPointNotFoundException(\"The Vulkan loader does not provide \" + name + \".\");");
        Text.Lines(text, 1, "}");
        text.Append('\n');
        Text.Lines(text, 1, "[DoesNotReturn]");
        Text.Lines(text, 1, "private static void ThrowNotLoaded(string name) => throw new InvalidOperationException(name + \" was called before Load resolved it.\");");

        foreach (var (command, returns, parameters, _, _) in signatures)
        {
            text.Append('\n');
            var list = string.Join(", ", command.Params.Select((p, i) => parameters[i] + " " + EscapeName(p.Name)));
            var arguments = string.Join(", ", command.Params.Select(p => EscapeName(p.Name)));
            Text.Lines(text, 1, $"/// <summary>Calls the native <c>{command.Name}</c>.</summary>");
            Text.Lines(text, 1, $"public static {returns} {command.Name}({list})");
            Text.Lines(text, 1, "{");
            Text.Lines(text, 2, $"var function = s_{command.Name};");
            Text.Lines(text, 2, "if (function == null)");
            Text.Lines(text, 2, "{");
            Text.Lines(text, 3, $"ThrowNotLoaded(\"{command.Name}\");");
            Text.Lines(text, 2, "}");
            Text.Lines(text, 2, (returns == "void" ? string.Empty : "return ") + $"function({arguments});");
            Text.Lines(text, 1, "}");
        }

        text.Append("}\n");
        return text.ToString();
    }

    private static string LoadLine(VkCommandDef command, string pointer, string lookup) =>
        command.IsCore
            ? $"s_{command.Name} = ({pointer})Resolve({lookup}, \"{command.Name}\");"
            : $"s_{command.Name} = ({pointer}){lookup}(\"{command.Name}\");";

    private string EmitLayout()
    {
        var text = new StringBuilder(Header());
        text.Append("\nusing System.Collections.Generic;\nusing ").Append(_config.Namespace).Append(";\n\nnamespace ").Append(_config.Namespace).Append(".Tests;\n\n");
        text.Append("/// <summary>The C size and field offsets of every bound struct and union, as the generator computed them from the registry.</summary>\n");
        text.Append("internal static unsafe class VulkanLayout\n{\n");
        Text.Lines(text, 1, "/// <summary>Compares each C# struct with its C layout; returns one line per difference (none when they agree).</summary>");
        Text.Lines(text, 1, "public static List<string> Verify()");
        Text.Lines(text, 1, "{");
        Text.Lines(text, 2, "var failures = new List<string>();");
        foreach (var name in _records)
        {
            var layout = _layouts[name];
            Text.Lines(text, 2, "{");
            Text.Lines(text, 3, $"var value = new {name}();");
            Text.Lines(text, 3, $"Check(failures, \"{name}\", sizeof({name}), {layout.Size.ToString(CultureInfo.InvariantCulture)});");
            foreach (var field in layout.Fields)
            {
                var access = EscapeName(field.Member.Name);
                var address = field.Member.Arrays.Count == 0 ? $"(byte*)&value.{access}" : field.FixedElement is null ? $"(byte*)&value.{access}" : $"(byte*)value.{access}";
                Text.Lines(text, 3, $"Check(failures, \"{name}.{field.Member.Name}\", (int)({address} - (byte*)&value), {field.Offset.ToString(CultureInfo.InvariantCulture)});");
            }

            Text.Lines(text, 2, "}");
        }

        Text.Lines(text, 2, "return failures;");
        Text.Lines(text, 1, "}");
        text.Append('\n');
        Text.Lines(text, 1, "private static void Check(List<string> failures, string what, int actual, int expected)");
        Text.Lines(text, 1, "{");
        Text.Lines(text, 2, "if (actual != expected)");
        Text.Lines(text, 2, "{");
        Text.Lines(text, 3, "failures.Add(what + \": C# has \" + actual + \", C has \" + expected);");
        Text.Lines(text, 2, "}");
        Text.Lines(text, 1, "}");
        text.Append("}\n");
        return text.ToString();
    }
}
