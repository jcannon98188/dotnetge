using System.Linq;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Shaders.Compiler.Cases;

/// <summary>Structure layout and the address space constraints on host-shareable memory (WGSL section 14.4).</summary>
public static class LayoutCases
{
    private static StructType Struct(string source, string name) => Wgsl.Accepts(source).Module!.Structs.Single(s => s.Name == name);

    [Case]
    public static void Members_are_laid_out_at_their_natural_alignment()
    {
        var s = Struct("struct S { a: f32, b: vec3f, c: f32 }", "S");
        Assert.SequenceEqual(new[] { 0, 16, 28 }, s.Members.Select(m => m.Offset).ToArray());
        Assert.Equal(16, s.Align);
        Assert.Equal(32, s.Size);

        var mixed = Struct("struct M { a: u32, b: vec2f, c: mat3x3f, d: array<vec2f, 3> }", "M");
        Assert.SequenceEqual(new[] { 0, 8, 16, 64 }, mixed.Members.Select(m => m.Offset).ToArray());
        Assert.Equal(96, mixed.Size);
        Assert.Equal(16, mixed.Align);
    }

    [Case]
    public static void Size_and_align_attributes_change_the_layout()
    {
        var s = Struct("struct S { @size(16) a: f32, @align(16) b: f32, c: f32 }", "S");
        Assert.SequenceEqual(new[] { 0, 16, 20 }, s.Members.Select(m => m.Offset).ToArray());
        Assert.Equal(16, s.Members[0].Size);
        Assert.Equal(32, s.Size);
        Wgsl.Rejects("struct S { @size(2) a: f32 }", "InvalidLayout");
        Wgsl.Rejects("struct S { @align(3) a: f32 }", "InvalidLayout");
        Wgsl.Rejects("struct S { @align(2) a: f32 }", "InvalidLayout");
        Wgsl.Rejects("struct S { @size(8) @size(8) a: f32 }", "InvalidAttribute");
    }

    [Case]
    public static void A_runtime_sized_array_is_last_and_only_in_storage()
    {
        Wgsl.Accepts("struct S { n: u32, data: array<f32> }\n@group(0) @binding(0) var<storage, read_write> s: S;");
        Wgsl.Rejects("struct S { data: array<f32>, n: u32 }", "InvalidStructure");
        Wgsl.Rejects("struct S { n: u32, data: array<f32> }\nvar<private> s: S;", "InvalidType");
        Wgsl.Rejects("struct S { data: array<f32> }\nstruct T { s: S }", "InvalidStructure");
        Wgsl.Rejects("@group(0) @binding(0) var<uniform> u: array<vec4f>;", "InvalidType");
    }

    [Case]
    public static void Uniform_buffers_use_the_standard_layout_of_storage_buffers()
    {
        // uniform_buffer_standard_layout: the 16-byte array stride and structure rounding rules of the original uniform layout no longer apply (Tint agrees).
        Wgsl.Accepts("@group(0) @binding(0) var<uniform> u: array<vec4f, 4>;");
        Wgsl.Accepts("@group(0) @binding(0) var<uniform> u: array<f32, 4>;");
        Wgsl.Accepts("@group(0) @binding(0) var<uniform> u: array<vec2f, 4>;");
        Wgsl.Accepts("requires uniform_buffer_standard_layout;\n@group(0) @binding(0) var<uniform> u: array<f32, 4>;");
        Wgsl.Accepts("@group(0) @binding(0) var<storage> s: array<f32, 4>;");
    }

    [Case]
    public static void Structure_members_in_uniform_buffers_follow_the_natural_layout()
    {
        Wgsl.Accepts("struct Inner { a: f32 }\nstruct Outer { @size(16) inner: Inner, b: f32 }\n@group(0) @binding(0) var<uniform> u: Outer;");
        Wgsl.Accepts("struct Inner { a: f32 }\nstruct Outer { inner: Inner, b: f32 }\n@group(0) @binding(0) var<uniform> u: Outer;");
        Wgsl.Rejects("@group(0) @binding(0) var<uniform> u: array<vec4f>;", "InvalidType");
    }

    [Case]
    public static void Workgroup_and_private_variables_need_suitable_types()
    {
        Wgsl.Accepts("var<workgroup> w: array<f32, 64>;\nvar<workgroup> a: atomic<u32>;\nvar<private> p: array<vec4f, 4>;");
        Wgsl.Rejects("var<workgroup> w: array<f32>;", "InvalidType");
        Wgsl.Rejects("override n: u32 = 4; var<private> p: array<f32, n>;", "InvalidArraySize");
        Wgsl.Accepts("override n: u32 = 4; var<workgroup> p: array<f32, n>;");
        Wgsl.Rejects("var<workgroup> t: texture_2d<f32>;", "InvalidAddressSpace");
        Wgsl.Rejects("var<private> b: array<atomic<u32>, 2>;", "InvalidType");
    }

    [Case]
    public static void Storage_buffers_with_atomics_need_read_write_access()
    {
        Wgsl.Accepts("@group(0) @binding(0) var<storage, read_write> a: atomic<u32>;");
        Wgsl.Rejects("@group(0) @binding(0) var<storage, read> a: atomic<u32>;", "InvalidAccessMode");
        Wgsl.Rejects("@group(0) @binding(0) var<storage> a: array<atomic<u32>, 4>;", "InvalidAccessMode");
    }

    [Case]
    public static void Address_spaces_and_access_modes_are_validated()
    {
        Wgsl.Rejects("@group(0) @binding(0) var<uniform, read> u: vec4f;", "InvalidAccessMode");
        Wgsl.Rejects("var<private, read> p: f32;", "InvalidAccessMode");
        Wgsl.Rejects("var<nowhere> p: f32;", "InvalidAddressSpace");
        Wgsl.Rejects("@group(0) @binding(0) var<handle> t: texture_2d<f32>;", "InvalidAddressSpace");
        Wgsl.Rejects("@group(0) @binding(0) var<uniform> t: texture_2d<f32>;", "InvalidAddressSpace");
        Wgsl.Rejects("@group(0) @binding(0) var<storage, write> s: array<f32>;", "InvalidAccessMode");
    }
}
