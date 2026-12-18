using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using DotNetGE.Bindings.Vulkan;

namespace DotNetGE.Rhi.Vulkan;

/// <summary>
/// The Vulkan reference Backend (ADR 0008, ADR 0033): it creates a Vulkan 1.3 device on the best adapter that meets the requested Limits, executes the RHI's recorded
/// work, answers readbacks when the GPU has finished a Frame, and presents to a window through a swapchain. Surface loss is recoverable (the surface and swapchain are
/// remade); device loss is fatal and surfaces as <see cref="DeviceLostException"/>.
/// </summary>
/// <remarks>
/// <para>
/// Vulkan 1.3 is required, for dynamic rendering and synchronization2: the Backend has no render passes, framebuffers or legacy barriers. Every image stays in the
/// <c>GENERAL</c> layout and is moved there once, when it is first used, so a texture can be attached, sampled, stored to and copied without per-use transitions;
/// every pass and copy ends with a full memory barrier, which is simple and correct and leaves room for finer synchronization later.
/// </para>
/// <para>
/// One <c>vkQueueSubmit2</c> carries each Frame: a head (layout transitions, then the staged Queue writes), the submitted encoders in order, and a tail (readbacks, then
/// the presentation transition). A fence per Frame says when it finished, so <see cref="CompletedFrameCount"/> is truthful and in order, and a Frame's staging memory,
/// command pools and readback buffers are reused only after it has. Resources have their own memory allocations.
/// </para>
/// </remarks>
public sealed unsafe partial class VulkanBackend : IBackend, IPresentingBackend, IDisposable
{
    private const int MaxFramesInFlight = 3;

    private readonly VulkanContext _cx;
    private readonly ConcurrentDictionary<ulong, BufferEntry> _buffers = new();
    private readonly ConcurrentDictionary<ulong, TextureEntry> _textures = new();
    private readonly ConcurrentDictionary<ulong, SamplerEntry> _samplers = new();
    private readonly ConcurrentDictionary<ulong, ShaderEntry> _shaders = new();
    private readonly ConcurrentDictionary<ulong, BindGroupLayoutEntryRecord> _bindGroupLayouts = new();
    private readonly ConcurrentDictionary<ulong, PipelineLayoutEntry> _pipelineLayouts = new();
    private readonly ConcurrentDictionary<ulong, BindGroupEntryRecord> _bindGroups = new();
    private readonly ConcurrentDictionary<ulong, PipelineEntry> _renderPipelines = new();
    private readonly ConcurrentDictionary<ulong, PipelineEntry> _computePipelines = new();
    private readonly object _sync = new();
    private bool _disposed;

    /// <summary>Creates the Backend on the adapter <paramref name="options"/> select. Throws <see cref="InvalidOperationException"/> with the reason when no adapter can run it.</summary>
    public VulkanBackend(VulkanBackendOptions? options = null)
    {
        options ??= new VulkanBackendOptions();
        var validation = options.EnableValidation || Environment.GetEnvironmentVariable("DOTNETGE_VULKAN_VALIDATION") == "1";
        var instance = VulkanInstance.Create(options.LibraryPath, validation);
        try
        {
            var adapter = Select(VulkanAdapter.Enumerate(instance), options);
            _cx = VulkanContext.Create(instance, adapter);
        }
        catch
        {
            instance.Dispose();
            throw;
        }

        // The only optional Feature the Backend offers is texture-compression-bc, which the device has on whenever the adapter has it (ADR 0040).
        Capabilities = new BackendCapabilities(options.Limits, _cx.Adapter.TextureCompressionBc ? [FeatureNames.ToName(Feature.TextureCompressionBc)] : [], ExecutesGpuWork: true) { ShaderFormat = ShaderFormat.SpirV };
        InitializeFrames();
        InitializePresentation();
    }

    /// <inheritdoc />
    public string Name => "Vulkan";

    /// <inheritdoc />
    public BackendCapabilities Capabilities { get; }

    /// <summary>The name of the adapter the Backend runs on.</summary>
    public string AdapterName => _cx.Adapter.Name;

    /// <summary>The kind of the adapter the Backend runs on.</summary>
    public AdapterKind AdapterKind => _cx.Adapter.Kind;

