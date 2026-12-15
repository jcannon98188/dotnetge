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

    /// <inheritdoc />
    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        var components = context.SyntaxProvider
            .ForAttributeWithMetadataName(ComponentAttributeMetadataName, static (node, _) => node is StructDeclarationSyntax, static (ctx, _) => Describe(ctx))
            .Collect();
        var target = context.CompilationProvider
            .Select(static (compilation, _) => compilation.GetTypeByMetadataName(DescriptorMetadataName) is null ? null : Sanitize(compilation.AssemblyName ?? "Assembly"));

        context.RegisterSourceOutput(components.Combine(target), static (spc, input) => Emit(spc, input.Left, input.Right));
    }

    private static ComponentInfo Describe(GeneratorAttributeSyntaxContext context)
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

        if (chain.Any(t => t.IsGenericType))
        {
            return ComponentInfo.Invalid(IsGeneric, name, location);
        }

        if (symbol.IsRefLikeType || chain.Any(t => !IsPartial(t)))
        {
            return ComponentInfo.Invalid(NotPartial, name, location);
        }

        if (!symbol.IsUnmanagedType)
        {
            return ComponentInfo.Invalid(NotUnmanaged, name, location);
        }

        if (chain.Any(t => t.DeclaredAccessibility is Accessibility.Private or Accessibility.Protected or Accessibility.ProtectedAndInternal))
        {
            return ComponentInfo.Invalid(NotAccessible, name, location);
        }

        var isTag = !symbol.GetMembers().OfType<IFieldSymbol>().Any(f => !f.IsStatic && !f.IsConst);
        var containers = string.Join("\u0001", chain.Take(chain.Count - 1).Select(t => Keyword(t) + " " + t.Name));
        var ns = symbol.ContainingNamespace is { IsGlobalNamespace: false } n ? n.ToDisplayString() : string.Empty;
        return new ComponentInfo(name, ns, containers, symbol.Name, isTag, location, null);
    }

    private static bool IsPartial(INamedTypeSymbol type) =>
        type.DeclaringSyntaxReferences.Length > 0
        && type.DeclaringSyntaxReferences.All(r => r.GetSyntax() is TypeDeclarationSyntax t && t.Modifiers.Any(m => m.Text == "partial"));

    private static string Keyword(INamedTypeSymbol type) =>
        type.IsRecord ? (type.IsValueType ? "record struct" : "record") : type.TypeKind == TypeKind.Struct ? "struct" : type.TypeKind == TypeKind.Interface ? "interface" : "class";

    private static void Emit(SourceProductionContext context, ImmutableArray<ComponentInfo> found, string? targetNamespace)
    {
        var valid = new List<ComponentInfo>();
        foreach (var info in found)
        {
            if (info.Error is { } error)
            {
                context.ReportDiagnostic(Diagnostic.Create(error, info.Location, info.Name));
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

            context.AddSource(info.Name + ".Component.g.cs", ComponentSource(info));
        }

        context.AddSource("GeneratedComponents.g.cs", RegistrySource(targetNamespace, sorted));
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
        text.Append(indent).Append("partial struct ").Append(info.Identifier).Append(" : global::DotNetGE.Ecs.IComponent\n");
        text.Append(indent).Append("{\n");
        text.Append(indent).Append("    /// <summary>The generated descriptor of <see cref=\"").Append(info.Identifier).Append("\"/>.</summary>\n");
        text.Append(indent).Append("    public static global::DotNetGE.Ecs.ComponentDescriptor Descriptor { get; } = new global::DotNetGE.Ecs.ComponentDescriptor(\n");
        text.Append(indent).Append("        0x").Append(info.StableId.ToString("X16")).Append("UL,\n");
        text.Append(indent).Append("        ").Append(Literal(info.Name)).Append(",\n");
        text.Append(indent).Append("        ").Append(size).Append(",\n");
        text.Append(indent).Append("        ").Append(info.IsTag ? "true" : "false").Append(");\n");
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

    private static string RegistrySource(string targetNamespace, List<ComponentInfo> components)
    {
        var text = new StringBuilder();
        text.Append("// <auto-generated/>\n#nullable enable\n\n");
        text.Append("namespace ").Append(targetNamespace).Append("\n{\n");
        text.Append("    /// <summary>The descriptors of the [Component] structs in this assembly, sorted by name.</summary>\n");
        text.Append("    public static class GeneratedComponents\n    {\n");
        text.Append("        /// <summary>Every Component descriptor in this assembly.</summary>\n");
        text.Append("        public static global::System.Collections.Generic.IReadOnlyList<global::DotNetGE.Ecs.ComponentDescriptor> All { get; } = new global::DotNetGE.Ecs.ComponentDescriptor[]\n        {\n");
        foreach (var info in components)
        {
            text.Append("            global::").Append(info.Name).Append(".Descriptor,\n");
        }

        text.Append("        };\n    }\n}\n");
        return text.ToString();
    }

    private static string Literal(string value) => Microsoft.CodeAnalysis.CSharp.SymbolDisplay.FormatLiteral(value, quote: true);

    private static string Sanitize(string assemblyName)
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
        public ComponentInfo(string name, string ns, string containers, string identifier, bool isTag, Location location, DiagnosticDescriptor? error)
        {
            Name = name;
            Namespace = ns;
            Containers = containers;
            Identifier = identifier;
            IsTag = isTag;
            Location = location;
            Error = error;
            StableId = Hash(name);
        }

        public string Name { get; }

        public string Namespace { get; }

        /// <summary>The containing types outermost first as "keyword Name", joined with U+0001 so the value compares by content.</summary>
        public string Containers { get; }

        public string Identifier { get; }

        public bool IsTag { get; }

        public Location Location { get; }

        public DiagnosticDescriptor? Error { get; }

        public ulong StableId { get; }

        public static ComponentInfo Invalid(DiagnosticDescriptor error, string name, Location location) => new(name, string.Empty, string.Empty, name, false, location, error);

        public bool Equals(ComponentInfo? other) =>
            other is not null && Name == other.Name && Namespace == other.Namespace && Containers == other.Containers && IsTag == other.IsTag && Error == other.Error && Location.Equals(other.Location);

        public override bool Equals(object? obj) => Equals(obj as ComponentInfo);

        public override int GetHashCode() => Name.GetHashCode();
    }
}
