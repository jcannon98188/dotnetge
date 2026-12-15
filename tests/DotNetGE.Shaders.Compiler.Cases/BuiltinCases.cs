using DotNetGE.Testing.Cases;

namespace DotNetGE.Shaders.Compiler.Cases;

/// <summary>Builtin function overloads and their constant evaluation (WGSL section 17).</summary>
public static class BuiltinCases
{
    [Case]
    public static void Numeric_builtins_accept_their_documented_overloads()
    {
        Wgsl.Accepts(Wgsl.InMain("_ = abs(-1); _ = abs(-1.5f); _ = abs(vec3<i32>()); _ = sqrt(2.0); _ = sqrt(vec2f()); _ = max(1u, 2u); _ = clamp(1.0, 0.0, 2.0); _ = mix(vec3f(), vec3f(), 0.5); _ = mix(1.0, 2.0, 0.25);"));
        Wgsl.Accepts(Wgsl.InMain("_ = dot(vec3f(), vec3f()); _ = cross(vec3f(), vec3f()); _ = length(vec2f()); _ = normalize(vec4f(1.0)); _ = select(1, 2, true); _ = select(vec2f(), vec2f(1.0), vec2<bool>(true, false));"));
        Wgsl.Accepts(Wgsl.InMain("_ = pow(2.0, 3.0); _ = floor(1.5); _ = fract(vec2f()); _ = step(0.5, 1.0); _ = smoothstep(0.0, 1.0, 0.5); _ = fma(1.0, 2.0, 3.0); _ = saturate(2.0); _ = sign(-3);"));
    }

    [Case]
    public static void Builtins_reject_arguments_no_overload_accepts()
    {
        Wgsl.Rejects(Wgsl.InMain("_ = abs(true);"), "NoMatchingOverload");
        Wgsl.Rejects(Wgsl.InMain("_ = sqrt(1i);"), "NoMatchingOverload");
        Wgsl.Rejects(Wgsl.InMain("_ = dot(vec3f(), vec2f());"), "NoMatchingOverload");
        Wgsl.Rejects(Wgsl.InMain("_ = dot(vec3f(), vec3i());"), "NoMatchingOverload");
        Wgsl.Rejects(Wgsl.InMain("_ = cross(vec2f(), vec2f());"), "NoMatchingOverload");
        Wgsl.Rejects(Wgsl.InMain("_ = max(1i, 2u);"), "NoMatchingOverload");
        Wgsl.Rejects(Wgsl.InMain("_ = select(1i, 2u, true);"), "NoMatchingOverload");
        Wgsl.Rejects(Wgsl.InMain("_ = abs();"), "WrongArgumentCount");
        Wgsl.Rejects(Wgsl.InMain("_ = abs(1, 2);"), "WrongArgumentCount");
        Wgsl.Rejects(Wgsl.InMain("_ = no_such_function(1);"), "UndefinedName");
    }

    [Case]
    public static void Abstract_arguments_pick_the_cheapest_conversion()
    {
        Wgsl.Accepts(Wgsl.InMain("let a: f32 = max(1, 2.5); let b: i32 = max(1, 2); let c: u32 = max(1u, 2); let d: f32 = clamp(1, 2, 3.0);"));
        Wgsl.Rejects(Wgsl.InMain("let a: i32 = max(1, 2.5);"), "TypeMismatch");
    }

    [Case]
    public static void Builtins_evaluate_in_constant_expressions()
    {
        Wgsl.Accepts("const_assert abs(-3) == 3; const_assert max(1, 2) == 2; const_assert min(4, 2) == 2; const_assert clamp(5, 0, 3) == 3;");
        Wgsl.Accepts("const_assert dot(vec2(1, 2), vec2(3, 4)) == 11; const_assert length(vec2(3.0, 4.0)) == 5.0; const_assert select(1, 2, true) == 2;");
        Wgsl.Accepts("const_assert all(vec2(true, true)); const_assert any(vec2(false, true)); const_assert !all(vec2(true, false));");
        Wgsl.Accepts("const_assert countOneBits(7u) == 3u; const_assert countLeadingZeros(1u) == 31u; const_assert countTrailingZeros(8u) == 3u; const_assert reverseBits(1u) == 0x80000000u;");
        Wgsl.Accepts("const_assert sign(-2) == -1; const_assert step(1.0, 2.0) == 1.0; const_assert pow(2.0, 3.0) == 8.0;");
        Wgsl.Rejects("const_assert abs(-3) == 4;", "ConstAssertFailed");
        Wgsl.Rejects("const_assert max(1, 2) == 1;", "ConstAssertFailed");
    }

