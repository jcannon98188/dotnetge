using System;

namespace DotNetGE.Rhi;

/// <summary>
/// The named misuses the managed validation layer reports (ADR 0008). A name is stable: tests and tools match on it, never on the message.
/// </summary>
public enum ValidationError
{
    /// <summary>A handle is the null handle (<c>default</c>).</summary>
    NullHandle,

    /// <summary>A handle's slot has been reused or released: the handle no longer refers to anything.</summary>
    StaleHandle,

    /// <summary>A handle was destroyed; its real destruction is still deferred but it may not be used by new work.</summary>
    UseAfterDestroy,

    /// <summary>A handle was destroyed twice.</summary>
    DoubleDestroy,

    /// <summary>A buffer descriptor is invalid (zero size, no usage, over the size limit).</summary>
    InvalidBufferDescriptor,

    /// <summary>A texture descriptor is invalid.</summary>
    InvalidTextureDescriptor,

    /// <summary>A sampler descriptor is invalid.</summary>
    InvalidSamplerDescriptor,

    /// <summary>A shader module descriptor is invalid (no format, empty blob).</summary>
    InvalidShaderModule,

    /// <summary>A bind group layout is invalid (duplicate binding, too many bindings, unsupported dynamic offset).</summary>
    InvalidBindGroupLayout,

    /// <summary>A pipeline layout is invalid (too many bind groups or dynamic buffers).</summary>
    InvalidPipelineLayout,

    /// <summary>A bind group does not match its layout (a missing, extra, duplicate or wrong-kind binding).</summary>
    BindGroupLayoutMismatch,

    /// <summary>A binding's range lies outside its buffer, exceeds a binding limit, or is not aligned.</summary>
    BindingOutOfBounds,

    /// <summary>A render pipeline descriptor is invalid.</summary>
    InvalidRenderPipeline,

    /// <summary>A compute pipeline descriptor is invalid.</summary>
    InvalidComputePipeline,

    /// <summary>A buffer is used in a way its usage flags do not allow.</summary>
    BufferUsageMismatch,

    /// <summary>A texture is used in a way its usage flags do not allow.</summary>
    TextureUsageMismatch,

    /// <summary>A range reaches past the end of its buffer.</summary>
    BufferOutOfBounds,

    /// <summary>A Queue write has a misaligned offset or size.</summary>
    WriteRangeInvalid,

    /// <summary>A texture write region lies outside the texture or the data does not cover it.</summary>
    TextureRegionInvalid,

    /// <summary>A buffer copy is misaligned or overlaps itself.</summary>
    CopyRangeInvalid,

    /// <summary>Recording on a Command Encoder that was already finished.</summary>
    EncoderFinished,

    /// <summary>Submitting a Command Encoder that was not finished.</summary>
    EncoderNotFinished,

    /// <summary>Submitting a Command Encoder that was already submitted: encoders are single-use.</summary>
    EncoderAlreadySubmitted,

    /// <summary>Submitting a Command Encoder that recorded an invalid command.</summary>
    EncoderInvalid,

    /// <summary>A pass is still open on the encoder (finishing, beginning another pass, or copying inside a pass).</summary>
    PassOpen,

    /// <summary>A pass encoder was used after its pass ended.</summary>
    PassEnded,

    /// <summary>A render pass descriptor is invalid.</summary>
    InvalidRenderPass,

    /// <summary>A draw or dispatch ran with no pipeline set.</summary>
    PipelineNotSet,

    /// <summary>A draw or dispatch used a pipeline that is not ready yet (asynchronous creation).</summary>
    PipelineNotReady,

    /// <summary>The pipeline's attachment formats do not match the render pass's.</summary>
    PipelineAttachmentMismatch,

    /// <summary>A bind group index is at or above the Baseline's bind group limit, or above the pipeline layout's group count.</summary>
    BindGroupIndexOutOfRange,

    /// <summary>A draw or dispatch ran with a bind group slot of the pipeline layout unset.</summary>
    BindGroupNotSet,

    /// <summary>The bind group set for a slot has a layout incompatible with the pipeline layout's.</summary>
    BindGroupIncompatibleWithPipeline,

    /// <summary>The number of dynamic offsets does not match the bind group's dynamic bindings.</summary>
    DynamicOffsetCountMismatch,

    /// <summary>A dynamic offset is not a multiple of the binding's alignment.</summary>
    DynamicOffsetMisaligned,

    /// <summary>A vertex buffer slot is at or above the limit.</summary>
    VertexBufferSlotOutOfRange,

    /// <summary>A draw ran with a vertex buffer slot the pipeline reads unset.</summary>
    VertexBufferNotSet,

    /// <summary>An indexed draw ran with no index buffer set, or with indices reaching past the buffer.</summary>
    IndexBufferNotSet,

    /// <summary>A dispatch exceeds the workgroup limit.</summary>
    DispatchTooLarge,
}

/// <summary>One report from the validation layer: a stable name and a human-readable message.</summary>
public sealed record ValidationDiagnostic(ValidationError Error, string Message)
{
    /// <summary>The diagnostic's stable name, such as <c>BufferUsageMismatch</c>.</summary>
    public string Name => Error.ToString();

    /// <inheritdoc />
    public override string ToString() => "RHI " + Name + ": " + Message;
}

/// <summary>Options for creating a <see cref="Device"/>.</summary>
public sealed record DeviceOptions
{
    /// <summary>Whether the managed validation layer runs. Dev builds turn it on; Release builds leave it off for speed.</summary>
    public bool Validation { get; init; } = true;

    /// <summary>How many Frames the GPU may still be using when a resource is destroyed (ADR 0008: two by default). Real destruction waits this long.</summary>
    public int FramesInFlight { get; init; } = 2;

    /// <summary>Called for every diagnostic, on the thread that caused it. Diagnostics are also kept for <see cref="Device.TakeDiagnostics"/>.</summary>
    public Action<ValidationDiagnostic>? DiagnosticSink { get; init; }
}
