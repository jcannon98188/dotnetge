using System;
using System.Collections.Generic;

namespace DotNetGE.Rhi;

// Descriptors carry only handles, enums, numbers and inline strings, never object references: the recording model must stay
// serialisable for the browser Backend's Command Stream (ADR 0021).

/// <summary>Describes a buffer.</summary>
public sealed record BufferDescriptor(ulong Size, BufferUsage Usage, string? Label = null);

/// <summary>Describes a 2D texture, or an array of them when <see cref="DepthOrArrayLayers"/> is above 1.</summary>
public sealed record TextureDescriptor(uint Width, uint Height, TextureFormat Format, TextureUsage Usage, uint DepthOrArrayLayers = 1, uint MipLevelCount = 1, string? Label = null);

/// <summary>Describes a sampler.</summary>
public sealed record SamplerDescriptor
{
    /// <summary>Addressing of the U coordinate.</summary>
    public AddressMode AddressModeU { get; init; } = AddressMode.ClampToEdge;

    /// <summary>Addressing of the V coordinate.</summary>
    public AddressMode AddressModeV { get; init; } = AddressMode.ClampToEdge;

    /// <summary>Addressing of the W coordinate.</summary>
    public AddressMode AddressModeW { get; init; } = AddressMode.ClampToEdge;

    /// <summary>Magnification filter.</summary>
    public FilterMode MagFilter { get; init; } = FilterMode.Nearest;

    /// <summary>Minification filter.</summary>
    public FilterMode MinFilter { get; init; } = FilterMode.Nearest;

    /// <summary>Filter between mip levels.</summary>
    public FilterMode MipmapFilter { get; init; } = FilterMode.Nearest;

    /// <summary>A debug name forwarded to the Backend's native labelling.</summary>
    public string? Label { get; init; }
}

/// <summary>Describes a precompiled shader module: a blob tagged with its format.</summary>
public sealed record ShaderModuleDescriptor(ShaderFormat Format, ReadOnlyMemory<byte> Code, string? Label = null);

/// <summary>One binding of a bind group layout.</summary>
public readonly record struct BindGroupLayoutEntry(uint Binding, ShaderStage Visibility, BindingKind Kind, bool HasDynamicOffset = false, ulong MinBindingSize = 0, TextureSampleType SampleType = TextureSampleType.Float);

/// <summary>Describes a bind group layout.</summary>
public sealed record BindGroupLayoutDescriptor(IReadOnlyList<BindGroupLayoutEntry> Entries, string? Label = null);

/// <summary>Describes a pipeline layout: the bind group layouts of groups 0, 1, 2 and so on.</summary>
public sealed record PipelineLayoutDescriptor(IReadOnlyList<BindGroupLayoutHandle> BindGroupLayouts, string? Label = null);

/// <summary>One resource bound by a bind group: exactly one of the three handles is set.</summary>
public readonly record struct BindGroupEntry(uint Binding, BufferHandle Buffer, TextureHandle Texture, SamplerHandle Sampler, ulong Offset, ulong Size)
{
    /// <summary>Binds a range of a buffer; a <paramref name="size"/> of 0 means the rest of the buffer.</summary>
    public static BindGroupEntry ForBuffer(uint binding, BufferHandle buffer, ulong offset = 0, ulong size = 0) => new(binding, buffer, default, default, offset, size);

    /// <summary>Binds a texture.</summary>
    public static BindGroupEntry ForTexture(uint binding, TextureHandle texture) => new(binding, default, texture, default, 0, 0);

    /// <summary>Binds a sampler.</summary>
    public static BindGroupEntry ForSampler(uint binding, SamplerHandle sampler) => new(binding, default, default, sampler, 0, 0);
}

/// <summary>Describes a bind group: the resources for every binding of a layout.</summary>
public sealed record BindGroupDescriptor(BindGroupLayoutHandle Layout, IReadOnlyList<BindGroupEntry> Entries, string? Label = null);

/// <summary>A shader module and the entry point a pipeline stage runs.</summary>
public readonly record struct ProgrammableStage(ShaderModuleHandle Module, string EntryPoint);

/// <summary>One attribute of a vertex buffer.</summary>
public readonly record struct VertexAttribute(VertexFormat Format, ulong Offset, uint ShaderLocation);

