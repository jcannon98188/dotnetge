using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace DotNetGE.Core.Generators;

/// <summary>
/// Builds the typed Actions (ADR 0031): every <c>[ActionMap("name")]</c> partial static class that carries <c>[ButtonAction]</c>, <c>[Axis1DAction]</c> and
/// <c>[Axis2DAction]</c> attributes gets one static readonly handle per Action, and the assembly gets a <c>GeneratedActions.All</c> list of the
/// <c>ActionDescriptor</c>s that the Input Service registers. A misspelt Action is then a compile error at the use, never a lookup that fails at run time.
/// </summary>
/// <remarks>
/// The catalog indices are assigned here and are part of the generated code, not of any file: Action Maps are ordered by name and the Actions inside a map by
/// name, both ordinally, so the same declarations give the same indices on every machine and in every build.
/// </remarks>
[Generator(LanguageNames.CSharp)]
public sealed class InputActionsGenerator : IIncrementalGenerator
{
    private const string MapAttributeMetadataName = "DotNetGE.Input.ActionMapAttribute";
    private const string ButtonAttributeMetadataName = "DotNetGE.Input.ButtonActionAttribute";
    private const string Axis1DAttributeMetadataName = "DotNetGE.Input.Axis1DActionAttribute";
    private const string Axis2DAttributeMetadataName = "DotNetGE.Input.Axis2DActionAttribute";
    private const string DescriptorMetadataName = "DotNetGE.Input.ActionDescriptor";
    private const string Category = "DotNetGE.Input";

