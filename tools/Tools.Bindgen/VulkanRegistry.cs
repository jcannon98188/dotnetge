using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Xml.Linq;

namespace DotNetGE.Tools.Bindgen;

/// <summary>One member of a structure or union, or one parameter of a command, as the registry declares it.</summary>
internal sealed class VkMember
{
    public string Name = "";
    public string Type = "";
    public int Pointers;
    public List<string> Arrays = [];
    public int BitWidth;
    public string? Values;
}

/// <summary>A type the registry declares: a base type, flags type, handle, enumeration, structure, union or function pointer.</summary>
internal sealed class VkTypeDef
{
    public string Name = "";
    public string Category = "";
    public List<VkMember> Members = [];

    /// <summary>For a base type, the C type it names; for a flags type, <c>VkFlags</c> or <c>VkFlags64</c>.</summary>
    public string Underlying = "";

    /// <summary>For a flags type, the enumeration that holds its bits, if any.</summary>
    public string? Bits;

    public bool Dispatchable;
}

internal sealed class VkEnumValue
{
    public string Name = "";
    public long Value;
}

internal sealed class VkEnumDef
{
    public string Name = "";
    public bool IsBitmask;
    public bool Is64;
    public List<VkEnumValue> Values = [];
    public List<(string Name, string Target)> Aliases = [];
}

internal sealed class VkCommandDef
{
    public string Name = "";
    public string ReturnType = "void";
    public int ReturnPointers;
    public List<VkMember> Params = [];

    /// <summary>The <c>feature</c> or <c>extension</c> that requires the command.</summary>
    public string Owner = "";

    public bool IsCore;
}

internal sealed class VkConstantDef
{
    public string Name = "";
    public string Type = "uint32_t";

    /// <summary>The value as C# source (a number, an expression or a string literal).</summary>
    public string Source = "";

    public bool IsString;
}

/// <summary>
/// The parts of <c>vk.xml</c> the generator reads: types, enumerations (with the values features and extensions add), API constants and commands.
/// Registry entries for the Vulkan SC profile are ignored.
/// </summary>
internal sealed class VkRegistry
{
    private readonly Dictionary<string, VkTypeDef> _types = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _typeAliases = new(StringComparer.Ordinal);
    private readonly Dictionary<string, VkEnumDef> _enums = new(StringComparer.Ordinal);
    private readonly Dictionary<string, VkCommandDef> _commands = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _commandAliases = new(StringComparer.Ordinal);
    private readonly Dictionary<string, VkConstantDef> _constants = new(StringComparer.Ordinal);
    private readonly HashSet<string> _externalTypes = new(StringComparer.Ordinal);

    public IReadOnlyDictionary<string, VkTypeDef> Types => _types;

    public IReadOnlyDictionary<string, VkEnumDef> Enums => _enums;

    public IReadOnlyDictionary<string, VkCommandDef> Commands => _commands;

    public IReadOnlyDictionary<string, VkConstantDef> Constants => _constants;

    public bool IsExternal(string name) => _externalTypes.Contains(name);

    /// <summary>Follows alias declarations to the type that is really declared.</summary>
    public string Canonical(string name)
    {
        var guard = 0;
        while (_typeAliases.TryGetValue(name, out var target) && guard++ < 16)
        {
            name = target;
        }

        return name;
    }

