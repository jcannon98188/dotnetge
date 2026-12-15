using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Reflection;
using DotNetGE.Launcher.Generators;
using DotNetGE.Rhi;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Assert = Microsoft.VisualStudio.TestTools.UnitTesting.Assert;

namespace DotNetGE.Tests.Launcher;

/// <summary>
/// Tests of the Requirements generator (ADR 0022, ADR 0020): the build-time Feature check against fake Backends, the merge rules and the
/// golden generated source. A fake Backend is a real assembly compiled from source that carries <c>[assembly: BackendFeatures(...)]</c>.
/// </summary>
[TestClass]
public sealed class RequirementsGeneratorTests
{
    private static readonly string[] AllFeatures = [.. Enum.GetNames<Feature>().Select(n => $"Feature.{n}")];

    private sealed record Output(ImmutableArray<Diagnostic> Diagnostics, ImmutableArray<Diagnostic> CompilationErrors, Dictionary<string, string> Sources, Compilation Compilation);

    // The test project references the real null Backend, which is a Backend a Launcher would link; leave it out so only the fake Backends a test passes are linked.
    private static List<MetadataReference> Trusted() => [.. ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
        .Split(Path.PathSeparator)
        .Where(p => !Path.GetFileName(p).StartsWith("DotNetGE.Rhi.Null", StringComparison.Ordinal))
        .Select(p => (MetadataReference)MetadataReference.CreateFromFile(p))];