    private static readonly DiagnosticDescriptor NotPartialStatic = new(
        "DNGEIN001",
        "An Action Map must be a partial static class",
        "[ActionMap] class '{0}' and every type that contains it must be declared 'partial', the class must be static and not generic, and neither may be private or protected, so the generator can add its Action handles",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    private static readonly DiagnosticDescriptor BadMapName = new(
        "DNGEIN002",
        "An Action Map name must be an identifier",
        "The Action Map name '{0}' of '{1}' is not a C# identifier; Binding files write Actions as Map.Action, so a name cannot hold dots, spaces or punctuation",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    private static readonly DiagnosticDescriptor DuplicateMap = new(
        "DNGEIN003",
        "Action Map names must be unique",
        "The classes '{0}' and '{1}' both declare the Action Map '{2}'; an Action Map is one class",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    private static readonly DiagnosticDescriptor BadActionName = new(
        "DNGEIN004",
        "An Action name must be an identifier",
        "The Action name '{0}' in the Action Map '{1}' is not a C# identifier (or is a keyword); it becomes the name of the Action's handle",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    private static readonly DiagnosticDescriptor DuplicateAction = new(
        "DNGEIN005",
        "Action names must be unique in their Action Map",
        "The Action '{0}' is declared twice in the Action Map '{1}'",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    private static readonly DiagnosticDescriptor NameTaken = new(
        "DNGEIN006",
        "An Action name collides with a member",
        "The Action '{0}' would be a handle called '{0}' in '{1}', which already declares a member with that name; rename one of them",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    private static readonly DiagnosticDescriptor NoMap = new(
        "DNGEIN007",
        "An Action attribute needs an Action Map",
        "'{0}' declares Actions but is not an [ActionMap] class, so they are ignored; add [ActionMap(\"name\")]",
        Category,
        DiagnosticSeverity.Warning,
        isEnabledByDefault: true);

    /// <inheritdoc />
    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        var maps = context.SyntaxProvider
            .ForAttributeWithMetadataName(MapAttributeMetadataName, static (node, _) => node is ClassDeclarationSyntax, static (ctx, _) => Describe(ctx))
            .Collect();
        var button = Orphans(context, ButtonAttributeMetadataName);
        var axis1 = Orphans(context, Axis1DAttributeMetadataName);
        var axis2 = Orphans(context, Axis2DAttributeMetadataName);
        var target = context.CompilationProvider
            .Select(static (compilation, _) => compilation.GetTypeByMetadataName(DescriptorMetadataName) is null ? null : Sanitize(compilation.AssemblyName ?? "Assembly"));

        context.RegisterSourceOutput(maps.Combine(target), static (spc, input) => Emit(spc, input.Left, input.Right));
        context.RegisterSourceOutput(button.Collect(), static (spc, found) => ReportOrphans(spc, found));
        context.RegisterSourceOutput(axis1.Collect(), static (spc, found) => ReportOrphans(spc, found));
        context.RegisterSourceOutput(axis2.Collect(), static (spc, found) => ReportOrphans(spc, found));
    }

    private static IncrementalValuesProvider<Orphan> Orphans(IncrementalGeneratorInitializationContext context, string attribute) =>
        context.SyntaxProvider
            .ForAttributeWithMetadataName(attribute, static (node, _) => node is ClassDeclarationSyntax, static (ctx, _) => DescribeOrphan(ctx))
            .Where(static orphan => orphan is not null)
            .Select(static (orphan, _) => orphan!);

    private static Orphan? DescribeOrphan(GeneratorAttributeSyntaxContext context)
    {
        var symbol = (INamedTypeSymbol)context.TargetSymbol;
        if (symbol.GetAttributes().Any(a => a.AttributeClass?.ToDisplayString() == MapAttributeMetadataName))
        {
            return null;
        }

        return new Orphan(symbol.ToDisplayString(SymbolDisplayFormat.CSharpErrorMessageFormat), ((ClassDeclarationSyntax)context.TargetNode).Identifier.GetLocation());
    }

    private static void ReportOrphans(SourceProductionContext context, ImmutableArray<Orphan> found)
    {
        foreach (var orphan in found)
        {
            context.ReportDiagnostic(Diagnostic.Create(NoMap, orphan.Location, orphan.Name));
        }
    }

    private static MapInfo Describe(GeneratorAttributeSyntaxContext context)
    {
        var symbol = (INamedTypeSymbol)context.TargetSymbol;
        var syntax = (ClassDeclarationSyntax)context.TargetNode;
        var location = syntax.Identifier.GetLocation();
        var name = symbol.ToDisplayString(SymbolDisplayFormat.CSharpErrorMessageFormat);
        var chain = new List<INamedTypeSymbol>();
        for (var type = symbol; type is not null; type = type.ContainingType)
        {
            chain.Insert(0, type);
        }

        var mapName = context.Attributes[0].ConstructorArguments.Length > 0 ? context.Attributes[0].ConstructorArguments[0].Value as string ?? string.Empty : string.Empty;
        var issues = new List<Issue>();
        var valid = true;
        if (!symbol.IsStatic
            || chain.Any(t => t.IsGenericType || !IsPartial(t) || t.DeclaredAccessibility is Accessibility.Private or Accessibility.Protected or Accessibility.ProtectedAndInternal))
        {
            issues.Add(new Issue(NotPartialStatic, location, name));
            valid = false;
        }

        if (!IsIdentifier(mapName, allowKeyword: true))
        {
            issues.Add(new Issue(BadMapName, location, mapName, name));
            valid = false;
        }

        var actions = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var attribute in symbol.GetAttributes())
        {
            var kind = attribute.AttributeClass?.ToDisplayString() switch
            {
                ButtonAttributeMetadataName => "Button",
                Axis1DAttributeMetadataName => "Axis1D",
                Axis2DAttributeMetadataName => "Axis2D",
                _ => null,
            };
            if (kind is null)
            {
                continue;
            }

            var actionName = attribute.ConstructorArguments.Length > 0 ? attribute.ConstructorArguments[0].Value as string ?? string.Empty : string.Empty;
            var where = attribute.ApplicationSyntaxReference?.GetSyntax().GetLocation() ?? location;
            if (!IsIdentifier(actionName, allowKeyword: false))
            {
                issues.Add(new Issue(BadActionName, where, actionName, mapName));
            }
            else if (!seen.Add(actionName))
            {
                issues.Add(new Issue(DuplicateAction, where, actionName, mapName));
            }
            else if (symbol.MemberNames.Contains(actionName))
            {
                issues.Add(new Issue(NameTaken, where, actionName, name));
            }
            else
            {
                actions.Add(kind + ":" + actionName);
            }
        }

        var containers = string.Join("\u0001", chain.Take(chain.Count - 1).Select(t => Keyword(t) + " " + t.Name));
        var ns = symbol.ContainingNamespace is { IsGlobalNamespace: false } n ? n.ToDisplayString() : string.Empty;
        return new MapInfo(name, mapName, ns, containers, symbol.Name, valid, string.Join("\u0001", actions), issues.ToImmutableArray(), location);
    }

    private static bool IsIdentifier(string value, bool allowKeyword)
    {
        if (!SyntaxFacts.IsValidIdentifier(value))
        {
            return false;
        }

        return allowKeyword || SyntaxFacts.GetKeywordKind(value) == SyntaxKind.None;
    }

    private static bool IsPartial(INamedTypeSymbol type) =>
        type.DeclaringSyntaxReferences.Length > 0
        && type.DeclaringSyntaxReferences.All(r => r.GetSyntax() is TypeDeclarationSyntax t && t.Modifiers.Any(m => m.Text == "partial"));

    private static string Keyword(INamedTypeSymbol type) =>
        type.IsRecord ? (type.IsValueType ? "record struct" : "record") : type.TypeKind == TypeKind.Struct ? "struct" : type.TypeKind == TypeKind.Interface ? "interface" : "class";

    private static void Emit(SourceProductionContext context, ImmutableArray<MapInfo> found, string? targetNamespace)
    {
        var usable = new List<MapInfo>();
        foreach (var info in found)
        {
            foreach (var issue in info.Issues)
            {
                context.ReportDiagnostic(Diagnostic.Create(issue.Descriptor, issue.Location, issue.Arguments));
            }

            if (info.IsValid)
            {
                usable.Add(info);
            }
        }

        if (targetNamespace is null)
        {
            return;
        }

        var sorted = usable.OrderBy(m => m.MapName, StringComparer.Ordinal).ThenBy(m => m.Name, StringComparer.Ordinal).ToList();
        var accepted = new List<MapInfo>();
        foreach (var info in sorted)
        {
            if (accepted.Count > 0 && accepted[accepted.Count - 1].MapName == info.MapName)
            {
                context.ReportDiagnostic(Diagnostic.Create(DuplicateMap, info.Location, accepted[accepted.Count - 1].Name, info.Name, info.MapName));
                continue;
            }

            accepted.Add(info);
        }

        var entries = new List<(string Map, string Kind, string Name, int Index)>();
        foreach (var info in accepted)
        {
            var actions = info.Actions.Length == 0 ? Array.Empty<string>() : info.Actions.Split('\u0001');
            var ordered = actions.Select(a => (Kind: a.Substring(0, a.IndexOf(':')), Name: a.Substring(a.IndexOf(':') + 1))).OrderBy(a => a.Name, StringComparer.Ordinal).ToList();
            var mapEntries = new List<(string Kind, string Name, int Index)>();
            foreach (var action in ordered)
            {
                var index = entries.Count;
                entries.Add((info.MapName, action.Kind, action.Name, index));
                mapEntries.Add((action.Kind, action.Name, index));
            }

            context.AddSource(info.Name + ".Actions.g.cs", MapSource(info, mapEntries));
        }

        context.AddSource("GeneratedActions.g.cs", RegistrySource(targetNamespace, entries));
    }

    private static string MapSource(MapInfo info, List<(string Kind, string Name, int Index)> actions)
    {
        var text = new StringBuilder();
        text.Append("// <auto-generated/>\n#nullable enable\n\n");
        var indent = string.Empty;
        if (info.Namespace.Length > 0)
        {
            text.Append("namespace ").Append(info.Namespace).Append("\n{\n");
            indent = "    ";
        }

        var containers = info.Containers.Length == 0 ? Array.Empty<string>() : info.Containers.Split('\u0001');
        foreach (var container in containers)
        {
            text.Append(indent).Append("partial ").Append(container).Append('\n').Append(indent).Append("{\n");
            indent += "    ";
        }

        text.Append(indent).Append("partial class ").Append(info.Identifier).Append('\n');
        text.Append(indent).Append("{\n");
        var first = true;
        foreach (var action in actions)
        {
            if (!first)
            {
                text.Append('\n');
            }

            first = false;
            var type = "global::DotNetGE.Input." + action.Kind + "Action";
            text.Append(indent).Append("    /// <summary>The ").Append(action.Kind == "Button" ? "button" : action.Kind == "Axis1D" ? "one-dimensional axis" : "two-dimensional axis").Append(" Action ").Append(info.MapName).Append('.').Append(action.Name).Append(".</summary>\n");
            text.Append(indent).Append("    public static readonly ").Append(type).Append(' ').Append(action.Name).Append(" = new ").Append(type).Append('(').Append(action.Index.ToString(System.Globalization.CultureInfo.InvariantCulture)).Append(");\n");
        }

        text.Append(indent).Append("}\n");
        for (var i = 0; i < containers.Length; i++)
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

    private static string RegistrySource(string targetNamespace, List<(string Map, string Kind, string Name, int Index)> entries)
    {
        var text = new StringBuilder();
        text.Append("// <auto-generated/>\n#nullable enable\n\n");
        text.Append("namespace ").Append(targetNamespace).Append("\n{\n");
        text.Append("    /// <summary>The Actions of the [ActionMap] classes in this assembly, ordered by Action Map and then Action name.</summary>\n");
        text.Append("    public static class GeneratedActions\n    {\n");
        text.Append("        /// <summary>Every Action descriptor in this assembly; a Game gives it to the Input Service when a World registers for Actions.</summary>\n");
        text.Append("        public static global::System.Collections.Generic.IReadOnlyList<global::DotNetGE.Input.ActionDescriptor> All { get; } = new global::DotNetGE.Input.ActionDescriptor[]\n        {\n");
        foreach (var entry in entries)
        {
            text.Append("            new global::DotNetGE.Input.ActionDescriptor(")
                .Append(Literal(entry.Map)).Append(", ")
                .Append(Literal(entry.Name)).Append(", global::DotNetGE.Input.ActionKind.").Append(entry.Kind).Append(", ")
                .Append(entry.Index.ToString(System.Globalization.CultureInfo.InvariantCulture)).Append("),\n");
        }

        text.Append("        };\n    }\n}\n");
        return text.ToString();
    }

    private static string Literal(string value) => SymbolDisplay.FormatLiteral(value, quote: true);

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

    private sealed class Issue : IEquatable<Issue>
    {
        public Issue(DiagnosticDescriptor descriptor, Location location, params object[] arguments)
        {
            Descriptor = descriptor;
            Location = location;
            Arguments = arguments;
        }

        public DiagnosticDescriptor Descriptor { get; }

        public Location Location { get; }

        public object[] Arguments { get; }

        public bool Equals(Issue? other) =>
            other is not null && Descriptor == other.Descriptor && Location.Equals(other.Location) && Arguments.SequenceEqual(other.Arguments);

        public override bool Equals(object? obj) => Equals(obj as Issue);

        public override int GetHashCode() => Descriptor.Id.GetHashCode();
    }

    private sealed class Orphan : IEquatable<Orphan>
    {
        public Orphan(string name, Location location)
        {
            Name = name;
            Location = location;
        }

        public string Name { get; }

        public Location Location { get; }

        public bool Equals(Orphan? other) => other is not null && Name == other.Name && Location.Equals(other.Location);

        public override bool Equals(object? obj) => Equals(obj as Orphan);

        public override int GetHashCode() => Name.GetHashCode();
    }

    private sealed class MapInfo : IEquatable<MapInfo>
    {
        public MapInfo(string name, string mapName, string ns, string containers, string identifier, bool isValid, string actions, ImmutableArray<Issue> issues, Location location)
        {
            Name = name;
            MapName = mapName;
            Namespace = ns;
            Containers = containers;
            Identifier = identifier;
            IsValid = isValid;
            Actions = actions;
            Issues = issues;
            Location = location;
        }

        public string Name { get; }

        public string MapName { get; }

        public string Namespace { get; }

        /// <summary>The containing types outermost first as "keyword Name", joined with U+0001 so the value compares by content.</summary>
        public string Containers { get; }

        public string Identifier { get; }

        public bool IsValid { get; }

        /// <summary>The Actions as "Kind:name", joined with U+0001 so the value compares by content.</summary>
        public string Actions { get; }

        public ImmutableArray<Issue> Issues { get; }

        public Location Location { get; }

        public bool Equals(MapInfo? other) =>
            other is not null
            && Name == other.Name
            && MapName == other.MapName
            && Namespace == other.Namespace
            && Containers == other.Containers
            && IsValid == other.IsValid
            && Actions == other.Actions
            && Issues.SequenceEqual(other.Issues)
            && Location.Equals(other.Location);

        public override bool Equals(object? obj) => Equals(obj as MapInfo);

        public override int GetHashCode() => Name.GetHashCode();
    }
}
