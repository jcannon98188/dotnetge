using DotNetGE.Testing.Cases;

namespace DotNetGE.Shaders.Compiler.Cases;

/// <summary>Slice 2: declarations, types, abstract numerics and constant evaluation, observed as accept or reject verdicts.</summary>
public static class TypeCases
{
    [Case]
    public static void Predeclared_types_resolve()
    {
        Wgsl.Accepts("""
            enable f16;
            var<private> a: array<vec4<f32>, 4>;
            var<private> b: mat3x4<f16>;
            var<private> c: vec2<bool>;
            var<private> d: vec3u;
            var<private> e: vec4f;
            var<private> f: mat2x2f;
            var<private> g: vec2<i32>;
            var<workgroup> h: atomic<u32>;
            alias P = ptr<private, f32>;
            """);
    }

    [Case]
    public static void A_structure_name_reused_by_a_later_Shader_is_a_different_type()
    {
        // Both Shaders take the address of a member, which makes a pointer type over the structure; the second must not see the first one's members.
        Wgsl.Accepts("struct S { a: array<i32, 4> }\nfn f() { var v: S; let q = &v.a; }");
        Wgsl.Accepts("struct S { a: i32 }\nfn f() { var v: S; let q = &v.a; var x = -v.a; }");
        Wgsl.Rejects("struct S { z: f32 }\nfn f() { var v: S; let q = &v.a; }", "UnknownMember");
    }

    [Case]
    public static void An_unknown_type_name_is_rejected()
    {
        Wgsl.Rejects("var<private> a: vec3<float>;", "UnknownType");
        Wgsl.Rejects("var<private> a: banana;", "UnknownType");
    }

    [Case]
    public static void An_undeclared_value_name_is_rejected()
    {
        Wgsl.Rejects(Wgsl.InMain("let x = y;"), "UndefinedName");
    }

    [Case]
    public static void A_name_cannot_be_declared_twice_in_one_scope_but_may_shadow_an_outer_one()
    {
        Wgsl.Rejects("const a = 1; const a = 2;", "Redeclaration");
        Wgsl.Rejects(Wgsl.InMain("let a = 1; let a = 2;"), "Redeclaration");
        Wgsl.Rejects("fn f(a: i32, a: i32) {}", "Redeclaration");
        Wgsl.Accepts("const a = 1; fn f() { let a = 2; { let a = 3; _ = a; } _ = a; }");
        Wgsl.Accepts("fn f() {} fn g() { f(); }");
    }

    [Case]
    public static void Module_scope_declarations_may_appear_in_any_order()
    {
        Wgsl.Accepts("fn f() -> i32 { return K; } const K = 3; struct A { b: B } struct B { x: f32 }");
    }

    [Case]
    public static void A_declaration_that_depends_on_itself_is_rejected()
    {
        Wgsl.Rejects("const a = b; const b = a;", "CyclicDeclaration");
        Wgsl.Rejects("struct S { s: S }", "CyclicDeclaration");
        Wgsl.Rejects("fn f() { f(); }", "CyclicDeclaration");
    }

    [Case]
    public static void Initializers_must_match_the_declared_type_after_abstract_conversion()
    {
        Wgsl.Accepts(Wgsl.InMain("let a: f32 = 1; let b: f32 = 1.5; let c: i32 = 1; let d: u32 = 1; let e: f32 = 1e3;"));
        Wgsl.Rejects(Wgsl.InMain("let a: i32 = 1.5;"), "TypeMismatch");
        Wgsl.Rejects(Wgsl.InMain("let a: i32 = 1u;"), "TypeMismatch");
        Wgsl.Rejects(Wgsl.InMain("let a: bool = 1;"), "TypeMismatch");
        Wgsl.Rejects(Wgsl.InMain("var a: f32 = true;"), "TypeMismatch");
    }

    [Case]
    public static void A_concrete_value_does_not_convert_implicitly()
    {
        Wgsl.Rejects(Wgsl.InMain("let a = 1i; let b: f32 = a;"), "TypeMismatch");
        Wgsl.Rejects(Wgsl.InMain("let a = 1u; let b: i32 = a;"), "TypeMismatch");
    }

