using System.Linq;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Shaders.Compiler.Cases;

/// <summary>Entry points, their inputs and outputs, resource bindings and overrides (WGSL sections 13 and 16).</summary>
public static class EntryPointCases
{
    [Case]
    public static void A_compute_entry_point_needs_a_workgroup_size()
    {
        Wgsl.Accepts("@compute @workgroup_size(8, 4, 2) fn main() { }");
        Wgsl.Rejects("@compute fn main() { }", "InvalidEntryPoint");
        Wgsl.Rejects("@fragment @workgroup_size(1) fn main() { }", "InvalidEntryPoint");
        Wgsl.Rejects("@workgroup_size(1) fn helper() { }", "InvalidEntryPoint");
        Wgsl.Rejects("@compute @workgroup_size(0) fn main() { }", "InvalidAttribute");
        Wgsl.Rejects("@compute @workgroup_size(1, 2, 3, 4) fn main() { }", "InvalidAttribute");
        Wgsl.Rejects("@compute @workgroup_size(1i, 2u) fn main() { }", "TypeMismatch");
        Wgsl.Rejects("@compute @workgroup_size(1.0) fn main() { }", "TypeMismatch");
        Wgsl.Rejects("@vertex @fragment fn main() { }", "InvalidEntryPoint");
    }

    [Case]
    public static void The_workgroup_size_is_recorded_with_zero_for_an_override()
    {
        var module = Wgsl.Accepts("override n: u32 = 4; @compute @workgroup_size(8, n) fn main() { }").Module!;
        var entry = module.EntryPoints.Single();
        Assert.Equal("main", entry.Name);
        Assert.Equal(ShaderStage.Compute, entry.Stage);
        Assert.SequenceEqual(new[] { 8, 0, 1 }, entry.WorkgroupSize!);
        var fixedSize = Wgsl.Accepts("const k = 16; @compute @workgroup_size(k) fn main() { }").Module!.EntryPoints.Single();
        Assert.SequenceEqual(new[] { 16, 1, 1 }, fixedSize.WorkgroupSize!);
    }

    [Case]
    public static void Entry_points_are_listed_in_declaration_order_and_cannot_be_called()
    {
        var module = Wgsl.Accepts("@vertex fn vs() -> @builtin(position) vec4f { return vec4f(); }\n@fragment fn fs() { }").Module!;
        Assert.SequenceEqual(new[] { "vs", "fs" }, module.EntryPoints.Select(e => e.Name).ToArray());
        Assert.Equal(ShaderStage.Vertex, module.EntryPoints[0].Stage);
        Assert.Equal(ShaderStage.Fragment, module.EntryPoints[1].Stage);
        Wgsl.Rejects("@fragment fn fs() { }\nfn other() { fs(); }" + Wgsl.InMain(""), "InvalidEntryPoint");
    }

    [Case]
    public static void A_vertex_entry_point_outputs_a_position()
    {
        Wgsl.Accepts("@vertex fn main() -> @builtin(position) vec4f { return vec4f(); }");
        Wgsl.Accepts("struct Out { @builtin(position) p: vec4f, @location(0) c: vec3f }\n@vertex fn main() -> Out { return Out(); }");
        Wgsl.Rejects("@vertex fn main() { }", "InvalidEntryPoint");
        Wgsl.Rejects("@vertex fn main() -> @location(0) vec4f { return vec4f(); }", "InvalidEntryPoint");
        Wgsl.Rejects("@vertex fn main() -> @builtin(position) vec3f { return vec3f(); }", "InvalidBuiltinIO");
    }

    [Case]
    public static void A_compute_entry_point_returns_nothing()
    {
        Wgsl.Rejects("@compute @workgroup_size(1) fn main() -> @location(0) f32 { return 0.0; }", "InvalidEntryPoint");
    }

    [Case]
    public static void Every_input_and_output_is_a_location_or_a_builtin()
    {
        Wgsl.Accepts("@fragment fn main(@location(0) a: vec4f, @builtin(front_facing) f: bool) -> @location(0) vec4f { return a; }");
        Wgsl.Rejects("@fragment fn main(a: vec4f) { }", "InvalidEntryPoint");
        Wgsl.Rejects("@fragment fn main(@location(0) @builtin(front_facing) a: bool) { }", "InvalidEntryPoint");
        Wgsl.Rejects("@fragment fn main() -> vec4f { return vec4f(); }", "InvalidEntryPoint");
        Wgsl.Rejects("fn helper(@location(0) a: f32) { }" + Wgsl.InMain(""), "InvalidAttribute");
    }