    /// <summary>True when the Khronos validation layer is active.</summary>
    public bool ValidationEnabled => _cx.Instance.ValidationEnabled;

    /// <summary>True when the Backend can make a swapchain: the loader has a surface extension for this platform and the device has <c>VK_KHR_swapchain</c>.</summary>
    public bool CanPresentToWindow => _cx.HasSwapchain;

    internal VulkanFaults Faults => _cx.Faults;

    internal VulkanContext Context => _cx;

    private static VulkanAdapter Select(List<VulkanAdapter> adapters, VulkanBackendOptions options)
    {
        if (adapters.Count == 0)
        {
            throw new InvalidOperationException("No Vulkan adapter can run the Vulkan Backend: it needs Vulkan 1.3 with dynamic rendering and synchronization2, and a graphics-and-compute queue.");
        }

        if (options.AdapterName is { } wanted)
        {
            var named = adapters.FirstOrDefault(a => string.Equals(a.Name, wanted, StringComparison.Ordinal))
                ?? throw new InvalidOperationException($"No Vulkan adapter is named '{wanted}'. Adapters: {string.Join(", ", adapters.Select(a => "'" + a.Name + "'"))}.");
            var named_shortfalls = VulkanLimits.Shortfalls(options.Limits, named.Limits);
            return named_shortfalls.Count == 0
                ? named
                : throw new InvalidOperationException($"The Vulkan adapter '{named.Name}' does not meet the requested Limits: {string.Join("; ", named_shortfalls)}.");
        }

        foreach (var adapter in adapters.OrderBy(a => a.Kind))
        {
            if (VulkanLimits.Shortfalls(options.Limits, adapter.Limits).Count == 0)
            {
                return adapter;
            }
        }

        var best = adapters.OrderBy(a => a.Kind).First();
        throw new InvalidOperationException($"No Vulkan adapter meets the requested Limits. '{best.Name}': {string.Join("; ", VulkanLimits.Shortfalls(options.Limits, best.Limits))}.");
    }

    private static T Get<T>(ConcurrentDictionary<ulong, T> table, ulong handle, string kind)
        where T : class =>
        table.TryGetValue(handle, out var entry) ? entry : throw new InvalidOperationException($"The Vulkan Backend has no {kind} for the handle with slot {GpuHandle.Slot(handle)} and generation {GpuHandle.Generation(handle)}.");

    // ---- buffers ----

    /// <inheritdoc />
    public void CreateBuffer(BufferHandle handle, BufferDescriptor descriptor)
    {
        _cx.ThrowIfLost();
        var (buffer, memory) = _cx.CreateBuffer(descriptor.Size, VulkanMapping.BufferUsage(descriptor.Usage), hostVisible: false, "CreateBuffer");
        _buffers[handle.Value] = new BufferEntry { Buffer = buffer, Memory = memory, Size = descriptor.Size };
    }

    /// <inheritdoc />
    public void DestroyBuffer(BufferHandle handle)
    {
        if (_buffers.TryRemove(handle.Value, out var entry))
        {
            Vk.vkDestroyBuffer(_cx.Device, entry.Buffer, null);
            Vk.vkFreeMemory(_cx.Device, entry.Memory, null);
        }
    }

    // ---- textures ----

