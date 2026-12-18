using System;
using System.Collections.Generic;

namespace DotNetGE.Rhi;

/// <summary>
/// The Device's Queue (ADR 0008): data writes and encoder submission. Queue writes are ordered before the Frame's encoders whatever order they
/// were issued in, so per-Frame uploads always land before the draws that read them. Calls are thread-safe and serialised in call order.
/// </summary>
public sealed class Queue
{
    private readonly Device _device;

    internal Queue(Device device)
    {
        _device = device;
    }

    /// <summary>Copies <paramref name="data"/> into a buffer that has <see cref="BufferUsage.CopyDst"/>. The offset and size must be multiples of 4.</summary>
    public void WriteBuffer(BufferHandle buffer, ulong offset, ReadOnlySpan<byte> data)
    {
        if (_device.Validating && !ValidateBufferWrite(buffer, offset, data.Length))
        {
            return;
        }

        lock (_device.Gate)
        {
            _device.Backend.WriteBuffer(buffer, offset, data);
        }
    }

    /// <summary>Copies <paramref name="data"/> into a region of a texture that has <see cref="TextureUsage.CopyDst"/>.</summary>
    public void WriteTexture(TextureHandle texture, TextureWriteRegion region, ReadOnlySpan<byte> data)
    {
        if (_device.Validating && !ValidateTextureWrite(texture, region, data.Length))
        {
            return;
        }

        lock (_device.Gate)
        {
            _device.Backend.WriteTexture(texture, region, data);
        }
    }

    /// <summary>
    /// Asks for <paramref name="size"/> bytes of a buffer that has <see cref="BufferUsage.CopySrc"/>. The answer arrives asynchronously, a few Frames
    /// later (see <see cref="Readback"/>), and includes every write and submitted encoder of the current Frame. The offset and size must be multiples of 4.
    /// A rejected request is reported and returns a readback that is already failed.
    /// </summary>
    public Readback ReadBuffer(BufferHandle buffer, ulong offset, ulong size)
    {
        if (_device.Validating && !ValidateBufferRead(buffer, offset, size))
        {
            return Readback.Rejected((int)Math.Min(size, int.MaxValue));
        }

        var readback = new Readback((int)Math.Min(size, int.MaxValue));
        lock (_device.Gate)
        {
            _device.Backend.ReadBuffer(buffer, offset, size, readback);
        }

        return readback;
    }

    /// <summary>
    /// Asks for one whole mip level of a texture that has <see cref="TextureUsage.CopySrc"/>, as tightly packed rows. The answer arrives asynchronously;
    /// see <see cref="ReadBuffer"/>.
    /// </summary>
    public Readback ReadTexture(TextureHandle texture, uint mipLevel = 0)
    {
        if (_device.Validating && !ValidateTextureRead(texture, mipLevel))
        {
            return Readback.Rejected(0);
        }

        lock (_device.Gate)
        {
            if (_device.Textures.Find(texture.Value, out var info) != HandleState.Live || info is null)
            {
                return Readback.Rejected(0);
            }

            var readback = new Readback(checked((int)MipBytes(info, mipLevel)));
            _device.Backend.ReadTexture(texture, mipLevel, readback);
            return readback;
        }
    }

    private static ulong MipBytes(TextureDescriptor info, uint mipLevel) =>
        TextureFormats.RowBytes(info.Format, Math.Max(1u, info.Width >> (int)mipLevel)) * TextureFormats.BlockRows(info.Format, Math.Max(1u, info.Height >> (int)mipLevel)) * info.DepthOrArrayLayers;

    private bool ValidateBufferRead(BufferHandle buffer, ulong offset, ulong size)
    {
        if (!_device.Resolve(_device.Buffers, buffer.Value, "readBuffer", out var info))
        {
            return false;
        }

        if ((info.Usage & BufferUsage.CopySrc) == 0)
        {
            _device.Report(ValidationError.BufferUsageMismatch, $"readBuffer: the buffer has usage {info.Usage} and needs CopySrc.");
            return false;
        }

        if (offset % 4 != 0 || size % 4 != 0 || size == 0)
        {
            _device.Report(ValidationError.WriteRangeInvalid, $"readBuffer: the offset {offset} and size {size} must be multiples of 4 and the size above 0.");
            return false;
        }

        if (offset > info.Size || size > info.Size - offset)
        {
            _device.Report(ValidationError.BufferOutOfBounds, $"readBuffer: the range {offset}+{size} reaches past the end of the {info.Size}-byte buffer.");
            return false;
        }

        return true;
    }

    private bool ValidateTextureRead(TextureHandle texture, uint mipLevel)
    {
        if (!_device.Resolve(_device.Textures, texture.Value, "readTexture", out var info))
        {
            return false;
        }

        if ((info.Usage & TextureUsage.CopySrc) == 0)
        {
            _device.Report(ValidationError.TextureUsageMismatch, $"readTexture: the texture has usage {info.Usage} and needs CopySrc.");
            return false;
        }

        if (mipLevel >= info.MipLevelCount)
        {
            _device.Report(ValidationError.TextureRegionInvalid, $"readTexture: mip level {mipLevel} does not exist; the texture has {info.MipLevelCount}.");
            return false;
        }

        return true;
    }

