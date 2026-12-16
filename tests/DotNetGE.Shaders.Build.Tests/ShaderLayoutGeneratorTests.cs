using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using DotNetGE.Launcher.Generators;
using DotNetGE.Rhi;
using DotNetGE.Shaders.Build;
using DotNetGE.Shaders.Compiler;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Assert = Microsoft.VisualStudio.TestTools.UnitTesting.Assert;

namespace DotNetGE.Tests.ShadersBuild;

/// <summary>
/// Tests of the Shader reflection generator (ADR 0009, ADR 0022, ADR 0020): the golden generated source, the generated layouts against the reflection
/// the Shader Compiler wrote, the Variant selector against its definition over every Feature combination, and the build-time Feature check through the
/// <c>[assembly: RequireFeature]</c> attributes the generator emits.
/// </summary>
[TestClass]
public sealed class ShaderLayoutGeneratorTests
{
    private const string Lit = """
        struct Camera {
            view_proj: mat4x4<f32>,
            tint: vec4<f32>,
            scale: f32,
        }

        struct Light { position: vec3<f32>, intensity: f32 }

        @group(0) @binding(0) var<uniform> camera: Camera;
        @group(0) @binding(1) var<storage, read> lights: array<Light>;
        @group(2) @binding(0) var albedo: texture_2d<f32>;
        @group(2) @binding(1) var albedo_sampler: sampler;

        struct VsIn {
            @location(0) position: vec3<f32>,
            @location(1) uv: vec2<f32>,
            @location(2) bone: u32,
        }

        struct VsOut {
            @builtin(position) clip: vec4<f32>,
            @location(0) uv: vec2<f32>,
        }

        @vertex
        fn vs(in: VsIn) -> VsOut {
            var out: VsOut;
            out.clip = camera.view_proj * vec4<f32>(in.position, 1.0) * camera.scale;
            out.uv = in.uv;
            return out;
        }

        @fragment
        fn fs(in: VsOut) -> @location(0) vec4<f32> {
            return textureSample(albedo, albedo_sampler, in.uv) * camera.tint * lights[0].intensity;
        }

        @compute @workgroup_size(8, 4)
        fn cull(@builtin(global_invocation_id) id: vec3<u32>) {
            _ = lights[id.x].intensity;
        }
        """;

    private const string Variants = """
        #require timestamp-query
        #optional clip-distances as CLIP
        #optional dual-source-blending as DUAL
        #variant Both CLIP DUAL
        #variant Clip CLIP
        #variant Dual DUAL
        #variant Plain
        @group(0) @binding(0) var<uniform> tint: vec4<f32>;
        @fragment fn fs() -> @location(0) vec4<f32> { return tint; }
        """;

    private sealed record Run(ImmutableArray<Diagnostic> Diagnostics, Dictionary<string, string> Sources, Compilation Compilation);

    private sealed class ShaderText(string path, string content) : AdditionalText
    {
        public override string Path { get; } = path;

        public override SourceText GetText(System.Threading.CancellationToken cancellationToken = default) => SourceText.From(content, Encoding.UTF8);
    }

    private sealed class Options(string? textureCompression = null) : AnalyzerConfigOptionsProvider
    {
        private sealed class Values(string? textureCompression) : AnalyzerConfigOptions
        {
            public override bool TryGetValue(string key, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out string? value)
            {
                value = key switch
                {
                    "build_property.TextureCompression" => textureCompression,
                    "build_metadata.AdditionalFiles.Namespace" => "Sample.Shaders",
                    _ => null,
                };
                return value is not null;
            }
        }

        public override AnalyzerConfigOptions GlobalOptions { get; } = new Values(textureCompression);

        public override AnalyzerConfigOptions GetOptions(SyntaxTree tree) => GlobalOptions;

        public override AnalyzerConfigOptions GetOptions(AdditionalText textFile) => GlobalOptions;
    }

    private static List<MetadataReference> Trusted() => [.. ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
        .Split(Path.PathSeparator)
        .Select(p => (MetadataReference)MetadataReference.CreateFromFile(p))];

