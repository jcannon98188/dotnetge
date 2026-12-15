using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace DotNetGE.Tools.Bindgen;

/// <summary>A C type resolved to C#: its spelling there, its C size and alignment (x64, pointers are eight bytes) and the enum or record it needs.</summary>
internal sealed record Resolved(string CSharp, int Size, int Align, string? Record, bool ByValue, bool IsEnum);

/// <summary>Resolves C types, walks what the bound functions and listed types need, and writes the C#.</summary>
internal sealed partial class Emitter
{
    private static readonly Dictionary<string, (string CSharp, int Size)> Primitives = new(StringComparer.Ordinal)
    {
        ["bool"] = ("byte", 1),
        ["char"] = ("byte", 1),
        ["signed char"] = ("sbyte", 1),
        ["unsigned char"] = ("byte", 1),
        ["short"] = ("short", 2),
        ["unsigned short"] = ("ushort", 2),
        ["int"] = ("int", 4),
        ["unsigned"] = ("uint", 4),
        ["unsigned int"] = ("uint", 4),
        ["long long"] = ("long", 8),
        ["unsigned long long"] = ("ulong", 8),
        ["float"] = ("float", 4),
        ["double"] = ("double", 8),
        ["size_t"] = ("nuint", 8),
        ["uintptr_t"] = ("nuint", 8),
        ["intptr_t"] = ("nint", 8),
        ["Uint8"] = ("byte", 1),
        ["Sint8"] = ("sbyte", 1),
        ["Uint16"] = ("ushort", 2),
        ["Sint16"] = ("short", 2),
        ["Uint32"] = ("uint", 4),
        ["Sint32"] = ("int", 4),
        ["Uint64"] = ("ulong", 8),
        ["Sint64"] = ("long", 8),
    };

    private static readonly HashSet<string> Keywords = new(StringComparer.Ordinal)
    {
        "abstract", "as", "base", "bool", "break", "byte", "case", "catch", "char", "checked", "class", "const", "continue", "decimal", "default", "delegate",
        "do", "double", "else", "enum", "event", "explicit", "extern", "false", "finally", "fixed", "float", "for", "foreach", "goto", "if", "implicit", "in",
        "int", "interface", "internal", "is", "lock", "long", "namespace", "new", "null", "object", "operator", "out", "override", "params", "private",
        "protected", "public", "readonly", "ref", "return", "sbyte", "sealed", "short", "sizeof", "stackalloc", "static", "string", "struct", "switch",
        "this", "throw", "true", "try", "typeof", "uint", "ulong", "unchecked", "unsafe", "ushort", "using", "virtual", "void", "volatile", "while",
    };

    private readonly BindgenConfig _config;
    private readonly HeaderModel _model;

    internal HeaderModel Model => _model;

    public Emitter(BindgenConfig config, HeaderModel model)
    {
        _config = config;
        _model = model;
    }

    public GeneratedOutput Emit()
    {
        var functions = _config.Functions.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).Select(Function).ToList();
        var needed = new TypeClosure(this);
        foreach (var function in functions)
        {
            needed.Add(function.Returns, function.Name);
            foreach (var parameter in function.Params)
            {
                needed.Add(parameter.Type, function.Name);
            }
        }

        foreach (var type in _config.Types)
        {
            needed.AddRoot(type);
        }

