using System;
using System.Collections.Generic;
using DotNetGE.Bindings.Vulkan;

namespace DotNetGE.Rhi.Vulkan;

/// <summary>A Vulkan physical device the Backend can run on, with the facts the start-up check and device creation need.</summary>
internal sealed unsafe class VulkanAdapter
{
    private VulkanAdapter(VkPhysicalDevice handle, string name, AdapterKind kind, Limits limits, uint queueFamily, bool swapchain, uint vertexStores, uint fragmentStores, bool textureCompressionBc)
    {
        TextureCompressionBc = textureCompressionBc;
        Handle = handle;
        Name = name;
        Kind = kind;
        Limits = limits;
        QueueFamily = queueFamily;
        HasSwapchainExtension = swapchain;
        VertexStoresAndAtomics = vertexStores != 0;
        FragmentStoresAndAtomics = fragmentStores != 0;
    }

    public VkPhysicalDevice Handle { get; }

    public string Name { get; }

    public AdapterKind Kind { get; }

    /// <summary>What the adapter can really do, mapped onto the RHI's 35 Limits.</summary>
    public Limits Limits { get; }

    /// <summary>The queue family that does graphics, compute and transfer.</summary>
    public uint QueueFamily { get; }

    public bool HasSwapchainExtension { get; }

    public bool VertexStoresAndAtomics { get; }

    public bool FragmentStoresAndAtomics { get; }

    /// <summary>True when the adapter samples the BC formats (<c>textureCompressionBC</c>): every desktop GPU and lavapipe, no mobile one. The device is created with it on and the Backend advertises <c>texture-compression-bc</c> (ADR 0037).</summary>
    public bool TextureCompressionBc { get; }

    /// <summary>The adapters of <paramref name="instance"/> the Backend can use: Vulkan 1.3 with dynamic rendering and synchronization2, and a graphics-and-compute queue family.</summary>
    public static List<VulkanAdapter> Enumerate(VulkanInstance instance)
    {
        var adapters = new List<VulkanAdapter>();
        foreach (var device in instance.PhysicalDevices())
        {
            if (TryDescribe(device) is { } adapter)
            {
                adapters.Add(adapter);
            }
        }

        return adapters;
    }

    private static VulkanAdapter? TryDescribe(VkPhysicalDevice device)
    {
        VkPhysicalDeviceProperties basic;
        Vk.vkGetPhysicalDeviceProperties(device, &basic);
        if (basic.apiVersion < VulkanUtil.ApiVersion13)
        {
            return null;
        }

        var features13 = new VkPhysicalDeviceVulkan13Features { sType = VkStructureType.VK_STRUCTURE_TYPE_PHYSICAL_DEVICE_VULKAN_1_3_FEATURES };
        var features2 = new VkPhysicalDeviceFeatures2 { sType = VkStructureType.VK_STRUCTURE_TYPE_PHYSICAL_DEVICE_FEATURES_2, pNext = &features13 };
        Vk.vkGetPhysicalDeviceFeatures2(device, &features2);
        // depthBiasClamp is optional in Vulkan but every desktop driver has it, and the RHI's depth bias has a clamp (RenderPipelineDescriptor.DepthBias), so an adapter without it is not usable.
        if (features13.dynamicRendering == 0 || features13.synchronization2 == 0 || features2.features.depthBiasClamp == 0)
        {
            return null;
        }

        var queueFamily = FindQueueFamily(device);
        if (queueFamily is null)
        {
            return null;
        }

        var properties13 = new VkPhysicalDeviceVulkan13Properties { sType = VkStructureType.VK_STRUCTURE_TYPE_PHYSICAL_DEVICE_VULKAN_1_3_PROPERTIES };
        var properties11 = new VkPhysicalDeviceVulkan11Properties { sType = VkStructureType.VK_STRUCTURE_TYPE_PHYSICAL_DEVICE_VULKAN_1_1_PROPERTIES, pNext = &properties13 };
        var properties2 = new VkPhysicalDeviceProperties2 { sType = VkStructureType.VK_STRUCTURE_TYPE_PHYSICAL_DEVICE_PROPERTIES_2, pNext = &properties11 };
        Vk.vkGetPhysicalDeviceProperties2(device, &properties2);

        var kind = basic.deviceType switch
        {
            VkPhysicalDeviceType.VK_PHYSICAL_DEVICE_TYPE_DISCRETE_GPU => AdapterKind.Discrete,
            VkPhysicalDeviceType.VK_PHYSICAL_DEVICE_TYPE_CPU => AdapterKind.Software,
            _ => AdapterKind.Integrated,
        };

        var features = features2.features;
        var limits = VulkanLimits.Map(properties2.properties.limits, properties11.maxPerSetDescriptors, properties13.maxBufferSize, features.vertexPipelineStoresAndAtomics != 0, features.fragmentStoresAndAtomics != 0);
        return new VulkanAdapter(device, VulkanUtil.Utf8(basic.deviceName), kind, limits, queueFamily.Value, HasDeviceExtension(device, "VK_KHR_swapchain"), features.vertexPipelineStoresAndAtomics, features.fragmentStoresAndAtomics, features.textureCompressionBC != 0);
    }

    private static uint? FindQueueFamily(VkPhysicalDevice device)
    {
        uint count = 0;
        Vk.vkGetPhysicalDeviceQueueFamilyProperties(device, &count, null);
        var families = new VkQueueFamilyProperties[count];
        if (count == 0)
        {
            return null;
        }

        fixed (VkQueueFamilyProperties* p = families)
        {
            Vk.vkGetPhysicalDeviceQueueFamilyProperties(device, &count, p);
        }

        const VkQueueFlagBits needed = VkQueueFlagBits.VK_QUEUE_GRAPHICS_BIT | VkQueueFlagBits.VK_QUEUE_COMPUTE_BIT;
        for (uint i = 0; i < count; i++)
        {
            if ((families[i].queueFlags & needed) == needed && families[i].queueCount > 0)
            {
                return i;
            }
        }

        return null;
    }