    public static VkRegistry Parse(string xml, VulkanBindgenConfig config)
    {
        XDocument document;
        try
        {
            document = XDocument.Parse(xml);
        }
        catch (System.Xml.XmlException error)
        {
            throw new BindgenException("The Vulkan registry is not well-formed XML: " + error.Message);
        }

        var root = document.Root ?? throw new BindgenException("The Vulkan registry is empty.");
        var registry = new VkRegistry();
        foreach (var types in root.Elements("types"))
        {
            foreach (var type in types.Elements("type"))
            {
                registry.ReadType(type);
            }
        }

        foreach (var enums in root.Elements("enums"))
        {
            registry.ReadEnums(enums);
        }

        foreach (var commands in root.Elements("commands"))
        {
            foreach (var command in commands.Elements("command"))
            {
                registry.ReadCommand(command);
            }
        }

        var featureElements = root.Elements("feature")
            .Where(f => IsVulkan((string?)f.Attribute("api")))
            .GroupBy(f => (string?)f.Attribute("name") ?? "", StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        var features = new HashSet<string>(config.Features, StringComparer.Ordinal);
        var extensions = new HashSet<string>(config.Extensions, StringComparer.Ordinal);
        var seen = new HashSet<string>(StringComparer.Ordinal);

        // A core version depends on the internal base, compute and graphics interface features, which hold its commands and enum values.
        var included = new SortedSet<string>(StringComparer.Ordinal);
        var work = new Stack<string>(config.Features);
        while (work.Count > 0)
        {
            var name = work.Pop();
            if (!featureElements.TryGetValue(name, out var element) || !included.Add(name))
            {
                continue;
            }

            seen.Add(name);
            foreach (var dependency in ((string?)element.Attribute("depends") ?? string.Empty).Split(['+', ',', '(', ')'], StringSplitOptions.RemoveEmptyEntries))
            {
                work.Push(dependency.Trim());
            }
        }

        foreach (var name in included)
        {
            registry.ReadRequirements(featureElements[name], name, "0", isCore: true);
        }

        foreach (var extension in root.Elements("extensions").Elements("extension"))
        {
            var name = (string?)extension.Attribute("name") ?? "";
            if (extensions.Contains(name))
            {
                if (!IsVulkan((string?)extension.Attribute("supported")))
                {
                    throw new BindgenException($"The config binds the extension {name}, which the registry does not mark as supported by Vulkan.");
                }

                seen.Add(name);
                registry.ReadRequirements(extension, name, (string?)extension.Attribute("number") ?? "0", isCore: false);
            }
        }

        foreach (var wanted in config.Features.Concat(config.Extensions))
        {
            if (!seen.Contains(wanted))
            {
                throw new BindgenException($"The config binds '{wanted}', which is not a Vulkan feature or extension of this registry.");
            }
        }

        registry.ApplyCommandAliases();
        return registry;
    }

    private static bool IsVulkan(string? api) => api is null || api.Split(',').Contains("vulkan", StringComparer.Ordinal);

    private static bool NotSc(XElement element) => IsVulkan((string?)element.Attribute("api"));

    private void ReadType(XElement type)
    {
        if (!NotSc(type))
        {
            return;
        }

        var category = (string?)type.Attribute("category");
        var attributeName = (string?)type.Attribute("name");
        var alias = (string?)type.Attribute("alias");
        if (alias is not null && attributeName is not null)
        {
            _typeAliases[attributeName] = alias;
            return;
        }

        if (category is null)
        {
            if (attributeName is not null)
            {
                _externalTypes.Add(attributeName);
            }

            return;
        }

        var name = attributeName ?? (string?)type.Element("name") ?? (string?)type.Element("proto")?.Element("name") ?? "";
        switch (category)
        {
            case "basetype":
            {
                var underlying = (string?)type.Element("type");
                if (name.Length > 0 && underlying is not null)
                {
                    _types[name] = new VkTypeDef { Name = name, Category = "basetype", Underlying = underlying };
                }
                else if (name.Length > 0)
                {
                    _externalTypes.Add(name);
                }

                break;
            }

            case "bitmask":
                _types[name] = new VkTypeDef
                {
                    Name = name,
                    Category = "bitmask",
                    Underlying = (string?)type.Element("type") ?? "VkFlags",
                    Bits = (string?)type.Attribute("requires") ?? (string?)type.Attribute("bitvalues"),
                };
                break;
            case "handle":
                _types[name] = new VkTypeDef { Name = name, Category = "handle", Dispatchable = (string?)type.Element("type") == "VK_DEFINE_HANDLE" };
                break;
            case "enum":
                _types[name] = new VkTypeDef { Name = name, Category = "enum" };
                break;
            case "funcpointer":
                _types[name] = new VkTypeDef { Name = name, Category = "funcpointer" };
                break;
            case "struct":
            case "union":
            {
                var definition = new VkTypeDef { Name = name, Category = category };
                foreach (var member in type.Elements("member"))
                {
                    if (NotSc(member))
                    {
                        definition.Members.Add(ReadMember(member, name));
                    }
                }

                _types[name] = definition;
                break;
            }
        }
    }

    private static VkMember ReadMember(XElement element, string owner)
    {
        var member = new VkMember { Values = (string?)element.Attribute("values") };
        var before = new StringBuilder();
        var between = new StringBuilder();
        var after = new StringBuilder();
        var stage = 0; // 0 before the type, 1 between type and name, 2 after the name
        foreach (var node in element.Nodes())
        {
            switch (node)
            {
                case XElement { Name.LocalName: "type" } typeElement:
                    member.Type = typeElement.Value;
                    stage = 1;
                    break;
                case XElement { Name.LocalName: "name" } nameElement:
                    member.Name = nameElement.Value;
                    stage = 2;
                    break;
                case XElement { Name.LocalName: "enum" } enumElement:
                    after.Append(enumElement.Value);
                    break;
                case XElement { Name.LocalName: "comment" }:
                    break;
                case XText text:
                    (stage == 0 ? before : stage == 1 ? between : after).Append(text.Value);
                    break;
            }
        }

        if (member.Type.Length == 0 || member.Name.Length == 0)
        {
            throw new BindgenException($"The registry member of {owner} has no type or no name: {element}");
        }

        member.Pointers = between.ToString().Count(c => c == '*');
        var tail = after.ToString();
        var colon = tail.IndexOf(':', StringComparison.Ordinal);
        if (colon >= 0)
        {
            member.BitWidth = int.Parse(tail[(colon + 1)..].Trim(), CultureInfo.InvariantCulture);
            tail = tail[..colon];
        }

        foreach (var part in tail.Split('['))
        {
            var size = part.Replace("]", string.Empty, StringComparison.Ordinal).Trim();
            if (size.Length > 0)
            {
                member.Arrays.Add(size);
            }
        }

        return member;
    }

    private void ReadEnums(XElement enums)
    {
        var name = (string?)enums.Attribute("name") ?? "";
        var kind = (string?)enums.Attribute("type");
        if (name == "API Constants")
        {
            foreach (var entry in enums.Elements("enum"))
            {
                ReadConstant(entry, (string?)entry.Attribute("name") ?? "");
            }

            return;
        }

        if (kind is not ("enum" or "bitmask") || !NotSc(enums))
        {
            return;
        }

        var definition = new VkEnumDef { Name = name, IsBitmask = kind == "bitmask", Is64 = (string?)enums.Attribute("bitwidth") == "64" };
        foreach (var entry in enums.Elements("enum"))
        {
            if (NotSc(entry))
            {
                AddEnumEntry(definition, entry, extensionNumber: 0);
            }
        }

        _enums[name] = definition;
    }

    private void ReadConstant(XElement entry, string name)
    {
        var alias = (string?)entry.Attribute("alias");
        if (alias is not null)
        {
            if (_constants.TryGetValue(alias, out var target))
            {
                _constants[name] = new VkConstantDef { Name = name, Type = target.Type, Source = target.Source, IsString = target.IsString };
            }

            return;
        }

        var type = (string?)entry.Attribute("type") ?? "uint32_t";
        var value = ((string?)entry.Attribute("value") ?? string.Empty).Trim();
        if (value.StartsWith('"'))
        {
            _constants[name] = new VkConstantDef { Name = name, Type = "string", Source = value, IsString = true };
            return;
        }

        _constants[name] = new VkConstantDef { Name = name, Type = type, Source = ConstantSource(name, type, value) };
    }

    private static string ConstantSource(string name, string type, string value)
    {
        var unsigned64 = type == "uint64_t";
        switch (value)
        {
            case "(~0U)":
                return "~0u";
            case "(~1U)":
                return "~1u";
            case "(~2U)":
                return "~2u";
            case "(~0U-1)":
                return "~0u - 1u";
            case "(~0U-2)":
                return "~0u - 2u";
            case "(~0ULL)":
                return "~0ul";
        }

        if (value.EndsWith('F') || value.EndsWith('f'))
        {
            return value[..^1].Replace(".0", ".0", StringComparison.Ordinal) + "f";
        }

        if (long.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var number))
        {
            return number.ToString(CultureInfo.InvariantCulture) + (unsigned64 ? "ul" : string.Empty);
        }

        throw new BindgenException($"The registry constant {name} has the value '{value}', which the generator cannot read.");
    }

