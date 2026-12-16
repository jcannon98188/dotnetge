using System.Linq;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Shaders.Compiler.Cases;

/// <summary>The SPIR-V lowering of WGSL's builtin functions: math, bits, atomics, derivatives and textures.</summary>
public static class SpirvBuiltinCases
{
    [Case]
    public static void Float_math_builtins_map_to_glsl_instructions_and_are_valid()
    {
        Spirv.EmitsValid("""
            @fragment
            fn fs(@location(0) v: vec3<f32>, @location(1) s: f32) -> @location(0) vec4<f32> {
                var r = abs(v) + sign(v) + floor(v) + ceil(v) + round(v) + trunc(v) + fract(v);
                r += sqrt(abs(v)) + inverseSqrt(abs(v) + 1.0) + exp(v) + exp2(v) + log(abs(v) + 1.0) + log2(abs(v) + 1.0);
                r += sin(v) + cos(v) + tan(v) + asin(clamp(v, vec3(-1.0), vec3(1.0))) + acos(clamp(v, vec3(-1.0), vec3(1.0))) + atan(v) + atan2(v, vec3(1.0));
                r += sinh(v) + cosh(v) + tanh(v) + asinh(v) + acosh(abs(v) + 1.0) + atanh(clamp(v, vec3(-0.5), vec3(0.5)));
                r += pow(abs(v), vec3(2.0)) + min(v, vec3(s)) + max(v, vec3(s)) + mix(v, vec3(s), 0.5) + step(vec3(s), v) + smoothstep(vec3(0.0), vec3(1.0), v);
                r += fma(v, v, v) + degrees(v) + radians(v) + saturate(v) + reflect(v, normalize(v + 1.0)) + refract(normalize(v + 1.0), normalize(v + 2.0), 0.5);
                r += cross(v, v.zxy) + normalize(v + 1.0) * length(v) * distance(v, v.yzx) + faceForward(v, v, v) + vec3(dot(v, v));
                r += ldexp(v, vec3<i32>(2)) + vec3(determinant(mat3x3<f32>(v, v.yzx, v.zxy)));
                let m = transpose(mat2x3<f32>(v, v));
                return vec4<f32>(r + vec3<f32>(m[0], m[2].y),f32(all(v > vec3(0.0))) + f32(any(v > vec3(0.0))));
            }
            """);
    }

    [Case]
    public static void Integer_and_bit_builtins_are_valid()
    {
        Spirv.EmitsValid("""
            @group(0) @binding(0) var<storage, read_write> out: array<u32>;

            @compute @workgroup_size(1)
            fn main(@builtin(global_invocation_id) id: vec3<u32>) {
                let u = id.x;
                let s = i32(id.y);
                out[0] = select(0u, 1u, abs(s) == 3);
                out[1] = countOneBits(u) + countLeadingZeros(u) + countTrailingZeros(u) + reverseBits(u) + firstLeadingBit(u) + firstTrailingBit(u);
                out[2] = extractBits(u, 3u, 5u) + insertBits(u, 7u, 3u, 5u);
                out[3] = u32(extractBits(s, 3u, 5u)) + u32(firstLeadingBit(s)) + u32(countOneBits(s));
                out[4] = u32(min(s, 4)) + u32(max(s, 4)) + u32(clamp(s, -2, 2)) + min(u, 4u) + max(u, 4u) + clamp(u, 1u, 3u);
                out[5] = dot(vec3<u32>(1u, 2u, 3u), id) + u32(dot(vec2<i32>(1, 2), vec2<i32>(s)));
                out[6] = select(1u, 2u, u > 3u) + bitcast<u32>(1.5) + bitcast<u32>(s);
                out[7] = pack4x8unorm(vec4<f32>(0.5)) + pack2x16float(vec2<f32>(1.0)) + pack2x16snorm(vec2<f32>(0.5)) + pack4x8snorm(vec4<f32>(0.5)) + pack2x16unorm(vec2<f32>(0.5));
                let un = unpack4x8unorm(u) + unpack2x16float(u).xyxy + unpack2x16snorm(u).xyxy + unpack4x8snorm(u) + unpack2x16unorm(u).xyxy;
                out[8] = u32(un.x);
            }
            """);
    }

