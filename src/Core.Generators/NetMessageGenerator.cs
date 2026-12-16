using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace DotNetGE.Core.Generators;

/// <summary>
/// Builds the network message descriptors (ADR 0005): every <c>[NetMessage]</c> struct gets an <c>INetMessage</c> implementation with a reflection-free <c>NetMessageDescriptor</c> (its stable id, size and the
/// fields that travel, with the offsets measured on a real value), and the assembly gets a <c>GeneratedNetMessages.All</c> registry. The Transport carries the listed fields, never the raw bytes of the struct.
/// </summary>
[Generator(LanguageNames.CSharp)]
public sealed class NetMessageGenerator : IIncrementalGenerator
{
    private const string MessageAttributeMetadataName = "DotNetGE.Net.NetMessageAttribute";
    private const string DescriptorMetadataName = "DotNetGE.Net.NetMessageDescriptor";

    private static readonly DiagnosticDescriptor NotPartial = new(
        "DNGENM001",
        "A network message must be a partial struct inside partial types",
        "[NetMessage] struct '{0}' and every type that contains it must be declared 'partial', and it must not be a ref struct, so the generator can add its descriptor",
        "DotNetGE.Net",
        DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    private static readonly DiagnosticDescriptor NotUnmanaged = new(
        "DNGENM002",
        "A network message must be unmanaged",
        "[NetMessage] struct '{0}' is not unmanaged: a message is plain data (ADR 0005), so send handles and numbers, not references",
        "DotNetGE.Net",
        DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    private static readonly DiagnosticDescriptor IsGeneric = new(
        "DNGENM003",
        "A network message must not be generic",
        "[NetMessage] struct '{0}' or one of its containing types is generic; each message is one concrete type",
        "DotNetGE.Net",
        DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    private static readonly DiagnosticDescriptor NotAccessible = new(
        "DNGENM004",
        "A network message must be reachable from the generated registry",
        "[NetMessage] struct '{0}' or one of its containing types is private or protected, so the generated registry cannot reach it; make it internal or public",
        "DotNetGE.Net",
        DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    private static readonly DiagnosticDescriptor IdCollision = new(
        "DNGENM005",
        "Network message stable ids must be unique",
        "Messages '{0}' and '{1}' have the same 64-bit stable id; rename one of them",
        "DotNetGE.Net",
        DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    private static readonly DiagnosticDescriptor HasText = new(
        "DNGENM006",
        "A network message must not hold a TextHandle",
        "[NetMessage] struct '{0}' holds a TextHandle, which belongs to one World's Text Store and means nothing to the receiver; replicate the text in a Component or send its parts as numbers",
        "DotNetGE.Net",
        DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    private static readonly DiagnosticDescriptor NoFields = new(
        "DNGENM007",
        "A network message must have a field",
        "[NetMessage] struct '{0}' has no fields the generator can send; an empty message carries nothing",
        "DotNetGE.Net",
        DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    /// <inheritdoc />
    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        var messages = context.SyntaxProvider
            .ForAttributeWithMetadataName(MessageAttributeMetadataName, static (node, _) => node is StructDeclarationSyntax, static (ctx, _) => Describe(ctx))
            .Collect();
        var target = context.CompilationProvider
            .Select(static (compilation, _) => compilation.GetTypeByMetadataName(DescriptorMetadataName) is null ? null : ComponentGenerator.Sanitize(compilation.AssemblyName ?? "Assembly"));

        context.RegisterSourceOutput(messages.Combine(target), static (spc, input) => Emit(spc, input.Left, input.Right));
    }

    private static MessageInfo Describe(GeneratorAttributeSyntaxContext context)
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
            return MessageInfo.Invalid(IsGeneric, name, location);
        }

        if (symbol.IsRefLikeType || chain.Any(t => !ComponentGenerator.IsPartial(t)))
        {
            return MessageInfo.Invalid(NotPartial, name, location);
        }

        if (!symbol.IsUnmanagedType)
        {
            return MessageInfo.Invalid(NotUnmanaged, name, location);
        }

        if (chain.Any(t => t.DeclaredAccessibility is Accessibility.Private or Accessibility.Protected or Accessibility.ProtectedAndInternal))
        {
            return MessageInfo.Invalid(NotAccessible, name, location);
        }

        var fields = new List<string>();
        ComponentGenerator.CollectFields(context.SemanticModel.Compilation, symbol, symbol, string.Empty, string.Empty, fields);
        if (fields.Any(f => f.StartsWith("TextHandle\u0002", StringComparison.Ordinal)))
        {
            return MessageInfo.Invalid(HasText, name, location);
        }

        if (fields.Count == 0)
        {
            return MessageInfo.Invalid(NoFields, name, location);
        }

        var containers = string.Join("\u0001", chain.Take(chain.Count - 1).Select(t => ComponentGenerator.Keyword(t) + " " + t.Name));
        var ns = symbol.ContainingNamespace is { IsGlobalNamespace: false } n ? n.ToDisplayString() : string.Empty;
        return new MessageInfo(name, ns, containers, symbol.Name, location, null, string.Join("\u0001", fields));
    }

    private static void Emit(SourceProductionContext context, ImmutableArray<MessageInfo> found, string? targetNamespace)
    {
        var valid = new List<MessageInfo>();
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

        var sorted = valid.OrderBy(m => m.Name, StringComparer.Ordinal).ToList();
        var seen = new Dictionary<ulong, MessageInfo>();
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

            context.AddSource(info.Name + ".NetMessage.g.cs", MessageSource(info));
        }

        context.AddSource("GeneratedNetMessages.g.cs", RegistrySource(targetNamespace, sorted));
    }

    private static string MessageSource(MessageInfo info)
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
        text.Append(indent).Append("partial struct ").Append(info.Identifier).Append(" : global::DotNetGE.Net.INetMessage\n");
        text.Append(indent).Append("{\n");
        text.Append(indent).Append("    /// <summary>The generated descriptor of <see cref=\"").Append(info.Identifier).Append("\"/>.</summary>\n");
        text.Append(indent).Append("    public static global::DotNetGE.Net.NetMessageDescriptor Descriptor { get; } = new global::DotNetGE.Net.NetMessageDescriptor(\n");
        text.Append(indent).Append("        0x").Append(info.StableId.ToString("X16")).Append("UL,\n");
        text.Append(indent).Append("        ").Append(ComponentGenerator.Literal(info.Name)).Append(",\n");
        text.Append(indent).Append("        global::System.Runtime.CompilerServices.Unsafe.SizeOf<").Append(full).Append(">(),\n");
        text.Append(indent).Append("        DotNetGEFields());\n");
        text.Append("\n").Append(indent).Append("    // The fields that travel with their offsets measured on a real value, so the layout is the runtime's, never a guess.\n");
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
                .Append(ComponentGenerator.Literal(parts[1])).Append(", (int)global::System.Runtime.CompilerServices.Unsafe.ByteOffset(ref start, ref global::System.Runtime.CompilerServices.Unsafe.As<")
                .Append(parts[3]).Append(", byte>(ref global::System.Runtime.CompilerServices.Unsafe.AsRef(in value.").Append(parts[2]).Append("))), global::System.Runtime.CompilerServices.Unsafe.SizeOf<")
                .Append(parts[3]).Append(">(), global::DotNetGE.Ecs.ComponentFieldKind.").Append(parts[0]).Append("),\n");
        }

        text.Append(indent).Append("        };\n");
        text.Append(indent).Append("    }\n");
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

    private static string RegistrySource(string targetNamespace, List<MessageInfo> messages)
    {
        var text = new StringBuilder();
        text.Append("// <auto-generated/>\n#nullable enable\n\n");
        text.Append("namespace ").Append(targetNamespace).Append("\n{\n");
        text.Append("    /// <summary>The descriptors of the [NetMessage] structs in this assembly, sorted by name.</summary>\n");
        text.Append("    public static class GeneratedNetMessages\n    {\n");
        text.Append("        /// <summary>Every network message descriptor in this assembly.</summary>\n");
        text.Append("        public static global::System.Collections.Generic.IReadOnlyList<global::DotNetGE.Net.NetMessageDescriptor> All { get; } = new global::DotNetGE.Net.NetMessageDescriptor[]\n        {\n");
        foreach (var info in messages)
        {
            text.Append("            global::").Append(info.Name).Append(".Descriptor,\n");
        }

        text.Append("        };\n    }\n}\n");
        return text.ToString();
    }

    private sealed class MessageInfo : IEquatable<MessageInfo>
    {
        public MessageInfo(string name, string ns, string containers, string identifier, Location location, DiagnosticDescriptor? error, string fields = "")
        {
            Name = name;
            Namespace = ns;
            Containers = containers;
            Identifier = identifier;
            Location = location;
            Error = error;
            Fields = fields;
            StableId = ComponentGenerator.Hash(name);
        }

        public string Name { get; }

        public string Namespace { get; }

        /// <summary>The containing types outermost first as "keyword Name", joined with U+0001 so the value compares by content.</summary>
        public string Containers { get; }

        public string Identifier { get; }

        /// <summary>The fields that travel, entries joined with U+0001 and parts with U+0002 so the value compares by content.</summary>
        public string Fields { get; }

        public Location Location { get; }

        public DiagnosticDescriptor? Error { get; }

        public ulong StableId { get; }

        public static MessageInfo Invalid(DiagnosticDescriptor error, string name, Location location) => new(name, string.Empty, string.Empty, name, location, error);

        public bool Equals(MessageInfo? other) =>
            other is not null && Name == other.Name && Namespace == other.Namespace && Containers == other.Containers && Fields == other.Fields && Error == other.Error && Location.Equals(other.Location);

        public override bool Equals(object? obj) => Equals(obj as MessageInfo);

        public override int GetHashCode() => Name.GetHashCode();
    }
}
