using System;

namespace DotNetGE.Rhi;

public sealed partial record Limits
{
    /// <summary>The largest width of a 1D texture.</summary>
    public uint MaxTextureDimension1D { get; init; } = 8192;

    /// <summary>The largest width, height or depth of a 3D texture.</summary>
    public uint MaxTextureDimension3D { get; init; } = 2048;

    /// <summary>The most bind groups plus vertex buffers a pipeline uses together.</summary>
    public uint MaxBindGroupsPlusVertexBuffers { get; init; } = 24;

    /// <summary>The most sampled textures a shader stage can use.</summary>
    public uint MaxSampledTexturesPerShaderStage { get; init; } = 16;

    /// <summary>The most samplers a shader stage can use.</summary>
    public uint MaxSamplersPerShaderStage { get; init; } = 16;

    /// <summary>The most storage buffers a shader stage can use.</summary>
    public uint MaxStorageBuffersPerShaderStage { get; init; } = 8;

    /// <summary>The most storage buffers the vertex stage can use.</summary>
    public uint MaxStorageBuffersInVertexStage { get; init; } = 8;

    /// <summary>The most storage buffers the fragment stage can use.</summary>
    public uint MaxStorageBuffersInFragmentStage { get; init; } = 8;

    /// <summary>The most storage textures a shader stage can use.</summary>
    public uint MaxStorageTexturesPerShaderStage { get; init; } = 4;

    /// <summary>The most storage textures the vertex stage can use.</summary>
    public uint MaxStorageTexturesInVertexStage { get; init; } = 4;

    /// <summary>The most storage textures the fragment stage can use.</summary>
    public uint MaxStorageTexturesInFragmentStage { get; init; } = 4;

    /// <summary>The most uniform buffers a shader stage can use.</summary>
    public uint MaxUniformBuffersPerShaderStage { get; init; } = 12;

    /// <summary>The most vertex attributes a pipeline can declare.</summary>
    public uint MaxVertexAttributes { get; init; } = 16;

    /// <summary>The largest array stride of a vertex buffer.</summary>
    public uint MaxVertexBufferArrayStride { get; init; } = 2048;

    /// <summary>The most inter-stage shader variables.</summary>
    public uint MaxInterStageShaderVariables { get; init; } = 16;

    /// <summary>The most bytes per sample all color attachments of a pass can take together.</summary>
    public uint MaxColorAttachmentBytesPerSample { get; init; } = 32;

    /// <summary>The most workgroup storage a compute shader can use, in bytes.</summary>
    public uint MaxComputeWorkgroupStorageSize { get; init; } = 16384;

    /// <summary>The most invocations in one workgroup.</summary>
    public uint MaxComputeInvocationsPerWorkgroup { get; init; } = 256;

    /// <summary>The largest workgroup size in x.</summary>
    public uint MaxComputeWorkgroupSizeX { get; init; } = 256;

    /// <summary>The largest workgroup size in y.</summary>
    public uint MaxComputeWorkgroupSizeY { get; init; } = 256;

    /// <summary>The largest workgroup size in z.</summary>
    public uint MaxComputeWorkgroupSizeZ { get; init; } = 64;

    /// <summary>The value of <paramref name="limit"/>.</summary>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="limit"/> is not a value of the enum.</exception>
    public ulong Get(Limit limit) => limit switch
    {
        Limit.MaxTextureDimension1D => MaxTextureDimension1D,
        Limit.MaxTextureDimension2D => MaxTextureDimension2D,
        Limit.MaxTextureDimension3D => MaxTextureDimension3D,
        Limit.MaxTextureArrayLayers => MaxTextureArrayLayers,
        Limit.MaxBindGroups => MaxBindGroups,
        Limit.MaxBindGroupsPlusVertexBuffers => MaxBindGroupsPlusVertexBuffers,
        Limit.MaxBindingsPerBindGroup => MaxBindingsPerBindGroup,
        Limit.MaxDynamicUniformBuffersPerPipelineLayout => MaxDynamicUniformBuffersPerPipelineLayout,
        Limit.MaxDynamicStorageBuffersPerPipelineLayout => MaxDynamicStorageBuffersPerPipelineLayout,
        Limit.MaxSampledTexturesPerShaderStage => MaxSampledTexturesPerShaderStage,
        Limit.MaxSamplersPerShaderStage => MaxSamplersPerShaderStage,
        Limit.MaxStorageBuffersPerShaderStage => MaxStorageBuffersPerShaderStage,
        Limit.MaxStorageBuffersInVertexStage => MaxStorageBuffersInVertexStage,
        Limit.MaxStorageBuffersInFragmentStage => MaxStorageBuffersInFragmentStage,
        Limit.MaxStorageTexturesPerShaderStage => MaxStorageTexturesPerShaderStage,
        Limit.MaxStorageTexturesInVertexStage => MaxStorageTexturesInVertexStage,
        Limit.MaxStorageTexturesInFragmentStage => MaxStorageTexturesInFragmentStage,
        Limit.MaxUniformBuffersPerShaderStage => MaxUniformBuffersPerShaderStage,
        Limit.MaxUniformBufferBindingSize => MaxUniformBufferBindingSize,
        Limit.MaxStorageBufferBindingSize => MaxStorageBufferBindingSize,
        Limit.MinUniformBufferOffsetAlignment => MinUniformBufferOffsetAlignment,
        Limit.MinStorageBufferOffsetAlignment => MinStorageBufferOffsetAlignment,
        Limit.MaxVertexBuffers => MaxVertexBuffers,
        Limit.MaxBufferSize => MaxBufferSize,
        Limit.MaxVertexAttributes => MaxVertexAttributes,
        Limit.MaxVertexBufferArrayStride => MaxVertexBufferArrayStride,
        Limit.MaxInterStageShaderVariables => MaxInterStageShaderVariables,
        Limit.MaxColorAttachments => MaxColorAttachments,
        Limit.MaxColorAttachmentBytesPerSample => MaxColorAttachmentBytesPerSample,
        Limit.MaxComputeWorkgroupStorageSize => MaxComputeWorkgroupStorageSize,
        Limit.MaxComputeInvocationsPerWorkgroup => MaxComputeInvocationsPerWorkgroup,
        Limit.MaxComputeWorkgroupSizeX => MaxComputeWorkgroupSizeX,
        Limit.MaxComputeWorkgroupSizeY => MaxComputeWorkgroupSizeY,
        Limit.MaxComputeWorkgroupSizeZ => MaxComputeWorkgroupSizeZ,
        Limit.MaxComputeWorkgroupsPerDimension => MaxComputeWorkgroupsPerDimension,
        _ => throw new ArgumentOutOfRangeException(nameof(limit), limit, "Not a Limit."),
    };