    private static CSharpCompilation Create(string name, string source, IEnumerable<MetadataReference> extra) => CSharpCompilation.Create(
        name,
        [CSharpSyntaxTree.ParseText(source)],
        [.. Trusted(), .. extra],
        new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable, generalDiagnosticOption: ReportDiagnostic.Error));

    private static MetadataReference Library(string name, string source, params MetadataReference[] references)
    {
        var compilation = Create(name, source, references);
        using var stream = new MemoryStream();
        var result = compilation.Emit(stream);
        Assert.IsTrue(result.Success, string.Join("\n", result.Diagnostics));
        return MetadataReference.CreateFromImage(stream.ToArray());
    }

    /// <summary>A fake Backend: an assembly that publishes exactly <paramref name="features"/>.</summary>
    private static MetadataReference FakeBackend(string name, params string[] features) =>
        Library(name, $"using DotNetGE.Rhi; [assembly: BackendFeatures({string.Join(", ", features)})]");

    private static MetadataReference Declares(string name, params string[] attributes) =>
        Library(name, $"using DotNetGE.Rhi; {string.Join(" ", attributes.Select(a => $"[assembly: {a}]"))}");

    private sealed class Options(string? textureCompression) : AnalyzerConfigOptionsProvider
    {
        private sealed class Global(string? textureCompression) : AnalyzerConfigOptions
        {
            public override bool TryGetValue(string key, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out string? value)
            {
                value = key == "build_property.TextureCompression" ? textureCompression : null;
                return value is not null;
            }
        }

        public override AnalyzerConfigOptions GlobalOptions { get; } = new Global(textureCompression);

        public override AnalyzerConfigOptions GetOptions(SyntaxTree tree) => GlobalOptions;

        public override AnalyzerConfigOptions GetOptions(AdditionalText textFile) => GlobalOptions;
    }

    private static Output Generate(string launcherSource, string? textureCompression = null, params MetadataReference[] references)
    {
        var compilation = Create("Sample.Launcher", launcherSource, references);

        GeneratorDriver driver = CSharpGeneratorDriver.Create(
            [new RequirementsGenerator().AsSourceGenerator()],
            optionsProvider: new Options(textureCompression));
        driver = driver.RunGeneratorsAndUpdateCompilation(compilation, out var output, out var diagnostics);

        var sources = driver.GetRunResult().Results.SelectMany(r => r.GeneratedSources).ToDictionary(s => s.HintName, s => s.SourceText.ToString().Replace("\r\n", "\n", StringComparison.Ordinal));
        var errors = output.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).ToImmutableArray();
        return new Output(diagnostics, errors, sources, output);
    }

    private static void AssertGolden(string goldenFile, string actual)
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Golden", goldenFile);
        var sourcePath = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "Golden", goldenFile));
        if (Environment.GetEnvironmentVariable("DOTNETGE_UPDATE_GOLDEN") == "1")
        {
            Directory.CreateDirectory(Path.GetDirectoryName(sourcePath)!);
            File.WriteAllText(sourcePath, actual);
            return;
        }

        var expected = File.ReadAllText(path).Replace("\r\n", "\n", StringComparison.Ordinal);
        Assert.AreEqual(expected, actual, $"Generated source differs from {goldenFile}. If the change is intended, rerun with DOTNETGE_UPDATE_GOLDEN=1 and review the diff.");
    }

    /// <summary>Loads the compiled Launcher and returns the value the generated code computes, independent of how the source reads.</summary>
    private static (RequirementSet Merged, string Manifest) Load(Output output)
    {
        using var stream = new MemoryStream();
        var result = output.Compilation.Emit(stream);
        Assert.IsTrue(result.Success, string.Join("\n", result.Diagnostics));
        var type = Assembly.Load(stream.ToArray()).GetType("DotNetGE.Launcher.GeneratedRequirements", throwOnError: true)!;
        var merged = (RequirementSet)type.GetProperty("Merged", BindingFlags.Public | BindingFlags.Static)!.GetValue(null)!;
        var manifest = (string)type.GetField("BootManifestJson", BindingFlags.Public | BindingFlags.Static)!.GetValue(null)!;
        return (merged, manifest);
    }

    // The build-time check.

    [TestMethod]
    public void A_fake_Backend_lacking_a_required_Feature_fails_the_build_with_a_named_diagnostic()
    {
        var backend = FakeBackend("Fake.Backend", "Feature.DepthClipControl");
        var renderer = Declares("Fake.Renderer", "RequireFeature(Feature.ClipDistances)");

        var output = Generate("namespace Sample { }", "None", backend, renderer);

        var diagnostic = output.Diagnostics.Single(d => d.Id == "DNGELG001");
        Assert.AreEqual(DiagnosticSeverity.Error, diagnostic.Severity);
        var message = diagnostic.GetMessage();
        StringAssert.Contains(message, "clip-distances");
        StringAssert.Contains(message, "Fake.Renderer");
        StringAssert.Contains(message, "Fake.Backend");
    }

    [TestMethod]
    public void A_Backend_that_publishes_the_Feature_passes_the_check()
    {
        var backend = FakeBackend("Fake.Backend", "Feature.ClipDistances");
        var renderer = Declares("Fake.Renderer", "RequireFeature(Feature.ClipDistances)");

        var output = Generate("namespace Sample { }", "None", backend, renderer);

        Assert.AreEqual(0, output.Diagnostics.Length, string.Join("\n", output.Diagnostics));
    }

    [TestMethod]
    public void Every_linked_Backend_must_publish_a_required_Feature()
    {
        var capable = FakeBackend("Fake.Capable", "Feature.ClipDistances");
        var lacking = FakeBackend("Fake.Lacking", "Feature.TimestampQuery");
        var renderer = Declares("Fake.Renderer", "RequireFeature(Feature.ClipDistances)");

        var output = Generate("namespace Sample { }", "None", capable, lacking, renderer);

        var diagnostic = output.Diagnostics.Single(d => d.Id == "DNGELG001");
        StringAssert.Contains(diagnostic.GetMessage(), "Fake.Lacking");
        Assert.IsFalse(diagnostic.GetMessage().Contains("Fake.Capable", StringComparison.Ordinal));
    }

    [TestMethod]
    public void An_optional_Feature_a_Backend_lacks_is_not_an_error()
    {
        var backend = FakeBackend("Fake.Backend", "Feature.DepthClipControl");
        var renderer = Declares("Fake.Renderer", "RequireFeature(Feature.ClipDistances, Optional = true)");

        var output = Generate("namespace Sample { }", "None", backend, renderer);

        Assert.AreEqual(0, output.Diagnostics.Length, string.Join("\n", output.Diagnostics));
    }

    [TestMethod]
    public void The_Launchers_own_assembly_can_declare_a_Requirement_and_is_named_as_the_declarer()
    {
        var backend = FakeBackend("Fake.Backend", "Feature.DepthClipControl");

        var output = Generate("using DotNetGE.Rhi; [assembly: RequireFeature(Feature.TimestampQuery)]", "None", backend);

        StringAssert.Contains(output.Diagnostics.Single(d => d.Id == "DNGELG001").GetMessage(), "Sample.Launcher");
    }

    [TestMethod]
    public void The_real_null_Backend_publishes_every_V1_Feature_but_not_the_reserved_mobile_ones()
    {
        var nullBackend = MetadataReference.CreateFromFile(typeof(DotNetGE.Rhi.Null.NullBackend).Assembly.Location);
        var everyV1 = Declares("Fake.Renderer", [.. FeatureNames.V1.Select(f => $"RequireFeature(Feature.{f})")]);

        var v1 = Generate("namespace Sample { }", null, nullBackend, everyV1);
        var astc = Generate("namespace Sample { }", "ASTC", nullBackend);

        Assert.AreEqual(0, v1.Diagnostics.Length, string.Join("\n", v1.Diagnostics));
        StringAssert.Contains(astc.Diagnostics.Single(d => d.Id == "DNGELG001").GetMessage(), "DotNetGE.Rhi.Null");
    }

    [TestMethod]
    public void A_Launcher_that_links_no_Backend_has_nothing_to_check()
    {
        var renderer = Declares("Fake.Renderer", "RequireFeature(Feature.ClipDistances)");

        var output = Generate("namespace Sample { }", null, renderer);

        Assert.AreEqual(0, output.Diagnostics.Length, string.Join("\n", output.Diagnostics));
    }

    // The merge.

    [TestMethod]
    public void A_Launcher_without_Requirements_gets_the_default_BC_Requirement()
    {
        var (merged, manifest) = Load(Generate("namespace Sample { }", null, FakeBackend("Fake.Backend", "Feature.TextureCompressionBc")));

        CollectionAssert.AreEqual(new[] { Feature.TextureCompressionBc }, merged.RequiredFeatures.ToArray());
        Assert.AreEqual(0, merged.OptionalFeatures.Count);
        Assert.AreEqual(0, merged.MinimumLimits.Count);
        Assert.AreEqual("""{"requiredFeatures":["texture-compression-bc"],"optionalFeatures":[],"minimumLimits":{}}""", manifest);
    }

    [TestMethod]
    public void A_Launcher_for_an_ASTC_profile_with_no_BC_merges_ASTC_and_not_BC()
    {
        var backend = FakeBackend("Fake.Mobile", "Feature.TextureCompressionAstc", "Feature.TimestampQuery");
        var renderer = Declares(
            "Fake.Renderer",
            "RequireFeature(Feature.TimestampQuery)",
            "RequireFeature(Feature.Float32Filterable, Optional = true)",
            "RequireLimit(Limit.MaxStorageBuffersPerShaderStage, 10)");

        var output = Generate("namespace Sample { }", "ASTC", backend, renderer);

        Assert.AreEqual(0, output.Diagnostics.Length, string.Join("\n", output.Diagnostics));
        var (merged, manifest) = Load(output);
        CollectionAssert.AreEqual(new[] { Feature.TimestampQuery, Feature.TextureCompressionAstc }, merged.RequiredFeatures.ToArray());
        CollectionAssert.AreEqual(new[] { Feature.Float32Filterable }, merged.OptionalFeatures.ToArray());
        Assert.AreEqual(10UL, merged.MinimumLimits[Limit.MaxStorageBuffersPerShaderStage]);
        Assert.IsFalse(merged.RequiredFeatures.Contains(Feature.TextureCompressionBc));
        AssertGolden("AstcNoBc.Manifest.json.txt", manifest);
    }

    [TestMethod]
    public void The_ASTC_setting_fails_the_build_against_a_Backend_that_cannot_advertise_ASTC()
    {
        var output = Generate("namespace Sample { }", "ASTC", FakeBackend("Fake.Desktop", "Feature.TextureCompressionBc"));

        var message = output.Diagnostics.Single(d => d.Id == "DNGELG001").GetMessage();
        StringAssert.Contains(message, "texture-compression-astc");
        StringAssert.Contains(message, "TextureCompression");
        StringAssert.Contains(message, "Fake.Desktop");
    }

    [TestMethod]
    public void TextureCompression_None_adds_no_texture_Feature()
    {
        var (merged, _) = Load(Generate("namespace Sample { }", "None"));

        Assert.AreEqual(0, merged.RequiredFeatures.Count);
    }

    [TestMethod]
    public void TextureCompression_is_case_insensitive_and_supports_ETC2()
    {
        var (merged, _) = Load(Generate("namespace Sample { }", "etc2"));

        CollectionAssert.AreEqual(new[] { Feature.TextureCompressionEtc2 }, merged.RequiredFeatures.ToArray());
    }

    [TestMethod]
    public void An_unknown_TextureCompression_value_is_an_error()
    {
        var output = Generate("namespace Sample { }", "PVRTC");

        var diagnostic = output.Diagnostics.Single(d => d.Id == "DNGELG002");
        Assert.AreEqual(DiagnosticSeverity.Error, diagnostic.Severity);
        StringAssert.Contains(diagnostic.GetMessage(), "PVRTC");
    }

    [TestMethod]
    public void Required_wins_over_optional_across_assemblies()
    {
        var a = Declares("Lib.A", "RequireFeature(Feature.TimestampQuery, Optional = true)");
        var b = Declares("Lib.B", "RequireFeature(Feature.TimestampQuery)");

        var (merged, _) = Load(Generate("namespace Sample { }", "None", a, b));

        CollectionAssert.AreEqual(new[] { Feature.TimestampQuery }, merged.RequiredFeatures.ToArray());
        Assert.AreEqual(0, merged.OptionalFeatures.Count);
    }

    [TestMethod]
    public void A_Limit_takes_the_largest_declared_value_and_an_alignment_the_smallest()
    {
        var a = Declares("Lib.A", "RequireLimit(Limit.MaxBindGroups, 6)", "RequireLimit(Limit.MinUniformBufferOffsetAlignment, 256)");
        var b = Declares("Lib.B", "RequireLimit(Limit.MaxBindGroups, 8)", "RequireLimit(Limit.MinUniformBufferOffsetAlignment, 64)");

        var (merged, _) = Load(Generate("namespace Sample { }", "None", a, b));

        Assert.AreEqual(8UL, merged.MinimumLimits[Limit.MaxBindGroups]);
        Assert.AreEqual(64UL, merged.MinimumLimits[Limit.MinUniformBufferOffsetAlignment]);
    }

    [TestMethod]
    public void The_manifest_names_use_the_same_kebab_and_camel_case_names_as_the_Rhi()
    {
        var limits = Enum.GetValues<Limit>().Select(l => $"RequireLimit(Limit.{l}, 1)").ToArray();
        var features = AllFeatures.Select(f => $"RequireFeature({f})").ToArray();
        var everything = Declares("Lib.Everything", [.. features, .. limits]);

        var (merged, manifest) = Load(Generate("namespace Sample { }", "None", everything));

        Assert.AreEqual(FeatureNames.All.Count, merged.RequiredFeatures.Count);
        foreach (var feature in FeatureNames.All)
        {
            StringAssert.Contains(manifest, $"\"{feature.ToName()}\"");
        }

        foreach (var limit in LimitNames.All)
        {
            StringAssert.Contains(manifest, $"\"{limit.ToName()}\":");
        }
    }

    // The emitted source.

    [TestMethod]
    public void The_generated_source_is_golden()
    {
        var backend = FakeBackend("Fake.Backend", "Feature.TextureCompressionBc", "Feature.ClipDistances", "Feature.TimestampQuery");
        var renderer = Declares(
            "Fake.Renderer",
            "RequireFeature(Feature.ClipDistances)",
            "RequireFeature(Feature.TimestampQuery, Optional = true)",
            "RequireLimit(Limit.MaxStorageBuffersPerShaderStage, 10)",
            "RequireLimit(Limit.MinStorageBufferOffsetAlignment, 128)");

        var output = Generate("namespace Sample { }", null, backend, renderer);

        Assert.AreEqual(0, output.Diagnostics.Length, string.Join("\n", output.Diagnostics));
        Assert.AreEqual(0, output.CompilationErrors.Length, string.Join("\n", output.CompilationErrors));
        CollectionAssert.AreEqual(new[] { "GeneratedRequirements.g.cs" }, output.Sources.Keys.ToArray());
        AssertGolden("GeneratedRequirements.g.cs.txt", output.Sources["GeneratedRequirements.g.cs"]);
    }

    [TestMethod]
    public void Generated_source_is_identical_across_runs_and_reference_order()
    {
        var a = Declares("Lib.A", "RequireFeature(Feature.TimestampQuery)", "RequireLimit(Limit.MaxBindGroups, 6)");
        var b = Declares("Lib.B", "RequireFeature(Feature.ClipDistances, Optional = true)");

        var first = Generate("namespace Sample { }", null, a, b).Sources;
        var second = Generate("namespace Sample { }", null, b, a).Sources;

        CollectionAssert.AreEqual(first.Keys.ToArray(), second.Keys.ToArray());
        foreach (var (name, text) in first)
        {
            Assert.AreEqual(text, second[name], name);
        }
    }

    [TestMethod]
    public void A_compilation_that_does_not_reference_the_Rhi_generates_nothing()
    {
        var compilation = CSharpCompilation.Create(
            "Sample.Plain",
            [CSharpSyntaxTree.ParseText("namespace Sample { }")],
            Trusted().Where(r => !Path.GetFileName(((PortableExecutableReference)r).FilePath)!.StartsWith("DotNetGE.Rhi", StringComparison.Ordinal)),
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        GeneratorDriver driver = CSharpGeneratorDriver.Create(new RequirementsGenerator().AsSourceGenerator());
        driver = driver.RunGeneratorsAndUpdateCompilation(compilation, out _, out var diagnostics);

        Assert.AreEqual(0, diagnostics.Length);
        Assert.AreEqual(0, driver.GetRunResult().GeneratedTrees.Length);
    }
}
