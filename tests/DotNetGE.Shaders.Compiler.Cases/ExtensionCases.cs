using DotNetGE.Testing.Cases;

namespace DotNetGE.Shaders.Compiler.Cases;

/// <summary>
/// The WebGPU extensions the compiler knows: subgroups, 64-bit atomic min and max, and the names of extensions and language features. The expected
/// verdicts are what Tint answers for the same programs.
/// </summary>
public static class ExtensionCases
{
    [Case]
    public static void Subgroup_builtins_need_the_subgroups_extension()
    {
        const string body = "_ = subgroupAdd(1u); _ = subgroupBallot(true); _ = subgroupElect(); _ = quadSwapX(1.0f);";
        Wgsl.Accepts("enable subgroups;\n" + Wgsl.InMain(body));
        Wgsl.Rejects(Wgsl.InMain(body), "ExtensionNotEnabled");
    }

    [Case]
    public static void Subgroup_builtins_are_not_available_to_a_vertex_entry_point()
    {
        Wgsl.Accepts("enable subgroups;\n@fragment fn main() { _ = subgroupAny(true); }");
        Wgsl.Rejects("enable subgroups;\n@vertex fn main() -> @builtin(position) vec4f { _ = subgroupAny(true); return vec4f(); }", "StageMismatch");
    }

    [Case]
    public static void Broadcast_ids_must_be_constants_inside_the_subgroup_or_quad()
    {
        const string head = "enable subgroups;\n";
        Wgsl.Accepts(head + Wgsl.InMain("_ = quadBroadcast(0, 3); _ = subgroupBroadcast(0, 127);"));
        Wgsl.Rejects(head + Wgsl.InMain("_ = quadBroadcast(0, 4);"), "ValueOutOfRange");
        Wgsl.Rejects(head + Wgsl.InMain("_ = quadBroadcast(0, -1);"), "ValueOutOfRange");
        Wgsl.Rejects(head + Wgsl.InMain("_ = subgroupBroadcast(0, 128);"), "ValueOutOfRange");
        Wgsl.Rejects(head + Wgsl.InMain("var x = 0u; _ = quadBroadcast(0, x);"), "NotConstant");
        Wgsl.Rejects(head + Wgsl.InMain("var x = 0u; _ = subgroupBroadcast(0, x);"), "NotConstant");
    }

    [Case]
    public static void Shuffle_operands_may_vary_but_a_constant_one_must_stay_inside_the_subgroup()
    {
        const string head = "enable subgroups;\n";
        Wgsl.Accepts(head + Wgsl.InMain("var x = 0u; _ = subgroupShuffle(0, x); _ = subgroupShuffleXor(0, x); _ = subgroupShuffleUp(0, 127u);"));
        Wgsl.Rejects(head + Wgsl.InMain("_ = subgroupShuffleUp(0, 128u);"), "ValueOutOfRange");
        Wgsl.Rejects(head + Wgsl.InMain("_ = subgroupShuffleXor(0, 128u);"), "ValueOutOfRange");
        Wgsl.Rejects(head + Wgsl.InMain("_ = subgroupShuffle(0, -3);"), "ValueOutOfRange");
    }

    [Case]
    public static void A_64_bit_atomic_is_a_vec2_of_u32_that_lives_in_storage_and_only_stores_min_and_max()
    {
        const string head = "enable atomic_vec2u_min_max;\n@group(0) @binding(0) var<storage, read_write> a : atomic<vec2u>;\n";
        Wgsl.Accepts(head + "fn foo() { atomicStoreMax(&a, vec2u(1, 1)); atomicStoreMin(&a, vec2u(1, 1)); }");
        Wgsl.Rejects(head + "fn foo() { atomicStore(&a, vec2u(1, 1)); }", "NoMatchingOverload");
        Wgsl.Rejects(head + "fn foo() { _ = atomicLoad(&a); }", "NoMatchingOverload");
        Wgsl.Rejects(head + "fn foo() { let x = atomicStoreMax(&a, vec2u(1, 1)); }", "TypeMismatch");
        Wgsl.Rejects("@group(0) @binding(0) var<storage, read_write> a : atomic<u32>;\nfn foo() { atomicStoreMax(&a, 1u); }", "NoMatchingOverload");
        Wgsl.Rejects("@group(0) @binding(0) var<storage, read_write> a : atomic<vec2u>;", "InvalidTemplateList");
        Wgsl.Rejects("enable atomic_vec2u_min_max;\nvar<workgroup> a : atomic<vec2u>;", "InvalidType");
    }

    [Case]
    public static void Extension_and_language_feature_names_are_the_ones_Tint_accepts()
    {
        Wgsl.Accepts("enable f16; enable clip_distances; enable dual_source_blending; enable subgroups; enable primitive_index; enable subgroup_size_control;");
        Wgsl.Rejects("enable subgroups_f16;", "UnknownExtension");
        Wgsl.Accepts("requires buffer_view; requires sized_binding_array; requires unrestricted_aliasing; requires swizzle_assignment;");
        Wgsl.Rejects("requires std140_layout;", "UnknownExtension");
        Wgsl.Rejects("requires primitive_index;", "UnknownExtension");
        Wgsl.Accepts("@group(0) @binding(0) var t : texture_storage_2d<rgba16unorm, write>; @group(0) @binding(1) var u : texture_storage_2d<rgba16snorm, write>;");
    }
}