    [Case]
    public static void Literals_must_fit_the_type_they_take()
    {
        Wgsl.Rejects(Wgsl.InMain("let a = 2147483648;"), "ValueOutOfRange");
        Wgsl.Rejects(Wgsl.InMain("let a = 2147483648i;"), "ValueOutOfRange");
        Wgsl.Rejects(Wgsl.InMain("let a = 4294967296u;"), "ValueOutOfRange");
        Wgsl.Rejects(Wgsl.InMain("let a: u32 = -1;"), "ValueOutOfRange");
        Wgsl.Rejects(Wgsl.InMain("let a = 1e40f;"), "ValueOutOfRange");
        Wgsl.Rejects("const a = 9223372036854775808;", "ValueOutOfRange");
        Wgsl.Accepts(Wgsl.InMain("let a = 2147483647; let b = -2147483648; let c = 4294967295u; let d = 3.4028234e38f;"));
        Wgsl.Accepts("const a = 9223372036854775807; const b = 1e300;");
    }

    [Case]
    public static void Constant_evaluation_that_overflows_or_divides_by_zero_is_rejected()
    {
        Wgsl.Rejects("const a = 2147483647i + 1i;", "ConstantOverflow");
        Wgsl.Rejects("const a = 4294967295u * 2u;", "ConstantOverflow");
        Wgsl.Rejects("const a = 9223372036854775807 + 1;", "ConstantOverflow");
        Wgsl.Rejects("const a = 1 / 0;", "DivisionByZero");
        Wgsl.Rejects("const a = 1i % 0i;", "DivisionByZero");
        Wgsl.Rejects("const a = 3.4e38f * 10.0f;", "ConstantOverflow");
        Wgsl.Accepts("const a = 2147483647i - 1i; const b = 7 / 2; const c = 7 % 4; const d: i32 = -2147483648;");
    }

    [Case]
    public static void Constants_feed_array_sizes_and_constant_assertions()
    {
        Wgsl.Accepts("const N = 2 + 2; var<private> a: array<f32, N>; const_assert N == 4;");
        Wgsl.Rejects("const N = 2 + 2; const_assert N == 5;", "ConstAssertFailed");
        Wgsl.Rejects("var<private> a: array<f32, 0>;", "InvalidArraySize");
        Wgsl.Rejects("var<private> a: array<f32, -1>;", "InvalidArraySize");
        Wgsl.Rejects("var<private> a: array<f32, 2.5>;", "InvalidArraySize");
        Wgsl.Rejects("override n: i32 = 4; var<private> a: array<f32, n>;", "InvalidArraySize");
        Wgsl.Accepts("override n: i32 = 4; var<workgroup> a: array<f32, n>;");
        Wgsl.Rejects("var<private> a: array<f32, 4, 4>;", "InvalidTemplateList");
    }

    [Case]
    public static void Constants_must_be_constant_expressions()
    {
        Wgsl.Rejects("var<private> v: i32; const c = v;", "NotConstant");
        Wgsl.Rejects(Wgsl.InMain("var v = 1; const c = v + 1;"), "NotConstant");
        Wgsl.Rejects(Wgsl.InMain("let l = 1; const c = l;"), "NotConstant");
        Wgsl.Accepts(Wgsl.InMain("const a = 1; const b = a + 2; let c = b;"));
    }

    [Case]
    public static void Binary_operators_require_matching_operand_types()
    {
        Wgsl.Accepts(Wgsl.InMain("let a = 1i; let b = 2i; let c = a + b; let d = a * b - a / b % b; let e = 1.5f + 2; let f = 2 * 3.5;"));
        Wgsl.Rejects(Wgsl.InMain("let a = 1i + 1u;"), "InvalidOperandTypes");
        Wgsl.Rejects(Wgsl.InMain("let a = 1i; let b = 1.0f; let c = a + b;"), "InvalidOperandTypes");
        Wgsl.Rejects(Wgsl.InMain("let a = true + true;"), "InvalidOperandTypes");
        Wgsl.Rejects(Wgsl.InMain("let a = 1 && true;"), "InvalidOperandTypes");
        Wgsl.Rejects(Wgsl.InMain("let a = ~1.0f;"), "InvalidOperandTypes");
        Wgsl.Accepts(Wgsl.InMain("let a = 5.5f % 2.0f; let b = 7i % 4i;"));
    }