    /// <summary>Submits one finished Command Encoder. Encoders are single-use.</summary>
    public void Submit(CommandEncoder encoder)
    {
        ArgumentNullException.ThrowIfNull(encoder);
        Submit([encoder]);
    }

    /// <summary>
    /// Submits finished Command Encoders in the order given, which is the serial System order. An encoder that is unfinished, already
    /// submitted or recorded an invalid command is reported by name and skipped.
    /// </summary>
    public void Submit(IReadOnlyList<CommandEncoder> encoders)
    {
        ArgumentNullException.ThrowIfNull(encoders);
        var accepted = new List<IBackendEncoder>(encoders.Count);
        foreach (var encoder in encoders)
        {
            if (encoder.TryTakeForSubmit() is { } backendEncoder)
            {
                accepted.Add(backendEncoder);
            }
        }

        if (accepted.Count == 0)
        {
            return;
        }

        lock (_device.Gate)
        {
            _device.Backend.Submit(accepted.ToArray());
        }
    }

    private bool ValidateBufferWrite(BufferHandle buffer, ulong offset, int length)
    {
        if (!_device.Resolve(_device.Buffers, buffer.Value, "writeBuffer", out var info))
        {
            return false;
        }

        if ((info.Usage & BufferUsage.CopyDst) == 0)
        {
            _device.Report(ValidationError.BufferUsageMismatch, $"writeBuffer: the buffer has usage {info.Usage} and needs CopyDst.");
            return false;
        }

        if (offset % 4 != 0 || length % 4 != 0)
        {
            _device.Report(ValidationError.WriteRangeInvalid, $"writeBuffer: the offset {offset} and size {length} must both be multiples of 4.");
            return false;
        }

        if (offset > info.Size || (ulong)length > info.Size - offset)
        {
            _device.Report(ValidationError.BufferOutOfBounds, $"writeBuffer: the range {offset}+{length} reaches past the end of the {info.Size}-byte buffer.");
            return false;
        }

        return true;
    }

    private bool ValidateTextureWrite(TextureHandle texture, TextureWriteRegion region, int length)
    {
        if (!_device.Resolve(_device.Textures, texture.Value, "writeTexture", out var info))
        {
            return false;
        }

        if ((info.Usage & TextureUsage.CopyDst) == 0)
        {
            _device.Report(ValidationError.TextureUsageMismatch, $"writeTexture: the texture has usage {info.Usage} and needs CopyDst.");
            return false;
        }

        if (region.MipLevel >= info.MipLevelCount)
        {
            _device.Report(ValidationError.TextureRegionInvalid, $"writeTexture: mip level {region.MipLevel} does not exist; the texture has {info.MipLevelCount}.");
            return false;
        }

        var mipWidth = Math.Max(1u, info.Width >> (int)region.MipLevel);
        var mipHeight = Math.Max(1u, info.Height >> (int)region.MipLevel);
        if (region.Width == 0 || region.Height == 0
            || (ulong)region.OriginX + region.Width > mipWidth || (ulong)region.OriginY + region.Height > mipHeight)
        {
            _device.Report(ValidationError.TextureRegionInvalid, $"writeTexture: the region {region.Width}x{region.Height} at ({region.OriginX}, {region.OriginY}) is empty or outside the {mipWidth}x{mipHeight} mip level.");
            return false;
        }

        if (TextureFormats.IsCompressed(info.Format))
        {
            // A BC texel is not addressable: a write covers whole 4x4 blocks, its origin is on a block, and its size is whole blocks unless it runs to the edge of the mip level
            // (the last, partial block of a level whose size is not a multiple of 4).
            var blockWidth = TextureFormats.BlockWidth(info.Format);
            var blockHeight = TextureFormats.BlockHeight(info.Format);
            if (region.OriginX % blockWidth != 0 || region.OriginY % blockHeight != 0
                || (region.Width % blockWidth != 0 && region.OriginX + region.Width != mipWidth)
                || (region.Height % blockHeight != 0 && region.OriginY + region.Height != mipHeight))
            {
                _device.Report(ValidationError.TextureRegionInvalid, $"writeTexture: a {info.Format} region must start on a {blockWidth}x{blockHeight} block and cover whole blocks or reach the edge of the mip level; the region {region.Width}x{region.Height} at ({region.OriginX}, {region.OriginY}) does neither.");
                return false;
            }
        }

        var rowBytes = TextureFormats.RowBytes(info.Format, region.Width);
        if (region.BytesPerRow < rowBytes)
        {
            _device.Report(ValidationError.TextureRegionInvalid, $"writeTexture: {region.BytesPerRow} bytes per row cannot hold a row of {region.Width} texels ({rowBytes} bytes).");
            return false;
        }

        var required = (ulong)region.BytesPerRow * (TextureFormats.BlockRows(info.Format, region.Height) - 1) + rowBytes;
        if ((ulong)length < required)
        {
            _device.Report(ValidationError.TextureRegionInvalid, $"writeTexture: the region needs {required} bytes of data but {length} were given.");
            return false;
        }

        return true;
    }
}
