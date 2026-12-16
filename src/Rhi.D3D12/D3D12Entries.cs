using System.Collections.Generic;
using DotNetGE.Bindings.D3D12;
using D3dTopology = DotNetGE.Bindings.D3D12.PrimitiveTopology;

namespace DotNetGE.Rhi.D3D12;

/// <summary>A buffer: the committed resource, rounded up to a multiple of 256 bytes, and the logical size the Game asked for.</summary>
internal sealed unsafe class BufferEntry
{
    public void* Resource;
    public ulong Size;
    public ulong Address;
    public ResourceStates State;
}

/// <summary>A texture: the committed resource, its description and the render or depth view of mip 0, layer 0.</summary>
internal sealed unsafe class TextureEntry
{
    public void* Resource;
    public TextureFormat RhiFormat;
    public ResourceDesc Desc;
    public Format ViewFormat;
    public Format CopyFormat;
    public uint Width;
    public uint Height;
    public uint Layers;
    public uint Mips;
    public uint BytesPerTexel;
    public bool IsDepth;
    public bool HasAttachmentView;

    /// <summary>False for a swapchain buffer: the swapchain owns the resource and its render target view, so destroying the entry releases neither.</summary>
    public bool Owned = true;

    public DescriptorBlock AttachmentBlock;
    public ResourceStates State;
}

internal sealed class SamplerEntry
{
    public SamplerDesc Desc;
}

/// <summary>A shader module: the DXIL container of each entry point.</summary>
internal sealed class ShaderEntry
{
    public Dictionary<string, byte[]> Entries = [];
}

/// <summary>Where a layout entry's descriptor lives: a class (views or samplers) and its position in that class's table, in binding order.</summary>
internal readonly record struct LayoutSlot(BindGroupLayoutEntry Entry, bool IsSampler, uint Index);

internal sealed class BindGroupLayoutRecord
{
    public LayoutSlot[] Slots = [];
    public uint ViewCount;
    public uint SamplerCount;
    public int DynamicCount;
}

internal sealed unsafe class PipelineLayoutEntry
{
    public void* RootSignature;
    public BindGroupLayoutRecord[] Groups = [];
    public int[] ViewParameter = [];
    public int[] SamplerParameter = [];

    /// <summary>The root parameter of the one 32-bit constant a vertex shader adds to its instance index (the draw's first instance), after the descriptor tables.</summary>
    public int FirstInstanceParameter;
    public bool UsesUav;
}

/// <summary>One descriptor of a bind group's view table, resolved: what it views and the range of it.</summary>
internal sealed class BoundView
{
    public BindingKind Kind;
    public uint Slot;
    public BufferEntry? Buffer;
    public TextureEntry? Texture;
    public ulong Offset;
    public ulong Size;
    public bool Dynamic;
}

internal sealed class BindGroupRecord
{
    public BindGroupLayoutRecord Layout = null!;
    public BoundView[] Views = [];
    public DescriptorBlock ViewBlock;
    public DescriptorBlock SamplerBlock;
}

internal sealed unsafe class PipelineEntry
{
    public void* State;
    public PipelineLayoutEntry Layout = null!;
    public D3dTopology Topology;
    public uint[] VertexStrides = [];
    public bool IsCompute;
}