    [Case]
    public static void Built_in_values_have_a_fixed_stage_direction_and_type()
    {
        Wgsl.Accepts("@vertex fn main(@builtin(vertex_index) v: u32, @builtin(instance_index) i: u32) -> @builtin(position) vec4f { return vec4f(); }");
        Wgsl.Rejects("@vertex fn main(@builtin(vertex_index) v: i32) -> @builtin(position) vec4f { return vec4f(); }", "InvalidBuiltinIO");
        Wgsl.Rejects("@fragment fn main(@builtin(vertex_index) v: u32) { }", "InvalidBuiltinIO");
        Wgsl.Rejects("@fragment fn main() -> @builtin(front_facing) bool { return true; }", "InvalidBuiltinIO");
        Wgsl.Rejects("@vertex fn main(@builtin(no_such_builtin) v: u32) -> @builtin(position) vec4f { return vec4f(); }", "InvalidBuiltinIO");
        Wgsl.Accepts("@fragment fn main() -> @builtin(frag_depth) f32 { return 0.5; }");
        Wgsl.Rejects("@fragment fn main(@builtin(position) a: vec4f, @builtin(position) b: vec4f) { }", "InvalidBuiltinIO");
        Wgsl.Accepts("@compute @workgroup_size(1) fn main(@builtin(global_invocation_id) g: vec3u, @builtin(local_invocation_index) l: u32, @builtin(workgroup_id) w: vec3<u32>, @builtin(num_workgroups) n: vec3u, @builtin(local_invocation_id) li: vec3u) { }");
        Wgsl.Rejects("@compute @workgroup_size(1) fn main(@builtin(global_invocation_id) g: vec3i) { }", "InvalidBuiltinIO");
    }

    [Case]
    public static void User_locations_are_unique_numeric_and_interpolated_correctly()
    {
        Wgsl.Rejects("@fragment fn main(@location(0) a: f32, @location(0) b: f32) { }", "InvalidLocation");
        Wgsl.Rejects("@fragment fn main(@location(0) a: bool) { }", "InvalidLocation");
        Wgsl.Rejects("@compute @workgroup_size(1) fn main(@location(0) a: f32) { }", "InvalidLocation");
        Wgsl.Rejects("@fragment fn main(@location(0) a: i32) { }", "InvalidInterpolation");
        Wgsl.Accepts("@fragment fn main(@location(0) @interpolate(flat) a: i32) { }");
        Wgsl.Accepts("@fragment fn main(@location(0) @interpolate(perspective, centroid) a: vec2f, @location(1) @interpolate(linear, sample) b: f32, @location(2) @interpolate(flat, either) c: u32) { }");
        Wgsl.Rejects("@fragment fn main(@location(0) @interpolate(flat, center) a: f32) { }", "InvalidInterpolation");
        Wgsl.Rejects("@fragment fn main(@location(0) @interpolate(linear, first) a: f32) { }", "InvalidInterpolation");
        Wgsl.Rejects("@fragment fn main(@location(0) @interpolate(bilinear) a: f32) { }", "InvalidInterpolation");
        Wgsl.Rejects("@fragment fn main(@builtin(front_facing) @interpolate(flat) a: bool) { }", "InvalidInterpolation");
        Wgsl.Accepts("@fragment fn main() -> @location(0) i32 { return 0; }");
    }

    [Case]
    public static void Invariant_applies_to_the_position_only()
    {
        Wgsl.Accepts("@vertex fn main() -> @builtin(position) @invariant vec4f { return vec4f(); }");
        Wgsl.Rejects("@fragment fn main(@location(0) @invariant a: f32) { }", "InvalidAttribute");
    }

    [Case]
    public static void Structure_interfaces_are_flattened_into_the_entry_point()
    {
        var module = Wgsl.Accepts(
            "struct In { @location(0) uv: vec2f, @builtin(position) pos: vec4f }\n" +
            "struct Out { @location(0) color: vec4f, @builtin(frag_depth) depth: f32 }\n" +
            "@fragment fn main(input: In, @builtin(front_facing) facing: bool) -> Out { return Out(); }").Module!;
        var entry = module.EntryPoints.Single();
        Assert.SequenceEqual(new[] { "uv", "pos", "facing" }, entry.Inputs.Select(i => i.Name).ToArray());
        Assert.Equal(0, entry.Inputs[0].Location);
        Assert.Equal("position", entry.Inputs[1].Builtin);
        Assert.SequenceEqual(new[] { "color", "depth" }, entry.Outputs.Select(o => o.Name).ToArray());
        Assert.Equal("frag_depth", entry.Outputs[1].Builtin);
        Wgsl.Rejects("struct In { a: f32 }\n@fragment fn main(i: In) { }", "InvalidEntryPoint");
        Wgsl.Rejects("struct In { @location(0) a: f32 }\n@fragment fn main(@location(1) i: In) { }", "InvalidAttribute");
    }