        return new GeneratedOutput(EmitTypes(needed), EmitConstants(), EmitFunctions(functions), EmitLayout(needed));
    }

    private CFunction Function(string name)
    {
        if (!_model.Functions.TryGetValue(name, out var function))
        {
            throw new BindgenException($"The config binds function '{name}', but no header (or config declaration) declares it.");
        }

        if (function.Problem is not null)
        {
            throw new BindgenException(function.Problem);
        }

        return function;
    }

    /// <summary>Resolves a C type, following typedefs, to its C# spelling.</summary>
    internal Resolved Resolve(CType type, string origin)
    {
        var name = type.Name;
        var pointers = type.Pointers;
        for (var hops = 0; hops < 32; hops++)
        {
            if (_config.TypeOverrides.TryGetValue(name, out var overridden))
            {
                return Pointer(overridden, SizeOfPrimitive(overridden), pointers, null, false, false);
            }

            if (_model.Typedefs.TryGetValue(name, out var typedef))
            {
                if (typedef.IsFunctionPointer || typedef.Target is null)
                {
                    return Pointer("nint", 8, pointers, null, false, false);
                }

                name = typedef.Target.Name;
                pointers += typedef.Target.Pointers;
                continue;
            }

            break;
        }

        if (name == "void")
        {
            return pointers == 0 ? new Resolved("void", 0, 1, null, false, false) : Pointer("void", 8, pointers, null, false, false);
        }

        if (Primitives.TryGetValue(name, out var primitive))
        {
            return Pointer(primitive.CSharp, primitive.Size, pointers, null, false, false);
        }

        if (_model.Enums.ContainsKey(name))
        {
            return Pointer(name, 4, pointers, name, true, true);
        }

        if (_model.Records.TryGetValue(name, out var record))
        {
            return Pointer(name, 0, pointers, record.Name, true, false);
        }

        throw new BindgenException($"{origin} uses the type '{name}', which no header read declares: add its header to the config, or map it with typeOverrides.");
    }

    private static Resolved Pointer(string csharp, int size, int pointers, string? record, bool byValueIfNoPointer, bool isEnum) =>
        pointers == 0
            ? new Resolved(csharp, size, Math.Max(size, 1), record, byValueIfNoPointer, isEnum)
            : new Resolved(csharp + new string('*', pointers), 8, 8, record, false, isEnum);

    private static int SizeOfPrimitive(string csharp) =>
        csharp switch
        {
            "byte" or "sbyte" => 1,
            "short" or "ushort" => 2,
            "int" or "uint" or "float" => 4,
            _ => 8,
        };

    internal static string EscapeName(string name) => Keywords.Contains(name) ? "@" + name : name;

    private string EmitFunctions(List<CFunction> functions)
    {
        var text = new StringBuilder(Text.Header(_config));
        text.Append("\nusing System;\nusing System.Diagnostics.CodeAnalysis;\n\nnamespace ").Append(_config.Namespace).Append(";\n\n");
        text.Append("public static unsafe partial class ").Append(_config.ClassName).Append('\n').Append("{\n");
        var signatures = new List<(CFunction Function, string Returns, string[] Parameters, string Pointer)>();
        foreach (var function in functions)
        {
            var returns = Resolve(function.Returns, function.Name).CSharp;
            var parameters = function.Params.Select(p => Resolve(p.Type, function.Name).CSharp).ToArray();
            var pointer = "delegate* unmanaged[Cdecl]<" + string.Join(", ", parameters.Append(returns)) + ">";
            signatures.Add((function, returns, parameters, pointer));
        }

        foreach (var signature in signatures)
        {
            Text.Lines(text, 1, $"private static {signature.Pointer} s_{signature.Function.Name};");
        }

        text.Append('\n');
        Text.Lines(text, 1, "/// <summary>True once <see cref=\"Load\"/> has resolved every bound function.</summary>");
        Text.Lines(text, 1, "public static bool IsLoaded { get; private set; }");
        text.Append('\n');
        Text.Lines(text, 1, "/// <summary>");
        Text.Lines(text, 1, "/// Resolves every bound function by its export name through <paramref name=\"getExport\"/> (the caller loads the native library and passes its export lookup,");
        Text.Lines(text, 1, "/// so these bindings never touch the loader). Throws <see cref=\"EntryPointNotFoundException\"/> naming the first function the library lacks.");
        Text.Lines(text, 1, "/// </summary>");
        Text.Lines(text, 1, "public static void Load(Func<string, nint> getExport)");
        Text.Lines(text, 1, "{");
        Text.Lines(text, 2, "ArgumentNullException.ThrowIfNull(getExport);");
        foreach (var signature in signatures)
        {
            Text.Lines(text, 2, $"s_{signature.Function.Name} = ({signature.Pointer})Resolve(getExport, \"{signature.Function.Name}\");");
        }

        Text.Lines(text, 2, "IsLoaded = true;");
        Text.Lines(text, 1, "}");
        text.Append('\n');
        Text.Lines(text, 1, "private static nint Resolve(Func<string, nint> getExport, string name)");
        Text.Lines(text, 1, "{");
        Text.Lines(text, 2, "var address = getExport(name);");
        Text.Lines(text, 2, "return address != 0 ? address : throw new EntryPointNotFoundException(\"The native library does not export \" + name + \".\");");
        Text.Lines(text, 1, "}");
        text.Append('\n');
        Text.Lines(text, 1, "[DoesNotReturn]");
        Text.Lines(text, 1, "private static void ThrowNotLoaded(string name) => throw new InvalidOperationException(name + \" was called before Load resolved the native library.\");");

        foreach (var (function, returns, parameters, _) in signatures)
        {
            text.Append('\n');
            var list = string.Join(", ", function.Params.Select((p, i) => parameters[i] + " " + EscapeName(p.Name)));
            var arguments = string.Join(", ", function.Params.Select(p => EscapeName(p.Name)));
            Text.Lines(text, 1, $"/// <summary>Calls the native <c>{function.Name}</c>.</summary>");
            Text.Lines(text, 1, $"public static {returns} {function.Name}({list})");
            Text.Lines(text, 1, "{");
            Text.Lines(text, 2, $"var function = s_{function.Name};");
            Text.Lines(text, 2, "if (function == null)");
            Text.Lines(text, 2, "{");
            Text.Lines(text, 3, $"ThrowNotLoaded(\"{function.Name}\");");
            Text.Lines(text, 2, "}");
            Text.Lines(text, 2, (returns == "void" ? string.Empty : "return ") + $"function({arguments});");
            Text.Lines(text, 1, "}");
        }

        text.Append("}\n");
        return text.ToString();
    }

    private string EmitTypes(TypeClosure needed) => Text.Header(_config) + "\nusing System.Runtime.InteropServices;\n\nnamespace " + _config.Namespace + ";\n" + needed.EmitTypes();

    private string EmitConstants()
    {
        var text = new StringBuilder(Text.Header(_config));
        text.Append("\nusing System;\n\nnamespace ").Append(_config.Namespace).Append(";\n\n");
        text.Append("public static partial class ").Append(_config.ClassName).Append("\n{\n");
        var written = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var wanted in _config.Constants.Distinct(StringComparer.Ordinal))
        {
            var prefix = wanted.EndsWith('*');
            var stem = prefix ? wanted[..^1] : wanted;
            var matches = _model.Defines.Values.Where(d => prefix ? d.Name.StartsWith(stem, StringComparison.Ordinal) : d.Name == wanted).ToList();
            if (matches.Count == 0)
            {
                throw new BindgenException($"The config binds constant '{wanted}', but no header read defines anything by that name.");
            }

            foreach (var define in matches)
            {
                var line = ConstantLine(define, prefix);
                if (line is not null)
                {
                    written[define.Name] = line;
                }
            }
        }

        foreach (var line in written.Values)
        {
            Text.Lines(text, 1, line);
        }

        text.Append("}\n");
        return text.ToString();
    }

    /// <summary>The C# line for one <c>#define</c>; null when a prefix match is not a constant this generator can bind (an exact name that cannot be bound is an error).</summary>
    private string? ConstantLine(CDefine define, bool skipUnbindable)
    {
        try
        {
            var tokens = CLexer.Lex(define.Value);
            if (tokens.Count == 1 && tokens[0].Kind == TokenKind.String)
            {
                return $"public static ReadOnlySpan<byte> {EscapeName(define.Name)} => {tokens[0].Text}u8;";
            }

            if (tokens.Count == 0)
            {
                throw new BindgenException($"The constant '{define.Name}' has no value.");
            }

            var value = Evaluate(tokens);
            return $"public const {value.CSharpType} {EscapeName(define.Name)} = {value.Literal};";
        }
        catch (BindgenException) when (skipUnbindable)
        {
            return null;
        }
        catch (BindgenException error)
        {
            throw new BindgenException($"The config binds constant '{define.Name}', which cannot be bound: {error.Message}");
        }
    }

    private string EmitLayout(TypeClosure needed) => needed.EmitLayout(_config);
}
