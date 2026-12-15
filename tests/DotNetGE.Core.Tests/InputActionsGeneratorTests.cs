using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using DotNetGE.Core.Generators;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Assert = Microsoft.VisualStudio.TestTools.UnitTesting.Assert;

namespace DotNetGE.Tests.Core;

/// <summary>Golden generated-source tests for the Input Actions generator (ADR 0020, ADR 0031).</summary>
[TestClass]
public sealed class InputActionsGeneratorTests
{
    private const string Sample = """
        using DotNetGE.Input;

        namespace Sample
        {
            [ActionMap("Gameplay")]
            [ButtonAction("Jump")]
            [ButtonAction("Fire")]
            [Axis2DAction("Move")]
            public static partial class Gameplay
            {
            }

            public static partial class Outer
            {
                [ActionMap("Menu")]
                [ButtonAction("Confirm")]
                [Axis1DAction("Scroll")]
                internal static partial class Menu
                {
                }
            }
        }
        """;

    private static (ImmutableArray<Diagnostic> GeneratorDiagnostics, ImmutableArray<Diagnostic> CompilationErrors, Dictionary<string, string> Sources) Generate(string source)
    {
        var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
            .Split(Path.PathSeparator)
            .Select(p => (MetadataReference)MetadataReference.CreateFromFile(p))
            .ToList();
        var compilation = CSharpCompilation.Create(
            "Sample.Game",
            [CSharpSyntaxTree.ParseText(source)],
            references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable, generalDiagnosticOption: ReportDiagnostic.Error));

        GeneratorDriver driver = CSharpGeneratorDriver.Create(new InputActionsGenerator().AsSourceGenerator());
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
    public void Each_Action_Map_gets_a_typed_handle_per_Action()
    {
        var (diagnostics, errors, sources) = Generate(Sample);

        Assert.AreEqual(0, diagnostics.Length, string.Join("\n", diagnostics));
        Assert.AreEqual(0, errors.Length, string.Join("\n", errors));
        CollectionAssert.AreEqual(
            new[] { "GeneratedActions.g.cs", "Sample.Gameplay.Actions.g.cs", "Sample.Outer.Menu.Actions.g.cs" },
            sources.Keys.Order(StringComparer.Ordinal).ToArray());
        AssertGolden("Gameplay.Actions.g.cs.txt", sources["Sample.Gameplay.Actions.g.cs"]);
        AssertGolden("Menu.Actions.g.cs.txt", sources["Sample.Outer.Menu.Actions.g.cs"]);
    }

    [TestMethod]
    public void The_registry_lists_every_Action_ordered_by_map_and_name_with_consecutive_indices()
    {
        var (_, _, sources) = Generate(Sample);

        AssertGolden("ActionsRegistry.g.cs.txt", sources["GeneratedActions.g.cs"]);
    }

    [TestMethod]
    public void Generated_source_is_identical_across_runs()
    {
        var first = Generate(Sample).Sources;
        var second = Generate(Sample).Sources;

        CollectionAssert.AreEquivalent(first.Keys.ToArray(), second.Keys.ToArray());
        foreach (var (name, text) in first)
        {
            Assert.AreEqual(text, second[name], name);
        }
    }

    [TestMethod]
    public void An_assembly_without_Action_Maps_generates_an_empty_registry()
    {
        var (diagnostics, errors, sources) = Generate("namespace Sample { public sealed class Nothing { } }");

        Assert.AreEqual(0, diagnostics.Length);
        Assert.AreEqual(0, errors.Length);
        CollectionAssert.AreEqual(new[] { "GeneratedActions.g.cs" }, sources.Keys.ToArray());
        Assert.IsFalse(sources["GeneratedActions.g.cs"].Contains("new global::DotNetGE.Input.ActionDescriptor(", StringComparison.Ordinal));
    }

    [TestMethod]
    [DataRow("[ActionMap(\"Play\")] [ButtonAction(\"Jump\")] public static class C { }", "DNGEIN001", DisplayName = "not partial")]
    [DataRow("[ActionMap(\"Play\")] [ButtonAction(\"Jump\")] public partial class C { }", "DNGEIN001", DisplayName = "not static")]
    [DataRow("[ActionMap(\"Play\")] [ButtonAction(\"Jump\")] private static partial class C { }", "DNGEIN001", DisplayName = "private class")]
    [DataRow("[ActionMap(\"Play.Menu\")] [ButtonAction(\"Jump\")] public static partial class C { }", "DNGEIN002", DisplayName = "map name with a dot")]
    [DataRow("[ActionMap(\"\")] [ButtonAction(\"Jump\")] public static partial class C { }", "DNGEIN002", DisplayName = "empty map name")]
    [DataRow("[ActionMap(\"Play\")] [ButtonAction(\"Jump now\")] public static partial class C { }", "DNGEIN004", DisplayName = "action name with a space")]
    [DataRow("[ActionMap(\"Play\")] [ButtonAction(\"class\")] public static partial class C { }", "DNGEIN004", DisplayName = "action name is a keyword")]
    [DataRow("[ActionMap(\"Play\")] [ButtonAction(\"Jump\")] [Axis1DAction(\"Jump\")] public static partial class C { }", "DNGEIN005", DisplayName = "duplicate action")]
    [DataRow("[ActionMap(\"Play\")] [ButtonAction(\"Jump\")] public static partial class C { public static int Jump; }", "DNGEIN006", DisplayName = "member collision")]
    public void A_declaration_the_generator_cannot_use_is_an_error_naming_the_rule(string declaration, string id)
    {
        var (diagnostics, _, _) = Generate($"using DotNetGE.Input; namespace Sample {{ {declaration} }}");

        var diagnostic = diagnostics.Single(d => d.Id == id);
        Assert.AreEqual(DiagnosticSeverity.Error, diagnostic.Severity);
    }

    [TestMethod]
    public void Two_classes_declaring_one_Action_Map_name_are_an_error()
    {
        var (diagnostics, _, sources) = Generate(
            "using DotNetGE.Input; namespace Sample { [ActionMap(\"Play\")] [ButtonAction(\"A\")] public static partial class One { } [ActionMap(\"Play\")] [ButtonAction(\"B\")] public static partial class Two { } }");

        Assert.AreEqual("DNGEIN003", diagnostics.Single().Id);
        Assert.AreEqual(1, sources.Count(s => s.Key.EndsWith(".Actions.g.cs", StringComparison.Ordinal)));
    }

    [TestMethod]
    public void Action_attributes_without_an_Action_Map_are_a_warning_and_generate_nothing()
    {
        var (diagnostics, _, sources) = Generate("using DotNetGE.Input; namespace Sample { [ButtonAction(\"Jump\")] public static partial class C { } }");

        var diagnostic = diagnostics.Single();
        Assert.AreEqual("DNGEIN007", diagnostic.Id);
        Assert.AreEqual(DiagnosticSeverity.Warning, diagnostic.DefaultSeverity);
        CollectionAssert.AreEqual(new[] { "GeneratedActions.g.cs" }, sources.Keys.ToArray());
    }
}
