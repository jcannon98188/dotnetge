using DotNetGE.Testing.Cases;

namespace DotNetGE.Shaders.Compiler.Cases;

/// <summary>Statements and control flow, observed through the accept or reject verdict and the stable diagnostic names (WGSL sections 7 and 9).</summary>
public static class StatementCases
{
    [Case]
    public static void Only_memory_can_be_assigned_to()
    {
        Wgsl.Accepts(Wgsl.InMain("var a = 1; a = 2; _ = a;"));
        Wgsl.Rejects(Wgsl.InMain("let a = 1; a = 2;"), "InvalidAssignmentTarget");
        Wgsl.Rejects(Wgsl.InMain("const a = 1; a = 2;"), "InvalidAssignmentTarget");
        Wgsl.Rejects("fn f(p: i32) { p = 2; }" + Wgsl.InMain(""), "InvalidAssignmentTarget");
        Wgsl.Rejects(Wgsl.InMain("1 = 2;"), "ExpectedStatement");
        Wgsl.Accepts(Wgsl.InMain("var v = vec3f(); v.xy = vec2f(); v.zx = vec2f(1.0);"));
        Wgsl.Rejects(Wgsl.InMain("var v = vec3f(); v.xx = vec2f();"), "InvalidAssignmentTarget");
        Wgsl.Rejects(Wgsl.InMain("var v = vec3f(); v.xy = vec3f();"), "TypeMismatch");
        Wgsl.Accepts(Wgsl.InMain("var v = vec3f(); v.x = 1.0; (v.y) = 2.0; v[2] = 3.0;"));
    }

    [Case]
    public static void Read_only_memory_cannot_be_written()
    {
        var module = "@group(0) @binding(0) var<uniform> u: vec4f;\n@group(0) @binding(1) var<storage, read> r: array<u32>;\n@group(0) @binding(2) var<storage, read_write> w: array<u32>;";
        Wgsl.Rejects(Wgsl.InMain("u.x = 1.0;", module), "ReadOnlyTarget");
        Wgsl.Rejects(Wgsl.InMain("r[0] = 1u;", module), "ReadOnlyTarget");
        Wgsl.Accepts(Wgsl.InMain("w[0] = r[0];", module));
    }

    [Case]
    public static void The_assigned_value_must_have_the_stored_type()
    {
        Wgsl.Accepts(Wgsl.InMain("var a: f32 = 1.0; a = 2;"));
        Wgsl.Rejects(Wgsl.InMain("var a = 1i; a = 2u;"), "TypeMismatch");
        Wgsl.Rejects(Wgsl.InMain("var a = 1.0; a = true;"), "TypeMismatch");
    }

    [Case]
    public static void Compound_assignment_follows_the_binary_operator_rules()
    {
        Wgsl.Accepts(Wgsl.InMain("var a = 1; a += 2; a -= 1; a *= 3; a /= 2; a %= 2; a <<= 1u; a >>= 1u; a |= 1; a &= 3; a ^= 1;"));
        Wgsl.Accepts(Wgsl.InMain("var v = vec2f(1.0); v *= 2.0; v += vec2f(1.0);"));
        Wgsl.Rejects(Wgsl.InMain("var a = 1; a += 2.0;"), "InvalidOperandTypes");
        Wgsl.Rejects(Wgsl.InMain("var v = vec2f(1.0); v *= vec3f(1.0);"), "InvalidOperandTypes");
        Wgsl.Rejects(Wgsl.InMain("var f = 1.0; f %= 2.0; var u = 1u; u += 1i;"), "InvalidOperandTypes");
    }

    [Case]
    public static void Increment_and_decrement_need_an_integer_variable()
    {
        Wgsl.Accepts(Wgsl.InMain("var i = 0u; i++; i--; var j = 0i; j++;"));
        Wgsl.Rejects(Wgsl.InMain("var f = 1.0; f++;"), "InvalidOperandTypes");
        Wgsl.Rejects(Wgsl.InMain("let i = 0u; i++;"), "InvalidAssignmentTarget");
    }

    [Case]
    public static void Local_variables_are_checked()
    {
        Wgsl.Accepts(Wgsl.InMain("var<function> a = 1; var b: vec3f; var c: array<f32, 4>;"));
        Wgsl.Rejects(Wgsl.InMain("var<private> a = 1;"), "InvalidAddressSpace");
        Wgsl.Rejects(Wgsl.InMain("var a;"), "InvalidType");
        Wgsl.Rejects(Wgsl.InMain("var a: array<i32>;"), "InvalidType");
        Wgsl.Rejects(Wgsl.InMain("let a = array<i32>();"), "InvalidConstructor");
        Wgsl.Rejects(Wgsl.InMain("let a;"), "ExpectedToken");
    }

    [Case]
    public static void A_function_body_shares_its_scope_with_the_parameters()
    {
        Wgsl.Rejects("fn f(a: i32) { var a = 1; }" + Wgsl.InMain(""), "Redeclaration");
        Wgsl.Accepts("fn f(a: i32) { { var a = 1; _ = a; } }" + Wgsl.InMain(""));
    }