    [Case]
    public static void Vector_and_matrix_arithmetic_follows_the_dimension_rules()
    {
        var module = "var<private> m: mat3x2<f32>; var<private> u: vec3<f32>; var<private> w: vec2<f32>;";
        Wgsl.Accepts(Wgsl.InMain("let a: vec2<f32> = m * u; let b: vec3<f32> = w * m; let c: mat3x2<f32> = m * 2.0; let d: vec3<f32> = u * 2.0;", module));
        Wgsl.Rejects(Wgsl.InMain("let a: vec3<f32> = m * u;", module), "TypeMismatch");
        Wgsl.Rejects(Wgsl.InMain("let a = m * w;", module), "InvalidOperandTypes");
        Wgsl.Rejects(Wgsl.InMain("let a = u + w;", module), "InvalidOperandTypes");
        Wgsl.Accepts(Wgsl.InMain("let a = m + m; let b = m * mat2x3<f32>(); let c: mat2x2<f32> = m * mat2x3<f32>();", module));
    }

    [Case]
    public static void Comparison_yields_bool_and_conditions_must_be_bool()
    {
        Wgsl.Accepts(Wgsl.InMain("let a: bool = 1 < 2; let b: vec2<bool> = vec2<f32>(1, 2) == vec2<f32>(1, 3); if a { }"));
        Wgsl.Rejects(Wgsl.InMain("if 1 { }"), "TypeMismatch");
        Wgsl.Accepts(Wgsl.InMain("let a = 1 < 2.0f;"));
        Wgsl.Rejects(Wgsl.InMain("let a = 1i < 2.0f;"), "InvalidOperandTypes");
        Wgsl.Rejects(Wgsl.InMain("let a = 1i < 2u;"), "InvalidOperandTypes");
        Wgsl.Rejects(Wgsl.InMain("let a = true < false;"), "InvalidOperandTypes");
    }

    [Case]
    public static void Swizzles_and_member_access_are_checked()
    {
        var module = "struct S { a: f32, b: vec3<f32> } var<private> s: S; var<private> v: vec2<f32>;";
        Wgsl.Accepts(Wgsl.InMain("let a = s.a; let b = s.b.zyx; let c = v.xxyy; let d: vec4<f32> = v.rgrg; let e = v.x + s.b.z;", module));
        Wgsl.Rejects(Wgsl.InMain("let a = v.z;", module), "InvalidSwizzle");
        Wgsl.Rejects(Wgsl.InMain("let a = v.xr;", module), "InvalidSwizzle");
        Wgsl.Rejects(Wgsl.InMain("let a = v.xxxxx;", module), "InvalidSwizzle");
        Wgsl.Rejects(Wgsl.InMain("let a = s.nope;", module), "UnknownMember");
        Wgsl.Rejects(Wgsl.InMain("let a = 1.0f; let b = a.x;", module), "UnknownMember");
    }

    [Case]
    public static void Indexing_checks_the_index_type_and_constant_bounds()
    {
        var module = "var<private> a: array<f32, 4>; var<private> v: vec3<f32>; var<private> m: mat2x3<f32>;";
        Wgsl.Accepts(Wgsl.InMain("let i = 2u; let x = a[i]; let y = a[1]; let z = v[2]; let w = m[1][2]; let q = m[1]; let r: vec3<f32> = q;", module));
        Wgsl.Rejects(Wgsl.InMain("let x = a[4];", module), "IndexOutOfBounds");
        Wgsl.Rejects(Wgsl.InMain("let x = v[3];", module), "IndexOutOfBounds");
        Wgsl.Rejects(Wgsl.InMain("let x = m[2];", module), "IndexOutOfBounds");
        Wgsl.Rejects(Wgsl.InMain("let x = a[1.0];", module), "TypeMismatch");
        Wgsl.Rejects(Wgsl.InMain("let x = a[-1];", module), "IndexOutOfBounds");
        Wgsl.Rejects(Wgsl.InMain("let x = 1.0f; let y = x[0];", module), "NotIndexable");
    }

