using System.Linq;
using DotNetGE.Shaders.Compiler;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Shaders.Compiler.Cases;

/// <summary>Slice 1: the front-end seam. WGSL text in, an accept or reject verdict with stable named, located diagnostics out.</summary>
public static class SyntaxCases
{
    [Case]
    public static void An_empty_module_is_accepted() => Wgsl.Accepts(string.Empty);

    [Case]
    public static void A_minimal_compute_entry_point_is_accepted_and_lowered_to_the_IR()
    {
        var result = Wgsl.Accepts("@compute @workgroup_size(1) fn main() {}");
        var entry = result.Module!.EntryPoints.Single();
        Assert.Equal("main", entry.Name);
        Assert.Equal(ShaderStage.Compute, entry.Stage);
        Assert.SequenceEqual([1, 1, 1], entry.WorkgroupSize!);
    }

    [Case]
    public static void Comments_and_whitespace_are_skipped_including_nested_block_comments()
    {
        Wgsl.Accepts("// line\n/* a /* nested */ still comment */ @compute @workgroup_size(1) fn main() {} // end");
    }

    [Case]
    public static void An_unterminated_block_comment_is_rejected()
    {
        Wgsl.Rejects("/* never closed", "UnterminatedComment");
    }

    [Case]
    public static void A_character_outside_the_grammar_is_rejected()
    {
        Wgsl.Rejects("fn f() { # }", "UnexpectedCharacter");
    }

    [Case]
    public static void A_missing_semicolon_names_the_expected_token()
    {
        var result = Wgsl.Rejects(Wgsl.InMain("let x = 1"), "ExpectedToken");
        var diagnostic = result.Diagnostics.First(d => d.Name == "ExpectedToken");
        Assert.True(diagnostic.Message.Contains("';'"), diagnostic.Message);
    }

    [Case]
    public static void Diagnostics_carry_a_one_based_line_and_column_and_a_fix_hint()
    {
        var result = Wgsl.Rejects("\n\n   fn f() { let = 1; }", "ExpectedIdentifier");
        var diagnostic = result.Diagnostics.First(d => d.Name == "ExpectedIdentifier");
        Assert.Equal(3, diagnostic.Span.Line);
        Assert.Equal(17, diagnostic.Span.Column);
        Assert.NotNull(diagnostic.FixHint);
        Assert.True(diagnostic.Code.StartsWith("WGSL", System.StringComparison.Ordinal));
    }

    [Case]
    public static void Template_lists_split_the_closing_double_angle_bracket()
    {
        Wgsl.Accepts("var<private> v: array<vec2<f32>, 2>;");
        Wgsl.Accepts("alias A = array<vec3<f32>, 4>;\nalias B = ptr<function, vec2<f32>>;");
    }

    [Case]
    public static void A_less_than_comparison_is_not_mistaken_for_a_template_list()
    {
        Wgsl.Accepts(Wgsl.InMain("var a = 1; var b = 2; var c = 3; let x = a < b; let y = a < b && b > c; let z = (a < b) == (b > c);"));
    }

    [Case]
    public static void The_same_rejection_always_gets_the_same_diagnostic_name_and_code()
    {
        var a = Wgsl.Rejects("fn f() { let a = 1 }", "ExpectedToken").Diagnostics.First(d => d.Name == "ExpectedToken");
        var b = Wgsl.Rejects("fn g() { var b = 2 }", "ExpectedToken").Diagnostics.First(d => d.Name == "ExpectedToken");
        Assert.Equal(a.Code, b.Code);
    }

    [Case]
    public static void Directives_and_every_kind_of_module_scope_declaration_are_accepted()
    {
        Wgsl.Accepts("""
            enable f16;
            requires readonly_and_readwrite_storage_textures;
            diagnostic(off, derivative_uniformity);
            const K = 4;
            const L: i32 = 2;
            override O: f32 = 1.5;
            override P: u32;
            alias Vec = vec3<f32>;
            struct S { @location(0) a: f32, b: vec2<f32>, }
            var<private> p: S;
            @group(0) @binding(1) var<uniform> u: vec4<f32>;
            @group(0) @binding(2) var<storage, read_write> buf: array<u32>;
            const_assert K > 1;
            ;
            fn helper(a: i32, b: f32,) -> f32 { return f32(a) + b; }
            """);
    }