    [Case]
    public static void Bitcast_reinterprets_between_equally_sized_types()
    {
        Wgsl.Accepts("enable f16;\n" + Wgsl.InMain("_ = bitcast<u32>(1.0f); _ = bitcast<f32>(1u); _ = bitcast<vec2<u32>>(vec2f()); _ = bitcast<i32>(vec2<f16>(1.0h, 2.0h));"));
        Wgsl.Rejects(Wgsl.InMain("_ = bitcast<f32>(vec2u());"), "NoMatchingOverload");
        Wgsl.Rejects(Wgsl.InMain("_ = bitcast<bool>(1u);"), "NoMatchingOverload");
    }

    [Case]
    public static void Atomics_operate_on_pointers_to_atomic_storage()
    {
        var module = "var<workgroup> a: atomic<u32>;\nvar<workgroup> i: atomic<i32>;\nvar<workgroup> plain: u32;";
        Wgsl.Accepts(Wgsl.InMain("_ = atomicLoad(&a); atomicStore(&a, 1u); _ = atomicAdd(&a, 1u); _ = atomicMax(&i, 2); _ = atomicCompareExchangeWeak(&a, 0u, 1u);", module));
        Wgsl.Rejects(Wgsl.InMain("_ = atomicAdd(&plain, 1u);", module), "NoMatchingOverload");
        Wgsl.Rejects(Wgsl.InMain("_ = atomicAdd(&a, 1i);", module), "TypeMismatch");
        Wgsl.Rejects(Wgsl.InMain("_ = atomicAdd(a, 1u);", module), "NoMatchingOverload");
        Wgsl.Rejects("var<private> p: atomic<u32>;", "InvalidType");
    }

    [Case]
    public static void Array_length_needs_a_pointer_to_a_runtime_sized_storage_array()
    {
        var module = "@group(0) @binding(0) var<storage> data: array<f32>;\n@group(0) @binding(1) var<storage> fixedData: array<f32, 4>;";
        Wgsl.Accepts(Wgsl.InMain("_ = arrayLength(&data);", module));
        Wgsl.Rejects(Wgsl.InMain("_ = arrayLength(&fixedData);", module), "NoMatchingOverload");
        Wgsl.Rejects(Wgsl.InMain("_ = arrayLength(data);", module), "NoMatchingOverload");
    }

    [Case]
    public static void Texture_builtins_check_the_texture_and_coordinate_types()
    {
        var module = "@group(0) @binding(0) var t: texture_2d<f32>;\n@group(0) @binding(1) var s: sampler;\n@group(0) @binding(2) var d: texture_depth_2d;\n@group(0) @binding(3) var sc: sampler_comparison;\n@group(0) @binding(4) var w: texture_storage_2d<rgba8unorm, write>;\n@group(0) @binding(5) var a: texture_2d_array<f32>;";
        Wgsl.Accepts("@fragment fn main() { _ = textureSample(t, s, vec2f()); _ = textureSampleLevel(t, s, vec2f(), 0.0); _ = textureSampleCompare(d, sc, vec2f(), 0.5); _ = textureSample(a, s, vec2f(), 1u); }" + "\n" + module);
        Wgsl.Accepts(Wgsl.InMain("_ = textureLoad(t, vec2i(), 0); _ = textureDimensions(t); _ = textureNumLevels(t); textureStore(w, vec2i(), vec4f()); _ = textureDimensions(w); _ = textureNumLayers(a);", module));
        Wgsl.Rejects(Wgsl.InMain("_ = textureSampleLevel(t, s, vec3f(), 0.0);", module), "NoMatchingOverload");
        Wgsl.Rejects(Wgsl.InMain("_ = textureSampleLevel(t, s, vec2f(), 0i);", module), "NoMatchingOverload");
        Wgsl.Rejects(Wgsl.InMain("textureStore(w, vec2i(), vec3f());", module), "NoMatchingOverload");
        Wgsl.Rejects(Wgsl.InMain("_ = textureLoad(t, vec2f(), 0);", module), "NoMatchingOverload");
        Wgsl.Rejects(Wgsl.InMain("_ = textureSampleLevel(t, s, vec2f(), 0.0, vec2i(9, 0));", module), "ValueOutOfRange");
    }
}
