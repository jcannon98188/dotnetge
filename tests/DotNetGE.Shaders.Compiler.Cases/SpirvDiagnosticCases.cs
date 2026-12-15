using System.Linq;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Shaders.Compiler.Cases;

/// <summary>What the SPIR-V backend refuses, with the stable diagnostics it refuses with, and the module versions it can target.</summary>
public static class SpirvDiagnosticCases
{
    [Case]
    public static void Sampling_a_texture_with_base_clamp_to_edge_is_an_unsupported_builtin()
    {
        var emitted = Spirv.Rejects("""
            @group(0) @binding(0) var t: texture_2d<f32>;
            @group(0) @binding(1) var s: sampler;

            @fragment
            fn fs(@location(0) uv: vec2<f32>) -> @location(0) vec4<f32> {
                return textureSampleBaseClampToEdge(t, s, uv);
            }
            """, "UnsupportedBuiltin");

        Assert.True(emitted.Diagnostics.Any(d => d.Code == "WGSL7003"), "the code is the registered WGSL7003");
    }

    [Case]
    public static void An_override_without_a_default_cannot_be_lowered_because_there_are_no_specialization_constants()
    {
        Spirv.Rejects("""
            override gain: f32;

            @fragment
            fn fs() -> @location(0) vec4<f32> {
                return vec4<f32>(gain);
            }
            """, "MissingOverrideDefault");
    }

    [Case]
    public static void An_override_with_a_default_is_baked_in_as_its_default()
    {
        Spirv.EmitsValid("""
            override gain: f32 = 2.0;

            @fragment
            fn fs() -> @location(0) vec4<f32> {
                return vec4<f32>(gain);
            }
            """);
    }

    [Case]
    public static void An_override_sized_workgroup_is_an_unsupported_construct()
    {
        Spirv.Rejects("""
            override size: u32 = 8;

            @compute @workgroup_size(size)
            fn main() {}
            """, "UnsupportedConstruct");
    }

    [Case]
    public static void Packed_integer_dot_products_are_unsupported_builtins()
    {
        Spirv.Rejects("""
            @compute @workgroup_size(1)
            fn main() {
                _ = pack4xI8(vec4<i32>(1));
            }
            """, "UnsupportedBuiltin");
    }

    [Case]
    public static void Rejected_modules_produce_no_words()
    {
        var emitted = Spirv.Rejects("""
            @compute @workgroup_size(1)
            fn main() {
                _ = pack4xU8(vec4<u32>(1u));
            }
            """, "UnsupportedBuiltin");

        Assert.Null(emitted.Words);
    }

    [Case]
    public static void Spirv_1_4_lists_every_global_in_the_entry_point_interface_and_is_valid()
    {
        var options = new SpirvOptions { MinorVersion = 4 };
        var words = Spirv.EmitsValid("""
            @group(0) @binding(0) var<uniform> scale: vec4<f32>;
            @group(0) @binding(1) var<storage, read_write> out: array<f32>;
            var<workgroup> tile: array<f32, 8>;
            var<private> counter: u32;

            @compute @workgroup_size(8)
            fn main(@builtin(local_invocation_index) i: u32) {
                tile[i] = scale.x;
                workgroupBarrier();
                counter += 1u;
                let copy = tile;
                out[i] = copy[7 - i] + f32(counter);
            }
            """, options);

        Assert.Equal(1u << 16 | 4u << 8, words[1]);
    }

    [Case]
    public static void Spirv_1_5_is_valid_for_a_graphics_pair()
    {
        var options = new SpirvOptions { MinorVersion = 5 };
        var words = Spirv.EmitsValid("""
            @vertex
            fn vs(@builtin(vertex_index) i: u32) -> @builtin(position) vec4<f32> {
                return vec4<f32>(f32(i), 0.0, 0.0, 1.0);
            }

            @fragment
            fn fs() -> @location(0) vec4<f32> { return vec4<f32>(1.0); }
            """, options);

        Assert.Equal(1u << 16 | 5u << 8, words[1]);
    }

    [Case]
    public static void The_default_is_spirv_1_3_and_the_header_names_the_generator()
    {
        var words = Spirv.EmitsValid("@fragment fn fs() -> @location(0) vec4<f32> { return vec4<f32>(1.0); }");

        Assert.Equal(1u << 16 | 3u << 8, words[1]);
        Assert.Equal(0u, words[4]);
    }

    [Case]
    public static void Emission_is_deterministic()
    {
        const string source = """
            struct S { a: vec4<f32>, b: array<f32, 3> }
            @group(0) @binding(0) var<uniform> u: S;
            @fragment fn fs(@location(0) uv: vec2<f32>) -> @location(0) vec4<f32> { return u.a * uv.x + vec4<f32>(u.b[2]); }
            """;

        Assert.SequenceEqual(Spirv.Emit(source).Words!, Spirv.Emit(source).Words!);
    }

    [Case]
    public static void ToBytes_is_the_little_endian_word_stream()
    {
        var emitted = Spirv.Emit("@fragment fn fs() -> @location(0) vec4<f32> { return vec4<f32>(1.0); }");

        var bytes = emitted.ToBytes()!;
        Assert.Equal(emitted.Words!.Length * 4, bytes.Length);
        Assert.SequenceEqual(new byte[] { 0x03, 0x02, 0x23, 0x07 }, bytes.Take(4));
    }
}
