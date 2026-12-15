using System.Globalization;

namespace DotNetGE.Rhi;

/// <summary>
/// The bit layout shared by every GPU handle (ADR 0008, ADR 0021): the low 32 bits are a slot in a dense per-type table and the high
/// 32 bits are the slot's generation, which starts at 1 and increases each time the slot is reused, so the all-zero value is never a
/// live handle and a stale handle never matches a reused slot.
/// </summary>
public static class GpuHandle
{
    /// <summary>Packs a slot and a generation.</summary>
    public static ulong Pack(uint slot, uint generation) => ((ulong)generation << 32) | slot;

    /// <summary>The slot of a handle value.</summary>
    public static uint Slot(ulong value) => (uint)value;

    /// <summary>The generation of a handle value.</summary>
    public static uint Generation(ulong value) => (uint)(value >> 32);

    internal static string Format(string kind, ulong value) =>
        value == 0 ? kind + "(null)" : string.Create(CultureInfo.InvariantCulture, $"{kind}(slot {Slot(value)}, generation {Generation(value)})");
}

/// <summary>A generational handle to a <see cref="Device"/> buffer.</summary>
public readonly record struct BufferHandle(ulong Value)
{
    /// <summary>True for <c>default</c>, which no Device ever issues.</summary>
    public bool IsNull => Value == 0;

    /// <inheritdoc />
    public override string ToString() => GpuHandle.Format("Buffer", Value);
}

/// <summary>A generational handle to a texture.</summary>
public readonly record struct TextureHandle(ulong Value)
{
    /// <summary>True for <c>default</c>, which no Device ever issues.</summary>
    public bool IsNull => Value == 0;

    /// <inheritdoc />
    public override string ToString() => GpuHandle.Format("Texture", Value);
}

/// <summary>A generational handle to a sampler.</summary>
public readonly record struct SamplerHandle(ulong Value)
{
    /// <summary>True for <c>default</c>, which no Device ever issues.</summary>
    public bool IsNull => Value == 0;

    /// <inheritdoc />
    public override string ToString() => GpuHandle.Format("Sampler", Value);
}

/// <summary>A generational handle to a precompiled shader module.</summary>
public readonly record struct ShaderModuleHandle(ulong Value)
{
    /// <summary>True for <c>default</c>, which no Device ever issues.</summary>
    public bool IsNull => Value == 0;

    /// <inheritdoc />
    public override string ToString() => GpuHandle.Format("ShaderModule", Value);
}

/// <summary>A generational handle to a bind group layout.</summary>
public readonly record struct BindGroupLayoutHandle(ulong Value)
{
    /// <summary>True for <c>default</c>, which no Device ever issues.</summary>
    public bool IsNull => Value == 0;

    /// <inheritdoc />
    public override string ToString() => GpuHandle.Format("BindGroupLayout", Value);
}

/// <summary>A generational handle to a pipeline layout.</summary>
public readonly record struct PipelineLayoutHandle(ulong Value)
{
    /// <summary>True for <c>default</c>, which no Device ever issues.</summary>
    public bool IsNull => Value == 0;

    /// <inheritdoc />
    public override string ToString() => GpuHandle.Format("PipelineLayout", Value);
}

/// <summary>A generational handle to a bind group.</summary>
public readonly record struct BindGroupHandle(ulong Value)
{
    /// <summary>True for <c>default</c>, which no Device ever issues.</summary>
    public bool IsNull => Value == 0;

    /// <inheritdoc />
    public override string ToString() => GpuHandle.Format("BindGroup", Value);
}

/// <summary>A generational handle to a render pipeline.</summary>
public readonly record struct RenderPipelineHandle(ulong Value)
{
    /// <summary>True for <c>default</c>, which no Device ever issues.</summary>
    public bool IsNull => Value == 0;

    /// <inheritdoc />
    public override string ToString() => GpuHandle.Format("RenderPipeline", Value);
}

/// <summary>A generational handle to a compute pipeline.</summary>
public readonly record struct ComputePipelineHandle(ulong Value)
{
    /// <summary>True for <c>default</c>, which no Device ever issues.</summary>
    public bool IsNull => Value == 0;

    /// <inheritdoc />
    public override string ToString() => GpuHandle.Format("ComputePipeline", Value);
}