    /// <inheritdoc />
    public void CreateTexture(TextureHandle handle, TextureDescriptor descriptor)
    {
        _cx.ThrowIfLost();
        var depth = TextureFormats.IsDepth(descriptor.Format);
        var format = VulkanMapping.Format(descriptor.Format);
        var info = new VkImageCreateInfo
        {
            sType = VkStructureType.VK_STRUCTURE_TYPE_IMAGE_CREATE_INFO,
            imageType = VkImageType.VK_IMAGE_TYPE_2D,
            format = format,
            extent = new VkExtent3D { width = descriptor.Width, height = descriptor.Height, depth = 1 },
            mipLevels = descriptor.MipLevelCount,
            arrayLayers = descriptor.DepthOrArrayLayers,
            samples = VkSampleCountFlagBits.VK_SAMPLE_COUNT_1_BIT,
            tiling = VkImageTiling.VK_IMAGE_TILING_OPTIMAL,
            usage = VulkanMapping.ImageUsage(descriptor.Usage, depth),
            sharingMode = VkSharingMode.VK_SHARING_MODE_EXCLUSIVE,
            initialLayout = VkImageLayout.VK_IMAGE_LAYOUT_UNDEFINED,
        };
        VkImage image;
        _cx.Check(Vk.vkCreateImage(_cx.Device, &info, null, &image), "CreateTexture");

        var entry = new TextureEntry
        {
            Image = image,
            Format = descriptor.Format,
            Width = descriptor.Width,
            Height = descriptor.Height,
            Layers = descriptor.DepthOrArrayLayers,
            Mips = descriptor.MipLevelCount,
            IsDepth = depth,
        };
        try
        {
            VkMemoryRequirements requirements;
            Vk.vkGetImageMemoryRequirements(_cx.Device, image, &requirements);
            entry.Memory = _cx.Allocate(requirements, 0, VkMemoryPropertyFlagBits.VK_MEMORY_PROPERTY_DEVICE_LOCAL_BIT, "CreateTexture");
            _cx.Check(Vk.vkBindImageMemory(_cx.Device, image, entry.Memory, 0), "CreateTexture");

            var aspect = VulkanMapping.Aspect(depth);
            if ((descriptor.Usage & TextureUsage.RenderAttachment) != 0)
            {
                entry.AttachView = CreateView(image, format, aspect, VkImageViewType.VK_IMAGE_VIEW_TYPE_2D, 0, 1, 0, 1);
            }

            if ((descriptor.Usage & (TextureUsage.TextureBinding | TextureUsage.StorageBinding)) != 0)
            {
                var type = descriptor.DepthOrArrayLayers > 1 ? VkImageViewType.VK_IMAGE_VIEW_TYPE_2D_ARRAY : VkImageViewType.VK_IMAGE_VIEW_TYPE_2D;
                entry.BindView = CreateView(image, format, aspect, type, 0, descriptor.MipLevelCount, 0, descriptor.DepthOrArrayLayers);
            }
        }
        catch
        {
            DestroyTextureEntry(entry);
            throw;
        }

        _textures[handle.Value] = entry;
        lock (_sync)
        {
            _uninitialized.Add(entry);
        }
    }

    private VkImageView CreateView(VkImage image, VkFormat format, VkImageAspectFlagBits aspect, VkImageViewType type, uint baseMip, uint mips, uint baseLayer, uint layers)
    {
        var info = new VkImageViewCreateInfo
        {
            sType = VkStructureType.VK_STRUCTURE_TYPE_IMAGE_VIEW_CREATE_INFO,
            image = image,
            viewType = type,
            format = format,
            subresourceRange = new VkImageSubresourceRange { aspectMask = aspect, baseMipLevel = baseMip, levelCount = mips, baseArrayLayer = baseLayer, layerCount = layers },
        };
        VkImageView view;
        _cx.Check(Vk.vkCreateImageView(_cx.Device, &info, null, &view), "CreateTexture");
        return view;
    }

    /// <inheritdoc />
    public void DestroyTexture(TextureHandle handle)
    {
        if (_textures.TryRemove(handle.Value, out var entry))
        {
            // A swapchain image is the swapchain's: dropping its record is all there is to do, and the swapchain destroys the image and its view.
            if (entry.Owned)
            {
                lock (_sync)
                {
                    _uninitialized.Remove(entry);
                }

                DestroyTextureEntry(entry);
            }
        }
    }

    private void DestroyTextureEntry(TextureEntry entry)
    {
        if (entry.AttachView.Handle != 0)
        {
            Vk.vkDestroyImageView(_cx.Device, entry.AttachView, null);
        }

        if (entry.BindView.Handle != 0)
        {
            Vk.vkDestroyImageView(_cx.Device, entry.BindView, null);
        }

        Vk.vkDestroyImage(_cx.Device, entry.Image, null);
        if (entry.Memory.Handle != 0)
        {
            Vk.vkFreeMemory(_cx.Device, entry.Memory, null);
        }
    }

    // ---- samplers and shaders ----