    private static long ParseInteger(string text, string context)
    {
        var value = text.Trim().TrimEnd('U', 'L', 'u', 'l');
        var negative = value.StartsWith('-');
        if (negative)
        {
            value = value[1..];
        }

        long parsed;
        if (value.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
        {
            parsed = unchecked((long)ulong.Parse(value[2..], NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture));
        }
        else if (!long.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out parsed))
        {
            throw new BindgenException($"The registry value '{text}' of {context} is not a number.");
        }

        return negative ? -parsed : parsed;
    }

    private void AddEnumEntry(VkEnumDef definition, XElement entry, int extensionNumber)
    {
        var name = (string?)entry.Attribute("name") ?? "";
        var alias = (string?)entry.Attribute("alias");
        if (alias is not null)
        {
            definition.Aliases.Add((name, alias));
            return;
        }

        long value;
        var bitpos = (string?)entry.Attribute("bitpos");
        var offset = (string?)entry.Attribute("offset");
        if (bitpos is not null)
        {
            value = 1L << int.Parse(bitpos, CultureInfo.InvariantCulture);
        }
        else if (offset is not null)
        {
            var number = (string?)entry.Attribute("extnumber") is { } own ? int.Parse(own, CultureInfo.InvariantCulture) : extensionNumber;
            value = 1_000_000_000L + ((number - 1) * 1000L) + int.Parse(offset, CultureInfo.InvariantCulture);
            if ((string?)entry.Attribute("dir") == "-")
            {
                value = -value;
            }
        }
        else
        {
            value = ParseInteger((string?)entry.Attribute("value") ?? "0", name);
        }

        if (definition.Values.All(v => v.Name != name))
        {
            definition.Values.Add(new VkEnumValue { Name = name, Value = value });
        }
    }

