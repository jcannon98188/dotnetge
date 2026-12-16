using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace DotNetGE.Rhi.D3D12.Tests;

/// <summary>The mapping from what Direct3D 12 reports (resource binding tier, feature level, memory) to the RHI's Limits, on hand-built values so it needs no GPU.</summary>
[TestClass]
public sealed class LimitsMappingTests
{
    private const ulong Gib = 1UL << 30;

    [TestMethod]
    public void Fixed_limits_do_not_depend_on_the_adapter()
    {
        var limits = D3D12Limits.Map(1, Gib, Gib);

        Assert.AreEqual(16384u, limits.MaxTextureDimension2D);
        Assert.AreEqual(2048u, limits.MaxTextureArrayLayers);
        Assert.AreEqual(256u, limits.MinUniformBufferOffsetAlignment);
        Assert.AreEqual(65536u, limits.MaxUniformBufferBindingSize);
        Assert.AreEqual(8u, limits.MaxColorAttachments);
        Assert.AreEqual(65535u, limits.MaxComputeWorkgroupsPerDimension);
    }

    [TestMethod]
    public void Binding_tier_one_caps_the_descriptors_a_stage_can_see()
    {
        var limits = D3D12Limits.Map(1, Gib, Gib);

        Assert.AreEqual(128u, limits.MaxSampledTexturesPerShaderStage);
        Assert.AreEqual(16u, limits.MaxSamplersPerShaderStage);
        Assert.AreEqual(8u, limits.MaxStorageBuffersPerShaderStage);
        Assert.AreEqual(14u, limits.MaxUniformBuffersPerShaderStage);
    }

    [TestMethod]
    public void Binding_tier_two_raises_the_sampled_texture_sampler_and_storage_caps()
    {
        var limits = D3D12Limits.Map(2, Gib, Gib);

        Assert.IsTrue(limits.MaxSampledTexturesPerShaderStage >= 1_000_000u);
        Assert.AreEqual(2048u, limits.MaxSamplersPerShaderStage);
        Assert.AreEqual(64u, limits.MaxStorageBuffersPerShaderStage);
    }

    [TestMethod]
    public void Binding_tier_three_has_no_descriptor_cap()
    {
        var limits = D3D12Limits.Map(3, Gib, Gib);

        Assert.IsTrue(limits.MaxStorageBuffersPerShaderStage >= 1_000_000u);
        Assert.IsTrue(limits.MaxUniformBuffersPerShaderStage >= 1_000_000u);
    }

    [TestMethod]
    public void Storage_textures_in_the_vertex_stage_need_feature_level_11_1()
    {
        var level11_0 = D3D12Limits.Map(1, Gib, Gib, level11_1: false);
        var level11_1 = D3D12Limits.Map(1, Gib, Gib, level11_1: true);

        Assert.AreEqual(0u, level11_0.MaxStorageTexturesInVertexStage);
        Assert.AreEqual(8u, level11_0.MaxStorageBuffersPerShaderStage);
        Assert.AreEqual(64u, level11_1.MaxStorageTexturesInVertexStage);
        Assert.AreEqual(64u, level11_1.MaxStorageBuffersPerShaderStage);
    }

    [TestMethod]
    public void The_largest_buffer_follows_the_memory_budget_between_256_MiB_and_2_GiB()
    {
        Assert.AreEqual(256UL << 20, D3D12Limits.Map(1, 0, Gib).MaxBufferSize);
        Assert.AreEqual(1UL * Gib, D3D12Limits.Map(1, 3 * Gib, Gib).MaxBufferSize);
        Assert.AreEqual(2UL * Gib, D3D12Limits.Map(1, 24 * Gib, 24 * Gib).MaxBufferSize);
    }

    [TestMethod]
    public void An_adapter_that_meets_the_baseline_has_no_shortfalls()
    {
        Assert.AreEqual(0, D3D12Limits.Shortfalls(Limits.Baseline, Limits.Baseline).Count);
        Assert.AreEqual(0, D3D12Limits.Shortfalls(Limits.Baseline, D3D12Limits.Map(3, Gib, Gib, level11_1: true)).Count);
    }

    [TestMethod]
    public void A_shortfall_names_the_limit_what_was_needed_and_what_the_adapter_has()
    {
        var weak = Limits.Baseline with { MaxTextureDimension2D = 4096 };

        var shortfalls = D3D12Limits.Shortfalls(Limits.Baseline, weak);

        Assert.AreEqual(1, shortfalls.Count);
        StringAssert.Contains(shortfalls[0], "8192");
        StringAssert.Contains(shortfalls[0], "4096");
    }

    [TestMethod]
    public void A_smaller_alignment_is_better_not_a_shortfall()
    {
        var finer = Limits.Baseline with { MinUniformBufferOffsetAlignment = 64 };

        Assert.AreEqual(0, D3D12Limits.Shortfalls(Limits.Baseline, finer).Count);
        Assert.AreEqual(1, D3D12Limits.Shortfalls(finer, Limits.Baseline).Count);
    }
}
