using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace DotNetGE.Testing.Cases.Generators;

/// <summary>
/// Builds the Case registry (ADR 0020): every method marked <c>[Case]</c> becomes an entry in the assembly's
/// <c>GeneratedCases.All</c>, so no host needs reflection to find Cases. When the project sets the MSBuild property
/// <c>DotNetGECaseAdapterRegistries</c> it also writes a MSTest class that exposes those registries on CoreCLR.
/// </summary>
[Generator(LanguageNames.CSharp)]
public sealed class CaseRegistryGenerator : IIncrementalGenerator
{
    private const string CaseAttributeMetadataName = "DotNetGE.Testing.Cases.CaseAttribute";
    private const string CaseTypeMetadataName = "DotNetGE.Testing.Cases.Case";
    private const string AdapterProperty = "build_property.DotNetGECaseAdapterRegistries";

    private static readonly DiagnosticDescriptor BadSignature = new(
        "DNGETC001",
        "A Case must be a static, parameterless, non-generic void method",
        "[Case] method '{0}' must be static, have no parameters, not be generic, return void and not sit in a generic type",
        "DotNetGE.Testing",
        DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    private static readonly DiagnosticDescriptor NotAccessible = new(
        "DNGETC002",
        "A Case must be reachable from the generated registry",
        "[Case] method '{0}' or one of its containing types is private or protected, so the generated registry cannot reach it; make it internal or public",
        "DotNetGE.Testing",
        DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    private static readonly DiagnosticDescriptor DuplicateName = new(
        "DNGETC003",
        "Case names must be unique",
        "Two Cases are named '{0}'",
        "DotNetGE.Testing",
        DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    /// <inheritdoc />
    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        var cases = context.SyntaxProvider
            .ForAttributeWithMetadataName(CaseAttributeMetadataName, static (node, _) => node is MethodDeclarationSyntax, static (ctx, _) => Describe(ctx))
            .Collect();
        var registries = context.AnalyzerConfigOptionsProvider
            .Select(static (options, _) => options.GlobalOptions.TryGetValue(AdapterProperty, out var value) ? value : string.Empty);
        var target = context.CompilationProvider
            .Select(static (compilation, _) => compilation.GetTypeByMetadataName(CaseTypeMetadataName) is null ? null : Sanitize(compilation.AssemblyName ?? "Assembly"));

        context.RegisterSourceOutput(cases.Combine(registries).Combine(target), static (spc, input) => Emit(spc, input.Left.Left, input.Left.Right, input.Right));
    }

    private static CaseInfo Describe(GeneratorAttributeSyntaxContext context)
    {
        var method = (IMethodSymbol)context.TargetSymbol;
        var location = context.TargetNode.GetLocation();
        var display = method.ContainingType.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
        var qualifiedMethod = display + "." + method.Name;
        var defaultName = StripGlobal(qualifiedMethod);

        if (!method.IsStatic || method.Parameters.Length != 0 || !method.ReturnsVoid || method.IsGenericMethod || AnyGeneric(method.ContainingType))
        {
            return CaseInfo.Invalid(BadSignature, defaultName, location);
        }

        if (!Reachable(method))
        {
            return CaseInfo.Invalid(NotAccessible, defaultName, location);
        }

        var attribute = context.Attributes[0];
        var tags = new List<string>();
        if (attribute.ConstructorArguments.Length == 1)
        {
            var argument = attribute.ConstructorArguments[0];
            if (argument.Kind == TypedConstantKind.Array)
            {
                foreach (var value in argument.Values)
                {
                    if (value.Value is string tag)
                    {
                        tags.Add(tag);
                    }
                }
            }
        }

        var name = defaultName;
        foreach (var named in attribute.NamedArguments)
        {
            if (named.Key == "Name" && named.Value.Value is string custom)
            {
                name = custom;
            }
        }

        return new CaseInfo(name, qualifiedMethod, string.Join("\u0001", tags), location, null);
    }

    private static bool AnyGeneric(INamedTypeSymbol? type)
    {
        for (; type is not null; type = type.ContainingType)
        {
            if (type.IsGenericType)
            {
                return true;
            }
        }

        return false;
    }

    private static bool Reachable(IMethodSymbol method)
    {
        if (method.DeclaredAccessibility is Accessibility.Private or Accessibility.Protected or Accessibility.ProtectedAndInternal)
        {
            return false;
        }

        for (var type = method.ContainingType; type is not null; type = type.ContainingType)
        {
            if (type.DeclaredAccessibility is Accessibility.Private or Accessibility.Protected or Accessibility.ProtectedAndInternal)
            {
                return false;
            }
        }

        return true;
    }

    private static void Emit(SourceProductionContext context, ImmutableArray<CaseInfo> found, string registries, string? targetNamespace)
    {
        var valid = new List<CaseInfo>();
        foreach (var info in found)
        {
            if (info.Error is { } error)
            {
                context.ReportDiagnostic(Diagnostic.Create(error, info.Location, info.QualifiedMethod));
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
        for (var i = 1; i < sorted.Count; i++)
        {
            if (string.Equals(sorted[i].Name, sorted[i - 1].Name, StringComparison.Ordinal))
            {
                context.ReportDiagnostic(Diagnostic.Create(DuplicateName, sorted[i].Location, sorted[i].Name));
            }
        }

        context.AddSource("GeneratedCases.g.cs", RegistrySource(targetNamespace, sorted));

        var adapterRegistries = registries
            .Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries)
            .Select(r => r.Trim())
            .Where(r => r.Length > 0)
            .ToList();
        if (adapterRegistries.Count > 0)
        {
            context.AddSource("GeneratedCaseTests.g.cs", AdapterSource(targetNamespace, adapterRegistries));
        }
    }

    private static string RegistrySource(string targetNamespace, List<CaseInfo> cases)
    {
        var text = new StringBuilder();
        text.Append("// <auto-generated/>\n#nullable enable\n\n");
        text.Append("namespace ").Append(targetNamespace).Append("\n{\n");
        text.Append("    /// <summary>The Cases registered by [Case] methods in this assembly, sorted by name.</summary>\n");
        text.Append("    public static class GeneratedCases\n    {\n");
        text.Append("        /// <summary>Every Case in this assembly.</summary>\n");
        text.Append("        public static global::System.Collections.Generic.IReadOnlyList<global::DotNetGE.Testing.Cases.Case> All { get; } = new global::DotNetGE.Testing.Cases.Case[]\n        {\n");
        foreach (var info in cases)
        {
            var tags = info.Tags.Length == 0
                ? "global::System.Array.Empty<string>()"
                : "new string[] { " + string.Join(", ", info.Tags.Split('\u0001').Select(t => Literal(t))) + " }";
            text.Append("            new global::DotNetGE.Testing.Cases.Case(").Append(Literal(info.Name)).Append(", ").Append(tags).Append(", ").Append(info.QualifiedMethod).Append("),\n");
        }

        text.Append("        };\n    }\n}\n");
        return text.ToString();
    }

    private static string AdapterSource(string targetNamespace, List<string> registries)
    {
        var text = new StringBuilder();
        text.Append("// <auto-generated/>\n#nullable enable\n\n");
        text.Append("namespace ").Append(targetNamespace).Append("\n{\n");
        text.Append("    /// <summary>Exposes every registered Case to MSTest on CoreCLR. Each Case is one test row named after it.</summary>\n");
        text.Append("    [global::Microsoft.VisualStudio.TestTools.UnitTesting.TestClass]\n");
        text.Append("    public sealed class GeneratedCaseTests\n    {\n");
        text.Append("        private static global::System.Collections.Generic.IReadOnlyList<global::DotNetGE.Testing.Cases.Case> Registry { get; } = global::DotNetGE.Testing.Cases.CaseAdapter.Combine(\n");
        text.Append(string.Join(",\n", registries.Select(r => "            global::" + r + ".All"))).Append(");\n\n");
        text.Append("        /// <summary>One row per Case, displayed by its name.</summary>\n");
        text.Append("        public static global::System.Collections.Generic.IEnumerable<global::Microsoft.VisualStudio.TestTools.UnitTesting.TestDataRow<string>> CaseNames()\n        {\n");
        text.Append("            foreach (var @case in Registry)\n            {\n");
        text.Append("                yield return new global::Microsoft.VisualStudio.TestTools.UnitTesting.TestDataRow<string>(@case.Name) { DisplayName = @case.Name };\n");
        text.Append("            }\n        }\n\n");
        text.Append("        /// <summary>Runs one Case. Capabilities come from the DOTNETGE_CASE_CAPABILITIES environment variable (semicolon-separated).</summary>\n");
        text.Append("        [global::Microsoft.VisualStudio.TestTools.UnitTesting.TestMethod]\n");
        text.Append("        [global::Microsoft.VisualStudio.TestTools.UnitTesting.DynamicData(nameof(CaseNames))]\n");
        text.Append("        public void Run(string name)\n        {\n");
        text.Append("            var result = global::DotNetGE.Testing.Cases.CaseAdapter.Execute(Registry, name);\n");
        text.Append("            switch (result.Outcome)\n            {\n");
        text.Append("                case global::DotNetGE.Testing.Cases.CaseOutcome.Skipped:\n");
        text.Append("                    global::Microsoft.VisualStudio.TestTools.UnitTesting.Assert.Inconclusive(result.Message ?? string.Empty);\n                    break;\n");
        text.Append("                case global::DotNetGE.Testing.Cases.CaseOutcome.Failed:\n");
        text.Append("                    global::Microsoft.VisualStudio.TestTools.UnitTesting.Assert.Fail(result.Detail ?? result.Message ?? string.Empty);\n                    break;\n");
        text.Append("            }\n        }\n    }\n}\n");
        return text.ToString();
    }

    private static string Literal(string value) => SymbolDisplay.FormatLiteral(value, quote: true);

    private static string StripGlobal(string name) => name.StartsWith("global::", StringComparison.Ordinal) ? name.Substring("global::".Length) : name;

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

    private sealed class CaseInfo : IEquatable<CaseInfo>
    {
        public CaseInfo(string name, string qualifiedMethod, string tags, Location location, DiagnosticDescriptor? error)
        {
            Name = name;
            QualifiedMethod = qualifiedMethod;
            Tags = tags;
            Location = location;
            Error = error;
        }

        public string Name { get; }

        public string QualifiedMethod { get; }

        /// <summary>The capability tags joined with U+0001, so the value compares by content and the incremental pipeline can cache.</summary>
        public string Tags { get; }

        public Location Location { get; }

        public DiagnosticDescriptor? Error { get; }

        public static CaseInfo Invalid(DiagnosticDescriptor error, string name, Location location) => new(name, name, string.Empty, location, error);

        public bool Equals(CaseInfo? other) =>
            other is not null && Name == other.Name && QualifiedMethod == other.QualifiedMethod && Tags == other.Tags && Error == other.Error && Location.Equals(other.Location);

        public override bool Equals(object? obj) => Equals(obj as CaseInfo);

        public override int GetHashCode() => Name.GetHashCode() ^ QualifiedMethod.GetHashCode();
    }
}