    /// <inheritdoc />
    public void CreateSampler(SamplerHandle handle, SamplerDescriptor descriptor)
    {
        _cx.ThrowIfLost();
        var info = new VkSamplerCreateInfo
        {
            sType = VkStructureType.VK_STRUCTURE_TYPE_SAMPLER_CREATE_INFO,
            magFilter = VulkanMapping.Filter(descriptor.MagFilter),
            minFilter = VulkanMapping.Filter(descriptor.MinFilter),
            mipmapMode = VulkanMapping.MipmapMode(descriptor.MipmapFilter),
            addressModeU = VulkanMapping.Address(descriptor.AddressModeU),
            addressModeV = VulkanMapping.Address(descriptor.AddressModeV),
            addressModeW = VulkanMapping.Address(descriptor.AddressModeW),
            minLod = 0,
            maxLod = Vk.VK_LOD_CLAMP_NONE,
            borderColor = VkBorderColor.VK_BORDER_COLOR_FLOAT_TRANSPARENT_BLACK,
        };
        VkSampler sampler;
        _cx.Check(Vk.vkCreateSampler(_cx.Device, &info, null, &sampler), "CreateSampler");
        _samplers[handle.Value] = new SamplerEntry { Sampler = sampler };
    }

    /// <inheritdoc />
    public void DestroySampler(SamplerHandle handle)
    {
        if (_samplers.TryRemove(handle.Value, out var entry))
        {
            Vk.vkDestroySampler(_cx.Device, entry.Sampler, null);
        }
    }

    /// <inheritdoc />
    public void CreateShaderModule(ShaderModuleHandle handle, ShaderModuleDescriptor descriptor)
    {
        _cx.ThrowIfLost();
        if (descriptor.Format != ShaderFormat.SpirV || descriptor.Code.Length % 4 != 0)
        {
            throw new InvalidOperationException($"The Vulkan Backend consumes SPIR-V: a {descriptor.Format} blob of {descriptor.Code.Length} bytes is not a whole number of SPIR-V words.");
        }

        // The blob may sit at any byte offset, and Vulkan reads 32-bit words: copy it to aligned memory.
        var words = new uint[descriptor.Code.Length / 4];
        for (var i = 0; i < words.Length; i++)
        {
            words[i] = System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(descriptor.Code.Span[(i * 4)..]);
        }

        VkShaderModule module;
        fixed (uint* code = words)
        {
            var info = new VkShaderModuleCreateInfo
            {
                sType = VkStructureType.VK_STRUCTURE_TYPE_SHADER_MODULE_CREATE_INFO,
                codeSize = (nuint)descriptor.Code.Length,
                pCode = code,
            };
            _cx.Check(Vk.vkCreateShaderModule(_cx.Device, &info, null, &module), "CreateShaderModule");
        }

        _shaders[handle.Value] = new ShaderEntry { Module = module };
    }

    /// <inheritdoc />
    public void DestroyShaderModule(ShaderModuleHandle handle)
    {
        if (_shaders.TryRemove(handle.Value, out var entry))
        {
            Vk.vkDestroyShaderModule(_cx.Device, entry.Module, null);
        }
    }

    // ---- layouts and bind groups ----

    /// <inheritdoc />
    public void CreateBindGroupLayout(BindGroupLayoutHandle handle, BindGroupLayoutDescriptor descriptor)
    {
        _cx.ThrowIfLost();
        var entries = descriptor.Entries.ToArray();
        var bindings = new VkDescriptorSetLayoutBinding[entries.Length];
        for (var i = 0; i < entries.Length; i++)
        {
            bindings[i] = new VkDescriptorSetLayoutBinding
            {
                binding = entries[i].Binding,
                descriptorType = VulkanMapping.Descriptor(entries[i].Kind, entries[i].HasDynamicOffset),
                descriptorCount = 1,
                stageFlags = VulkanMapping.Stages(entries[i].Visibility),
            };
        }

        VkDescriptorSetLayout layout;
        fixed (VkDescriptorSetLayoutBinding* b = bindings)
        {
            var info = new VkDescriptorSetLayoutCreateInfo
            {
                sType = VkStructureType.VK_STRUCTURE_TYPE_DESCRIPTOR_SET_LAYOUT_CREATE_INFO,
                bindingCount = (uint)bindings.Length,
                pBindings = b,
            };
            _cx.Check(Vk.vkCreateDescriptorSetLayout(_cx.Device, &info, null, &layout), "CreateBindGroupLayout");
        }

        _bindGroupLayouts[handle.Value] = new BindGroupLayoutEntryRecord { Layout = layout, Entries = entries };
    }

