using System;
using System.Collections.Generic;
using DotNetGE.Bindings.Vulkan;

namespace DotNetGE.Rhi.Vulkan;

/// <summary>
/// Faults a test can inject to exercise the recovery paths no healthy driver produces on demand: a lost surface and a lost device (ADR 0033). Each fault
/// is consumed by the first call that can fail that way, which then sees the Vulkan result as though the driver had returned it.
/// </summary>
internal sealed class VulkanFaults
{
    private int _acquire;
    private int _present;
    private int _submit;

    /// <summary>The next <c>vkAcquireNextImageKHR</c> returns <paramref name="result"/> instead of running.</summary>
    public void FailNextAcquire(VkResult result) => _acquire = (int)result;

    /// <summary>The next <c>vkQueuePresentKHR</c> returns <paramref name="result"/> instead of running.</summary>
    public void FailNextPresent(VkResult result) => _present = (int)result;

    /// <summary>The next <c>vkQueueSubmit2</c> returns <paramref name="result"/> instead of running.</summary>
    public void FailNextSubmit(VkResult result) => _submit = (int)result;

    public VkResult? TakeAcquire() => Take(ref _acquire);

    public VkResult? TakePresent() => Take(ref _present);

    public VkResult? TakeSubmit() => Take(ref _submit);

    private static VkResult? Take(ref int slot)
    {
        var value = System.Threading.Interlocked.Exchange(ref slot, 0);
        return value == 0 ? null : (VkResult)value;
    }
}

/// <summary>The instance, physical device, logical device and queue the Backend works on, plus the helpers every part of it shares: result checking and memory allocation.</summary>
internal sealed unsafe class VulkanContext : IDisposable
{
    private readonly (VkMemoryPropertyFlagBits Flags, uint Heap)[] _memoryTypes;
    private volatile string? _lostMessage;

    private VulkanContext(VulkanInstance instance, VulkanAdapter adapter, VkDevice device, VkQueue queue, bool swapchain, (VkMemoryPropertyFlagBits, uint)[] memoryTypes)
    {
        Instance = instance;
        Adapter = adapter;
        Device = device;
        Queue = queue;
        HasSwapchain = swapchain;
        _memoryTypes = memoryTypes;
    }

    public VulkanInstance Instance { get; }

    public VulkanAdapter Adapter { get; }

    public VkDevice Device { get; }

    public VkQueue Queue { get; }

    /// <summary>True when the device has <c>VK_KHR_swapchain</c> and the instance has a surface extension: the Backend can present.</summary>
    public bool HasSwapchain { get; }

    public VulkanFaults Faults { get; } = new();

    public uint QueueFamily => Adapter.QueueFamily;

    /// <summary>True once the device was lost; every call then throws <see cref="DeviceLostException"/>.</summary>
    public bool IsLost => _lostMessage is not null;

    public static VulkanContext Create(VulkanInstance instance, VulkanAdapter adapter)
    {
        var priority = 1.0f;
        var queueInfo = new VkDeviceQueueCreateInfo
        {
            sType = VkStructureType.VK_STRUCTURE_TYPE_DEVICE_QUEUE_CREATE_INFO,
            queueFamilyIndex = adapter.QueueFamily,
            queueCount = 1,
            pQueuePriorities = &priority,
        };

        var swapchain = adapter.HasSwapchainExtension && instance.CanPresent;
        var extensions = new List<string>();
        if (swapchain)
        {
            extensions.Add("VK_KHR_swapchain");
        }

        using var extensionNames = new Utf8Strings(extensions);
        var features13 = new VkPhysicalDeviceVulkan13Features
        {
            sType = VkStructureType.VK_STRUCTURE_TYPE_PHYSICAL_DEVICE_VULKAN_1_3_FEATURES,
            synchronization2 = VK_TRUE,
            dynamicRendering = VK_TRUE,
        };
        var features2 = new VkPhysicalDeviceFeatures2 { sType = VkStructureType.VK_STRUCTURE_TYPE_PHYSICAL_DEVICE_FEATURES_2, pNext = &features13 };
        features2.features.depthBiasClamp = VK_TRUE;
        features2.features.vertexPipelineStoresAndAtomics = adapter.VertexStoresAndAtomics ? VK_TRUE : 0;
        features2.features.fragmentStoresAndAtomics = adapter.FragmentStoresAndAtomics ? VK_TRUE : 0;
        features2.features.textureCompressionBC = adapter.TextureCompressionBc ? VK_TRUE : 0;

        var deviceInfo = new VkDeviceCreateInfo
        {
            sType = VkStructureType.VK_STRUCTURE_TYPE_DEVICE_CREATE_INFO,
            pNext = &features2,
            queueCreateInfoCount = 1,
            pQueueCreateInfos = &queueInfo,
            enabledExtensionCount = (uint)extensionNames.Count,
            ppEnabledExtensionNames = extensionNames.Pointer,
        };

        VkDevice device;
        var result = Vk.vkCreateDevice(adapter.Handle, &deviceInfo, null, &device);
        if (result != VkResult.VK_SUCCESS)
        {
            throw new InvalidOperationException($"vkCreateDevice failed on '{adapter.Name}': {result}.");
        }

        VkQueue queue;
        Vk.vkGetDeviceQueue(device, adapter.QueueFamily, 0, &queue);

        VkPhysicalDeviceMemoryProperties memory;
        Vk.vkGetPhysicalDeviceMemoryProperties(adapter.Handle, &memory);
        var types = new (VkMemoryPropertyFlagBits, uint)[memory.memoryTypeCount];
        var source = (VkMemoryType*)&memory.memoryTypes;
        for (var i = 0; i < types.Length; i++)
        {
            types[i] = (source[i].propertyFlags, source[i].heapIndex);
        }

        return new VulkanContext(instance, adapter, device, queue, swapchain, types);
    }

