using System;

namespace DotNetGE.Rhi;

/// <summary>
/// A single-use recorder of GPU work (ADR 0008): record passes and copies, <see cref="Finish"/>, then submit it once to the
/// <see cref="Queue"/>. A Render System records into its own encoder, so encoders may be recorded in parallel; one encoder is used by one thread at a time.
/// </summary>
/// <remarks>
/// A command the validation layer rejects is reported by name and not recorded, and the encoder becomes invalid: submitting it is itself
/// reported and drops it. A pass that failed to begin hands back an inert pass encoder, so one mistake does not cascade into a report per command.
/// </remarks>
public sealed class CommandEncoder
{
    private enum State
    {
        Recording,
        Finished,
        Submitted,
    }

    private readonly Device _device;
    private readonly IBackendEncoder _backend;
    private State _state;
    private bool _passOpen;

    internal CommandEncoder(Device device, IBackendEncoder backend, string? label)
    {
        _device = device;
        _backend = backend;
        Label = label;
    }

    /// <summary>The debug label the encoder was created with.</summary>
    public string? Label { get; }

    /// <summary>True once a command was reported invalid: the encoder can no longer be submitted.</summary>
    public bool IsInvalid { get; private set; }

    internal Device Device => _device;

    internal IBackendEncoder Backend => _backend;

    /// <summary>Begins a render pass with explicit load and store operations. The pass must end before anything else is recorded.</summary>
    public RenderPassEncoder BeginRenderPass(RenderPassDescriptor descriptor)
    {
        ArgumentNullException.ThrowIfNull(descriptor);
        if (!_device.Validating)
        {
            _backend.BeginRenderPass(descriptor);
            _passOpen = true;
            return new RenderPassEncoder(this, [], TextureFormat.Undefined, inert: false);
        }

        if (!CanRecord("beginRenderPass") || !TryDescribePass(descriptor, out var formats, out var depthFormat))
        {
            return new RenderPassEncoder(this, [], TextureFormat.Undefined, inert: true);
        }

        _backend.BeginRenderPass(descriptor);
        _passOpen = true;
        return new RenderPassEncoder(this, formats, depthFormat, inert: false);
    }

    /// <summary>Begins a compute pass. The pass must end before anything else is recorded.</summary>
    public ComputePassEncoder BeginComputePass(string? label = null)
    {
        if (_device.Validating && !CanRecord("beginComputePass"))
        {
            return new ComputePassEncoder(this, inert: true);
        }

        _backend.BeginComputePass(label);
        _passOpen = true;
        return new ComputePassEncoder(this, inert: false);
    }

    /// <summary>Copies bytes between buffers. Offsets and size must be multiples of 4 and a buffer may not overlap itself.</summary>
    public void CopyBufferToBuffer(BufferHandle source, ulong sourceOffset, BufferHandle destination, ulong destinationOffset, ulong size)
    {
        if (_device.Validating)
        {
            if (!CanRecord("copyBufferToBuffer") || !ValidateCopy(source, sourceOffset, destination, destinationOffset, size))
            {
                return;
            }
        }

        _backend.CopyBufferToBuffer(source, sourceOffset, destination, destinationOffset, size);
    }

    /// <summary>Finishes recording. A pass must not be open. The encoder is then ready to submit, once.</summary>
    public void Finish()
    {
        if (_device.Validating)
        {
            if (_state != State.Recording)
            {
                Fail(ValidationError.EncoderFinished, $"finish: the encoder '{Label}' is already finished.");
                return;
            }

            if (_passOpen)
            {
                Fail(ValidationError.PassOpen, $"finish: a pass is still open on the encoder '{Label}'; end it first.");
                return;
            }
        }

        _backend.Finish();
        _state = State.Finished;
    }

    internal void PassEnded() => _passOpen = false;

    internal IBackendEncoder? TryTakeForSubmit()
    {
        if (!_device.Validating)
        {
            _state = State.Submitted;
            return _backend;
        }

        switch (_state)
        {
            case State.Recording:
                _device.Report(ValidationError.EncoderNotFinished, $"submit: the encoder '{Label}' was not finished.");
                return null;
            case State.Submitted:
                _device.Report(ValidationError.EncoderAlreadySubmitted, $"submit: the encoder '{Label}' was already submitted; encoders are single-use.");
                return null;
        }

        _state = State.Submitted;
        if (IsInvalid)
        {
            _device.Report(ValidationError.EncoderInvalid, $"submit: the encoder '{Label}' recorded an invalid command and is dropped.");
            return null;
        }

        return _backend;
    }

    internal void Fail(ValidationError error, string message)
    {
        IsInvalid = true;
        _device.Report(error, message);
    }

    internal bool Resolve<T>(ResourceTable<T> table, ulong value, string role, out T info)
        where T : class
    {
        if (_device.Resolve(table, value, role, out info))
        {
            return true;
        }

        IsInvalid = true;
        return false;
    }

    private bool CanRecord(string command)
    {
        if (_state != State.Recording)
        {
            Fail(ValidationError.EncoderFinished, $"{command}: the encoder '{Label}' is already finished; encoders are single-use.");
            return false;
        }

        if (_passOpen)
        {
            Fail(ValidationError.PassOpen, $"{command}: a pass is still open on the encoder '{Label}'; end it first.");
            return false;
        }

        return true;
    }

