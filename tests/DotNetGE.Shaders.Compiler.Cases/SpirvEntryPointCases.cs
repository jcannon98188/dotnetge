using System.Linq;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Shaders.Compiler.Cases;

/// <summary>The SPIR-V backend at its seam: WGSL in, a valid module with the right entry points, interface decorations and resources out.</summary>
public static class SpirvEntryPointCases
{
    private const string Triangle = """
        struct VsOut {
            @builtin(position) position: vec4<f32>,
            @location(0) color: vec3<f32>,
        }

        @vertex
        fn vs(@builtin(vertex_index) index: u32) -> VsOut {
            var positions = array<vec2<f32>, 3>(vec2(0.0, 0.5), vec2(-0.5, -0.5), vec2(0.5, -0.5));
            var out: VsOut;
            out.position = vec4<f32>(positions[index], 0.0, 1.0);
            out.color = vec3<f32>(f32(index), 1.0, 0.5);
            return out;
        }

        @fragment
        fn fs(in: VsOut) -> @location(0) vec4<f32> {
            return vec4<f32>(in.color, 1.0);
        }
        """;

    [Case]
    public static void A_vertex_and_fragment_pair_emits_a_valid_module_with_both_entry_points()
    {
        var words = Spirv.EmitsValid(Triangle);

        var entries = Spirv.EntryPoints(words);
        Assert.SequenceEqual(new[] { (0, "vs"), (4, "fs") }, entries);
        Assert.True(Spirv.Capabilities(words).Contains(1), "the Shader capability is declared");
    }

    [Case]
    public static void Stage_inputs_and_outputs_carry_their_locations_and_builtins()
    {
        var words = Spirv.EmitsValid(Triangle);

        // Location 0 is the vertex output, the fragment input and the fragment output.
        Assert.SequenceEqual(new uint[] { 0, 0, 0 }, Spirv.Decorations(words, 30).Select(d => d.Operands[0]).OrderBy(x => x).ToArray());

        // BuiltIn Position (0) on the vertex output, VertexIndex (42), and FragCoord (15) for the fragment's `position`.
        Assert.SequenceEqual(new uint[] { 0, 15, 42 }, Spirv.Decorations(words, 11).Select(d => d.Operands[0]).OrderBy(x => x).ToArray());
    }

    [Case]
    public static void Interpolation_attributes_become_interface_decorations()
    {
        var words = Spirv.EmitsValid("""
            struct VsOut {
                @builtin(position) position: vec4<f32>,
                @location(0) @interpolate(flat) id: u32,
                @location(1) @interpolate(linear, centroid) uv: vec2<f32>,
                @location(2) @interpolate(perspective, sample) tint: vec3<f32>,
            }

            @vertex
            fn vs() -> VsOut {
                var out: VsOut;
                out.id = 3u;
                return out;
            }

            @fragment
            fn fs(in: VsOut) -> @location(0) vec4<f32> {
                return vec4<f32>(in.uv, f32(in.id), in.tint.x);
            }
            """);

        Assert.True(Spirv.Decorations(words, 14).Count >= 2, "flat is decorated on the vertex output and the fragment input");
        Assert.True(Spirv.Decorations(words, 13).Count >= 2, "linear is NoPerspective");
        Assert.True(Spirv.Decorations(words, 16).Count >= 2, "centroid sampling is Centroid");
        Assert.True(Spirv.Decorations(words, 17).Count >= 2, "sample sampling is Sample");
        Assert.True(Spirv.Capabilities(words).Contains(35), "sample-rate interpolation needs SampleRateShading");
    }

    [Case]
    public static void A_compute_entry_point_gets_its_workgroup_size_and_builtins()
    {
        var words = Spirv.EmitsValid("""
            @compute @workgroup_size(8, 4, 2)
            fn main(
                @builtin(local_invocation_id) lid: vec3<u32>,
                @builtin(local_invocation_index) index: u32,
                @builtin(global_invocation_id) gid: vec3<u32>,
                @builtin(workgroup_id) wid: vec3<u32>,
                @builtin(num_workgroups) count: vec3<u32>) {
                var sink = lid.x + index + gid.y + wid.z + count.x;
                sink += 1u;
            }
            """);

        Assert.SequenceEqual(new[] { (5, "main") }, Spirv.EntryPoints(words));
        var mode = Spirv.Decode(words).Single(i => i.Op == 16);
        Assert.SequenceEqual(new uint[] { 17, 8, 4, 2 }, mode.Operands.Skip(1).ToArray());
        Assert.SequenceEqual(new uint[] { 24, 26, 27, 28, 29 }, Spirv.Decorations(words, 11).Select(d => d.Operands[0]).OrderBy(x => x).ToArray());
    }

    [Case]
    public static void Fragment_depth_output_sets_the_depth_replacing_mode_and_front_facing_is_read()
    {
        var words = Spirv.EmitsValid("""
            struct Out {
                @builtin(frag_depth) depth: f32,
                @location(0) color: vec4<f32>,
            }

            @fragment
            fn fs(@builtin(front_facing) front: bool, @builtin(position) pos: vec4<f32>, @builtin(sample_index) sample: u32, @builtin(sample_mask) mask: u32) -> Out {
                var out: Out;
                out.depth = select(0.25, pos.z, front);
                out.color = vec4<f32>(f32(sample), f32(mask), 0.0, 1.0);
                return out;
            }
            """);

        var modes = Spirv.Decode(words).Where(i => i.Op == 16).Select(i => (int)i.Operands[1]).ToList();
        Assert.True(modes.Contains(7), "the origin is the upper left, as Vulkan's framebuffer has it");
        Assert.True(modes.Contains(12), "writing frag_depth is DepthReplacing");
    }

    [Case]
    public static void Dual_source_blending_outputs_get_distinct_indexes()
    {
        var words = Spirv.EmitsValid("""
            enable dual_source_blending;

            struct Out {
                @location(0) @blend_src(0) color: vec4<f32>,
                @location(0) @blend_src(1) factor: vec4<f32>,
            }

            @fragment
            fn fs() -> Out {
                var out: Out;
                out.color = vec4<f32>(1.0);
                out.factor = vec4<f32>(0.5);
                return out;
            }
            """);

        Assert.SequenceEqual(new uint[] { 0, 1 }, Spirv.Decorations(words, 32).Select(d => d.Operands[0]).OrderBy(x => x).ToArray());
    }

    [Case]
    public static void A_vertex_output_marked_invariant_is_decorated_invariant()
    {
        var words = Spirv.EmitsValid("""
            struct Out {
                @builtin(position) @invariant position: vec4<f32>,
            }

            @vertex
            fn vs() -> Out {
                var out: Out;
                return out;
            }
            """);

        Assert.True(Spirv.Decorations(words, 18).Count == 1, "the Invariant decoration is on the position output");
    }

    [Case]
    public static void An_unused_entry_point_function_is_still_emitted_for_every_stage_in_the_module_in_declaration_order()
    {
        var words = Spirv.EmitsValid("""
            @compute @workgroup_size(1) fn a() {}
            @compute @workgroup_size(2) fn b() {}
            @fragment fn c() -> @location(0) vec4<f32> { return vec4<f32>(0.0); }
            """);

        Assert.SequenceEqual(new[] { (5, "a"), (5, "b"), (4, "c") }, Spirv.EntryPoints(words));
    }
}
