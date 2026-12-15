using System;
using System.Collections.Generic;

namespace DotNetGE.Rhi;

/// <summary>
/// A numeric limit a Game can require a minimum of (ADR 0022). The 35 values mirror WebGPU's limits, names and defaults, except
/// <c>maxImmediateSize</c>: immediates are not in V1. Like <see cref="Feature"/> the enum is append-only.
/// </summary>
/// <remarks>
/// For the two alignment limits (<see cref="MinUniformBufferOffsetAlignment"/> and <see cref="MinStorageBufferOffsetAlignment"/>) lower is better,
/// so a declaration names the largest value the code tolerates.
/// </remarks>
public enum Limit
{
    /// <summary><c>maxTextureDimension1D</c>.</summary>
    MaxTextureDimension1D = 0,

    /// <summary><c>maxTextureDimension2D</c>.</summary>
    MaxTextureDimension2D = 1,

    /// <summary><c>maxTextureDimension3D</c>.</summary>
    MaxTextureDimension3D = 2,

    /// <summary><c>maxTextureArrayLayers</c>.</summary>
    MaxTextureArrayLayers = 3,

    /// <summary><c>maxBindGroups</c>.</summary>
    MaxBindGroups = 4,

    /// <summary><c>maxBindGroupsPlusVertexBuffers</c>.</summary>
    MaxBindGroupsPlusVertexBuffers = 5,

    /// <summary><c>maxBindingsPerBindGroup</c>.</summary>
    MaxBindingsPerBindGroup = 6,

    /// <summary><c>maxDynamicUniformBuffersPerPipelineLayout</c>.</summary>
    MaxDynamicUniformBuffersPerPipelineLayout = 7,

    /// <summary><c>maxDynamicStorageBuffersPerPipelineLayout</c>.</summary>
    MaxDynamicStorageBuffersPerPipelineLayout = 8,

    /// <summary><c>maxSampledTexturesPerShaderStage</c>.</summary>
    MaxSampledTexturesPerShaderStage = 9,

    /// <summary><c>maxSamplersPerShaderStage</c>.</summary>
    MaxSamplersPerShaderStage = 10,

    /// <summary><c>maxStorageBuffersPerShaderStage</c>.</summary>
    MaxStorageBuffersPerShaderStage = 11,

    /// <summary><c>maxStorageBuffersInVertexStage</c>.</summary>
    MaxStorageBuffersInVertexStage = 12,

    /// <summary><c>maxStorageBuffersInFragmentStage</c>.</summary>
    MaxStorageBuffersInFragmentStage = 13,

    /// <summary><c>maxStorageTexturesPerShaderStage</c>.</summary>
    MaxStorageTexturesPerShaderStage = 14,

    /// <summary><c>maxStorageTexturesInVertexStage</c>.</summary>
    MaxStorageTexturesInVertexStage = 15,

    /// <summary><c>maxStorageTexturesInFragmentStage</c>.</summary>
    MaxStorageTexturesInFragmentStage = 16,

    /// <summary><c>maxUniformBuffersPerShaderStage</c>.</summary>
    MaxUniformBuffersPerShaderStage = 17,

    /// <summary><c>maxUniformBufferBindingSize</c>.</summary>
    MaxUniformBufferBindingSize = 18,

    /// <summary><c>maxStorageBufferBindingSize</c>.</summary>
    MaxStorageBufferBindingSize = 19,

    /// <summary><c>minUniformBufferOffsetAlignment</c>: lower is better.</summary>
    MinUniformBufferOffsetAlignment = 20,

    /// <summary><c>minStorageBufferOffsetAlignment</c>: lower is better.</summary>
    MinStorageBufferOffsetAlignment = 21,

    /// <summary><c>maxVertexBuffers</c>.</summary>
    MaxVertexBuffers = 22,

    /// <summary><c>maxBufferSize</c>.</summary>
    MaxBufferSize = 23,

    /// <summary><c>maxVertexAttributes</c>.</summary>
    MaxVertexAttributes = 24,

    /// <summary><c>maxVertexBufferArrayStride</c>.</summary>
    MaxVertexBufferArrayStride = 25,

    /// <summary><c>maxInterStageShaderVariables</c>.</summary>
    MaxInterStageShaderVariables = 26,

    /// <summary><c>maxColorAttachments</c>.</summary>
    MaxColorAttachments = 27,

    /// <summary><c>maxColorAttachmentBytesPerSample</c>.</summary>
    MaxColorAttachmentBytesPerSample = 28,

    /// <summary><c>maxComputeWorkgroupStorageSize</c>.</summary>
    MaxComputeWorkgroupStorageSize = 29,

    /// <summary><c>maxComputeInvocationsPerWorkgroup</c>.</summary>
    MaxComputeInvocationsPerWorkgroup = 30,

    /// <summary><c>maxComputeWorkgroupSizeX</c>.</summary>
    MaxComputeWorkgroupSizeX = 31,

    /// <summary><c>maxComputeWorkgroupSizeY</c>.</summary>
    MaxComputeWorkgroupSizeY = 32,

    /// <summary><c>maxComputeWorkgroupSizeZ</c>.</summary>
    MaxComputeWorkgroupSizeZ = 33,

    /// <summary><c>maxComputeWorkgroupsPerDimension</c>.</summary>
    MaxComputeWorkgroupsPerDimension = 34,
}

/// <summary>The WebGPU names of <see cref="Limit"/>s and how a value is compared.</summary>
public static class LimitNames
{
    /// <summary>The number of <see cref="Limit"/>s in V1.</summary>
    public const int Count = 35;

    /// <summary>The WebGPU name of <paramref name="limit"/>, such as <c>maxStorageBuffersPerShaderStage</c>.</summary>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="limit"/> is not a value of the enum.</exception>
    public static string ToName(this Limit limit)
    {
        if (!IsDefined(limit))
        {
            throw new ArgumentOutOfRangeException(nameof(limit), limit, "Not a Limit.");
        }

        var pascal = limit.ToString();
        return string.Concat(char.ToLowerInvariant(pascal[0]).ToString(), pascal.AsSpan(1));
    }

    /// <summary>True for the two alignment limits, where a lower value is better and a declaration is the largest value the code tolerates.</summary>
    public static bool IsLowerBetter(this Limit limit) => limit is Limit.MinUniformBufferOffsetAlignment or Limit.MinStorageBufferOffsetAlignment;

    /// <summary>True when an adapter's <paramref name="actual"/> value meets a declared <paramref name="required"/> one.</summary>
    public static bool IsMet(this Limit limit, ulong required, ulong actual) => limit.IsLowerBetter() ? actual <= required : actual >= required;

    /// <summary>Every Limit, in declaration order.</summary>
    public static IReadOnlyList<Limit> All { get; } = CreateAll();

    private static bool IsDefined(Limit limit) => (uint)limit < Count;

    private static Limit[] CreateAll()
    {
        var all = new Limit[Count];
        for (var i = 0; i < all.Length; i++)
        {
            all[i] = (Limit)i;
        }

        return all;
    }
}
