using System.Linq;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Shaders.Compiler.Cases;

/// <summary>The SPIR-V backend's resources: buffers with their layouts, workgroup memory, textures and samplers.</summary>
public static class SpirvResourceCases
{
    [Case]
    public static void A_uniform_struct_is_a_decorated_block_in_descriptor_set_and_binding()
    {
        var words = Spirv.EmitsValid("""
            struct Camera {
                view: mat4x4<f32>,
                position: vec3<f32>,
                time: f32,
            }

            @group(1) @binding(3) var<uniform> camera: Camera;

            @vertex
            fn vs() -> @builtin(position) vec4<f32> {
                return camera.view * vec4<f32>(camera.position, camera.time);
            }
            """);

        Assert.Equal(1, Spirv.Decorations(words, 2).Count);
        Assert.SequenceEqual(new uint[] { 1 }, Spirv.Decorations(words, 34).Select(d => d.Operands[0]));
        Assert.SequenceEqual(new uint[] { 3 }, Spirv.Decorations(words, 33).Select(d => d.Operands[0]));

        // view at 0 (column-major, stride 16), position at 64, time at 76 (it packs after the vec3, as WGSL lays it out).
        // (The block wrapper's single member is at 0 as well.)
        Assert.SequenceEqual(new uint[] { 0, 64, 76 }, Spirv.Decorations(words, 35).Select(d => d.Operands[0]).Distinct().OrderBy(x => x).ToArray());
        Assert.SequenceEqual(new uint[] { 16 }, Spirv.Decorations(words, 7).Select(d => d.Operands[0]));
    }

    [Case]
    public static void A_storage_buffer_with_a_runtime_array_reports_its_length_and_is_valid()
    {
        var words = Spirv.EmitsValid("""
            struct Particle {
                position: vec3<f32>,
                life: f32,
            }

            struct Particles {
                count: u32,
                items: array<Particle>,
            }

            @group(0) @binding(0) var<storage, read_write> particles: Particles;

            @compute @workgroup_size(64)
            fn main(@builtin(global_invocation_id) id: vec3<u32>) {
                let length = arrayLength(&particles.items);
                if (id.x < length) {
                    particles.items[id.x].life -= 0.01;
                }
                particles.count = length;
            }
            """);

        Assert.True(Spirv.Decode(words).Any(i => i.Op == 68), "arrayLength is OpArrayLength");
        // Particle is a vec3 and an f32 packed into 16 bytes.
        Assert.SequenceEqual(new uint[] { 16 }, Spirv.Decorations(words, 6).Select(d => d.Operands[0]).Distinct());
    }

    [Case]
    public static void A_read_only_storage_buffer_is_decorated_non_writable()
    {
        var words = Spirv.EmitsValid("""
            @group(0) @binding(0) var<storage, read> values: array<f32>;
            @group(0) @binding(1) var<storage, read_write> sums: array<f32>;

            @compute @workgroup_size(1)
            fn main() {
                sums[0] = values[0] + values[1];
            }
            """);

        Assert.Equal(1, Spirv.Decorations(words, 24).Count);
    }

    [Case]
    public static void Dynamic_indexes_of_fixed_arrays_are_clamped_into_range()
    {
        var words = Spirv.EmitsValid("""
            @group(0) @binding(0) var<uniform> table: array<vec4<f32>, 8>;

            @fragment
            fn fs(@location(0) @interpolate(flat) i: u32) -> @location(0) vec4<f32> {
                return table[i];
            }
            """);

        // GLSL.std.450 UMin(i, 7): the access stays inside the array whatever the index is.
        Assert.True(Spirv.Decode(words).Any(i => i.Op == 12 && i.Operands[3] == 38), "the index is clamped with UMin");
    }

    [Case]
    public static void Workgroup_memory_and_barriers_in_a_reduction_are_valid()
    {
        Spirv.EmitsValid("""
            var<workgroup> scratch: array<f32, 64>;
            var<workgroup> total: atomic<u32>;

            @group(0) @binding(0) var<storage, read_write> output: array<f32>;

            @compute @workgroup_size(64)
            fn main(@builtin(local_invocation_index) index: u32) {
                scratch[index] = f32(index);
                workgroupBarrier();
                var stride = 32u;
                while (stride > 0u) {
                    if (index < stride) {
                        scratch[index] += scratch[index + stride];
                    }
                    workgroupBarrier();
                    stride = stride >> 1u;
                }

                atomicAdd(&total, 1u);
                storageBarrier();
                if (index == 0u) {
                    output[0] = scratch[0] + f32(atomicLoad(&total));
                }
            }
            """);
    }

    [Case]
    public static void Private_module_variables_and_constants_are_valid()
    {
        Spirv.EmitsValid("""
            const scale = 2.5;
            const offsets = array<vec2<f32>, 2>(vec2(1.0, 0.0), vec2(0.0, 1.0));
            var<private> counter: u32 = 3u;

            @fragment
            fn fs() -> @location(0) vec4<f32> {
                counter += 1u;
                return vec4<f32>(offsets[counter & 1u] * scale, f32(counter), 1.0);
            }
            """);
    }

    [Case]
    public static void Sampled_and_storage_textures_and_samplers_are_valid()
    {
        var words = Spirv.EmitsValid("""
            @group(0) @binding(0) var color: texture_2d<f32>;
            @group(0) @binding(1) var smp: sampler;
            @group(0) @binding(2) var out: texture_storage_2d<rgba8unorm, write>;

            @compute @workgroup_size(8, 8)
            fn main(@builtin(global_invocation_id) id: vec3<u32>) {
                let uv = vec2<f32>(id.xy) / 64.0;
                let c = textureSampleLevel(color, smp, uv, 0.0);
                textureStore(out, vec2<i32>(id.xy), c);
            }
            """);

        Assert.True(Spirv.Capabilities(words).Contains(1), "Shader");
        Assert.True(Spirv.Decode(words).Any(i => i.Op == 86), "textureSampleLevel is OpSampledImage then an image sample");
    }
}