    /// <inheritdoc />
    public void DestroyBindGroupLayout(BindGroupLayoutHandle handle)
    {
        if (_bindGroupLayouts.TryRemove(handle.Value, out var entry))
        {
            Vk.vkDestroyDescriptorSetLayout(_cx.Device, entry.Layout, null);
        }
    }

    /// <inheritdoc />
    public void CreatePipelineLayout(PipelineLayoutHandle handle, PipelineLayoutDescriptor descriptor)
    {
        _cx.ThrowIfLost();
        var sets = descriptor.BindGroupLayouts.Select(l => Get(_bindGroupLayouts, l.Value, "BindGroupLayout").Layout).ToArray();
        VkPipelineLayout layout;
        fixed (VkDescriptorSetLayout* s = sets)
        {
            var info = new VkPipelineLayoutCreateInfo
            {
                sType = VkStructureType.VK_STRUCTURE_TYPE_PIPELINE_LAYOUT_CREATE_INFO,
                setLayoutCount = (uint)sets.Length,
                pSetLayouts = s,
            };
            _cx.Check(Vk.vkCreatePipelineLayout(_cx.Device, &info, null, &layout), "CreatePipelineLayout");
        }

        _pipelineLayouts[handle.Value] = new PipelineLayoutEntry { Layout = layout, GroupCount = sets.Length };
    }

    /// <inheritdoc />
    public void DestroyPipelineLayout(PipelineLayoutHandle handle)
    {
        if (_pipelineLayouts.TryRemove(handle.Value, out var entry))
        {
            Vk.vkDestroyPipelineLayout(_cx.Device, entry.Layout, null);
        }
    }

    /// <inheritdoc />
    public void CreateBindGroup(BindGroupHandle handle, BindGroupDescriptor descriptor)
    {
        _cx.ThrowIfLost();
        var layout = Get(_bindGroupLayouts, descriptor.Layout.Value, "BindGroupLayout");

        // Vulkan has no way to free one set of a pool without a flag the bindings do not carry, so every bind group owns a one-set pool and dies with it.
        var counts = new Dictionary<VkDescriptorType, uint>();
        foreach (var entry in layout.Entries)
        {
            var type = VulkanMapping.Descriptor(entry.Kind, entry.HasDynamicOffset);
            counts[type] = counts.GetValueOrDefault(type) + 1;
        }

        if (counts.Count == 0)
        {
            counts[VkDescriptorType.VK_DESCRIPTOR_TYPE_UNIFORM_BUFFER] = 1;
        }

        var sizes = counts.Select(c => new VkDescriptorPoolSize { type = c.Key, descriptorCount = c.Value }).ToArray();
        VkDescriptorPool pool;
        fixed (VkDescriptorPoolSize* s = sizes)
        {
            var poolInfo = new VkDescriptorPoolCreateInfo
            {
                sType = VkStructureType.VK_STRUCTURE_TYPE_DESCRIPTOR_POOL_CREATE_INFO,
                maxSets = 1,
                poolSizeCount = (uint)sizes.Length,
                pPoolSizes = s,
            };
            _cx.Check(Vk.vkCreateDescriptorPool(_cx.Device, &poolInfo, null, &pool), "CreateBindGroup");
        }

        VkDescriptorSet set;
        try
        {
            var setLayout = layout.Layout;
            var allocate = new VkDescriptorSetAllocateInfo
            {
                sType = VkStructureType.VK_STRUCTURE_TYPE_DESCRIPTOR_SET_ALLOCATE_INFO,
                descriptorPool = pool,
                descriptorSetCount = 1,
                pSetLayouts = &setLayout,
            };
            _cx.Check(Vk.vkAllocateDescriptorSets(_cx.Device, &allocate, &set), "CreateBindGroup");
            WriteDescriptors(set, layout, descriptor.Entries);
        }
        catch
        {
            Vk.vkDestroyDescriptorPool(_cx.Device, pool, null);
            throw;
        }

        _bindGroups[handle.Value] = new BindGroupEntryRecord { Pool = pool, Set = set };
    }