    /// <summary>A copy with <paramref name="limit"/> set to <paramref name="value"/> (a 32-bit limit saturates at <see cref="uint.MaxValue"/>).</summary>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="limit"/> is not a value of the enum.</exception>
    public Limits With(Limit limit, ulong value)
    {
        var narrow = (uint)Math.Min(value, uint.MaxValue);
        return limit switch
        {
            Limit.MaxTextureDimension1D => this with { MaxTextureDimension1D = narrow },
            Limit.MaxTextureDimension2D => this with { MaxTextureDimension2D = narrow },
            Limit.MaxTextureDimension3D => this with { MaxTextureDimension3D = narrow },
            Limit.MaxTextureArrayLayers => this with { MaxTextureArrayLayers = narrow },
            Limit.MaxBindGroups => this with { MaxBindGroups = narrow },
            Limit.MaxBindGroupsPlusVertexBuffers => this with { MaxBindGroupsPlusVertexBuffers = narrow },
            Limit.MaxBindingsPerBindGroup => this with { MaxBindingsPerBindGroup = narrow },
            Limit.MaxDynamicUniformBuffersPerPipelineLayout => this with { MaxDynamicUniformBuffersPerPipelineLayout = narrow },
            Limit.MaxDynamicStorageBuffersPerPipelineLayout => this with { MaxDynamicStorageBuffersPerPipelineLayout = narrow },
            Limit.MaxSampledTexturesPerShaderStage => this with { MaxSampledTexturesPerShaderStage = narrow },
            Limit.MaxSamplersPerShaderStage => this with { MaxSamplersPerShaderStage = narrow },
            Limit.MaxStorageBuffersPerShaderStage => this with { MaxStorageBuffersPerShaderStage = narrow },
            Limit.MaxStorageBuffersInVertexStage => this with { MaxStorageBuffersInVertexStage = narrow },
            Limit.MaxStorageBuffersInFragmentStage => this with { MaxStorageBuffersInFragmentStage = narrow },
            Limit.MaxStorageTexturesPerShaderStage => this with { MaxStorageTexturesPerShaderStage = narrow },
            Limit.MaxStorageTexturesInVertexStage => this with { MaxStorageTexturesInVertexStage = narrow },
            Limit.MaxStorageTexturesInFragmentStage => this with { MaxStorageTexturesInFragmentStage = narrow },
            Limit.MaxUniformBuffersPerShaderStage => this with { MaxUniformBuffersPerShaderStage = narrow },
            Limit.MaxUniformBufferBindingSize => this with { MaxUniformBufferBindingSize = value },
            Limit.MaxStorageBufferBindingSize => this with { MaxStorageBufferBindingSize = value },
            Limit.MinUniformBufferOffsetAlignment => this with { MinUniformBufferOffsetAlignment = narrow },
            Limit.MinStorageBufferOffsetAlignment => this with { MinStorageBufferOffsetAlignment = narrow },
            Limit.MaxVertexBuffers => this with { MaxVertexBuffers = narrow },
            Limit.MaxBufferSize => this with { MaxBufferSize = value },
            Limit.MaxVertexAttributes => this with { MaxVertexAttributes = narrow },
            Limit.MaxVertexBufferArrayStride => this with { MaxVertexBufferArrayStride = narrow },
            Limit.MaxInterStageShaderVariables => this with { MaxInterStageShaderVariables = narrow },
            Limit.MaxColorAttachments => this with { MaxColorAttachments = narrow },
            Limit.MaxColorAttachmentBytesPerSample => this with { MaxColorAttachmentBytesPerSample = narrow },
            Limit.MaxComputeWorkgroupStorageSize => this with { MaxComputeWorkgroupStorageSize = narrow },
            Limit.MaxComputeInvocationsPerWorkgroup => this with { MaxComputeInvocationsPerWorkgroup = narrow },
            Limit.MaxComputeWorkgroupSizeX => this with { MaxComputeWorkgroupSizeX = narrow },
            Limit.MaxComputeWorkgroupSizeY => this with { MaxComputeWorkgroupSizeY = narrow },
            Limit.MaxComputeWorkgroupSizeZ => this with { MaxComputeWorkgroupSizeZ = narrow },
            Limit.MaxComputeWorkgroupsPerDimension => this with { MaxComputeWorkgroupsPerDimension = narrow },
            _ => throw new ArgumentOutOfRangeException(nameof(limit), limit, "Not a Limit."),
        };
    }
}