    [Case]
    public static void If_and_switch_check_their_conditions()
    {
        Wgsl.Accepts(Wgsl.InMain("if true { } else if false { } else { }"));
        Wgsl.Rejects(Wgsl.InMain("if 1 { }"), "TypeMismatch");
        Wgsl.Accepts(Wgsl.InMain("let x = 1u; switch x { case 1u, 2u { } case 3u: { } default { } }"));
        Wgsl.Accepts(Wgsl.InMain("let x = 1i; switch x { case 1, default { } }"));
        Wgsl.Rejects(Wgsl.InMain("let x = 1i; switch x { case 1 { } }"), "MissingDefault");
        Wgsl.Rejects(Wgsl.InMain("let x = 1i; switch x { case 1 { } case 1 { } default { } }"), "DuplicateCase");
        Wgsl.Rejects(Wgsl.InMain("let x = 1i; switch x { case 1, 1 { } default { } }"), "DuplicateCase");
        Wgsl.Rejects(Wgsl.InMain("let x = 1i; switch x { default { } default { } }"), "DuplicateCase");
        Wgsl.Rejects(Wgsl.InMain("let x = 1.0; switch x { default { } }"), "TypeMismatch");
        Wgsl.Rejects(Wgsl.InMain("let x = 1i; var y = 2i; switch x { case y { } default { } }"), "NotConstant");
        Wgsl.Rejects(Wgsl.InMain("let x = 1u; switch x { case 1i { } default { } }"), "TypeMismatch");
    }

    [Case]
    public static void Break_and_continue_need_an_enclosing_loop()
    {
        Wgsl.Accepts(Wgsl.InMain("loop { break; }"));
        Wgsl.Accepts(Wgsl.InMain("let x = 1i; switch x { default { break; } }"));
        Wgsl.Accepts(Wgsl.InMain("loop { let x = 1i; switch x { default { continue; } } }"));
        Wgsl.Rejects(Wgsl.InMain("break;"), "InvalidControlFlow");
        Wgsl.Rejects(Wgsl.InMain("continue;"), "InvalidControlFlow");
        Wgsl.Rejects(Wgsl.InMain("let x = 1i; switch x { default { continue; } }"), "InvalidControlFlow");
        Wgsl.Rejects(Wgsl.InMain("if true { break; }"), "InvalidControlFlow");
    }

    [Case]
    public static void A_continuing_block_has_its_own_restrictions()
    {
        Wgsl.Accepts(Wgsl.InMain("var i = 0; loop { if i > 3 { break; } continuing { i++; break if i > 5; } }"));
        Wgsl.Accepts(Wgsl.InMain("loop { let a = 1; continuing { _ = a; break if true; } }"));
        Wgsl.Rejects(Wgsl.InMain("loop { break; continuing { break; } }"), "InvalidControlFlow");
        Wgsl.Rejects(Wgsl.InMain("loop { break; continuing { continue; } }"), "InvalidControlFlow");
        Wgsl.Rejects(Wgsl.InMain("loop { break; continuing { return; } }"), "InvalidControlFlow");
        Wgsl.Rejects(Wgsl.InMain("loop { break; continuing { break if 1; } }"), "TypeMismatch");
        Wgsl.Rejects(Wgsl.InMain("break if true;"), "InvalidControlFlow");
    }

    [Case]
    public static void For_and_while_loops_scope_their_variables()
    {
        Wgsl.Accepts(Wgsl.InMain("for (var i = 0; i < 4; i++) { _ = i; } for (var i = 0u; i < 2u; i += 1u) { }"));
        Wgsl.Accepts(Wgsl.InMain("for (;;) { break; } var n = 3; while n > 0 { n--; }"));
        Wgsl.Rejects(Wgsl.InMain("for (var i = 0; i < 4; i++) { } _ = i;"), "UndefinedName");
        Wgsl.Rejects(Wgsl.InMain("for (var i = 0; 1; i++) { }"), "TypeMismatch");
        Wgsl.Rejects(Wgsl.InMain("while 1.0 { }"), "TypeMismatch");
        Wgsl.Accepts(Wgsl.InMain("for (var i = 0; i < 4; i++) { if i == 2 { continue; } }"));
    }