    private void WriteDescriptors(VkDescriptorSet set, BindGroupLayoutEntryRecord layout, IReadOnlyList<BindGroupEntry> entries)
    {
        var writes = new VkWriteDescriptorSet[entries.Count];
        var buffers = new VkDescriptorBufferInfo[entries.Count];
        var images = new VkDescriptorImageInfo[entries.Count];
        for (var i = 0; i < entries.Count; i++)
        {
            var entry = entries[i];
            var declared = layout.Entries.First(e => e.Binding == entry.Binding);
            var type = VulkanMapping.Descriptor(declared.Kind, declared.HasDynamicOffset);
            writes[i] = new VkWriteDescriptorSet
            {
                sType = VkStructureType.VK_STRUCTURE_TYPE_WRITE_DESCRIPTOR_SET,
                dstSet = set,
                dstBinding = entry.Binding,
                descriptorCount = 1,
                descriptorType = type,
            };
            switch (declared.Kind)
            {
                case BindingKind.UniformBuffer or BindingKind.StorageBuffer or BindingKind.ReadOnlyStorageBuffer:
                    var buffer = Get(_buffers, entry.Buffer.Value, "Buffer");
                    buffers[i] = new VkDescriptorBufferInfo { buffer = buffer.Buffer, offset = entry.Offset, range = entry.Size == 0 ? buffer.Size - entry.Offset : entry.Size };
                    break;
                case BindingKind.Sampler:
                    images[i] = new VkDescriptorImageInfo { sampler = Get(_samplers, entry.Sampler.Value, "Sampler").Sampler };
                    break;
                default:
                    var texture = Get(_textures, entry.Texture.Value, "Texture");
                    images[i] = new VkDescriptorImageInfo { imageView = texture.BindView, imageLayout = VkImageLayout.VK_IMAGE_LAYOUT_GENERAL };
                    break;
            }
        }

        fixed (VkDescriptorBufferInfo* b = buffers)
        fixed (VkDescriptorImageInfo* im = images)
        fixed (VkWriteDescriptorSet* w = writes)
        {
            for (var i = 0; i < writes.Length; i++)
            {
                w[i].pBufferInfo = &b[i];
                w[i].pImageInfo = &im[i];
            }

            Vk.vkUpdateDescriptorSets(_cx.Device, (uint)writes.Length, w, 0, null);
        }
    }

    /// <inheritdoc />
    public void DestroyBindGroup(BindGroupHandle handle)
    {
        if (_bindGroups.TryRemove(handle.Value, out var entry))
        {
            Vk.vkDestroyDescriptorPool(_cx.Device, entry.Pool, null);
        }
    }

    // ---- teardown ----

    /// <summary>Waits for the GPU, then destroys everything the Backend made, the device and the instance. Safe to call twice.</summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        if (!_cx.IsLost)
        {
            try
            {
                Vk.vkDeviceWaitIdle(_cx.Device);
            }
            catch (Exception e) when (e is InvalidOperationException or EntryPointNotFoundException)
            {
                // Tearing down after a failure: destroy what can be destroyed.
            }
        }

        TearDownFrames();
        TearDownPresentation();
        foreach (var key in _bindGroups.Keys)
        {
            DestroyBindGroup(new BindGroupHandle(key));
        }

        foreach (var key in _renderPipelines.Keys)
        {
            DestroyRenderPipeline(new RenderPipelineHandle(key));
        }

        foreach (var key in _computePipelines.Keys)
        {
            DestroyComputePipeline(new ComputePipelineHandle(key));
        }

        foreach (var key in _pipelineLayouts.Keys)
        {
            DestroyPipelineLayout(new PipelineLayoutHandle(key));
        }

        foreach (var key in _bindGroupLayouts.Keys)
        {
            DestroyBindGroupLayout(new BindGroupLayoutHandle(key));
        }

        foreach (var key in _shaders.Keys)
        {
            DestroyShaderModule(new ShaderModuleHandle(key));
        }

        foreach (var key in _samplers.Keys)
        {
            DestroySampler(new SamplerHandle(key));
        }

        foreach (var key in _textures.Keys)
        {
            DestroyTexture(new TextureHandle(key));
        }

        foreach (var key in _buffers.Keys)
        {
            DestroyBuffer(new BufferHandle(key));
        }

        _cx.Dispose();
    }
}
