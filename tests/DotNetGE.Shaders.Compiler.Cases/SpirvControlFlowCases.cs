using System.Linq;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Shaders.Compiler.Cases;

/// <summary>The SPIR-V backend's structured control flow, calls and the value semantics WGSL fixes.</summary>
public static class SpirvControlFlowCases
{
    [Case]
    public static void If_else_chains_with_returns_on_some_paths_are_structured_and_valid()
    {
        Spirv.EmitsValid("""
            fn classify(x: f32) -> i32 {
                if (x < 0.0) {
                    return -1;
                } else if (x == 0.0) {
                    return 0;
                } else {
                    if (x > 100.0) { return 2; }
                }
                return 1;
            }

            @fragment
            fn fs(@location(0) v: f32) -> @location(0) vec4<f32> {
                return vec4<f32>(f32(classify(v)));
            }
            """);
    }

    [Case]
    public static void For_while_and_loop_statements_with_break_continue_and_break_if_are_valid()
    {
        Spirv.EmitsValid("""
            @group(0) @binding(0) var<storage, read_write> data: array<u32>;

            @compute @workgroup_size(1)
            fn main() {
                var sum = 0u;
                for (var i = 0u; i < 16u; i++) {
                    if (i % 2u == 0u) { continue; }
                    if (i > 12u) { break; }
                    sum += i;
                }

                var n = 5u;
                while (n > 0u) {
                    n -= 1u;
                }

                var j = 0u;
                loop {
                    j += 1u;
                    if (j == 3u) { continue; }
                    continuing {
                        j += 1u;
                        break if j > 20u;
                    }
                }

                data[0] = sum + n + j;
            }
            """);
    }

    [Case]
    public static void A_loop_whose_body_always_breaks_and_code_after_a_return_are_valid()
    {
        Spirv.EmitsValid("""
            fn f(x: u32) -> u32 {
                loop {
                    break;
                }

                for (var i = 0u; i < 2u; i++) {
                    return x + i;
                }

                return x;
            }

            @compute @workgroup_size(1)
            fn main() {
                _ = f(1u);
            }
            """);
    }

    [Case]
    public static void Nested_loops_break_only_the_innermost_loop()
    {
        Spirv.EmitsValid("""
            @compute @workgroup_size(1)
            fn main() {
                var count = 0;
                for (var i = 0; i < 4; i++) {
                    for (var j = 0; j < 4; j++) {
                        if (j == 2) { break; }
                        count++;
                    }
                    if (i == 3) { break; }
                }
            }
            """);
    }

    [Case]
    public static void Switch_with_multiple_selectors_a_default_and_break_is_valid()
    {
        Spirv.EmitsValid("""
            @fragment
            fn fs(@location(0) @interpolate(flat) i: i32) -> @location(0) vec4<f32> {
                var color = vec4<f32>(0.0);
                switch (i) {
                    case 0, 1: {
                        color = vec4<f32>(1.0, 0.0, 0.0, 1.0);
                    }
                    case 2: {
                        color.g = 1.0;
                        if (color.g > 0.5) { break; }
                        color.b = 1.0;
                    }
                    case 3: {
                        return vec4<f32>(0.5);
                    }
                    default: {
                        color = vec4<f32>(0.25);
                    }
                }

                return color;
            }
            """);
    }

    [Case]
    public static void Switch_in_a_loop_can_continue_the_loop()
    {
        Spirv.EmitsValid("""
            @compute @workgroup_size(1)
            fn main() {
                var total = 0u;
                for (var i = 0u; i < 6u; i++) {
                    switch (i) {
                        case 1u: { continue; }
                        case 4u: { break; }
                        default: { total += i; }
                    }
                }
            }
            """);
    }

    [Case]
    public static void Discard_ends_the_fragment_and_code_after_it_is_dropped()
    {
        var words = Spirv.EmitsValid("""
            @fragment
            fn fs(@location(0) alpha: f32) -> @location(0) vec4<f32> {
                if (alpha < 0.5) {
                    discard;
                }

                return vec4<f32>(1.0, 1.0, 1.0, alpha);
            }
            """);

        Assert.True(Spirv.Decode(words).Any(i => i.Op == 252), "discard is OpKill");
    }

    [Case]
    public static void Short_circuit_operators_do_not_evaluate_a_guarded_right_hand_side()
    {
        var words = Spirv.EmitsValid("""
            @group(0) @binding(0) var<storage, read> values: array<f32>;

            fn check(i: u32) -> bool {
                return i < arrayLength(&values) && values[i] > 0.5;
            }

            fn either(a: bool, b: bool) -> bool {
                return a || (b && a);
            }

            @compute @workgroup_size(1)
            fn main() {
                _ = check(0u) || either(true, false);
            }
            """);

        Assert.True(Spirv.Decode(words).Any(i => i.Op == 245), "a right-hand side with a dynamic index is evaluated in its own block and merged with OpPhi");
    }

