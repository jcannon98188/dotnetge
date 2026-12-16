using DotNetGE.Bindings.Vulkan;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace DotNetGE.Rhi.Vulkan.Tests;

/// <summary>The mapping from Vulkan's physical-device limits to the RHI's Limits, on hand-built values so it needs no GPU.</summary>
[TestClass]
public sealed unsafe class LimitsMappingTests
{
    private static VkPhysicalDeviceLimits Sample()
    {
        var l = new VkPhysicalDeviceLimits
        {
            maxImageDimension1D = 16384,
            maxImageDimension2D = 16000,
            maxImageDimension3D = 2048,
            maxImageArrayLayers = 2048,
            maxBoundDescriptorSets = 8,
            maxVertexInputBindings = 32,
            maxPerStageDescriptorStorageBuffers = 16,
            maxPerStageDescriptorStorageImages = 8,
            maxUniformBufferRange = 65536,
            maxStorageBufferRange = 4_294_967_295,
            minUniformBufferOffsetAlignment = 64,
            minStorageBufferOffsetAlignment = 16,
            maxColorAttachments = 8,
            maxFragmentOutputAttachments = 4,
            maxVertexOutputComponents = 128,
        };
        l.maxComputeWorkGroupSize[0] = 1024;
        l.maxComputeWorkGroupSize[1] = 1024;
        l.maxComputeWorkGroupSize[2] = 64;
        l.maxComputeWorkGroupCount[0] = 65535;
        l.maxComputeWorkGroupCount[1] = 32768;
        l.maxComputeWorkGroupCount[2] = 65535;
        return l;
    }

    [TestMethod]
    public void Texture_and_binding_limits_map_one_to_one()
    {
        var limits = VulkanLimits.Map(Sample(), maxPerSetDescriptors: 500_000, maxBufferSize: 1UL << 30, vertexStores: true, fragmentStores: true);

        Assert.AreEqual(16384u, limits.MaxTextureDimension1D);
        Assert.AreEqual(16000u, limits.MaxTextureDimension2D);
        Assert.AreEqual(2048u, limits.MaxTextureArrayLayers);
        Assert.AreEqual(8u, limits.MaxBindGroups);
        Assert.AreEqual(40u, limits.MaxBindGroupsPlusVertexBuffers);
        Assert.AreEqual(500_000u, limits.MaxBindingsPerBindGroup);
        Assert.AreEqual(16u, limits.MaxStorageBuffersPerShaderStage);
        Assert.AreEqual(4_294_967_295UL, limits.MaxStorageBufferBindingSize);
        Assert.AreEqual(64u, limits.MinUniformBufferOffsetAlignment);
        Assert.AreEqual(1UL << 30, limits.MaxBufferSize);
    }

    [TestMethod]
    public void Compute_limits_take_the_smallest_dispatch_dimension()
    {
        var limits = VulkanLimits.Map(Sample(), 1000, 1UL << 28, true, true);

        Assert.AreEqual(1024u, limits.MaxComputeWorkgroupSizeX);
        Assert.AreEqual(64u, limits.MaxComputeWorkgroupSizeZ);
        Assert.AreEqual(32768u, limits.MaxComputeWorkgroupsPerDimension);
    }

    [TestMethod]
    public void Color_attachments_follow_the_smaller_of_the_two_vulkan_limits()
    {
        var limits = VulkanLimits.Map(Sample(), 1000, 1UL << 28, true, true);

        Assert.AreEqual(4u, limits.MaxColorAttachments);
        Assert.AreEqual(64u, limits.MaxColorAttachmentBytesPerSample);
        Assert.AreEqual(32u, limits.MaxInterStageShaderVariables);
    }

    [TestMethod]
    public void Storage_in_the_vertex_and_fragment_stages_needs_the_device_features()
    {
        var without = VulkanLimits.Map(Sample(), 1000, 1UL << 28, vertexStores: false, fragmentStores: true);

        Assert.AreEqual(0u, without.MaxStorageBuffersInVertexStage);
        Assert.AreEqual(0u, without.MaxStorageTexturesInVertexStage);
        Assert.AreEqual(16u, without.MaxStorageBuffersInFragmentStage);
        Assert.AreEqual(8u, without.MaxStorageTexturesInFragmentStage);
    }

    [TestMethod]
    public void An_adapter_that_meets_the_baseline_has_no_shortfalls()
    {
        Assert.AreEqual(0, VulkanLimits.Shortfalls(Limits.Baseline, Limits.Baseline).Count);
    }

    [TestMethod]
    public void A_shortfall_names_the_limit_what_was_needed_and_what_the_adapter_has()
    {
        var weak = Limits.Baseline with { MaxTextureDimension2D = 4096 };

        var shortfalls = VulkanLimits.Shortfalls(Limits.Baseline, weak);

        Assert.AreEqual(1, shortfalls.Count);
        StringAssert.Contains(shortfalls[0], "8192");
        StringAssert.Contains(shortfalls[0], "4096");
    }

    [TestMethod]
    public void A_smaller_alignment_is_better_not_a_shortfall()
    {
        var finer = Limits.Baseline with { MinUniformBufferOffsetAlignment = 64 };

        Assert.AreEqual(0, VulkanLimits.Shortfalls(Limits.Baseline, finer).Count);
        Assert.AreEqual(1, VulkanLimits.Shortfalls(finer, Limits.Baseline).Count);
    }
}