    private static CSharpCompilation Create(string name, string source, IEnumerable<MetadataReference>? extra = null) => CSharpCompilation.Create(
        name,
        [CSharpSyntaxTree.ParseText(source)],
        [.. Trusted(), .. extra ?? []],
        new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable, generalDiagnosticOption: ReportDiagnostic.Error));

    private static ShaderReflection Reflect(string name, string source)
    {
        var result = ShaderBuilder.Build(name, source);
        Assert.IsTrue(result.Succeeded, string.Join("\n", result.Diagnostics.Select(d => d.Code + " " + d.Message)));
        return result.Reflection!;
    }

    private static Run Generate(string name, string json, string? textureCompression = null, IEnumerable<MetadataReference>? references = null)
    {
        var compilation = Create("Sample.Shaders", "namespace Sample { }", references);
        GeneratorDriver driver = CSharpGeneratorDriver.Create(
            [new ShaderLayoutGenerator().AsSourceGenerator()],
            additionalTexts: [new ShaderText(name + ".shader.json", json)],
            optionsProvider: new Options(textureCompression));
        driver = driver.RunGeneratorsAndUpdateCompilation(compilation, out var output, out var diagnostics);
        var sources = driver.GetRunResult().Results.SelectMany(r => r.GeneratedSources).ToDictionary(s => s.HintName, s => s.SourceText.ToString().Replace("\r\n", "\n", StringComparison.Ordinal));
        return new Run(diagnostics, sources, output);
    }

    private static Run Generate(string name, ShaderReflection reflection) => Generate(name, reflection.ToJson());

    private static Assembly Load(Run run)
    {
        using var stream = new MemoryStream();
        var result = run.Compilation.Emit(stream);
        Assert.IsTrue(result.Success, string.Join("\n", result.Diagnostics));
        return Assembly.Load(stream.ToArray());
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

    // Golden generated source.

    [TestMethod]
    public void The_generated_source_for_a_Shader_with_layouts_matches_the_golden_file()
    {
        var run = Generate("Lit", Reflect("Lit", Lit));

        Assert.AreEqual(0, run.Diagnostics.Length, string.Join("\n", run.Diagnostics));
        AssertGolden("LitShader.g.cs.txt", run.Sources["LitShader.g.cs"]);
    }

    [TestMethod]
    public void The_generated_source_for_a_Shader_with_Variants_matches_the_golden_file()
    {
        var run = Generate("Variants", Reflect("Variants", Variants));

        Assert.AreEqual(0, run.Diagnostics.Length, string.Join("\n", run.Diagnostics));
        AssertGolden("VariantsShader.g.cs.txt", run.Sources["VariantsShader.g.cs"]);
    }

    [TestMethod]
    public void Generated_source_compiles_without_diagnostics()
    {
        var run = Generate("Lit", Reflect("Lit", Lit));

        var errors = run.Compilation.GetDiagnostics().Where(d => d.Severity >= Microsoft.CodeAnalysis.DiagnosticSeverity.Warning).ToList();
        Assert.AreEqual(0, errors.Count, string.Join("\n", errors));
    }

    // Generated layouts against the reflection.

    [TestMethod]
    public void Generated_bind_group_layouts_match_the_reflection()
    {
        var reflection = Reflect("Lit", Lit);
        var type = Load(Generate("Lit", reflection)).GetType("Sample.Shaders.LitShader", throwOnError: true)!;

        var layouts = (IReadOnlyList<BindGroupLayoutDescriptor>)type.GetProperty("BindGroupLayouts")!.GetValue(null)!;

        // Group 1 has no resource: it is there and empty so the index is the group number.
        Assert.AreEqual(3, layouts.Count);
        Assert.AreEqual(0, layouts[1].Entries.Count);
        foreach (var group in reflection.BindGroups)
        {
            var expected = group.Bindings.Select(b => new BindGroupLayoutEntry(
                (uint)b.Binding,
                b.Stages.Aggregate(Rhi.ShaderStage.None, (all, s) => all | Enum.Parse<Rhi.ShaderStage>(s.ToString())),
                Enum.Parse<BindingKind>(b.Kind.ToString()),
                false,
                (ulong)(b.Type is null ? 0 : b.MinBindingSize))).ToArray();
            CollectionAssert.AreEqual(expected, layouts[group.Group].Entries.ToArray());
        }

        // Independent expectations, written down by hand: the camera uniform is 96 bytes and seen by two stages.
        var camera = layouts[0].Entries[0];
        Assert.AreEqual(BindingKind.UniformBuffer, camera.Kind);
        Assert.AreEqual(96UL, camera.MinBindingSize);
        Assert.AreEqual(Rhi.ShaderStage.Vertex | Rhi.ShaderStage.Fragment, camera.Visibility);
        Assert.AreEqual(BindingKind.ReadOnlyStorageBuffer, layouts[0].Entries[1].Kind);
        Assert.AreEqual(Rhi.ShaderStage.Fragment | Rhi.ShaderStage.Compute, layouts[0].Entries[1].Visibility);
        Assert.AreEqual(BindingKind.SampledTexture, layouts[2].Entries[0].Kind);
        Assert.AreEqual(BindingKind.Sampler, layouts[2].Entries[1].Kind);
    }

    [TestMethod]
    public void Generated_vertex_layout_matches_the_reflection()
    {
        var reflection = Reflect("Lit", Lit);
        var type = Load(Generate("Lit", reflection)).GetType("Sample.Shaders.LitShader", throwOnError: true)!;

        var layout = (VertexBufferLayout)type.GetProperty("VsVertexLayout")!.GetValue(null)!;

        var vertex = reflection.EntryPoints.Single(e => e.Stage == DotNetGE.Shaders.Compiler.ShaderStage.Vertex);
        Assert.AreEqual(vertex.Inputs.Aggregate(0UL, (sum, i) => sum + (ulong)i.Size), layout.ArrayStride);
        CollectionAssert.AreEqual(
            vertex.Inputs.Select(i => i.Location).ToArray(),
            layout.Attributes.Select(a => (int)a.ShaderLocation).ToArray());
        CollectionAssert.AreEqual(
            vertex.Inputs.Select(i => i.Format).ToArray(),
            layout.Attributes.Select(a => a.Format.ToString()).ToArray());

        // Written down by hand: vec3<f32> at 0, vec2<f32> at 12, u32 at 20, tightly packed to 24 bytes.
        Assert.AreEqual(24UL, layout.ArrayStride);
        CollectionAssert.AreEqual(
            new[] { new VertexAttribute(VertexFormat.Float32x3, 0, 0), new VertexAttribute(VertexFormat.Float32x2, 12, 1), new VertexAttribute(VertexFormat.Uint32, 20, 2) },
            layout.Attributes.ToArray());
    }

    [TestMethod]
    public void Generated_structure_constants_and_entry_points_match_the_reflection()
    {
        var reflection = Reflect("Lit", Lit);
        var type = Load(Generate("Lit", reflection)).GetType("Sample.Shaders.LitShader", throwOnError: true)!;

        var camera = type.GetNestedType("CameraLayout")!;
        var reflected = reflection.Structs.Single(s => s.Name == "Camera");
        Assert.AreEqual(reflected.Size, (int)camera.GetField("Size")!.GetRawConstantValue()!);
        Assert.AreEqual(reflected.Align, (int)camera.GetField("Align")!.GetRawConstantValue()!);
        Assert.AreEqual(64, (int)camera.GetField("TintOffset")!.GetRawConstantValue()!);
        Assert.AreEqual(80, (int)camera.GetField("ScaleOffset")!.GetRawConstantValue()!);
        Assert.AreEqual(96, (int)camera.GetField("Size")!.GetRawConstantValue()!);

        Assert.AreEqual("vs", (string)type.GetField("VsEntry")!.GetRawConstantValue()!);
        Assert.AreEqual("cull", (string)type.GetField("CullEntry")!.GetRawConstantValue()!);
        Assert.AreEqual((8u, 4u, 1u), ((uint, uint, uint))type.GetProperty("CullWorkgroupSize")!.GetValue(null)!);
    }

    // The Variant selector.

    private static readonly string[] OptionalFeatures = ["clip-distances", "dual-source-blending"];

    private static readonly Feature[] RelevantFeatures = [Feature.ClipDistances, Feature.DualSourceBlending, Feature.TimestampQuery, Feature.TextureCompressionBc];

    private static (MethodInfo Select, Type Variant) SelectorOf(string name, string source)
    {
        var type = Load(Generate(name, Reflect(name, source))).GetType("Sample.Shaders." + name + "Shader", throwOnError: true)!;
        return (type.GetMethod("Select")!, type.GetNestedType("Variant")!);
    }

    [TestMethod]
    public void The_selector_picks_the_first_Variant_whose_Features_are_all_present()
    {
        var (select, _) = SelectorOf("Variants", Variants);

        string Pick(params Feature[] present) => select.Invoke(null, [new FeatureSet(present)])!.ToString()!;

        Assert.AreEqual("Both", Pick(Feature.ClipDistances, Feature.DualSourceBlending));
        Assert.AreEqual("Clip", Pick(Feature.ClipDistances));
        Assert.AreEqual("Dual", Pick(Feature.DualSourceBlending));
        Assert.AreEqual("Plain", Pick());
        // Features no Variant asks for do not change the choice, and the required Feature is the Launcher's business.
        Assert.AreEqual("Plain", Pick(Feature.TimestampQuery, Feature.TextureCompressionBc));
        Assert.AreEqual("Both", Pick(Feature.TimestampQuery, Feature.ClipDistances, Feature.DualSourceBlending, Feature.TextureCompressionBc));
    }

    [TestMethod]
    public void The_selector_agrees_with_the_definition_for_every_combination_of_Features()
    {
        var reflection = Reflect("Variants", Variants);
        var (select, _) = SelectorOf("Variants", Variants);

        for (var mask = 0; mask < 1 << RelevantFeatures.Length; mask++)
        {
            var present = RelevantFeatures.Where((_, bit) => (mask & (1 << bit)) != 0).ToArray();
            var names = present.Select(FeatureNames.ToName).ToHashSet(StringComparer.Ordinal);

            // The definition (ADR 0022): the first Variant, most capable first, whose Features are all present. The required Feature does not count.
            var expected = reflection.Variants
                .First(v => v.Features.Where(f => !reflection.RequiredFeatures.Contains(f)).All(names.Contains))
                .Name;

            Assert.AreEqual(expected, select.Invoke(null, [new FeatureSet(present)])!.ToString(), "combination " + string.Join(",", names));
        }
    }

    [TestMethod]
    public void A_Shader_without_optional_Features_has_one_Variant_the_selector_always_returns()
    {
        var (select, variant) = SelectorOf("Lit", Lit);

        CollectionAssert.AreEqual(new[] { "Default" }, Enum.GetNames(variant));
        Assert.AreEqual("Default", select.Invoke(null, [new FeatureSet([])])!.ToString());
        Assert.AreEqual("Default", select.Invoke(null, [new FeatureSet(Enum.GetValues<Feature>())])!.ToString());
    }

    [TestMethod]
    public void The_SPIR_V_resource_name_is_the_Shader_and_Variant_name()
    {
        var type = Load(Generate("Variants", Reflect("Variants", Variants))).GetType("Sample.Shaders.VariantsShader", throwOnError: true)!;
        var variant = type.GetNestedType("Variant")!;

        var name = (string)type.GetMethod("SpirvResourceName")!.Invoke(null, [Enum.Parse(variant, "Clip")])!;

        Assert.AreEqual("Variants.Clip.spv", name);
    }

    // Features and the build-time check.

    [TestMethod]
    public void Every_Feature_a_Shader_can_declare_is_a_member_of_the_RHI_Feature_enum()
    {
        foreach (var feature in ShaderFeatures.Names)
        {
            var source = "#require " + feature + "\n@fragment fn fs() -> @location(0) vec4<f32> { return vec4<f32>(1.0); }\n";
            var result = ShaderBuilder.Build("Probe", source, new ShaderBuildOptions { EmitSpirv = false });
            if (!result.Succeeded)
            {
                // A Feature that needs WGSL the probe does not write is still a known name; only the RHI mapping matters here.
                continue;
            }

            var run = Generate("Probe", result.Reflection!);
            Assert.IsFalse(run.Diagnostics.Any(d => d.Id == "DNGESG002"), feature + " has no RHI Feature member");
            StringAssert.Contains(run.Sources["ProbeShader.g.cs"], "RequireFeature(global::DotNetGE.Rhi.Feature.");
        }

        CollectionAssert.AreEqual(FeatureNames.All.Select(FeatureNames.ToName).ToArray(), ShaderFeatures.Names.ToArray(), "the compiler's Feature list equals the RHI's");
    }

    [TestMethod]
    public void Declared_Features_become_assembly_attributes_with_optional_ones_marked()
    {
        var run = Generate("Variants", Reflect("Variants", Variants));

        var source = run.Sources["VariantsShader.g.cs"];
        StringAssert.Contains(source, "[assembly: global::DotNetGE.Rhi.RequireFeature(global::DotNetGE.Rhi.Feature.TimestampQuery)]");
        StringAssert.Contains(source, "[assembly: global::DotNetGE.Rhi.RequireFeature(global::DotNetGE.Rhi.Feature.ClipDistances, Optional = true)]");
        StringAssert.Contains(source, "[assembly: global::DotNetGE.Rhi.RequireFeature(global::DotNetGE.Rhi.Feature.DualSourceBlending, Optional = true)]");
    }

    [TestMethod]
    public void A_required_Feature_no_linked_Backend_publishes_fails_the_Launcher_build()
    {
        var shader = Generate("Needs", Reflect("Needs", "#require timestamp-query\n@fragment fn fs() -> @location(0) vec4<f32> { return vec4<f32>(1.0); }\n"));
        using var shaderImage = new MemoryStream();
        Assert.IsTrue(shader.Compilation.Emit(shaderImage).Success);
        var shaderAssembly = MetadataReference.CreateFromImage(shaderImage.ToArray());

        var backend = Create("Fake.Backend", "using DotNetGE.Rhi; [assembly: BackendFeatures(Feature.DepthClipControl)]");
        using var backendImage = new MemoryStream();
        Assert.IsTrue(backend.Emit(backendImage).Success);
        var backendAssembly = MetadataReference.CreateFromImage(backendImage.ToArray());

        var launcher = Create("Sample.Launcher", "namespace Sample { }", [shaderAssembly, backendAssembly]);
        GeneratorDriver driver = CSharpGeneratorDriver.Create([new RequirementsGenerator().AsSourceGenerator()], optionsProvider: new Options("None"));
        driver.RunGeneratorsAndUpdateCompilation(launcher, out _, out var diagnostics);

        var diagnostic = diagnostics.Single(d => d.Id == "DNGELG001");
        StringAssert.Contains(diagnostic.GetMessage(), "timestamp-query");
        StringAssert.Contains(diagnostic.GetMessage(), "Sample.Shaders");
        StringAssert.Contains(diagnostic.GetMessage(), "Fake.Backend");
    }

    // Bad input.

    [TestMethod]
    public void A_reflection_file_that_is_not_JSON_is_a_named_error()
    {
        var run = Generate("Broken", "{ \"name\": ");

        Assert.IsTrue(run.Diagnostics.Any(d => d.Id == "DNGESG001"), string.Join("\n", run.Diagnostics));
        Assert.AreEqual(0, run.Sources.Count);
    }

    [TestMethod]
    public void A_reflection_of_another_version_is_a_named_error()
    {
        var run = Generate("Future", "{\"version\": 99, \"name\": \"Future\"}");

        Assert.IsTrue(run.Diagnostics.Any(d => d.Id == "DNGESG001"), string.Join("\n", run.Diagnostics));
    }

    [TestMethod]
    public void A_Feature_the_RHI_does_not_have_is_a_named_error()
    {
        var run = Generate("Odd", "{\"version\": 1, \"name\": \"Odd\", \"required\": [\"no-such-feature\"], \"optional\": [], \"variants\": [], \"entryPoints\": [], \"bindGroups\": [], \"structs\": []}");

        var diagnostic = run.Diagnostics.Single(d => d.Id == "DNGESG002");
        StringAssert.Contains(diagnostic.GetMessage(), "no-such-feature");
        Assert.AreEqual(0, run.Sources.Count);
    }

    [TestMethod]
    public void Nothing_is_generated_when_the_compilation_does_not_reference_the_RHI()
    {
        var compilation = CSharpCompilation.Create(
            "NoRhi",
            [CSharpSyntaxTree.ParseText("namespace Sample { }")],
            [MetadataReference.CreateFromFile(typeof(object).Assembly.Location)],
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        GeneratorDriver driver = CSharpGeneratorDriver.Create(
            [new ShaderLayoutGenerator().AsSourceGenerator()],
            additionalTexts: [new ShaderText("Lit.shader.json", Reflect("Lit", Lit).ToJson())],
            optionsProvider: new Options());

        driver = driver.RunGeneratorsAndUpdateCompilation(compilation, out _, out var diagnostics);

        Assert.AreEqual(0, diagnostics.Length);
        Assert.AreEqual(0, driver.GetRunResult().Results.SelectMany(r => r.GeneratedSources).Count());
    }
}