    [Case]
    public static void Atomics_on_workgroup_and_storage_memory_are_valid()
    {
        var words = Spirv.EmitsValid("""
            struct Counters { a: atomic<u32>, b: atomic<i32> }

            var<workgroup> shared_counter: atomic<u32>;
            var<workgroup> shared_struct: Counters;
            @group(0) @binding(0) var<storage, read_write> counters: Counters;
            @group(0) @binding(1) var<storage, read_write> list: array<atomic<u32>>;

            @compute @workgroup_size(32)
            fn main(@builtin(local_invocation_index) i: u32) {
                atomicStore(&shared_counter, 0u);
                workgroupBarrier();
                let old = atomicAdd(&shared_counter, 1u);
                atomicSub(&counters.a, 1u);
                atomicMax(&counters.b, 3);
                atomicMin(&counters.b, -3);
                atomicAnd(&shared_struct.a, 7u);
                atomicOr(&shared_struct.a, 8u);
                atomicXor(&shared_struct.b, 1);
                let swapped = atomicExchange(&list[i % 4u], old);
                let result = atomicCompareExchangeWeak(&list[0], 0u, 1u);
                if (result.exchanged) { atomicAdd(&list[1], swapped + result.old_value); }
                _ = atomicLoad(&counters.a);
            }
            """);

        Assert.True(Spirv.Decode(words).Any(i => i.Op == 230), "compare-exchange is OpAtomicCompareExchange");
    }

    [Case]
    public static void Derivatives_and_texture_sampling_families_are_valid()
    {
        Spirv.EmitsValid("""
            @group(0) @binding(0) var t2d: texture_2d<f32>;
            @group(0) @binding(1) var t2da: texture_2d_array<f32>;
            @group(0) @binding(2) var t3d: texture_3d<f32>;
            @group(0) @binding(3) var tcube: texture_cube<f32>;
            @group(0) @binding(4) var tcubea: texture_cube_array<f32>;
            @group(0) @binding(5) var t1d: texture_1d<f32>;
            @group(0) @binding(6) var smp: sampler;
            @group(0) @binding(7) var cmp: sampler_comparison;
            @group(0) @binding(8) var depth: texture_depth_2d;
            @group(0) @binding(9) var deptha: texture_depth_2d_array;
            @group(0) @binding(10) var depthc: texture_depth_cube;

            @fragment
            fn fs(@location(0) uv: vec2<f32>) -> @location(0) vec4<f32> {
                var c = textureSample(t2d, smp, uv) + textureSample(t2d, smp, uv, vec2<i32>(1, 2));
                c += textureSample(t2da, smp, uv, 1) + textureSample(t3d, smp, vec3<f32>(uv, 0.5)) + textureSample(tcube, smp, vec3<f32>(uv, 1.0));
                c += textureSample(tcubea, smp, vec3<f32>(uv, 1.0), 2) + textureSample(t1d, smp, uv.x);
                c += textureSampleBias(t2d, smp, uv, 0.5) + textureSampleLevel(t2d, smp, uv, 2.0) + textureSampleGrad(t2d, smp, uv, dpdx(uv), dpdy(uv));
                c += textureSampleLevel(t2da, smp, uv, 1u, 1.0) + textureSampleLevel(t2d, smp, uv, 1.0, vec2<i32>(1, 1));
                c += vec4<f32>(textureSample(depth, smp, uv), textureSampleLevel(depth, smp, uv, 1), textureSampleCompare(depth, cmp, uv, 0.5), textureSampleCompareLevel(depth, cmp, uv, 0.5));
                c += vec4<f32>(textureSampleCompare(deptha, cmp, uv, 1, 0.5), textureSampleCompare(depthc, cmp, vec3<f32>(uv, 1.0), 0.5), 0.0, 0.0);
                c += textureGather(1, t2d, smp, uv) + textureGather(depth, smp, uv) + textureGatherCompare(depth, cmp, uv, 0.5);
                c += dpdxCoarse(c) + dpdyFine(c) + fwidth(c) + fwidthCoarse(c) + dpdxFine(c) + dpdyCoarse(c) + fwidthFine(c);
                return c;
            }
            """);
    }