    private void ReadRequirements(XElement owner, string ownerName, string number, bool isCore)
    {
        var extensionNumber = int.Parse(number, CultureInfo.InvariantCulture);
        foreach (var require in owner.Elements("require"))
        {
            if (!NotSc(require))
            {
                continue;
            }

            foreach (var entry in require.Elements())
            {
                switch (entry.Name.LocalName)
                {
                    case "command":
                    {
                        var name = (string?)entry.Attribute("name") ?? "";
                        _commandOwners.TryAdd(name, (ownerName, isCore));
                        break;
                    }

                    case "enum":
                    {
                        var extends = (string?)entry.Attribute("extends");
                        var name = (string?)entry.Attribute("name") ?? "";
                        if (extends is not null)
                        {
                            if (_enums.TryGetValue(extends, out var target))
                            {
                                AddEnumEntry(target, entry, extensionNumber);
                            }
                            else if (_typeAliases.TryGetValue(extends, out var canonical) && _enums.TryGetValue(canonical, out var aliased))
                            {
                                AddEnumEntry(aliased, entry, extensionNumber);
                            }
                        }
                        else if (name.Length > 0 && ((string?)entry.Attribute("value") is not null || (string?)entry.Attribute("alias") is not null))
                        {
                            ReadConstant(entry, name);
                        }

                        break;
                    }
                }
            }
        }
    }

    private readonly Dictionary<string, (string Owner, bool IsCore)> _commandOwners = new(StringComparer.Ordinal);

    private void ReadCommand(XElement command)
    {
        if (!NotSc(command))
        {
            return;
        }

        var alias = (string?)command.Attribute("alias");
        var attributeName = (string?)command.Attribute("name");
        if (alias is not null && attributeName is not null)
        {
            _commandAliases[attributeName] = alias;
            return;
        }

        var proto = command.Element("proto") ?? throw new BindgenException("A registry command has no prototype: " + command);
        var returnMember = ReadMember(proto, "a command prototype");
        var definition = new VkCommandDef { Name = returnMember.Name, ReturnType = returnMember.Type, ReturnPointers = returnMember.Pointers };
        foreach (var parameter in command.Elements("param"))
        {
            if (NotSc(parameter))
            {
                var member = ReadMember(parameter, definition.Name);
                if (member.Arrays.Count > 0)
                {
                    member.Pointers++;
                    member.Arrays.Clear();
                }

                definition.Params.Add(member);
            }
        }

        _commands[definition.Name] = definition;
    }

    private void ApplyCommandAliases()
    {
        foreach (var (alias, target) in _commandAliases)
        {
            var guard = 0;
            var resolved = target;
            while (_commandAliases.TryGetValue(resolved, out var next) && guard++ < 8)
            {
                resolved = next;
            }

            if (!_commands.ContainsKey(alias) && _commands.TryGetValue(resolved, out var original))
            {
                _commands[alias] = new VkCommandDef { Name = alias, ReturnType = original.ReturnType, ReturnPointers = original.ReturnPointers, Params = original.Params };
            }
        }

        foreach (var (name, owner) in _commandOwners)
        {
            if (_commands.TryGetValue(name, out var command))
            {
                command.Owner = owner.Owner;
                command.IsCore = owner.IsCore;
            }
        }
    }
}
