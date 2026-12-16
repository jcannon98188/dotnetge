using System.Collections.Generic;

namespace DotNetGE.Rhi;

/// <summary>
/// The limits a Device was created with (ADR 0008). The defaults are the Baseline: WebGPU's default limits, which every Backend
/// guarantees. A Backend requests exactly the larger of each declared minimum and the Baseline.
/// </summary>
public sealed partial record Limits
{
    /// <summary>The Baseline.</summary>
    public static Limits Baseline { get; } = new();

    /// <summary>The largest width or height of a 2D texture.</summary>
    public uint MaxTextureDimension2D { get; init; } = 8192;

    /// <summary>The most array layers of a texture.</summary>
    public uint MaxTextureArrayLayers { get; init; } = 256;

    /// <summary>The most bind groups a pipeline layout has.</summary>
    public uint MaxBindGroups { get; init; } = 4;

    /// <summary>The most bindings in one bind group layout.</summary>
    public uint MaxBindingsPerBindGroup { get; init; } = 1000;

    /// <summary>The most dynamic-offset uniform buffers in one pipeline layout.</summary>
    public uint MaxDynamicUniformBuffersPerPipelineLayout { get; init; } = 8;

    /// <summary>The most dynamic-offset storage buffers in one pipeline layout.</summary>
    public uint MaxDynamicStorageBuffersPerPipelineLayout { get; init; } = 4;

    /// <summary>The largest range a uniform buffer binding covers.</summary>
    public ulong MaxUniformBufferBindingSize { get; init; } = 65536;

    /// <summary>The largest range a storage buffer binding covers.</summary>
    public ulong MaxStorageBufferBindingSize { get; init; } = 134_217_728;

    /// <summary>The alignment of a uniform buffer binding's offset, dynamic or not.</summary>
    public uint MinUniformBufferOffsetAlignment { get; init; } = 256;

    /// <summary>The alignment of a storage buffer binding's offset, dynamic or not.</summary>
    public uint MinStorageBufferOffsetAlignment { get; init; } = 256;

    /// <summary>The most vertex buffer slots.</summary>
    public uint MaxVertexBuffers { get; init; } = 8;

    /// <summary>The largest buffer.</summary>
    public ulong MaxBufferSize { get; init; } = 268_435_456;

    /// <summary>The most color attachments in a render pass.</summary>
    public uint MaxColorAttachments { get; init; } = 8;

    /// <summary>The most workgroups a dispatch may launch in each dimension.</summary>
    public uint MaxComputeWorkgroupsPerDimension { get; init; } = 65535;
}

/// <summary>What a Backend tells the Device about itself.</summary>
/// <param name="Limits">The limits the Backend created its device with.</param>
/// <param name="Features">The names of the optional Features it advertises, none in V1's Baseline-only Backends.</param>
/// <param name="ExecutesGpuWork">True when submitted work really runs, so result Cases (clears, copies, readback) apply; false for the null Backend.</param>
public sealed record BackendCapabilities(Limits Limits, IReadOnlyList<string> Features, bool ExecutesGpuWork)
{
    /// <summary>
    /// The one shader format the Backend consumes: SPIR-V for Vulkan, WGSL for WebGPU. The Device rejects a shader module of any other format, so a
    /// Renderer that bakes every format (ADR 0009) picks the one this names. The null Backend accepts WGSL.
    /// </summary>
    public ShaderFormat ShaderFormat { get; init; } = ShaderFormat.Wgsl;
}