    [Case]
    public static void Integer_division_and_remainder_guard_against_a_zero_divisor_and_signed_overflow()
    {
        var words = Spirv.EmitsValid("""
            @group(0) @binding(0) var<storage, read_write> out: array<i32>;

            @compute @workgroup_size(1)
            fn main(@builtin(global_invocation_id) id: vec3<u32>) {
                let a = i32(id.x) - 5;
                let b = i32(id.y);
                out[0] = a / b;
                out[1] = a % b;
                out[2] = i32(id.x / id.y) + i32(id.x % id.y);
            }
            """);

        Assert.True(Spirv.Decode(words).Any(i => i.Op == 169), "the divisor is chosen with OpSelect");
    }

    [Case]
    public static void Shift_counts_are_masked_to_the_bit_width()
    {
        var words = Spirv.EmitsValid("""
            @compute @workgroup_size(1)
            fn main(@builtin(global_invocation_id) id: vec3<u32>) {
                var x = id.x << id.y;
                x = x >> (id.z + 33u);
                var s = i32(x) >> id.x;
                _ = s;
            }
            """);

        Assert.True(Spirv.Decode(words).Any(i => i.Op == 199), "a shift count is combined with a constant 31 via OpBitwiseAnd");
    }

    [Case]
    public static void Float_to_integer_conversions_saturate_and_integer_conversions_reinterpret()
    {
        var words = Spirv.EmitsValid("""
            @compute @workgroup_size(1)
            fn main(@builtin(global_invocation_id) id: vec3<u32>) {
                let f = f32(id.x) * 1.0e10;
                let a = i32(f);
                let b = u32(f);
                let c = u32(a);
                let d = i32(b);
                let e = vec3<i32>(vec3<f32>(f));
                let g = f32(c) + f32(d) + f32(e.x);
                _ = g;
            }
            """);

        Assert.True(Spirv.Decode(words).Any(i => i.Op == 12 && i.Operands[3] == 43), "a float to integer conversion clamps with GLSL FClamp");
    }

    [Case]
    public static void Compound_assignment_through_swizzles_and_nested_member_access_is_valid()
    {
        Spirv.EmitsValid("""
            struct Inner { a: vec4<f32>, b: array<vec2<f32>, 3> }
            struct Outer { inner: Inner, m: mat3x3<f32> }

            var<private> state: Outer;

            @compute @workgroup_size(1)
            fn main(@builtin(local_invocation_index) i: u32) {
                state.inner.a.xz = vec2<f32>(1.0, 2.0);
                state.inner.a.w += 2.0;
                state.inner.b[i % 3u].y *= 3.0;
                state.m[1] = vec3<f32>(1.0);
                state.m[2][0] = 5.0;
                var copy = state;
                copy.inner.a.yx = copy.inner.a.xy;
            }
            """);
    }

    [Case]
    public static void Pointer_parameters_into_locals_privates_and_workgroup_memory_are_valid()
    {
        Spirv.EmitsValid("""
            var<private> p: vec4<f32>;
            var<workgroup> w: array<f32, 4>;

            fn bump(v: ptr<function, f32>) { *v += 1.0; }
            fn bump_private(v: ptr<private, vec4<f32>>) { (*v).x += 1.0; }
            fn bump_workgroup(v: ptr<workgroup, array<f32, 4>>) { (*v)[1] += 1.0; }

            @compute @workgroup_size(4)
            fn main() {
                var local = 1.0;
                bump(&local);
                bump_private(&p);
                bump_workgroup(&w);
                var arr = array<f32, 4>(1.0, 2.0, 3.0, 4.0);
                bump(&arr[2]);
                workgroupBarrier();
                let whole = w;
                w = arr;
                _ = whole[0] + local;
            }
            """);
    }

    [Case]
    public static void Recursion_free_helper_chains_and_value_parameters_are_valid()
    {
        Spirv.EmitsValid("""
            struct Light { position: vec3<f32>, color: vec3<f32> }

            fn attenuate(d: f32) -> f32 { return 1.0 / (1.0 + d * d); }
            fn shade(l: Light, p: vec3<f32>, n: vec3<f32>) -> vec3<f32> {
                let to_light = l.position - p;
                let d = length(to_light);
                return l.color * max(dot(n, to_light / d), 0.0) * attenuate(d);
            }

            @fragment
            fn fs(@location(0) p: vec3<f32>, @location(1) n: vec3<f32>) -> @location(0) vec4<f32> {
                let light = Light(vec3<f32>(0.0, 5.0, 0.0), vec3<f32>(1.0));
                return vec4<f32>(shade(light, p, normalize(n)), 1.0);
            }
            """);
    }
}
