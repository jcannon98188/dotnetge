using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace DotNetGE.Core.Generators;

/// <summary>
/// Builds the Component descriptors (ADR 0002): every <c>[Component]</c> struct gets an <c>IComponent</c> implementation with a
/// reflection-free <c>ComponentDescriptor</c>, and the assembly gets a <c>GeneratedComponents.All</c> registry of them.
/// </summary>
[Generator(LanguageNames.CSharp)]
public sealed class ComponentGenerator : IIncrementalGenerator
{
    private const string ComponentAttributeMetadataName = "DotNetGE.Ecs.ComponentAttribute";
    private const string DescriptorMetadataName = "DotNetGE.Ecs.ComponentDescriptor";
    private const string TextHandleMetadataName = "DotNetGE.Ecs.TextHandle";
    private const string ReplicatedMetadataName = "DotNetGE.Ecs.ReplicatedAttribute";
    private const string ResourceAttributeMetadataName = "DotNetGE.Ecs.ResourceAttribute";
    private const string EventAttributeMetadataName = "DotNetGE.Ecs.EventAttribute";
    private const string ComponentKind = "Component";
    private const string ResourceKind = "Resource";
    private const string EventKind = "Event";

    private static readonly DiagnosticDescriptor NotPartial = new(
        "DNGECO001",
        "A Component must be a partial struct inside partial types",
        "[Component] struct '{0}' and every type that contains it must be declared 'partial', and it must not be a ref struct, so the generator can add its descriptor",
        "DotNetGE.Ecs",
        DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    private static readonly DiagnosticDescriptor NotUnmanaged = new(
        "DNGECO002",
        "A Component must be unmanaged",
        "[Component] struct '{0}' is not unmanaged: Components are plain bytes (ADR 0002), so keep managed data in a Service or Resource and refer to it by a handle",
        "DotNetGE.Ecs",
        DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    private static readonly DiagnosticDescriptor IsGeneric = new(
        "DNGECO003",
        "A Component must not be generic",
        "[Component] struct '{0}' or one of its containing types is generic; each Component is one concrete type (ADR 0002)",
        "DotNetGE.Ecs",
        DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    private static readonly DiagnosticDescriptor NotAccessible = new(
        "DNGECO004",
        "A Component must be reachable from the generated registry",
        "[Component] struct '{0}' or one of its containing types is private or protected, so the generated registry cannot reach it; make it internal or public",
        "DotNetGE.Ecs",
        DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    private static readonly DiagnosticDescriptor IdCollision = new(
        "DNGECO005",
        "Component stable ids must be unique",
        "Components '{0}' and '{1}' have the same 64-bit stable id; rename one of them",
        "DotNetGE.Ecs",
        DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    private static readonly DiagnosticDescriptor TextHandleNotAField = new(
        "DNGECO006",
        "A TextHandle in a Component must be a plain field",
        "[Component] struct '{0}' holds a TextHandle that the generator cannot locate (an auto-property or a field it cannot reach, or one inside an inline array); keep it in a plain field of an accessible struct so the text sweep can find it (ADR 0018)",
        "DotNetGE.Ecs",
        DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    private static readonly DiagnosticDescriptor StoreNotUnmanaged = new(
        "DNGECO022",
        "A Resource or Event must be unmanaged",
        "[{1}] struct '{0}' is not unmanaged: Resources and Events are plain bytes that Snapshots capture, so keep managed data in a Service and refer to it by a handle",
        "DotNetGE.Ecs",
        DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    private static readonly DiagnosticDescriptor StoreNotUsable = new(
        "DNGECO023",
        "A Resource or Event must be a concrete partial struct the generated registry can reach",
        "[{1}] struct '{0}' and every type that contains it must be declared 'partial', non-generic, not a ref struct and not private or protected, so the generator can add its descriptor and the registry can reach it",
        "DotNetGE.Ecs",
        DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    /// <inheritdoc />
    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        var components = context.SyntaxProvider
            .ForAttributeWithMetadataName(ComponentAttributeMetadataName, static (node, _) => node is StructDeclarationSyntax, static (ctx, _) => Describe(ctx, ComponentKind))
            .Collect();
        var resources = context.SyntaxProvider
            .ForAttributeWithMetadataName(ResourceAttributeMetadataName, static (node, _) => node is StructDeclarationSyntax, static (ctx, _) => Describe(ctx, ResourceKind))
            .Collect();
        var events = context.SyntaxProvider
            .ForAttributeWithMetadataName(EventAttributeMetadataName, static (node, _) => node is StructDeclarationSyntax, static (ctx, _) => Describe(ctx, EventKind))
            .Collect();
        var target = context.CompilationProvider
            .Select(static (compilation, _) => compilation.GetTypeByMetadataName(DescriptorMetadataName) is null ? null : Sanitize(compilation.AssemblyName ?? "Assembly"));

        context.RegisterSourceOutput(components.Combine(target), static (spc, input) => Emit(spc, input.Left, input.Right, ComponentKind));
        context.RegisterSourceOutput(resources.Combine(target), static (spc, input) => Emit(spc, input.Left, input.Right, ResourceKind));
        context.RegisterSourceOutput(events.Combine(target), static (spc, input) => Emit(spc, input.Left, input.Right, EventKind));
    }

    private static ComponentInfo Describe(GeneratorAttributeSyntaxContext context, string kind)
    {
        var symbol = (INamedTypeSymbol)context.TargetSymbol;
        var syntax = (StructDeclarationSyntax)context.TargetNode;
        var location = syntax.Identifier.GetLocation();
        var name = symbol.ToDisplayString(SymbolDisplayFormat.CSharpErrorMessageFormat);
        var chain = new List<INamedTypeSymbol>();
        for (var type = symbol; type is not null; type = type.ContainingType)
        {
            chain.Insert(0, type);
        }

        var isComponent = kind == ComponentKind;
        if (chain.Any(t => t.IsGenericType))
        {
            return ComponentInfo.Invalid(isComponent ? IsGeneric : StoreNotUsable, name, location, kind);
        }

        if (symbol.IsRefLikeType || chain.Any(t => !IsPartial(t)))
        {
            return ComponentInfo.Invalid(isComponent ? NotPartial : StoreNotUsable, name, location, kind);
        }

        if (!symbol.IsUnmanagedType)
        {
            return ComponentInfo.Invalid(isComponent ? NotUnmanaged : StoreNotUnmanaged, name, location, kind);
        }

        if (chain.Any(t => t.DeclaredAccessibility is Accessibility.Private or Accessibility.Protected or Accessibility.ProtectedAndInternal))
        {
            return ComponentInfo.Invalid(isComponent ? NotAccessible : StoreNotUsable, name, location, kind);
        }

        var paths = new List<string>();
        var textHandle = context.SemanticModel.Compilation.GetTypeByMetadataName(TextHandleMetadataName);
        if (textHandle is not null && !CollectTextPaths(context.SemanticModel.Compilation, symbol, symbol, string.Empty, textHandle, paths))
        {
            return ComponentInfo.Invalid(TextHandleNotAField, name, location, kind);
        }

        var isTag = !symbol.GetMembers().OfType<IFieldSymbol>().Any(f => !f.IsStatic && !f.IsConst);
        var containers = string.Join("\u0001", chain.Take(chain.Count - 1).Select(t => Keyword(t) + " " + t.Name));
        var ns = symbol.ContainingNamespace is { IsGlobalNamespace: false } n ? n.ToDisplayString() : string.Empty;

        var fields = new List<string>();
        var replicated = false;
        if (isComponent)
        {
            CollectFields(context.SemanticModel.Compilation, symbol, symbol, string.Empty, string.Empty, fields);
            replicated = symbol.GetAttributes().Any(a => a.AttributeClass?.ToDisplayString() == ReplicatedMetadataName);
        }

        return new ComponentInfo(name, ns, containers, symbol.Name, isTag, location, null, string.Join("\u0001", paths), string.Join("\u0001", fields), replicated, kind);
    }

    /// <summary>
    /// Lists the settable fields of <paramref name="type"/> for Scenes and JSON Schemas (ADR 0023): one entry per primitive, enum, <c>Entity</c>, <c>AssetRef&lt;T&gt;</c> and
    /// <c>TextHandle</c> field, following nested structs. Each entry is <c>kind U+0002 display-path U+0002 code-path U+0002 type</c>. A field the generated code cannot reach, or one of another
    /// type (a fixed buffer, a pointer), is left out and keeps its default when a Scene spawns.
    /// </summary>
    internal static void CollectFields(Compilation compilation, INamedTypeSymbol root, INamedTypeSymbol type, string displayPrefix, string codePrefix, List<string> fields)
    {
        foreach (var field in type.GetMembers().OfType<IFieldSymbol>())
        {
            if (field.IsStatic || field.IsConst || field.IsFixedSizeBuffer || field.AssociatedSymbol is not null || !compilation.IsSymbolAccessibleWithin(field, root))
            {
                continue;
            }

            var display = displayPrefix + (displayPrefix.Length == 0 ? string.Empty : ".") + field.Name;
            var code = codePrefix + (codePrefix.Length == 0 ? string.Empty : ".") + Identifier(field.Name);
            var fieldType = field.Type;
            var kind = KindOf(fieldType);
            if (kind is not null)
            {
                fields.Add(kind + "\u0002" + display + "\u0002" + code + "\u0002" + fieldType.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat));
            }
            else if (fieldType is INamedTypeSymbol { TypeKind: TypeKind.Struct, SpecialType: SpecialType.None } nested
                && !nested.GetAttributes().Any(a => a.AttributeClass?.ToDisplayString() == "System.Runtime.CompilerServices.InlineArrayAttribute"))
            {
                CollectFields(compilation, root, nested, display, code, fields);
            }
        }
    }

    private static string? KindOf(ITypeSymbol type)
    {
        if (type.TypeKind == TypeKind.Enum && type is INamedTypeSymbol { EnumUnderlyingType: { } underlying })
        {
            type = underlying;
        }

        switch (type.SpecialType)
        {
            case SpecialType.System_Boolean: return "Bool";
            case SpecialType.System_SByte: return "Int8";
            case SpecialType.System_Byte: return "UInt8";
            case SpecialType.System_Int16: return "Int16";
            case SpecialType.System_UInt16:
            case SpecialType.System_Char: return "UInt16";
            case SpecialType.System_Int32: return "Int32";
            case SpecialType.System_UInt32: return "UInt32";
            case SpecialType.System_Int64: return "Int64";
            case SpecialType.System_UInt64: return "UInt64";
            case SpecialType.System_Single: return "Single";
            case SpecialType.System_Double: return "Double";
        }

        var original = type.OriginalDefinition.ToDisplayString();
        return original switch
        {
            "DotNetGE.Ecs.Entity" => "Entity",
            "DotNetGE.Ecs.TextHandle" => "TextHandle",
            "DotNetGE.Assets.AssetRef<T>" => "AssetRef",
            _ => null,
        };
    }

    /// <summary>
    /// Lists the field paths (<c>Heading.Title</c>) of every <c>TextHandle</c> in <paramref name="type"/>, following nested structs. False when one cannot be
    /// reached by name: it backs an auto-property, is not accessible from the Component, or sits in an inline array.
    /// </summary>
    private static bool CollectTextPaths(Compilation compilation, INamedTypeSymbol root, INamedTypeSymbol type, string prefix, INamedTypeSymbol textHandle, List<string> paths)
    {
        foreach (var field in type.GetMembers().OfType<IFieldSymbol>())
        {
            if (field.IsStatic || field.IsConst || field.IsFixedSizeBuffer || field.Type is not INamedTypeSymbol fieldType)
            {
                continue;
            }

            var isText = SymbolEqualityComparer.Default.Equals(fieldType, textHandle);
            if (!isText && (fieldType.TypeKind != TypeKind.Struct || fieldType.SpecialType != SpecialType.None))
            {
                continue;
            }

            var reachable = field.AssociatedSymbol is null && compilation.IsSymbolAccessibleWithin(field, root);
            var path = prefix + (prefix.Length == 0 ? string.Empty : ".") + Identifier(field.Name);
            if (isText)
            {
                if (!reachable)
                {
                    return false;
                }

                paths.Add(path);
                continue;
            }

            var before = paths.Count;
            if (!CollectTextPaths(compilation, root, fieldType, path, textHandle, paths))
            {
                return false;
            }

            if (paths.Count > before && (!reachable || fieldType.GetAttributes().Any(a => a.AttributeClass?.ToDisplayString() == "System.Runtime.CompilerServices.InlineArrayAttribute")))
            {
                return false;
            }
        }

        return true;
    }

    internal static string Identifier(string name) =>
        Microsoft.CodeAnalysis.CSharp.SyntaxFacts.GetKeywordKind(name) != Microsoft.CodeAnalysis.CSharp.SyntaxKind.None
        || Microsoft.CodeAnalysis.CSharp.SyntaxFacts.GetContextualKeywordKind(name) != Microsoft.CodeAnalysis.CSharp.SyntaxKind.None
            ? "@" + name
            : name;

    internal static bool IsPartial(INamedTypeSymbol type) =>
        type.DeclaringSyntaxReferences.Length > 0
        && type.DeclaringSyntaxReferences.All(r => r.GetSyntax() is TypeDeclarationSyntax t && t.Modifiers.Any(m => m.Text == "partial"));

    internal static string Keyword(INamedTypeSymbol type) =>
        type.IsRecord ? (type.IsValueType ? "record struct" : "record") : type.TypeKind == TypeKind.Struct ? "struct" : type.TypeKind == TypeKind.Interface ? "interface" : "class";

    private static void Emit(SourceProductionContext context, ImmutableArray<ComponentInfo> found, string? targetNamespace, string kind)
    {
        var valid = new List<ComponentInfo>();
        foreach (var info in found)
        {
            if (info.Error is { } error)
            {
                context.ReportDiagnostic(Diagnostic.Create(error, info.Location, info.Name, kind));
            }
            else
            {
                valid.Add(info);
            }
        }

        if (targetNamespace is null)
        {
            return;
        }

        var sorted = valid.OrderBy(c => c.Name, StringComparer.Ordinal).ToList();
        var seen = new Dictionary<ulong, ComponentInfo>();
        foreach (var info in sorted)
        {
            if (seen.TryGetValue(info.StableId, out var other))
            {
                context.ReportDiagnostic(Diagnostic.Create(IdCollision, info.Location, other.Name, info.Name));
            }
            else
            {
                seen.Add(info.StableId, info);
            }

            context.AddSource(info.Name + "." + kind + ".g.cs", ComponentSource(info));
        }

        if (kind == ComponentKind)
        {
            context.AddSource("GeneratedComponents.g.cs", RegistrySource(targetNamespace, sorted));
        }
        else if (sorted.Count > 0)
        {
            // The Resource and Event registries exist only in an assembly that declares some, so an assembly without any generates what it always did.
            context.AddSource(kind == ResourceKind ? "GeneratedResources.g.cs" : "GeneratedEvents.g.cs", RegistrySource(targetNamespace, sorted, kind));
        }
    }

    private static string ComponentSource(ComponentInfo info)
    {
        var text = new StringBuilder();
        text.Append("// <auto-generated/>\n#nullable enable\n\n");
        var indent = string.Empty;
        if (info.Namespace.Length > 0)
        {
            text.Append("namespace ").Append(info.Namespace).Append("\n{\n");
            indent = "    ";
        }

        foreach (var container in info.Containers.Length == 0 ? Array.Empty<string>() : info.Containers.Split('\u0001'))
        {
            text.Append(indent).Append("partial ").Append(container).Append("\n").Append(indent).Append("{\n");
            indent += "    ";
        }

        var full = "global::" + info.Name;
        var size = info.IsTag ? "0" : "global::System.Runtime.CompilerServices.Unsafe.SizeOf<" + full + ">()";
        text.Append(indent).Append("partial struct ").Append(info.Identifier).Append(" : global::DotNetGE.Ecs.I").Append(info.Kind).Append('\n');
        text.Append(indent).Append("{\n");
        text.Append(indent).Append("    /// <summary>The generated descriptor of <see cref=\"").Append(info.Identifier).Append("\"/>.</summary>\n");
        text.Append(indent).Append("    public static global::DotNetGE.Ecs.ComponentDescriptor Descriptor { get; } = new global::DotNetGE.Ecs.ComponentDescriptor(\n");
        text.Append(indent).Append("        0x").Append(info.StableId.ToString("X16")).Append("UL,\n");
        text.Append(indent).Append("        ").Append(Literal(info.Name)).Append(",\n");
        text.Append(indent).Append("        ").Append(size).Append(",\n");
        var hasFields = info.Fields.Length > 0 || info.IsReplicated;
        if (info.TextPaths.Length == 0 && !hasFields)
        {
            text.Append(indent).Append("        ").Append(info.IsTag ? "true" : "false").Append(");\n");
        }
        else
        {
            text.Append(indent).Append("        ").Append(info.IsTag ? "true" : "false").Append(",\n");
            if (hasFields)
            {
                text.Append(indent).Append("        ").Append(info.TextPaths.Length == 0 ? "null" : "DotNetGETextHandleOffsets()").Append(",\n");
                text.Append(indent).Append("        ").Append(info.Fields.Length == 0 ? "null" : "DotNetGEFields()").Append(",\n");
                text.Append(indent).Append("        ").Append(info.IsReplicated ? "true" : "false").Append(");\n");
            }
            else
            {
                text.Append(indent).Append("        DotNetGETextHandleOffsets());\n");
            }
        }

        if (info.Fields.Length > 0)
        {
            text.Append("\n").Append(indent).Append("    // The settable fields with their offsets measured on a real value, so the layout is the runtime's, never a guess (ADR 0023).\n");
            text.Append(indent).Append("    private static global::DotNetGE.Ecs.ComponentField[] DotNetGEFields()\n");
            text.Append(indent).Append("    {\n");
            text.Append(indent).Append("        var value = default(").Append(full).Append(");\n");
            text.Append(indent).Append("        ref var start = ref global::System.Runtime.CompilerServices.Unsafe.As<").Append(full).Append(", byte>(ref value);\n");
            text.Append(indent).Append("        return new global::DotNetGE.Ecs.ComponentField[]\n");
            text.Append(indent).Append("        {\n");
            foreach (var entry in info.Fields.Split('\u0001'))
            {
                var parts = entry.Split('\u0002');
                text.Append(indent).Append("            new global::DotNetGE.Ecs.ComponentField(")
                    .Append(Literal(parts[1])).Append(", (int)global::System.Runtime.CompilerServices.Unsafe.ByteOffset(ref start, ref global::System.Runtime.CompilerServices.Unsafe.As<")
                    .Append(parts[3]).Append(", byte>(ref global::System.Runtime.CompilerServices.Unsafe.AsRef(in value.").Append(parts[2]).Append("))), global::System.Runtime.CompilerServices.Unsafe.SizeOf<")
                    .Append(parts[3]).Append(">(), global::DotNetGE.Ecs.ComponentFieldKind.").Append(parts[0]).Append("),\n");
            }

            text.Append(indent).Append("        };\n");
            text.Append(indent).Append("    }\n");
        }

        if (info.TextPaths.Length > 0)
        {
            text.Append("\n").Append(indent).Append("    // Where the TextHandle fields sit, measured on a real value so the layout is the runtime's, never a guess (ADR 0018).\n");
            text.Append(indent).Append("    private static int[] DotNetGETextHandleOffsets()\n");
            text.Append(indent).Append("    {\n");
            text.Append(indent).Append("        var value = default(").Append(full).Append(");\n");
            text.Append(indent).Append("        ref var start = ref global::System.Runtime.CompilerServices.Unsafe.As<").Append(full).Append(", byte>(ref value);\n");
            text.Append(indent).Append("        return new int[]\n");
            text.Append(indent).Append("        {\n");
            foreach (var path in info.TextPaths.Split('\u0001'))
            {
                text.Append(indent).Append("            (int)global::System.Runtime.CompilerServices.Unsafe.ByteOffset(ref start, ref global::System.Runtime.CompilerServices.Unsafe.As<global::DotNetGE.Ecs.TextHandle, byte>(ref value.").Append(path).Append(")),\n");
            }

            text.Append(indent).Append("        };\n");
            text.Append(indent).Append("    }\n");
        }

        text.Append(indent).Append("}\n");

        var depth = info.Containers.Length == 0 ? 0 : info.Containers.Split('\u0001').Length;
        for (var i = 0; i < depth; i++)
        {
            indent = indent.Substring(4);
            text.Append(indent).Append("}\n");
        }

        if (info.Namespace.Length > 0)
        {
            text.Append("}\n");
        }

        return text.ToString();
    }

    private static string RegistrySource(string targetNamespace, List<ComponentInfo> components, string kind = ComponentKind)
    {
        var text = new StringBuilder();
        text.Append("// <auto-generated/>\n#nullable enable\n\n");
        text.Append("namespace ").Append(targetNamespace).Append("\n{\n");
        text.Append("    /// <summary>The descriptors of the [").Append(kind).Append("] structs in this assembly, sorted by name.</summary>\n");
        text.Append("    public static class Generated").Append(kind).Append("s\n    {\n");
        text.Append("        /// <summary>Every ").Append(kind).Append(" descriptor in this assembly.</summary>\n");
        text.Append("        public static global::System.Collections.Generic.IReadOnlyList<global::DotNetGE.Ecs.ComponentDescriptor> All { get; } = new global::DotNetGE.Ecs.ComponentDescriptor[]\n        {\n");
        foreach (var info in components)
        {
            text.Append("            global::").Append(info.Name).Append(".Descriptor,\n");
        }

        text.Append("        };\n    }\n}\n");
        return text.ToString();
    }

    internal static string Literal(string value) => Microsoft.CodeAnalysis.CSharp.SymbolDisplay.FormatLiteral(value, quote: true);

    internal static string Sanitize(string assemblyName)
    {
        var text = new StringBuilder(assemblyName.Length);
        foreach (var c in assemblyName)
        {
            text.Append(char.IsLetterOrDigit(c) || c == '_' || c == '.' ? c : '_');
        }

        var result = text.ToString();
        return result.Length == 0 || char.IsDigit(result[0]) ? "_" + result : result;
    }

    /// <summary>64-bit FNV-1a over the UTF-16 code units of the name, low byte first.</summary>
    internal static ulong Hash(string name)
    {
        var hash = 14695981039346656037UL;
        foreach (var c in name)
        {
            hash = (hash ^ (byte)(c & 0xFF)) * 1099511628211UL;
            hash = (hash ^ (byte)(c >> 8)) * 1099511628211UL;
        }

        return hash;
    }

    private sealed class ComponentInfo : IEquatable<ComponentInfo>
    {
        public ComponentInfo(string name, string ns, string containers, string identifier, bool isTag, Location location, DiagnosticDescriptor? error, string textPaths = "", string fields = "", bool isReplicated = false, string kind = ComponentKind)
        {
            Kind = kind;
            TextPaths = textPaths;
            Fields = fields;
            IsReplicated = isReplicated;
            Name = name;
            Namespace = ns;
            Containers = containers;
            Identifier = identifier;
            IsTag = isTag;
            Location = location;
            Error = error;
            StableId = Hash(name);
        }

        /// <summary>Component, Resource or Event.</summary>
        public string Kind { get; }

        public string Name { get; }

        public string Namespace { get; }

        /// <summary>The containing types outermost first as "keyword Name", joined with U+0001 so the value compares by content.</summary>
        public string Containers { get; }

        public string Identifier { get; }

        public bool IsTag { get; }

        /// <summary>The field paths of the <c>TextHandle</c>s, joined with U+0001 so the value compares by content.</summary>
        public string TextPaths { get; }

        /// <summary>The settable fields, entries joined with U+0001 and parts with U+0002 so the value compares by content.</summary>
        public string Fields { get; }

        public bool IsReplicated { get; }

        public Location Location { get; }

        public DiagnosticDescriptor? Error { get; }

        public ulong StableId { get; }

        public static ComponentInfo Invalid(DiagnosticDescriptor error, string name, Location location, string kind = ComponentKind) => new(name, string.Empty, string.Empty, name, false, location, error, kind: kind);

        public bool Equals(ComponentInfo? other) =>
            other is not null && Kind == other.Kind && Name == other.Name && Namespace == other.Namespace && Containers == other.Containers && IsTag == other.IsTag && TextPaths == other.TextPaths && Fields == other.Fields && IsReplicated == other.IsReplicated && Error == other.Error && Location.Equals(other.Location);

        public override bool Equals(object? obj) => Equals(obj as ComponentInfo);

        public override int GetHashCode() => Name.GetHashCode();
    }
}
