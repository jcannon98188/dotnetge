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

/// <summary>Golden generated-source tests for the Component generator (ADR 0020: source generators are tested by golden generated-source tests).</summary>
[TestClass]
public sealed class ComponentGeneratorTests
{
    private const string Sample = """
        using DotNetGE.Ecs;

        namespace Sample
        {
            [Component]
            public partial struct Position
            {
                public float X;
                public float Y;
            }

            [Component]
            public partial struct Frozen
            {
            }

            public static partial class Outer
            {
                [Component]
                public partial struct Inner
                {
                    public int Value;
                    public long Big;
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
            "Sample",
            [CSharpSyntaxTree.ParseText(source)],
            references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable, generalDiagnosticOption: ReportDiagnostic.Error));

        GeneratorDriver driver = CSharpGeneratorDriver.Create(new ComponentGenerator().AsSourceGenerator());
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
    public void Each_Component_gets_a_descriptor_and_IComponent()
    {
        var (diagnostics, errors, sources) = Generate(Sample);

        Assert.AreEqual(0, diagnostics.Length, string.Join("\n", diagnostics));
        Assert.AreEqual(0, errors.Length, string.Join("\n", errors));
        CollectionAssert.AreEqual(
            new[] { "GeneratedComponents.g.cs", "Sample.Frozen.Component.g.cs", "Sample.Outer.Inner.Component.g.cs", "Sample.Position.Component.g.cs" },
            sources.Keys.Order(StringComparer.Ordinal).ToArray());
        AssertGolden("Position.Component.g.cs.txt", sources["Sample.Position.Component.g.cs"]);
        AssertGolden("Frozen.Component.g.cs.txt", sources["Sample.Frozen.Component.g.cs"]);
        AssertGolden("Inner.Component.g.cs.txt", sources["Sample.Outer.Inner.Component.g.cs"]);
    }

    [TestMethod]
    public void The_registry_lists_every_descriptor_sorted_by_name()
    {
        var (_, _, sources) = Generate(Sample);

        AssertGolden("Registry.g.cs.txt", sources["GeneratedComponents.g.cs"]);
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

    private const string StoreSample = """
        using DotNetGE.Ecs;

        namespace Sample
        {
            [Resource]
            public partial struct Score
            {
                public int Points;
                public TextHandle Caption;
            }

            [Event]
            public partial struct Hit
            {
                public int Amount;
                public Entity Target;
            }
        }
        """;

    [TestMethod]
    public void A_Resource_and_an_Event_get_a_descriptor_and_their_own_interface_and_registry()
    {
        var (diagnostics, errors, sources) = Generate(StoreSample);

        Assert.AreEqual(0, diagnostics.Length, string.Join("\n", diagnostics));
        Assert.AreEqual(0, errors.Length, string.Join("\n", errors));
        CollectionAssert.AreEqual(
            new[] { "GeneratedComponents.g.cs", "GeneratedEvents.g.cs", "GeneratedResources.g.cs", "Sample.Hit.Event.g.cs", "Sample.Score.Resource.g.cs" },
            sources.Keys.Order(StringComparer.Ordinal).ToArray());
        AssertGolden("Score.Resource.g.cs.txt", sources["Sample.Score.Resource.g.cs"]);
        AssertGolden("Hit.Event.g.cs.txt", sources["Sample.Hit.Event.g.cs"]);
        AssertGolden("ResourcesRegistry.g.cs.txt", sources["GeneratedResources.g.cs"]);
        AssertGolden("EventsRegistry.g.cs.txt", sources["GeneratedEvents.g.cs"]);
    }

    [TestMethod]
    public void An_assembly_without_Resources_and_Events_generates_no_registry_for_them()
    {
        var (_, _, sources) = Generate(Sample);

        Assert.IsFalse(sources.ContainsKey("GeneratedResources.g.cs"));
        Assert.IsFalse(sources.ContainsKey("GeneratedEvents.g.cs"));
    }

    [TestMethod]
    [DataRow("Resource", "public partial struct S { public string Name; }", "DNGECO022", DisplayName = "Resource with a reference field")]
    [DataRow("Event", "public partial struct S { public string Name; }", "DNGECO022", DisplayName = "Event with a reference field")]
    [DataRow("Event", "public partial struct S { public int[] Values; }", "DNGECO022", DisplayName = "Event with an array")]
    [DataRow("Resource", "public struct S { public int X; }", "DNGECO023", DisplayName = "Resource that is not partial")]
    [DataRow("Event", "public struct S { public int X; }", "DNGECO023", DisplayName = "Event that is not partial")]
    [DataRow("Resource", "public partial struct S<T> where T : unmanaged { public T Value; }", "DNGECO023", DisplayName = "generic Resource")]
    public void A_struct_that_cannot_be_a_Resource_or_an_Event_is_an_error_naming_the_rule(string kind, string declaration, string id)
    {
        var (diagnostics, _, _) = Generate("using DotNetGE.Ecs; namespace Sample { [" + kind + "] " + declaration + " }");

        Assert.AreEqual(id, diagnostics.Single().Id);
        Assert.AreEqual(DiagnosticSeverity.Error, diagnostics.Single().Severity);
    }

    private const string Settable = """
        using DotNetGE.Assets;
        using DotNetGE.Ecs;