/// <summary>The layout of one vertex buffer slot.</summary>
public sealed record VertexBufferLayout(ulong ArrayStride, IReadOnlyList<VertexAttribute> Attributes);

/// <summary>
/// A depth bias (polygon offset): <c>constant</c> units of the depth format's smallest resolvable difference plus <c>slope scale</c> times the triangle's largest depth slope, with the sum limited to
/// <c>clamp</c> (a positive clamp caps the bias from above, a negative one from below, zero means unclamped). Positive bias moves the fragment away from the camera for the default depth range.
/// The units follow WebGPU's <c>depthBias</c>, <c>depthBiasSlopeScale</c> and <c>depthBiasClamp</c>, and every Backend applies the formula of its API for the depth format.
/// </summary>
public readonly record struct DepthBias(int Constant = 0, float SlopeScale = 0f, float Clamp = 0f)
{
    /// <summary>True when this bias changes nothing.</summary>
    public bool IsZero => Constant == 0 && SlopeScale == 0f && Clamp == 0f;
}

/// <summary>Describes a render pipeline.</summary>
public sealed record RenderPipelineDescriptor(PipelineLayoutHandle Layout, ProgrammableStage Vertex)
{
    /// <summary>The fragment stage, if any.</summary>
    public ProgrammableStage? Fragment { get; init; }

    /// <summary>The formats of the color attachments this pipeline renders to, by attachment index.</summary>
    public IReadOnlyList<TextureFormat> ColorFormats { get; init; } = [];

    /// <summary>The depth attachment's format, or <see cref="TextureFormat.Undefined"/> for none.</summary>
    public TextureFormat DepthFormat { get; init; }

    /// <summary>How the fragment output blends with the color attachments; opaque by default.</summary>
    public BlendMode Blend { get; init; }

    /// <summary>How vertices form primitives.</summary>
    public PrimitiveTopology Topology { get; init; } = PrimitiveTopology.TriangleList;

    /// <summary>Which faces of a triangle are discarded; none by default.</summary>
    public CullMode CullMode { get; init; }

    /// <summary>The winding order of a front face; counterclockwise by default, as in glTF and WebGPU.</summary>
    public FrontFace FrontFace { get; init; }

    /// <summary>The offset added to the depth of every triangle fragment before the depth test and the depth write; none by default. Zero is the only valid value for line and point topologies. Ignored when there is no depth attachment.</summary>
    public DepthBias DepthBias { get; init; }

    /// <summary>Whether a fragment that passes the depth test writes its depth to the depth attachment; true by default. Ignored when there is no depth attachment.</summary>
    public bool DepthWriteEnabled { get; init; } = true;

    /// <summary>The vertex buffer slots the pipeline reads, by slot.</summary>
    public IReadOnlyList<VertexBufferLayout> VertexBuffers { get; init; } = [];

    /// <summary>A debug name forwarded to the Backend's native labelling.</summary>
    public string? Label { get; init; }
}

/// <summary>Describes a compute pipeline.</summary>
public sealed record ComputePipelineDescriptor(PipelineLayoutHandle Layout, ProgrammableStage Compute, string? Label = null);

/// <summary>A color value.</summary>
public readonly record struct Color(float R, float G, float B, float A);

/// <summary>A color attachment of a render pass.</summary>
public readonly record struct RenderPassColorAttachment(TextureHandle Texture, LoadOp LoadOp, StoreOp StoreOp, Color ClearValue = default);

/// <summary>The depth attachment of a render pass.</summary>
public readonly record struct RenderPassDepthAttachment(TextureHandle Texture, LoadOp LoadOp, StoreOp StoreOp, float ClearDepth = 1f);

/// <summary>Describes a render pass with explicit load and store operations.</summary>
public sealed record RenderPassDescriptor(IReadOnlyList<RenderPassColorAttachment> ColorAttachments, RenderPassDepthAttachment? Depth = null, string? Label = null);

/// <summary>The part of a texture a Queue write fills.</summary>
public readonly record struct TextureWriteRegion(uint MipLevel, uint OriginX, uint OriginY, uint Width, uint Height, uint BytesPerRow);