    [Case]
    public static void Texture_loads_stores_and_queries_are_valid()
    {
        Spirv.EmitsValid("""
            @group(0) @binding(0) var t2d: texture_2d<f32>;
            @group(0) @binding(1) var t2da: texture_2d_array<u32>;
            @group(0) @binding(2) var tms: texture_multisampled_2d<f32>;
            @group(0) @binding(3) var depth: texture_depth_2d;
            @group(0) @binding(4) var depthms: texture_depth_multisampled_2d;
            @group(0) @binding(5) var store_w: texture_storage_2d<rgba8unorm, write>;
            @group(0) @binding(6) var store_rw: texture_storage_2d<r32float, read_write>;
            @group(0) @binding(7) var store_3d: texture_storage_3d<rgba16float, write>;
            @group(0) @binding(8) var store_a: texture_storage_2d_array<rgba32uint, write>;
            @group(0) @binding(9) var store_1d: texture_storage_1d<rgba8sint, write>;
            @group(0) @binding(10) var t3d: texture_3d<i32>;

            @compute @workgroup_size(8, 8)
            fn main(@builtin(global_invocation_id) id: vec3<u32>) {
                let p = vec2<i32>(id.xy);
                var c = textureLoad(t2d, p, 0) + textureLoad(tms, p, 1);
                c += vec4<f32>(textureLoad(depth, p, 0), textureLoad(depthms, p, 0), 0.0, 0.0);
                c += vec4<f32>(textureLoad(t2da, p, 1, 0)) + vec4<f32>(textureLoad(t3d, vec3<i32>(p, 0), 0));
                c += textureLoad(store_rw, p);
                textureStore(store_w, p, c);
                textureStore(store_rw, p, c);
                textureStore(store_3d, vec3<i32>(p, 1), c);
                textureStore(store_a, p, 1, vec4<u32>(1u));
                textureStore(store_1d, p.x, vec4<i32>(1));

                let size = textureDimensions(t2d) + textureDimensions(t2d, 1) + textureDimensions(store_w) + textureDimensions(tms) + textureDimensions(t2da).xy;
                let size3 = textureDimensions(t3d);
                let size1 = textureDimensions(store_1d);
                let layers = textureNumLayers(t2da) + textureNumLayers(store_a);
                let levels = textureNumLevels(t2d) + textureNumLevels(t3d);
                let samples = textureNumSamples(tms) + textureNumSamples(depthms);
                textureStore(store_w, p, vec4<f32>(f32(size.x + size3.z + size1 + layers + levels + samples)));
            }
            """);
    }

    [Case]
    public static void Workgroup_uniform_load_and_array_length_are_valid()
    {
        Spirv.EmitsValid("""
            var<workgroup> flag: u32;
            @group(0) @binding(0) var<storage, read_write> data: array<u32>;

            @compute @workgroup_size(4)
            fn main(@builtin(local_invocation_index) i: u32) {
                if (i == 0u) { flag = arrayLength(&data); }
                let n = workgroupUniformLoad(&flag);
                for (var k = 0u; k < n; k++) { data[k] += 1u; }
                textureBarrier();
            }

            @group(0) @binding(1) var t: texture_storage_2d<r32float, write>;
            """);
    }

    [Case]
    public static void Constant_expressions_and_vector_constructors_of_every_shape_are_valid()
    {
        Spirv.EmitsValid("""
            const pi_half = 3.14159265 / 2.0;
            const v = vec4<f32>(1.0, vec2<f32>(2.0, 3.0), 4.0);
            const m = mat2x2<f32>(1.0, 2.0, 3.0, 4.0);
            const names = array<u32, 3>(1u, 2u, 3u);

            struct S { a: f32, b: vec2<u32>, c: array<i32, 2> }

            @fragment
            fn fs() -> @location(0) vec4<f32> {
                let s = S(1.0, vec2<u32>(1u, 2u), array<i32, 2>(3, 4));
                let zero = S();
                let splat = vec3<f32>(0.5);
                let from_scalars = vec2<u32>(u32(s.c[0]), names[2]);
                let converted = vec4<f32>(vec4<i32>(1, 2, 3, 4)) + vec4<f32>(vec4<bool>(true, false, true, false));
                let mm = mat3x3<f32>(vec3<f32>(1.0), vec3<f32>(2.0), vec3<f32>(3.0)) * splat;
                return v + converted + vec4<f32>(m[0], m[1]) + vec4<f32>(splat, pi_half) + vec4<f32>(f32(zero.b.x + from_scalars.x), mm.xy, s.a);
            }
            """);
    }
}
