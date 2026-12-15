using DotNetGE.Testing.Cases;

namespace DotNetGE.Shaders.Compiler.Cases;

/// <summary>Where attributes, diagnostic controls and shadowed names are allowed. The expected verdicts are what Tint answers for the same programs.</summary>
public static class AttributeCases
{
    [Case]
    public static void A_diagnostic_rule_cannot_get_two_severities_from_directives()
    {
        Wgsl.Accepts("diagnostic(off, derivative_uniformity);\ndiagnostic(off, derivative_uniformity);");
        Wgsl.Accepts("diagnostic(off, derivative_uniformity);\ndiagnostic(warning, chromium.unreachable_code);");
        Wgsl.Rejects("diagnostic(off, derivative_uniformity);\ndiagnostic(warning, derivative_uniformity);", "InvalidAttribute");
    }

    [Case]
    public static void A_diagnostic_rule_may_appear_once_per_attribute_location()
    {
        Wgsl.Accepts("fn f() { @diagnostic(off, derivative_uniformity) @diagnostic(off, chromium.unreachable_code) while true { break; } }");
        Wgsl.Accepts("fn f() { @diagnostic(off, derivative_uniformity) { @diagnostic(error, derivative_uniformity) { } } }");
        Wgsl.Rejects("fn f() { @diagnostic(off, derivative_uniformity) @diagnostic(off, derivative_uniformity) while true { break; } }", "InvalidAttribute");
        Wgsl.Rejects("fn f() { @diagnostic(off, derivative_uniformity) @diagnostic(error, derivative_uniformity) if true { } }", "InvalidAttribute");
        Wgsl.Rejects("fn f() { while true @diagnostic(error, derivative_uniformity) @diagnostic(error, derivative_uniformity) { break; } }", "InvalidAttribute");
        Wgsl.Rejects("@diagnostic(off, derivative_uniformity) @diagnostic(off, derivative_uniformity) fn f() { }", "InvalidAttribute");
    }

    [Case]
    public static void A_declaration_named_like_an_access_mode_hides_it_in_template_lists()
    {
        Wgsl.Accepts("var<private> read : i32;\n@group(0) @binding(0) var<storage> a: i32;");
        Wgsl.Rejects("var<private> read : i32;\n@group(0) @binding(0) var<storage, read> a: i32;", "InvalidAccessMode");
        Wgsl.Rejects("var<private> read_write : i32;\n@group(0) @binding(0) var<storage, read_write> a: i32;", "InvalidAccessMode");
        Wgsl.Rejects("var<private> storage : i32;\n@group(0) @binding(0) var<storage> a: i32;", "InvalidAddressSpace");
        Wgsl.Rejects("const write = 1;\n@group(0) @binding(0) var t : texture_storage_2d<rgba8unorm, write>;", "InvalidAccessMode");
    }

    [Case]
    public static void Invariant_belongs_on_a_position_member_even_outside_entry_point_interfaces()
    {
        Wgsl.Accepts("struct S { @invariant @builtin(position) a : vec4f }");
        Wgsl.Rejects("struct S { @invariant a : vec4f }", "InvalidAttribute");
    }

    [Case]
    public static void Structure_and_alias_declarations_take_no_attributes()
    {
        Wgsl.Rejects("@size(4) struct S { a: f32 }", "InvalidAttribute");
        Wgsl.Rejects("@align(4) struct S { a: f32 }", "InvalidAttribute");
        Wgsl.Rejects("@size(4) alias A = f32;", "InvalidAttribute");
        Wgsl.Accepts("struct S { @size(8) a: f32 }");
    }

    [Case]
    public static void A_vertex_entry_point_cannot_reach_read_write_storage()
    {
        const string vertexWrite = "@group(0) @binding(0) var<storage, read_write> a : u32;\n@vertex fn main() -> @builtin(position) vec4f { a = 1u; return vec4f(); }";
        const string vertexRead = "@group(0) @binding(0) var<storage, read> a : u32;\n@vertex fn main() -> @builtin(position) vec4f { _ = a; return vec4f(); }";
        const string fragmentWrite = "@group(0) @binding(0) var<storage, read_write> a : u32;\n@fragment fn main() { a = 1u; }";
        Wgsl.Rejects(vertexWrite, "StageMismatch");
        Wgsl.Accepts(vertexRead);
        Wgsl.Accepts(fragmentWrite);
    }
}