    private bool TryDescribePass(RenderPassDescriptor d, out TextureFormat[] formats, out TextureFormat depthFormat)
    {
        formats = [];
        depthFormat = TextureFormat.Undefined;
        var limits = _device.Limits;
        if (d.ColorAttachments.Count == 0 && d.Depth is null)
        {
            Fail(ValidationError.InvalidRenderPass, "beginRenderPass: the pass has no color and no depth attachment.");
            return false;
        }

        if (d.ColorAttachments.Count > limits.MaxColorAttachments)
        {
            Fail(ValidationError.InvalidRenderPass, $"beginRenderPass: {d.ColorAttachments.Count} color attachments are above the maxColorAttachments limit {limits.MaxColorAttachments}.");
            return false;
        }

        var found = new TextureFormat[d.ColorAttachments.Count];
        uint width = 0;
        uint height = 0;
        for (var i = 0; i < d.ColorAttachments.Count; i++)
        {
            var attachment = d.ColorAttachments[i];
            if (!Resolve(_device.Textures, attachment.Texture.Value, $"beginRenderPass: color attachment {i}", out var texture)
                || !CheckAttachment(texture, attachment.LoadOp, attachment.StoreOp, $"color attachment {i}", wantDepth: false, ref width, ref height))
            {
                return false;
            }

            found[i] = texture.Format;
        }

        if (d.Depth is { } depth)
        {
            if (!Resolve(_device.Textures, depth.Texture.Value, "beginRenderPass: the depth attachment", out var texture)
                || !CheckAttachment(texture, depth.LoadOp, depth.StoreOp, "the depth attachment", wantDepth: true, ref width, ref height))
            {
                return false;
            }

            depthFormat = texture.Format;
        }

        formats = found;
        return true;
    }

    private bool CheckAttachment(TextureDescriptor texture, LoadOp load, StoreOp store, string role, bool wantDepth, ref uint width, ref uint height)
    {
        if ((texture.Usage & TextureUsage.RenderAttachment) == 0)
        {
            Fail(ValidationError.TextureUsageMismatch, $"beginRenderPass: {role} has usage {texture.Usage} and needs RenderAttachment.");
            return false;
        }

        if (TextureFormats.IsDepth(texture.Format) != wantDepth)
        {
            Fail(ValidationError.InvalidRenderPass, $"beginRenderPass: {role} is a {texture.Format} texture; {(wantDepth ? "a depth attachment needs a depth format" : "a color attachment cannot be a depth format")}.");
            return false;
        }

        if (!Enum.IsDefined(load) || !Enum.IsDefined(store))
        {
            Fail(ValidationError.InvalidRenderPass, $"beginRenderPass: {role} has an unknown load or store operation.");
            return false;
        }

        if (width == 0)
        {
            width = texture.Width;
            height = texture.Height;
        }
        else if (texture.Width != width || texture.Height != height)
        {
            Fail(ValidationError.InvalidRenderPass, $"beginRenderPass: {role} is {texture.Width}x{texture.Height} but the other attachments are {width}x{height}.");
            return false;
        }

        return true;
    }

    private bool ValidateCopy(BufferHandle source, ulong sourceOffset, BufferHandle destination, ulong destinationOffset, ulong size)
    {
        if (!Resolve(_device.Buffers, source.Value, "copyBufferToBuffer: the source", out var from)
            || !Resolve(_device.Buffers, destination.Value, "copyBufferToBuffer: the destination", out var to))
        {
            return false;
        }

        if ((from.Usage & BufferUsage.CopySrc) == 0)
        {
            Fail(ValidationError.BufferUsageMismatch, $"copyBufferToBuffer: the source has usage {from.Usage} and needs CopySrc.");
            return false;
        }

        if ((to.Usage & BufferUsage.CopyDst) == 0)
        {
            Fail(ValidationError.BufferUsageMismatch, $"copyBufferToBuffer: the destination has usage {to.Usage} and needs CopyDst.");
            return false;
        }

        if (sourceOffset % 4 != 0 || destinationOffset % 4 != 0 || size % 4 != 0)
        {
            Fail(ValidationError.CopyRangeInvalid, $"copyBufferToBuffer: the offsets {sourceOffset} and {destinationOffset} and the size {size} must all be multiples of 4.");
            return false;
        }

        if (sourceOffset > from.Size || size > from.Size - sourceOffset || destinationOffset > to.Size || size > to.Size - destinationOffset)
        {
            Fail(ValidationError.BufferOutOfBounds, $"copyBufferToBuffer: copying {size} bytes from {sourceOffset} of a {from.Size}-byte buffer to {destinationOffset} of a {to.Size}-byte buffer reaches past an end.");
            return false;
        }

        if (source == destination && sourceOffset < destinationOffset + size && destinationOffset < sourceOffset + size)
        {
            Fail(ValidationError.CopyRangeInvalid, "copyBufferToBuffer: the source and destination ranges of one buffer overlap.");
            return false;
        }

        return true;
    }
}