    [Case]
    public static void Every_statement_form_is_accepted()
    {
        Wgsl.Accepts(Wgsl.InMain("""
            let a = 1; const c = 2; var v: i32 = 3; var w = a;
            { v = 4; }
            v += 1; v -= 1; v *= 2; v /= 2; v %= 3; v &= 1; v |= 1; v ^= 1; v <<= 1u; v >>= 1u;
            v++; v--;
            _ = a;
            if v > 1 { v = 0; } else if v > 0 { v = 1; } else { v = 2; }
            switch v { case 1, 2: { v = 3; } case 3 { } default: { } }
            switch v { case 1, default: { } }
            loop { if v > 10 { break; } continuing { v++; break if v > 5; } }
            for (var i = 0; i < 4; i++) { if i == 2 { continue; } }
            for (;;) { break; }
            while v < 10 { v++; }
            const_assert true;
            """));
    }

    [Case]
    public static void Chaining_operators_without_parentheses_is_rejected_where_WGSL_forbids_it()
    {
        Wgsl.Rejects(Wgsl.InMain("let a = 1u; let b = 2u; let c = 3u; let x = a & b | c;"), "MixedBinaryOperators");
        Wgsl.Rejects(Wgsl.InMain("let a = true; let b = false; let c = true; let x = a && b || c;"), "MixedBinaryOperators");
        Wgsl.Rejects(Wgsl.InMain("let a = 1; let b = 2; let c = 3; let x = a < b < c;"), "MixedBinaryOperators");
        Wgsl.Accepts(Wgsl.InMain("let a = 1u; let b = 2u; let c = 3u; let x = a & b & c; let y = (a & b) | c; let z = a << 1u;"));
        Wgsl.Accepts(Wgsl.InMain("let a = true; let b = false; let c = true; let x = a && b && c; let y = (a && b) || c;"));
    }

    [Case]
    public static void Keywords_and_reserved_words_cannot_be_declared_as_names()
    {
        Wgsl.Rejects(Wgsl.InMain("let var = 1;"), "ReservedWordUsed");
        Wgsl.Rejects(Wgsl.InMain("let enum = 1;"), "ReservedWordUsed");
        Wgsl.Rejects("fn switch() {}", "ReservedWordUsed");
    }

    [Case]
    public static void Names_may_not_start_with_two_underscores()
    {
        Wgsl.Rejects(Wgsl.InMain("let __x = 1;"), "InvalidIdentifier");
    }

    [Case]
    public static void Unicode_identifiers_are_accepted()
    {
        Wgsl.Accepts(Wgsl.InMain("let π = 3.14159; let Δx = π;"));
    }

    [Case]
    public static void Missing_pieces_are_reported_by_what_was_expected()
    {
        Wgsl.Rejects(Wgsl.InMain("var x: i32 = ;"), "ExpectedExpression");
        Wgsl.Rejects(Wgsl.InMain("let x: = 1;"), "ExpectedType");
        Wgsl.Rejects("1;", "ExpectedDeclaration");
        Wgsl.Rejects(Wgsl.InMain(")"), "ExpectedStatement");
        Wgsl.Rejects("@banana fn f() {}", "UnknownAttribute");
    }

    [Case]
    public static void Malformed_numeric_literals_are_rejected_and_valid_forms_accepted()
    {
        Wgsl.Rejects(Wgsl.InMain("let x = 0x;"), "InvalidNumericLiteral");
        Wgsl.Rejects(Wgsl.InMain("let x = 01;"), "InvalidNumericLiteral");
        Wgsl.Rejects(Wgsl.InMain("let x = 1.5u;"), "InvalidNumericLiteral");
        Wgsl.Accepts("enable f16;\n" + Wgsl.InMain("let a = 0x1F; let b = 0xFFu; let c = 1e3; let d = .5; let e = 1.; let f = 2.5h; let g = 0x1.8p1; let h = 1f; let i = 0i;"));
        Wgsl.Rejects(Wgsl.InMain("let f = 2.5h;"), "ExtensionNotEnabled");
    }
}