    [Case]
    public static void Overrides_with_the_same_id_are_rejected()
    {
        Wgsl.Accepts("@id(0) override a: f32 = 1.0; @id(1) override b: f32 = 2.0; override c: u32;");
        Wgsl.Rejects("@id(7) override a: f32 = 1.0; @id(7) override b: i32 = 2;", "DuplicateOverrideId");
        Wgsl.Rejects("@id(-1) override a: f32 = 1.0;", "InvalidAttribute");
        Wgsl.Rejects("@id(70000) override a: f32 = 1.0;", "InvalidAttribute");
    }

    [Case]
    public static void Resource_variables_need_a_group_and_binding()
    {
        Wgsl.Accepts("@group(0) @binding(0) var<uniform> u: vec4f;" + Wgsl.InMain("_ = u;"));
        Wgsl.Rejects("@group(0) var<uniform> u: vec4f;", "MissingBinding");
        Wgsl.Rejects("@binding(0) var<storage> u: array<f32>;", "MissingBinding");
        Wgsl.Rejects("@group(0) @binding(0) var<private> p: f32;", "InvalidAttribute");
    }

    [Case]
    public static void Two_resources_used_by_one_entry_point_cannot_share_a_binding()
    {
        var module = "@group(0) @binding(0) var<uniform> a: vec4f;\n@group(0) @binding(0) var<uniform> b: vec4f;\n@group(0) @binding(1) var<uniform> c: vec4f;";
        Wgsl.Rejects(Wgsl.InMain("_ = a; _ = b;", module), "BindingConflict");
        Wgsl.Accepts(Wgsl.InMain("_ = a; _ = c;", module));
        Wgsl.Accepts(Wgsl.InMain("_ = a;", module));
        Wgsl.Rejects("fn use_b() -> vec4f { return b; }" + Wgsl.InMain("_ = a; _ = use_b();", module), "BindingConflict");
    }

    [Case]
    public static void An_entry_point_lists_the_resources_it_statically_uses()
    {
        var module = Wgsl.Accepts(
            "@group(0) @binding(0) var<uniform> a: vec4f;\n" +
            "@group(0) @binding(1) var<storage, read_write> b: array<f32>;\n" +
            "@group(1) @binding(0) var t: texture_2d<f32>;\n" +
            "var<private> scratch: f32;\n" +
            "fn helper() -> f32 { return b[0]; }\n" +
            "@compute @workgroup_size(1) fn first() { _ = a; scratch = helper(); }\n" +
            "@compute @workgroup_size(1) fn second() { _ = t; }").Module!;
        Assert.SequenceEqual(new[] { "a", "b" }, module.EntryPoints[0].Resources.Select(r => r.Name).OrderBy(n => n).ToArray());
        Assert.SequenceEqual(new[] { "t" }, module.EntryPoints[1].Resources.Select(r => r.Name).ToArray());
        Assert.Equal(1, module.EntryPoints[1].Resources[0].Group);
        Assert.Equal(0, module.EntryPoints[1].Resources[0].Binding);
    }

    [Case]
    public static void Stage_specific_builtins_are_limited_to_their_stage()
    {
        Wgsl.Accepts("@group(0) @binding(0) var t: texture_2d<f32>;\n@group(0) @binding(1) var s: sampler;\n@fragment fn main() -> @location(0) vec4f { return textureSample(t, s, vec2f()); }");
        Wgsl.Rejects("@group(0) @binding(0) var t: texture_2d<f32>;\n@group(0) @binding(1) var s: sampler;\n@vertex fn main() -> @builtin(position) vec4f { return textureSample(t, s, vec2f()); }", "StageMismatch");
        Wgsl.Rejects(Wgsl.InMain("_ = dpdx(1.0);"), "StageMismatch");
        Wgsl.Accepts("@fragment fn main() { _ = dpdx(1.0); }");
        Wgsl.Rejects("@fragment fn main() { workgroupBarrier(); }", "StageMismatch");
        Wgsl.Accepts(Wgsl.InMain("workgroupBarrier(); storageBarrier();"));
    }
}