        namespace Sample
        {
            public enum Mode : byte { A, B }

            public struct Pair
            {
                public int First;
                public readonly int Second;
                private int _hidden;

                public Pair(int hidden)
                {
                    First = 0;
                    Second = hidden;
                    _hidden = hidden;
                }
            }

            [Component]
            [Replicated]
            public partial struct Rich
            {
                public bool Flag;
                public Mode Mode;
                public Pair Pair;
                public Entity Target;
                public AssetRef<object> Icon;
                public TextHandle Title;
                public Entity @event;
            }
        }
        """;

    [TestMethod]
    public void A_Component_lists_its_settable_fields_and_whether_it_is_replicated()
    {
        var (diagnostics, errors, sources) = Generate(Settable);

        Assert.AreEqual(0, diagnostics.Length, string.Join("\n", diagnostics));
        Assert.AreEqual(0, errors.Length, string.Join("\n", errors));
        AssertGolden("Rich.Component.g.cs.txt", sources["Sample.Rich.Component.g.cs"]);
    }

    [TestMethod]
    public void An_assembly_without_Components_generates_an_empty_registry()
    {
        var (diagnostics, errors, sources) = Generate("namespace Sample { public sealed class Nothing { } }");

        Assert.AreEqual(0, diagnostics.Length);
        Assert.AreEqual(0, errors.Length);
        CollectionAssert.AreEqual(new[] { "GeneratedComponents.g.cs" }, sources.Keys.ToArray());
        Assert.IsFalse(sources["GeneratedComponents.g.cs"].Contains(".Descriptor", StringComparison.Ordinal));
    }

    [TestMethod]
    [DataRow("public struct S { public int X; }", "DNGECO001")]
    [DataRow("public partial struct S { public string Name; }", "DNGECO002")]
    [DataRow("public partial struct S { public int[] Values; }", "DNGECO002")]
    [DataRow("public partial struct S<T> where T : unmanaged { public T Value; }", "DNGECO003")]
    public void A_struct_that_cannot_be_a_Component_is_an_error_naming_the_rule(string declaration, string id)
    {
        var (diagnostics, _, _) = Generate($"using DotNetGE.Ecs; namespace Sample {{ [Component] {declaration} }}");

        var diagnostic = diagnostics.Single();
        Assert.AreEqual(id, diagnostic.Id);
        Assert.AreEqual(DiagnosticSeverity.Error, diagnostic.Severity);
    }

    [TestMethod]
    public void A_Component_inside_a_non_partial_type_is_an_error()
    {
        var (diagnostics, _, _) = Generate("using DotNetGE.Ecs; namespace Sample { public class Outer { [Component] public partial struct S { public int X; } } }");

        Assert.AreEqual("DNGECO001", diagnostics.Single().Id);
    }

    private const string TextSample = """
        using DotNetGE.Ecs;

        namespace Sample
        {
            public struct Heading
            {
                public byte Flag;
                public TextHandle Title;
            }

            [Component]
            public partial struct Panel
            {
                public long Id;
                public Heading Top;
                private TextHandle _body;
                public int After;
            }
        }
        """;

    [TestMethod]
    public void A_Component_with_text_handles_gets_their_offsets_in_its_descriptor()
    {
        var (diagnostics, errors, sources) = Generate(TextSample);

        Assert.AreEqual(0, diagnostics.Length, string.Join("\n", diagnostics));
        Assert.AreEqual(0, errors.Length, string.Join("\n", errors));
        AssertGolden("Panel.Component.g.cs.txt", sources["Sample.Panel.Component.g.cs"]);
    }

    [TestMethod]
    public void A_TextHandle_declared_as_a_property_is_an_error_because_its_offset_is_not_findable()
    {
        var (diagnostics, _, _) = Generate("using DotNetGE.Ecs; namespace Sample { [Component] public partial struct S { public TextHandle Text { get; set; } } }");

        var diagnostic = diagnostics.Single();
        Assert.AreEqual("DNGECO006", diagnostic.Id);
        Assert.AreEqual(DiagnosticSeverity.Error, diagnostic.Severity);
    }

    [TestMethod]
    public void A_Component_in_a_private_nested_type_is_an_error()
    {
        var (diagnostics, _, _) = Generate("using DotNetGE.Ecs; namespace Sample { public partial class Outer { [Component] private partial struct S { public int X; } } }");

        Assert.AreEqual("DNGECO004", diagnostics.Single().Id);
    }
}
