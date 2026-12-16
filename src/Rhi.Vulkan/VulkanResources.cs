using System.Collections.Generic;
using DotNetGE.Bindings.Vulkan;

namespace DotNetGE.Rhi.Vulkan;

// The Backend's records of what each RHI handle names. They are plain data; the Backend owns creation and destruction.

internal sealed class BufferEntry
{
    public VkBuffer Buffer;
    public VkDeviceMemory Memory;
    public ulong Size;
}

internal sealed class TextureEntry
{
    public VkImage Image;
    public VkDeviceMemory Memory;

    /// <summary>A view of mip 0, layer 0 as a 2D image: what a render pass attaches.</summary>
    public VkImageView AttachView;

    /// <summary>A view of every mip and layer: what a bind group binds. A 2D array when the texture has layers.</summary>
    public VkImageView BindView;

    public TextureFormat Format;
    public uint Width;
    public uint Height;
    public uint Layers;
    public uint Mips;
    public bool IsDepth;

    /// <summary>False for a swapchain image, which the swapchain owns.</summary>
    public bool Owned = true;

    public uint BytesPerTexel => TextureFormats.BytesPerTexel(Format);
}

internal sealed class SamplerEntry
{
    public VkSampler Sampler;
}

internal sealed class ShaderEntry
{
    public VkShaderModule Module;
}

internal sealed class BindGroupLayoutEntryRecord
{
    public VkDescriptorSetLayout Layout;
    public BindGroupLayoutEntry[] Entries = [];
}

internal sealed class PipelineLayoutEntry
{
    public VkPipelineLayout Layout;
    public int GroupCount;
}

internal sealed class BindGroupEntryRecord
{
    public VkDescriptorPool Pool;
    public VkDescriptorSet Set;
}

internal sealed class PipelineEntry
{
    public VkPipeline Pipeline;
    public VkPipelineLayout Layout;
    public int GroupCount;
}

/// <summary>A command pool with the one primary command buffer allocated from it. Each Command Encoder records on its own, so a pool is only ever used by one thread at a time.</summary>
internal sealed class CommandSlot
{
    public VkCommandPool Pool;
    public VkCommandBuffer Buffer;
}

/// <summary>A host-visible, persistently mapped buffer that Queue writes are copied into on their way to the GPU.</summary>
internal sealed unsafe class StagingChunk
{
    public VkBuffer Buffer;
    public VkDeviceMemory Memory;
    public byte* Mapped;
    public ulong Size;
    public ulong Used;
}

/// <summary>A readback in flight: the host-visible buffer the GPU copies into, and the <see cref="Readback"/> to answer when the Frame has finished.</summary>
internal sealed unsafe class PendingReadback
{
    public VkBuffer Buffer;
    public VkDeviceMemory Memory;
    public byte* Mapped;
    public int Size;
    public required Readback Target;
}

/// <summary>A Frame handed to the GPU: the fence that says it finished and everything that can be reused or answered once it has.</summary>
internal sealed class FrameRecord
{
    public ulong Index;
    public VkFence Fence;
    public List<CommandSlot> Slots = [];
    public List<StagingChunk> Chunks = [];
    public List<PendingReadback> Readbacks = [];
}
