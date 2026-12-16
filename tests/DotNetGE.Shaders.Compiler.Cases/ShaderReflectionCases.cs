using System.Linq;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Shaders.Compiler.Cases;

/// <summary>Reflection at its seam: a built Shader reports the bind group layouts, vertex inputs and structures the generator emits (ADR 0022).</summary>
public static class ShaderReflectionCases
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
        @group(1) @binding(0) var albedo: texture_2d<f32>;
        @group(1) @binding(1) var albedo_sampler: sampler;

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
        """;

    private static ShaderReflection Reflect(string source)
    {
        var result = ShaderBuilder.Build("Lit", source);
        Assert.True(result.Succeeded, "the Shader builds: " + string.Join("; ", result.Diagnostics.Select(d => d.Code + " " + d.Message)));
        return result.Reflection ?? throw new System.InvalidOperationException("no reflection");
    }

    [Case]
    public static void Bind_groups_list_each_resource_with_its_kind_and_stages()
    {
        var reflection = Reflect(Lit);

        Assert.SequenceEqual(new[] { 0, 1 }, reflection.BindGroups.Select(g => g.Group).ToArray());
        var group0 = reflection.BindGroups[0].Bindings;
        Assert.SequenceEqual(new[] { "camera", "lights" }, group0.Select(b => b.Name).ToArray());
        Assert.Equal(ReflectedBindingKind.UniformBuffer, group0[0].Kind);
        Assert.Equal(ReflectedBindingKind.ReadOnlyStorageBuffer, group0[1].Kind);
        Assert.SequenceEqual(new[] { ShaderStage.Vertex, ShaderStage.Fragment }, group0[0].Stages.ToArray());
        Assert.SequenceEqual(new[] { ShaderStage.Fragment }, group0[1].Stages.ToArray());

        var group1 = reflection.BindGroups[1].Bindings;
        Assert.Equal(ReflectedBindingKind.SampledTexture, group1[0].Kind);
        Assert.Equal("2d", group1[0].Texture!.Dimension);
        Assert.Equal("float", group1[0].Texture!.SampleType);
        Assert.Equal(ReflectedBindingKind.Sampler, group1[1].Kind);
    }

    [Case]
    public static void A_uniform_buffer_reports_its_WGSL_layout_and_minimum_binding_size()
    {
        var reflection = Reflect(Lit);

        var camera = reflection.BindGroups[0].Bindings[0];
        // mat4x4<f32> 64 bytes, vec4<f32> 16, f32 4: the struct rounds up to its 16-byte alignment.
        Assert.Equal(96L, camera.MinBindingSize);
        var structure = reflection.Structs.Single(s => s.Name == "Camera");
        Assert.SequenceEqual(new[] { 0, 64, 80 }, structure.Members.Select(m => m.Offset).ToArray());
        Assert.Equal(96, structure.Size);
        Assert.Equal(16, structure.Align);
        Assert.Equal(ReflectedShape.Matrix, structure.Members[0].Type.Shape);
        Assert.Equal(4, structure.Members[0].Type.Columns);
    }

    [Case]
    public static void A_runtime_sized_storage_array_needs_one_element_at_least()
    {
        var reflection = Reflect(Lit);

        var lights = reflection.BindGroups[0].Bindings[1];
        // Light is a vec3 (16-byte aligned) then an f32 in its padding: 16 bytes, so the stride is 16 and one element is the minimum.
        Assert.Equal(16L, lights.MinBindingSize);
        Assert.Equal(ReflectedShape.Array, lights.Type!.Shape);
        Assert.Null(lights.Type.Count);
        Assert.Equal(16, lights.Type.Stride);
        Assert.Equal("Light", lights.Type.ElementType!.StructName);
    }

    [Case]
    public static void Vertex_inputs_are_listed_by_location_with_the_vertex_format_that_carries_them()
    {
        var reflection = Reflect(Lit);

        var vertex = reflection.EntryPoints.Single(e => e.Stage == ShaderStage.Vertex);
        Assert.Equal("vs", vertex.Name);
        Assert.SequenceEqual(new[] { 0, 1, 2 }, vertex.Inputs.Select(i => i.Location).ToArray());
        Assert.SequenceEqual(new[] { "Float32x3", "Float32x2", "Uint32" }, vertex.Inputs.Select(i => i.Format!).ToArray());
        Assert.SequenceEqual(new[] { 12, 8, 4 }, vertex.Inputs.Select(i => i.Size).ToArray());
        Assert.SequenceEqual(new[] { "position", "uv", "bone" }, vertex.Inputs.Select(i => i.Name).ToArray());

        var fragment = reflection.EntryPoints.Single(e => e.Stage == ShaderStage.Fragment);
        Assert.Equal(1, fragment.Outputs.Count);
        Assert.Equal("vec4<f32>", fragment.Outputs[0].Wgsl);
    }

    [Case]
    public static void A_vertex_input_no_vertex_format_carries_is_an_error()
    {
        var result = ShaderBuilder.Build("Bad", """
            @vertex
            fn vs(@location(0) matrix_row: vec3<i32>) -> @builtin(position) vec4<f32> {
                return vec4<f32>(f32(matrix_row.x), 0.0, 0.0, 1.0);
            }
            """);

        Assert.False(result.Succeeded);
        Assert.True(result.Diagnostics.Any(d => d.Code == "WGSL6015"), "WGSL6015 UnsupportedVertexInput is reported");
    }

    [Case]
    public static void A_compute_entry_point_reports_its_workgroup_size_and_a_storage_buffer_its_access()
    {
        var reflection = Reflect("""
            @group(0) @binding(0) var<storage, read_write> data: array<u32>;
            @compute @workgroup_size(8, 4)
            fn main(@builtin(global_invocation_id) id: vec3<u32>) {
                data[id.x] = data[id.x] + 1u;
            }
            """);

        var entry = reflection.EntryPoints.Single();
        Assert.Equal(ShaderStage.Compute, entry.Stage);
        Assert.SequenceEqual(new[] { 8, 4, 1 }, entry.WorkgroupSize!.ToArray());
        Assert.Equal(ReflectedBindingKind.StorageBuffer, reflection.BindGroups[0].Bindings[0].Kind);
        Assert.Equal(4L, reflection.BindGroups[0].Bindings[0].MinBindingSize);
    }

    [Case]
    public static void Variants_that_declare_a_resource_differently_are_an_error()
    {
        var result = ShaderBuilder.Build("Clash", """
            #optional dual-source-blending as DUAL
            #variant Dual DUAL
            #variant Plain
            #if DUAL
            @group(0) @binding(0) var<uniform> params: vec4<f32>;
            #else
            @group(0) @binding(0) var<uniform> params: vec3<f32>;
            #endif
            @fragment fn fs() -> @location(0) vec4<f32> { return vec4<f32>(params.x); }
            """);

        Assert.False(result.Succeeded);
        Assert.True(result.Diagnostics.Any(d => d.Code == "WGSL6014"), "WGSL6014 InconsistentVariantLayout is reported");
    }

    [Case]
    public static void Variants_that_agree_on_every_resource_union_their_stages_and_may_differ_in_fragment_outputs()
    {
        var reflection = Reflect("""
            #optional dual-source-blending as DUAL
            #variant Dual DUAL
            #variant Plain
            @group(0) @binding(0) var<uniform> params: vec4<f32>;
            #if DUAL
            struct Out { @location(0) @blend_src(0) color: vec4<f32>, @location(0) @blend_src(1) mask: vec4<f32> }
            #else
            struct Out { @location(0) color: vec4<f32> }
            #endif
            @fragment fn fs() -> Out { var o: Out; o.color = params; return o; }
            """);

        Assert.SequenceEqual(new[] { "Dual", "Plain" }, reflection.Variants.Select(v => v.Name).ToArray());
        Assert.SequenceEqual(new[] { "DUAL" }, reflection.Variants[0].Toggles.ToArray());
        Assert.SequenceEqual(new[] { "dual-source-blending" }, reflection.Variants[0].Features.ToArray());
        Assert.Equal(0, reflection.Variants[1].Features.Count);
        Assert.Equal(1, reflection.BindGroups[0].Bindings.Count);
        Assert.Equal("dual-source-blending", reflection.OptionalFeatures.Single().Feature);
    }

    [Case]
    public static void Every_Variant_gets_its_own_valid_SPIR_V_module_and_the_modules_differ_where_the_toggles_do()
    {
        const string Source = """
            #optional dual-source-blending as DUAL
            #variant Dual DUAL
            #variant Plain
            #if DUAL
            struct Out { @location(0) @blend_src(0) color: vec4<f32>, @location(0) @blend_src(1) mask: vec4<f32> }
            #else
            struct Out { @location(0) color: vec4<f32> }
            #endif
            @fragment fn fs() -> Out { var o: Out; return o; }
            """;
        var result = ShaderBuilder.Build("Blend", Source);

        Assert.True(result.Succeeded, "the Shader builds");
        Assert.Equal(2, result.Variants.Count);
        foreach (var variant in result.Variants)
        {
            Assert.NotNull(variant.Spirv);
            Assert.True(variant.Spirv!.Succeeded, "the Variant '" + variant.Name + "' emitted SPIR-V");
            Spirv.AssertValid(variant.Spirv.Words!, variant.Wgsl);
        }

        Assert.False(result.Variants[0].Spirv!.Words!.SequenceEqual(result.Variants[1].Spirv!.Words!), "the two Variants are different modules");
    }

    [Case]
    public static void A_build_can_skip_SPIR_V_and_stop_at_the_IR()
    {
        var result = ShaderBuilder.Build("Skip", "@fragment fn fs() -> @location(0) vec4<f32> { return vec4<f32>(1.0); }", new ShaderBuildOptions { EmitSpirv = false });

        Assert.True(result.Succeeded, "the Shader builds");
        Assert.Null(result.Variants[0].Spirv);
        Assert.NotNull(result.Variants[0].Module);
    }

    [Case]
    public static void The_JSON_form_is_stable_and_carries_the_layout()
    {
        var first = Reflect(Lit).ToJson();
        var second = Reflect(Lit).ToJson();

        Assert.Equal(first, second);
        Assert.True(first.Contains("\"minBindingSize\": 96"), "the camera's minimum binding size is in the JSON");
        Assert.True(first.Contains("\"format\": \"Float32x3\""), "the vertex format is in the JSON");
        Assert.False(first.Contains("\r"), "the JSON uses LF line endings");
    }
}