    [Case]
    public static void Constructors_check_their_arguments()
    {
        Wgsl.Accepts(Wgsl.InMain("""
            let a = vec3<f32>(1, 2, 3); let b = vec3(1.0, vec2(2.0, 3.0)); let c = vec4<f32>(a, 1); let d = vec2<f32>(1);
            let e = mat2x2<f32>(1, 2, 3, 4); let f = mat2x2<f32>(vec2<f32>(1, 2), vec2<f32>(3, 4)); let g = array<i32, 2>(1, 2); let h = array(1, 2, 3);
            let i = vec3<f32>(); let j = i32(); let k = bool(); let l = f32(1u); let m = u32(2.0f); let n = bool(3); let o = vec3<u32>(a);
            """));
        Wgsl.Rejects(Wgsl.InMain("let a = vec3<f32>(1, 2);"), "InvalidConstructor");
        Wgsl.Rejects(Wgsl.InMain("let a = vec3<f32>(1, 2, 3, 4);"), "InvalidConstructor");
        Wgsl.Rejects(Wgsl.InMain("let a = mat2x2<f32>(1, 2, 3);"), "InvalidConstructor");
        Wgsl.Rejects(Wgsl.InMain("let a = array<i32, 2>(1, 2, 3);"), "InvalidConstructor");
        Wgsl.Rejects(Wgsl.InMain("let a = i32(vec2<i32>());"), "InvalidConstructor");
        Wgsl.Rejects(Wgsl.InMain("let a = vec2<f32>(1u, 2i);"), "InvalidConstructor");
        Wgsl.Rejects(Wgsl.InMain("let a = array(1, 2.5, true);"), "InvalidConstructor");
    }

    [Case]
    public static void Struct_values_are_built_with_their_constructor()
    {
        var module = "struct S { a: f32, b: vec2<i32> }";
        Wgsl.Accepts(Wgsl.InMain("let s = S(1, vec2<i32>(2, 3)); let t = S(); let f: f32 = s.a;", module));
        Wgsl.Rejects(Wgsl.InMain("let s = S(1);", module), "InvalidConstructor");
        Wgsl.Rejects(Wgsl.InMain("let s = S(vec2<i32>(), 1.0);", module), "InvalidConstructor");
    }

    [Case]
    public static void Unary_operators_check_their_operand()
    {
        Wgsl.Accepts(Wgsl.InMain("let a = -1; let b = !true; let c = ~1u; let d = -vec2<f32>(1, 2); let e = !vec2<bool>(true, false);"));
        Wgsl.Rejects(Wgsl.InMain("let a = -1u;"), "InvalidOperandTypes");
        Wgsl.Rejects(Wgsl.InMain("let a = !1;"), "InvalidOperandTypes");
        Wgsl.Rejects(Wgsl.InMain("let a = ~1.0f;"), "InvalidOperandTypes");
        Wgsl.Rejects(Wgsl.InMain("let a = -true;"), "InvalidOperandTypes");
    }

    [Case]
    public static void Shifts_take_an_unsigned_amount_and_stay_in_range()
    {
        Wgsl.Accepts(Wgsl.InMain("let a = 1u << 2u; let b = 1i >> 3u; let c = vec2<u32>(1) << vec2<u32>(2); let d = 1 << 2u;"));
        Wgsl.Rejects(Wgsl.InMain("let a = 1u << 2i;"), "InvalidOperandTypes");
        Wgsl.Rejects(Wgsl.InMain("let a = 1.0f << 2u;"), "InvalidOperandTypes");
        Wgsl.Rejects("const a = 1u << 32u;", "ShiftOutOfRange");
        Wgsl.Rejects("const a = 1i << 33u;", "ShiftOutOfRange");
        Wgsl.Accepts("const a = 1u << 31u; const b = -1i << 31u; const c = 1i << 30u;");
    }

    [Case]
    public static void A_left_shift_must_keep_the_mathematical_result_inside_the_type()
    {
        // Tint's verdicts: the shifted value must fit, so bits may not be lost.
        Wgsl.Rejects("const a = 1i << 31u;", "ConstantOverflow");
        Wgsl.Rejects("const a = 3u << 31u;", "ConstantOverflow");
        Wgsl.Rejects("const a = -2i << 31u;", "ConstantOverflow");
        Wgsl.Rejects("const a = 1073741824i << 1u;", "ConstantOverflow");
        Wgsl.Rejects("const a = 0x80000000u << 1u;", "ConstantOverflow");
    }

    [Case]
    public static void Type_conversion_in_a_constant_context_keeps_the_value_representable()
    {
        Wgsl.Rejects("const a = u32(-1);", "ValueOutOfRange");
        Wgsl.Rejects("const a = i32(3000000000);", "ValueOutOfRange");
        Wgsl.Rejects("const a = f32(1e39);", "ValueOutOfRange");
        Wgsl.Accepts("const a = u32(1.5); const b = i32(-2.7); const c = f32(16777217); const d = bool(0.0);");
    }
}
