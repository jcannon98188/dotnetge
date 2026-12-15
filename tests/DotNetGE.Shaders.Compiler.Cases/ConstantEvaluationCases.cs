using DotNetGE.Testing.Cases;

namespace DotNetGE.Shaders.Compiler.Cases;

/// <summary>
/// Constant evaluation of floating point builtins: every intermediate result must be finite. The expected verdicts are what Tint answers for
/// the same programs, found while comparing this compiler with Tint over the WebGPU CTS corpus.
/// </summary>
public static class ConstantEvaluationCases
{
    [Case]
    public static void A_float_result_that_overflows_f32_in_the_middle_of_a_builtin_is_rejected()
    {
        Wgsl.Accepts("const a = length(vec2f(3.0, 4.0));");
        Wgsl.Rejects("const a = length(vec2f(3e30, 0.0));", "ConstantOverflow");
        Wgsl.Accepts("const a = dot(vec2f(3.0, 4.0), vec2f(1.0, 2.0));");
        Wgsl.Rejects("const a = dot(vec2f(3e30, 3e30), vec2f(3e30, 3e30));", "ConstantOverflow");
    }

    [Case]
    public static void Smoothstep_rejects_equal_edges_but_not_reversed_ones()
    {
        Wgsl.Accepts("const a = smoothstep(2.0, 1.0, 1.5);");
        Wgsl.Rejects("const a = smoothstep(1.0, 1.0, 0.5);", "ConstantOverflow");
        Wgsl.Rejects(Wgsl.InMain("var x = 0.5; _ = smoothstep(1.0, 1.0, x);"), "ConstantOverflow");
    }

    [Case]
    public static void Ldexp_limits_the_exponent_by_the_type_of_the_mantissa()
    {
        Wgsl.Accepts("const a = ldexp(1.0f, 127i);");
        Wgsl.Rejects("const a = ldexp(1.0f, 129i);", "ConstantOverflow");

        // An abstract mantissa keeps the abstract-float range, so the same exponent is fine there.
        Wgsl.Accepts("const a = ldexp(vec2(1), vec2(i32(511)));");
    }

    [Case]
    public static void Conversions_to_f16_and_back_reject_values_f16_cannot_hold()
    {
        Wgsl.Accepts("const a = quantizeToF16(1.0f); const b = unpack2x16float(0x3C00u);");
        Wgsl.Rejects("const a = quantizeToF16(70000.0f);", "ConstantOverflow");
        Wgsl.Rejects("const a = unpack2x16float(0x7C00u);", "ConstantOverflow");
        Wgsl.Rejects("const a = pack2x16float(vec2f(70000.0, 0.0));", "ConstantOverflow");
    }

    [Case]
    public static void Bitcasts_must_produce_finite_floats_and_convert_abstract_integers_to_u32()
    {
        Wgsl.Accepts("const a = bitcast<f32>(0x3F800000u); const b = bitcast<u32>(4294967295);");
        Wgsl.Rejects("const a = bitcast<f32>(0x7F800000u);", "ConstantOverflow");
        Wgsl.Rejects("const a = bitcast<u32>(-1);", "ValueOutOfRange");
    }

    [Case]
    public static void A_right_operand_that_is_never_evaluated_may_fail_constant_evaluation()
    {
        const string module = "const zero_i32 = 0i;";
        Wgsl.Accepts(Wgsl.InMain("let a = true || (1 / zero_i32) == 0;", module));
        Wgsl.Accepts(Wgsl.InMain("let a = false && (1 / zero_i32) == 0;", module));
        Wgsl.Rejects(Wgsl.InMain("let a = false || (1 / zero_i32) == 0;", module), "DivisionByZero");
        Wgsl.Rejects(Wgsl.InMain("let a = true && (1 / zero_i32) == 0;", module), "DivisionByZero");
    }
}