    private const uint VK_TRUE = 1;

    /// <summary>Throws <see cref="DeviceLostException"/> if the device was lost.</summary>
    public void ThrowIfLost()
    {
        if (_lostMessage is { } message)
        {
            throw new DeviceLostException(message);
        }
    }

    /// <summary>Turns a Vulkan result into success or an exception. A lost device marks the Backend lost for good (device loss is fatal, ADR 0033).</summary>
    public void Check(VkResult result, string operation)
    {
        if (result >= VkResult.VK_SUCCESS)
        {
            return;
        }

        Fail(result, operation);
    }

    /// <summary>Throws for a failed Vulkan result: <see cref="DeviceLostException"/> for a lost device, <see cref="OutOfMemoryException"/> for exhausted memory, otherwise <see cref="InvalidOperationException"/>.</summary>
    public void Fail(VkResult result, string operation)
    {
        switch (result)
        {
            case VkResult.VK_ERROR_DEVICE_LOST:
                _lostMessage ??= $"The Vulkan device on '{Adapter.Name}' was lost during {operation} (VK_ERROR_DEVICE_LOST). Device loss is fatal: every resource lived on the lost device, so the Game must restart.";
                throw new DeviceLostException(_lostMessage);
            case VkResult.VK_ERROR_OUT_OF_DEVICE_MEMORY or VkResult.VK_ERROR_OUT_OF_HOST_MEMORY:
                throw new OutOfMemoryException($"Vulkan ran out of memory during {operation} ({result}).");
            default:
                throw new InvalidOperationException($"Vulkan failed during {operation}: {result}.");
        }
    }

    /// <summary>Finds a memory type allowed by <paramref name="typeBits"/> that has every flag in <paramref name="required"/>, preferring one that also has <paramref name="preferred"/>.</summary>
    public uint FindMemoryType(uint typeBits, VkMemoryPropertyFlagBits required, VkMemoryPropertyFlagBits preferred)
    {
        var fallback = -1;
        for (var i = 0; i < _memoryTypes.Length; i++)
        {
            if ((typeBits & (1u << i)) == 0 || (_memoryTypes[i].Flags & required) != required)
            {
                continue;
            }

            if ((_memoryTypes[i].Flags & preferred) == preferred)
            {
                return (uint)i;
            }

            if (fallback < 0)
            {
                fallback = i;
            }
        }

        return fallback >= 0 ? (uint)fallback : throw new InvalidOperationException($"No Vulkan memory type on '{Adapter.Name}' has {required}.");
    }

    /// <summary>Allocates a dedicated block of memory of <paramref name="requirements"/>' size from a type with the given properties.</summary>
    public VkDeviceMemory Allocate(in VkMemoryRequirements requirements, VkMemoryPropertyFlagBits required, VkMemoryPropertyFlagBits preferred, string operation)
    {
        var info = new VkMemoryAllocateInfo
        {
            sType = VkStructureType.VK_STRUCTURE_TYPE_MEMORY_ALLOCATE_INFO,
            allocationSize = requirements.size,
            memoryTypeIndex = FindMemoryType(requirements.memoryTypeBits, required, preferred),
        };
        VkDeviceMemory memory;
        Check(Vk.vkAllocateMemory(Device, &info, null, &memory), operation);
        return memory;
    }

    /// <summary>A buffer with its own memory, host-visible and coherent (staging and readback) or device-local.</summary>
    public (VkBuffer Buffer, VkDeviceMemory Memory) CreateBuffer(ulong size, VkBufferUsageFlagBits usage, bool hostVisible, string operation)
    {
        var info = new VkBufferCreateInfo
        {
            sType = VkStructureType.VK_STRUCTURE_TYPE_BUFFER_CREATE_INFO,
            size = size,
            usage = usage,
            sharingMode = VkSharingMode.VK_SHARING_MODE_EXCLUSIVE,
        };
        VkBuffer buffer;
        Check(Vk.vkCreateBuffer(Device, &info, null, &buffer), operation);

        VkMemoryRequirements requirements;
        Vk.vkGetBufferMemoryRequirements(Device, buffer, &requirements);
        VkDeviceMemory memory;
        try
        {
            memory = hostVisible
                ? Allocate(requirements, VkMemoryPropertyFlagBits.VK_MEMORY_PROPERTY_HOST_VISIBLE_BIT | VkMemoryPropertyFlagBits.VK_MEMORY_PROPERTY_HOST_COHERENT_BIT, VkMemoryPropertyFlagBits.VK_MEMORY_PROPERTY_HOST_CACHED_BIT, operation)
                : Allocate(requirements, 0, VkMemoryPropertyFlagBits.VK_MEMORY_PROPERTY_DEVICE_LOCAL_BIT, operation);
            Check(Vk.vkBindBufferMemory(Device, buffer, memory, 0), operation);
        }
        catch
        {
            Vk.vkDestroyBuffer(Device, buffer, null);
            throw;
        }

        return (buffer, memory);
    }

    /// <summary>Maps all of <paramref name="memory"/>, host-visible and coherent, and returns the pointer.</summary>
    public byte* Map(VkDeviceMemory memory, string operation)
    {
        void* pointer;
        Check(Vk.vkMapMemory(Device, memory, 0, Vk.VK_WHOLE_SIZE, 0, &pointer), operation);
        return (byte*)pointer;
    }

    public void Dispose()
    {
        Vk.vkDestroyDevice(Device, null);
        Instance.Dispose();
    }
}