    [Case]
    public static void A_function_returns_a_value_on_every_path()
    {
        Wgsl.Accepts("fn f() -> i32 { return 1; }" + Wgsl.InMain(""));
        Wgsl.Accepts("fn f(x: bool) -> i32 { if x { return 1; } else { return 2; } }" + Wgsl.InMain(""));
        Wgsl.Accepts("fn f() -> i32 { loop { } }" + Wgsl.InMain(""));
        Wgsl.Accepts("fn f() -> i32 { for (;;) { } }" + Wgsl.InMain(""));
        Wgsl.Accepts("fn f(x: i32) -> i32 { switch x { case 1 { return 1; } default { return 2; } } }" + Wgsl.InMain(""));
        Wgsl.Rejects("fn f() -> i32 { }" + Wgsl.InMain(""), "MissingReturn");
        Wgsl.Rejects("fn f(x: bool) -> i32 { if x { return 1; } }" + Wgsl.InMain(""), "MissingReturn");
        Wgsl.Rejects("fn f(x: bool) -> i32 { while x { return 1; } }" + Wgsl.InMain(""), "MissingReturn");
        Wgsl.Rejects("fn f() -> i32 { loop { break; } }" + Wgsl.InMain(""), "MissingReturn");
        Wgsl.Rejects("fn f(x: i32) -> i32 { switch x { case 1 { return 1; } default { } } }" + Wgsl.InMain(""), "MissingReturn");
    }

    [Case]
    public static void Return_values_must_match_the_return_type()
    {
        Wgsl.Accepts("fn f() -> f32 { return 1; }" + Wgsl.InMain(""));
        Wgsl.Rejects("fn f() -> f32 { return 1i; }" + Wgsl.InMain(""), "TypeMismatch");
        Wgsl.Rejects("fn f() -> f32 { return; }" + Wgsl.InMain(""), "TypeMismatch");
        Wgsl.Rejects("fn f() { return 1; }" + Wgsl.InMain(""), "TypeMismatch");
    }

    [Case]
    public static void A_discarded_call_result_is_rejected_only_for_must_use_functions()
    {
        var module = "fn plain() -> i32 { return 1; }\n@must_use fn kept() -> i32 { return 1; }\nvar<workgroup> counter: atomic<u32>;";
        Wgsl.Accepts(Wgsl.InMain("plain(); _ = kept();", module));
        Wgsl.Rejects(Wgsl.InMain("kept();", module), "UnusedResult");
        Wgsl.Rejects(Wgsl.InMain("max(1, 2);"), "UnusedResult");
        Wgsl.Accepts(Wgsl.InMain("atomicAdd(&counter, 1u); workgroupBarrier();", module));
        Wgsl.Rejects("@must_use fn f() { }" + Wgsl.InMain(""), "InvalidAttribute");
    }

    [Case]
    public static void Only_a_diagnostic_attribute_applies_to_a_statement()
    {
        Wgsl.Accepts(Wgsl.InMain("@diagnostic(off, derivative_uniformity) if true { }"));
        Wgsl.Rejects(Wgsl.InMain("@location(0) if true { }"), "InvalidAttribute");
    }

    [Case]
    public static void Constant_assertions_inside_functions_are_evaluated()
    {
        Wgsl.Accepts(Wgsl.InMain("const_assert 1 < 2;"));
        Wgsl.Rejects(Wgsl.InMain("const_assert 1 > 2;"), "ConstAssertFailed");
        Wgsl.Rejects(Wgsl.InMain("var a = 1; const_assert a == 1;"), "NotConstant");
    }

    [Case]
    public static void Discard_is_a_fragment_stage_operation()
    {
        Wgsl.Accepts("@fragment fn main() { discard; }");
        Wgsl.Rejects(Wgsl.InMain("discard;"), "StageMismatch");
        Wgsl.Rejects("fn helper() { discard; }\n@vertex fn main() -> @builtin(position) vec4f { helper(); return vec4f(); }", "StageMismatch");
        Wgsl.Accepts("fn unused() { discard; }" + Wgsl.InMain(""));
    }

    [Case]
    public static void Functions_cannot_recurse()
    {
        Wgsl.Rejects("fn f() { f(); }" + Wgsl.InMain(""), "CyclicDeclaration");
        Wgsl.Rejects("fn a() { b(); }\nfn b() { a(); }" + Wgsl.InMain(""), "CyclicDeclaration");
        Wgsl.Accepts("fn a() { b(); }\nfn b() { }" + Wgsl.InMain("a();"));
    }

    [Case]
    public static void A_swizzle_of_a_vector_variable_can_be_assigned_when_its_components_differ()
    {
        Wgsl.Accepts(Wgsl.InMain("var v = vec3f(); v.zy = vec2f(1.0, 2.0); v.xz += vec2f(1.0);"));
        Wgsl.Rejects(Wgsl.InMain("var v = vec3f(); v.xx = vec2f();"), "InvalidAssignmentTarget");
        Wgsl.Rejects(Wgsl.InMain("let v = vec3f(); v.xy = vec2f();"), "InvalidAssignmentTarget");
        Wgsl.Rejects(Wgsl.InMain("var v = vec3f(); v.xy = vec3f();"), "TypeMismatch");
    }

    [Case]
    public static void A_module_scope_var_takes_its_type_from_the_initializer()
    {
        Wgsl.Accepts("var<private> a = 2.0;\nvar<private> b = array(1, 2, 3);\nfn f() -> f32 { return a + f32(b[0]); }");
        Wgsl.Rejects("var<private> a;", "InvalidType");
        Wgsl.Rejects("var<workgroup> a = 1;", "InvalidAddressSpace");
    }

}