    private static bool HasDeviceExtension(VkPhysicalDevice device, string name)
    {
        uint count = 0;
        Vk.vkEnumerateDeviceExtensionProperties(device, null, &count, null);
        if (count == 0)
        {
            return false;
        }

        var properties = new VkExtensionProperties[count];
        fixed (VkExtensionProperties* p = properties)
        {
            Vk.vkEnumerateDeviceExtensionProperties(device, null, &count, p);
            for (var i = 0; i < count; i++)
            {
                if (VulkanUtil.Utf8(p[i].extensionName) == name)
                {
                    return true;
                }
            }
        }

        return false;
    }
}

/// <summary>Maps what Vulkan reports onto the RHI's Limits (ADR 0008: the Limits mirror WebGPU's, which Vulkan's own limits cover).</summary>
internal static class VulkanLimits
{
    public static Limits Map(in VkPhysicalDeviceLimits l, uint maxPerSetDescriptors, ulong maxBufferSize, bool vertexStores, bool fragmentStores)
    {
        var colorAttachments = Math.Min(l.maxColorAttachments, l.maxFragmentOutputAttachments);
        return new Limits
        {
            MaxTextureDimension1D = l.maxImageDimension1D,
            MaxTextureDimension2D = l.maxImageDimension2D,
            MaxTextureDimension3D = l.maxImageDimension3D,
            MaxTextureArrayLayers = l.maxImageArrayLayers,
            MaxBindGroups = l.maxBoundDescriptorSets,
            MaxBindGroupsPlusVertexBuffers = l.maxBoundDescriptorSets + l.maxVertexInputBindings,
            MaxBindingsPerBindGroup = maxPerSetDescriptors,
            MaxDynamicUniformBuffersPerPipelineLayout = l.maxDescriptorSetUniformBuffersDynamic,
            MaxDynamicStorageBuffersPerPipelineLayout = l.maxDescriptorSetStorageBuffersDynamic,
            MaxSampledTexturesPerShaderStage = l.maxPerStageDescriptorSampledImages,
            MaxSamplersPerShaderStage = l.maxPerStageDescriptorSamplers,
            MaxStorageBuffersPerShaderStage = l.maxPerStageDescriptorStorageBuffers,
            MaxStorageBuffersInVertexStage = vertexStores ? l.maxPerStageDescriptorStorageBuffers : 0,
            MaxStorageBuffersInFragmentStage = fragmentStores ? l.maxPerStageDescriptorStorageBuffers : 0,
            MaxStorageTexturesPerShaderStage = l.maxPerStageDescriptorStorageImages,
            MaxStorageTexturesInVertexStage = vertexStores ? l.maxPerStageDescriptorStorageImages : 0,
            MaxStorageTexturesInFragmentStage = fragmentStores ? l.maxPerStageDescriptorStorageImages : 0,
            MaxUniformBuffersPerShaderStage = l.maxPerStageDescriptorUniformBuffers,
            MaxUniformBufferBindingSize = l.maxUniformBufferRange,
            MaxStorageBufferBindingSize = l.maxStorageBufferRange,
            MinUniformBufferOffsetAlignment = (uint)Math.Min(l.minUniformBufferOffsetAlignment, uint.MaxValue),
            MinStorageBufferOffsetAlignment = (uint)Math.Min(l.minStorageBufferOffsetAlignment, uint.MaxValue),
            MaxVertexBuffers = l.maxVertexInputBindings,
            MaxBufferSize = maxBufferSize,
            MaxVertexAttributes = l.maxVertexInputAttributes,
            MaxVertexBufferArrayStride = l.maxVertexInputBindingStride,
            MaxInterStageShaderVariables = l.maxVertexOutputComponents / 4,
            MaxColorAttachments = colorAttachments,
            MaxColorAttachmentBytesPerSample = colorAttachments * 16,
            MaxComputeWorkgroupStorageSize = l.maxComputeSharedMemorySize,
            MaxComputeInvocationsPerWorkgroup = l.maxComputeWorkGroupInvocations,
            MaxComputeWorkgroupSizeX = WorkgroupSize(l, 0),
            MaxComputeWorkgroupSizeY = WorkgroupSize(l, 1),
            MaxComputeWorkgroupSizeZ = WorkgroupSize(l, 2),
            MaxComputeWorkgroupsPerDimension = Math.Min(WorkgroupCount(l, 0), Math.Min(WorkgroupCount(l, 1), WorkgroupCount(l, 2))),
        };
    }

    /// <summary>The Limits <paramref name="actual"/> falls short of <paramref name="required"/> on, named for a message; empty when it meets every one.</summary>
    public static List<string> Shortfalls(Limits required, Limits actual)
    {
        var shortfalls = new List<string>();
        foreach (var limit in LimitNames.All)
        {
            if (!limit.IsMet(required.Get(limit), actual.Get(limit)))
            {
                shortfalls.Add($"{limit.ToName()} needs {required.Get(limit)} but the adapter has {actual.Get(limit)}");
            }
        }

        return shortfalls;
    }

    private static unsafe uint WorkgroupSize(in VkPhysicalDeviceLimits l, int axis)
    {
        fixed (VkPhysicalDeviceLimits* p = &l)
        {
            return p->maxComputeWorkGroupSize[axis];
        }
    }

    private static unsafe uint WorkgroupCount(in VkPhysicalDeviceLimits l, int axis)
    {
        fixed (VkPhysicalDeviceLimits* p = &l)
        {
            return p->maxComputeWorkGroupCount[axis];
        }
    }
}
