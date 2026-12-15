using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using DotNetGE.Testing.Cases.Generators;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Assert = Microsoft.VisualStudio.TestTools.UnitTesting.Assert;

namespace DotNetGE.Tests.TestingCases;

/// <summary>Golden generated-source tests for the Case registry and the MSTest adapter (ADR 0020: source generators are tested by golden generated-source tests).</summary>
[TestClass]
public sealed class GeneratorTests
{
    private const string TwoCases = """
        using DotNetGE.Testing.Cases;

        namespace Sample.Suite
        {
            public static class MathCases
            {
                [Case]
                public static void Adds() { }

                [Case("gpu", "compute", Name = "custom \"name\"")]
                internal static void Named() { }
            }

            public static class Nested
            {
                public static class Inner
                {
                    [Case]
                    public static void Deep() { }
                }
            }
        }
        """;

    private sealed class Options(IReadOnlyDictionary<string, string> global) : AnalyzerConfigOptionsProvider
    {
        private sealed class Set(IReadOnlyDictionary<string, string> values) : AnalyzerConfigOptions
        {
            public override bool TryGetValue(string key, out string value) => values.TryGetValue(key, out value!);
        }

        public override AnalyzerConfigOptions GlobalOptions { get; } = new Set(global);

        public override AnalyzerConfigOptions GetOptions(SyntaxTree tree) => new Set(new Dictionary<string, string>());

        public override AnalyzerConfigOptions GetOptions(AdditionalText textFile) => new Set(new Dictionary<string, string>());
    }

    private static (ImmutableArray<Diagnostic> GeneratorDiagnostics, ImmutableArray<Diagnostic> CompilationErrors, Dictionary<string, string> Sources) Generate(
        string source,
        string? adapterRegistries = null)
    {
        var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
            .Split(Path.PathSeparator)
            .Select(p => (MetadataReference)MetadataReference.CreateFromFile(p))
            .ToList();
        var compilation = CSharpCompilation.Create(
            "Sample",
            [CSharpSyntaxTree.ParseText(source)],
            references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable, generalDiagnosticOption: ReportDiagnostic.Error));

        var global = new Dictionary<string, string>();
        if (adapterRegistries is not null)
        {
            global["build_property.DotNetGECaseAdapterRegistries"] = adapterRegistries;
        }

        GeneratorDriver driver = CSharpGeneratorDriver.Create(
            generators: [new CaseRegistryGenerator().AsSourceGenerator()],
            optionsProvider: new Options(global));
        driver = driver.RunGeneratorsAndUpdateCompilation(compilation, out var output, out var diagnostics);

        var sources = driver.GetRunResult().Results.SelectMany(r => r.GeneratedSources).ToDictionary(s => s.HintName, s => s.SourceText.ToString().Replace("\r\n", "\n", StringComparison.Ordinal));
        var errors = output.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error && d.Id != "CS8019").ToImmutableArray();
        return (diagnostics, errors, sources);
    }

    private static void AssertGolden(string goldenFile, string actual)
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Golden", goldenFile);
        var sourcePath = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "Golden", goldenFile));
        if (Environment.GetEnvironmentVariable("DOTNETGE_UPDATE_GOLDEN") == "1")
        {
            File.WriteAllText(sourcePath, actual);
            return;
        }

        var expected = File.ReadAllText(path).Replace("\r\n", "\n", StringComparison.Ordinal);
        Assert.AreEqual(expected, actual, $"Generated source differs from {goldenFile}. If the change is intended, rerun with DOTNETGE_UPDATE_GOLDEN=1 and review the diff.");
    }

    [TestMethod]
    public void The_registry_lists_every_Case_sorted_by_name_with_its_tags()
    {
        var (diagnostics, errors, sources) = Generate(TwoCases);

        Assert.AreEqual(0, diagnostics.Length);
        Assert.AreEqual(0, errors.Length, string.Join("\n", errors));
        CollectionAssert.AreEqual(new[] { "GeneratedCases.g.cs" }, sources.Keys.ToArray());
        AssertGolden("Registry.g.cs.txt", sources["GeneratedCases.g.cs"]);
    }

    [TestMethod]
    public void With_adapter_registries_it_also_writes_the_MSTest_adapter_and_it_compiles()
    {
        var (diagnostics, errors, sources) = Generate(TwoCases, "Sample.GeneratedCases; Sample.Suite.Other");

        Assert.AreEqual(0, diagnostics.Length);
        AssertGolden("Adapter.g.cs.txt", sources["GeneratedCaseTests.g.cs"]);
        Assert.AreEqual(1, errors.Count(e => e.Id == "CS0234" || e.Id == "CS0426"), "only the made-up second registry may fail to bind: " + string.Join("\n", errors));
    }

    [TestMethod]
    public void Without_adapter_registries_no_adapter_is_written()
    {
        var (_, _, sources) = Generate(TwoCases);

        Assert.IsFalse(sources.ContainsKey("GeneratedCaseTests.g.cs"));
    }

    [TestMethod]
    public void The_adapter_compiles_against_MSTest()
    {
        var (_, errors, _) = Generate(TwoCases, "Sample.GeneratedCases");

        Assert.AreEqual(0, errors.Length, string.Join("\n", errors));
    }

    [TestMethod]
    public void An_assembly_without_Cases_generates_an_empty_registry()
    {
        var (diagnostics, errors, sources) = Generate("namespace Sample { public sealed class Nothing { } }");

        Assert.AreEqual(0, diagnostics.Length);
        Assert.AreEqual(0, errors.Length);
        Assert.IsFalse(sources["GeneratedCases.g.cs"].Contains("new global::DotNetGE.Testing.Cases.Case(", StringComparison.Ordinal));
    }

    [TestMethod]
    [DataRow("public void Instance() { }", "DNGETC001")]
    [DataRow("public static int Returns() => 1;", "DNGETC001")]
    [DataRow("public static void WithParameter(int x) { }", "DNGETC001")]
    [DataRow("public static void Generic<T>() { }", "DNGETC001")]
    [DataRow("private static void Hidden() { }", "DNGETC002")]
    public void A_method_that_cannot_be_a_Case_is_an_error_naming_the_rule(string method, string id)
    {
        var (diagnostics, _, _) = Generate($"using DotNetGE.Testing.Cases; namespace Sample {{ public class C {{ [Case] {method} }} }}");

        var diagnostic = diagnostics.Single();
        Assert.AreEqual(id, diagnostic.Id);
        Assert.AreEqual(DiagnosticSeverity.Error, diagnostic.Severity);
    }

    [TestMethod]
    public void A_Case_in_a_private_nested_type_is_an_error()
    {
        var (diagnostics, _, _) = Generate("using DotNetGE.Testing.Cases; namespace Sample { public class C { private static class Hidden { [Case] public static void M() { } } } }");

        Assert.AreEqual("DNGETC002", diagnostics.Single().Id);
    }

    [TestMethod]
    public void Two_Cases_with_one_name_are_an_error()
    {
        var (diagnostics, _, _) = Generate("using DotNetGE.Testing.Cases; namespace Sample { public static class C { [Case(Name = \"x\")] public static void A() { } [Case(Name = \"x\")] public static void B() { } } }");

        Assert.AreEqual("DNGETC003", diagnostics.Single().Id);
    }
}
