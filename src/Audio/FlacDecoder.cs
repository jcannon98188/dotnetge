using System;

namespace DotNetGE.Audio;

/// <summary>
/// The managed FLAC decoder (ADR 0025: our own decoders, with native libraries as test oracles only). It reads a native FLAC file (the <c>fLaC</c> marker, the metadata
/// blocks and the frames) with one or two channels and 4 to 24 bits per sample, and produces the 16-bit PCM an <see cref="AudioClip"/> holds. 16-bit files come through bit
/// for bit, like every FLAC decoder produces them; narrower samples are shifted up and wider ones rounded to the nearest 16-bit value, as the WAV decoder does.
/// Every frame is checked against its CRC-8 and CRC-16, so a damaged file fails instead of playing noise.
/// </summary>
[UnstableApi]
public static class FlacDecoder
{
    /// <summary>Decodes a whole FLAC file into an Audio Clip. A last frame that is cut off is dropped.</summary>
    /// <exception cref="AudioDecodeException">The file is not a FLAC file this decoder can read, or a frame is damaged: the message says why.</exception>
    public static AudioClip Decode(ReadOnlySpan<byte> flac)
    {
        var decoder = new FlacFrameDecoder();
        if (decoder.ReadHeader(flac, out var offset) != FlacStatus.Ok)
        {
            throw new AudioDecodeException("The FLAC file ends before its header does.");
        }

        var channels = decoder.Channels;
        var samples = new short[decoder.TotalFrames is > 0 and < 1L << 28 ? (int)decoder.TotalFrames * channels : 0];
        var written = 0;
        while (offset < flac.Length)
        {
            if (decoder.DecodeFrame(flac[offset..], out var consumed) != FlacStatus.Ok)
            {
                break;
            }

            var pcm = decoder.Pcm;
            if (written + pcm.Length > samples.Length)
            {
                Array.Resize(ref samples, Math.Max(samples.Length * 2, written + pcm.Length));
            }

            pcm.CopyTo(samples.AsSpan(written));
            written += pcm.Length;
            offset += consumed;
        }

        if (written == 0)
        {
            throw new AudioDecodeException("The FLAC file holds no audio frames.");
        }

        if (written != samples.Length)
        {
            Array.Resize(ref samples, written);
        }

        return new AudioClip(samples, channels, decoder.SampleRate);
    }
}

internal enum FlacStatus
{
    Ok,
    NeedMoreData,
}

/// <summary>
/// The frame-at-a-time FLAC decoder under <see cref="FlacDecoder"/> and the streaming loader: it reads the header, then decodes one frame per call from whatever bytes
/// the caller has, saying so when the frame is not all there yet (a stream reads its file in chunks).
/// </summary>
internal sealed class FlacFrameDecoder
{
    private static readonly byte[] Crc8Table = BuildCrc8();
    private static readonly ushort[] Crc16Table = BuildCrc16();

    private int[][] _channels = [];
    private short[] _pcm = [];
    private int _pcmLength;

    public int Channels { get; private set; }

    public int SampleRate { get; private set; }

    public int BitsPerSample { get; private set; }

    /// <summary>The number of frames the header declares, or 0 when it does not say.</summary>
    public long TotalFrames { get; private set; }

    public int MaxBlockSize { get; private set; }

    /// <summary>The interleaved 16-bit samples of the frame <see cref="DecodeFrame"/> just decoded.</summary>
    public ReadOnlySpan<short> Pcm => _pcm.AsSpan(0, _pcmLength);

    /// <summary>Reads the marker and the metadata blocks; <paramref name="length"/> is where the first frame starts.</summary>
    public FlacStatus ReadHeader(ReadOnlySpan<byte> data, out int length)
    {
        length = 0;
        if (data.Length < 4)
        {
            return FlacStatus.NeedMoreData;
        }

        if (!data[..4].SequenceEqual("fLaC"u8))
        {
            throw new AudioDecodeException("Not a FLAC file (the 'fLaC' marker is missing).");
        }

        var offset = 4;
        var haveInfo = false;
        while (true)
        {
            if (data.Length < offset + 4)
            {
                return FlacStatus.NeedMoreData;
            }

            var last = (data[offset] & 0x80) != 0;
            var type = data[offset] & 0x7F;
            var size = (data[offset + 1] << 16) | (data[offset + 2] << 8) | data[offset + 3];
            offset += 4;
            if (data.Length < offset + size)
            {
                return FlacStatus.NeedMoreData;
            }

            if (type == 0)
            {
                if (size < 34)
                {
                    throw new AudioDecodeException("The FLAC STREAMINFO block is too short.");
                }

                var info = data.Slice(offset, 34);
                MaxBlockSize = (info[2] << 8) | info[3];
                SampleRate = (info[10] << 12) | (info[11] << 4) | (info[12] >> 4);
                Channels = ((info[12] >> 1) & 7) + 1;
                BitsPerSample = (((info[12] & 1) << 4) | (info[13] >> 4)) + 1;
                TotalFrames = ((long)(info[13] & 0xF) << 32) | ((long)info[14] << 24) | ((long)info[15] << 16) | ((long)info[16] << 8) | info[17];
                haveInfo = true;
            }
            else if (!haveInfo)
            {
                throw new AudioDecodeException("The FLAC STREAMINFO block is not first.");
            }

            offset += size;
            if (last)
            {
                break;
            }
        }

        if (!haveInfo)
        {
            throw new AudioDecodeException("The FLAC file has no STREAMINFO block.");
        }

        if (Channels > 2)
        {
            throw new AudioDecodeException($"The FLAC file has {Channels} channels; an Audio Clip is mono or stereo, so bake a downmix.");
        }

        if (SampleRate is 0 || BitsPerSample is < 4 or > 24 || MaxBlockSize < 16)
        {
            throw new AudioDecodeException("The FLAC STREAMINFO block holds an unsupported sample rate, sample size or block size.");
        }

        _channels = [new int[65536], new int[65536]];
        _pcm = new short[65536 * Channels];
        length = offset;
        return FlacStatus.Ok;
    }

    /// <summary>Decodes the frame that starts at the beginning of <paramref name="data"/>.</summary>
    /// <param name="data">The bytes from the start of a frame; more bytes than the frame holds are fine.</param>
    /// <param name="consumed">The length of the frame in bytes, when it decoded.</param>
    public FlacStatus DecodeFrame(ReadOnlySpan<byte> data, out int consumed)
    {
        consumed = 0;
        var bits = new FlacBits(data);
        var sync = bits.ReadBits(15);
        bits.ReadBits(1); // the blocking strategy: fixed or variable block size, which the frame number below tells apart and decoding does not need
        if (bits.Overrun)
        {
            return FlacStatus.NeedMoreData;
        }

        if (sync != 0x7FFC)
        {
            throw new AudioDecodeException("A FLAC frame does not start with the frame sync code.");
        }

        var blockCode = (int)bits.ReadBits(4);
        var rateCode = (int)bits.ReadBits(4);
        var assignment = (int)bits.ReadBits(4);
        var sizeCode = (int)bits.ReadBits(3);
        bits.ReadBits(1);
        bits.ReadUtf8();
        var blockSize = blockCode switch
        {
            0 => throw new AudioDecodeException("A FLAC frame has the reserved block size code."),
            1 => 192,
            >= 2 and <= 5 => 576 << (blockCode - 2),
            6 => (int)bits.ReadBits(8) + 1,
            7 => (int)bits.ReadBits(16) + 1,
            _ => 256 << (blockCode - 8),
        };
        switch (rateCode)
        {
            case 12:
                bits.ReadBits(8);
                break;
            case 13 or 14:
                bits.ReadBits(16);
                break;
            case 15:
                throw new AudioDecodeException("A FLAC frame has an invalid sample rate code.");
        }

        var headerLength = bits.BytePosition;
        var headerCrc = bits.ReadBits(8);
        if (bits.Overrun)
        {
            return FlacStatus.NeedMoreData;
        }

        if (Crc8(data[..headerLength]) != headerCrc)
        {
            throw new AudioDecodeException("A FLAC frame header fails its CRC-8.");
        }

        var bps = sizeCode switch
        {
            0 => BitsPerSample,
            1 => 8,
            2 => 12,
            4 => 16,
            5 => 20,
            6 => 24,
            _ => throw new AudioDecodeException("A FLAC frame has a sample size this decoder does not read."),
        };
        var frameChannels = assignment < 8 ? assignment + 1 : 2;
        if (frameChannels != Channels || bps > 24 || blockSize > 65535)
        {
            throw new AudioDecodeException("A FLAC frame does not match the stream's channel count or sample size.");
        }

        for (var c = 0; c < frameChannels; c++)
        {
            // The side channel of a stereo pair carries one bit more.
            var sideBit = (assignment == 8 && c == 1) || (assignment == 9 && c == 0) || (assignment == 10 && c == 1) ? 1 : 0;
            DecodeSubframe(ref bits, _channels[c], blockSize, bps + sideBit);
            if (bits.Overrun)
            {
                return FlacStatus.NeedMoreData;
            }
        }

        bits.AlignToByte();
        var crcPosition = bits.BytePosition;
        var frameCrc = bits.ReadBits(16);
        if (bits.Overrun)
        {
            return FlacStatus.NeedMoreData;
        }

        if (Crc16(data[..crcPosition]) != frameCrc)
        {
            throw new AudioDecodeException("A FLAC frame fails its CRC-16.");
        }

        Decorrelate(assignment, blockSize);
        Interleave(blockSize, bps);
        consumed = bits.BytePosition;
        return FlacStatus.Ok;
    }

    private static void DecodeSubframe(ref FlacBits bits, int[] output, int blockSize, int bps)
    {
        if (bits.ReadBits(1) != 0)
        {
            throw new AudioDecodeException("A FLAC subframe header has a nonzero padding bit.");
        }

        var type = (int)bits.ReadBits(6);
        var wasted = 0;
        if (bits.ReadBits(1) != 0)
        {
            wasted = 1;
            while (!bits.Overrun && bits.ReadBits(1) == 0)
            {
                wasted++;
            }
        }

        var width = bps - wasted;
        if (width < 1)
        {
            throw new AudioDecodeException("A FLAC subframe wastes all of its bits.");
        }

        if (type == 0)
        {
            output.AsSpan(0, blockSize).Fill(bits.ReadSigned(width));
        }
        else if (type == 1)
        {
            for (var i = 0; i < blockSize; i++)
            {
                output[i] = bits.ReadSigned(width);
            }
        }
        else if (type is >= 8 and <= 12)
        {
            DecodeFixed(ref bits, output, blockSize, width, type & 7);
        }
        else if (type >= 32)
        {
            DecodeLpc(ref bits, output, blockSize, width, (type & 31) + 1);
        }
        else
        {
            throw new AudioDecodeException("A FLAC subframe has a reserved type.");
        }

        if (wasted > 0)
        {
            for (var i = 0; i < blockSize; i++)
            {
                output[i] <<= wasted;
            }
        }
    }

    private static void DecodeFixed(ref FlacBits bits, int[] output, int blockSize, int width, int order)
    {
        if (order > blockSize)
        {
            throw new AudioDecodeException("A FLAC subframe has a predictor order larger than its block.");
        }

        for (var i = 0; i < order; i++)
        {
            output[i] = bits.ReadSigned(width);
        }

        DecodeResidual(ref bits, output, blockSize, order);
        switch (order)
        {
            case 1:
                for (var i = 1; i < blockSize; i++)
                {
                    output[i] += output[i - 1];
                }

                break;
            case 2:
                for (var i = 2; i < blockSize; i++)
                {
                    output[i] += (2 * output[i - 1]) - output[i - 2];
                }

                break;
            case 3:
                for (var i = 3; i < blockSize; i++)
                {
                    output[i] += (3 * output[i - 1]) - (3 * output[i - 2]) + output[i - 3];
                }

                break;
            case 4:
                for (var i = 4; i < blockSize; i++)
                {
                    output[i] += (4 * output[i - 1]) - (6 * output[i - 2]) + (4 * output[i - 3]) - output[i - 4];
                }

                break;
        }
    }

    private static void DecodeLpc(ref FlacBits bits, int[] output, int blockSize, int width, int order)
    {
        if (order > blockSize)
        {
            throw new AudioDecodeException("A FLAC subframe has a predictor order larger than its block.");
        }

        for (var i = 0; i < order; i++)
        {
            output[i] = bits.ReadSigned(width);
        }

        var precision = (int)bits.ReadBits(4) + 1;
        if (precision == 16)
        {
            throw new AudioDecodeException("A FLAC subframe has an invalid coefficient precision.");
        }

        var shift = bits.ReadSigned(5);
        if (shift < 0)
        {
            throw new AudioDecodeException("A FLAC subframe has a negative prediction shift.");
        }

        Span<int> coefficients = stackalloc int[32];
        for (var i = 0; i < order; i++)
        {
            coefficients[i] = bits.ReadSigned(precision);
        }

        DecodeResidual(ref bits, output, blockSize, order);
        for (var i = order; i < blockSize; i++)
        {
            long sum = 0;
            for (var j = 0; j < order; j++)
            {
                sum += (long)coefficients[j] * output[i - 1 - j];
            }

            output[i] += (int)(sum >> shift);
        }
    }

    /// <summary>Reads the Rice-coded residual into <c>output[order..blockSize]</c>.</summary>
    private static void DecodeResidual(ref FlacBits bits, int[] output, int blockSize, int order)
    {
        var method = bits.ReadBits(2);
        if (method > 1)
        {
            throw new AudioDecodeException("A FLAC residual has a reserved coding method.");
        }

        var parameterBits = method == 0 ? 4 : 5;
        var escape = (1 << parameterBits) - 1;
        var partitionOrder = (int)bits.ReadBits(4);
        var partitionSize = blockSize >> partitionOrder;
        if ((blockSize & ((1 << partitionOrder) - 1)) != 0 || partitionSize < order)
        {
            throw new AudioDecodeException("A FLAC residual has a partition order the block size does not allow.");
        }

        var index = order;
        for (var partition = 0; partition < 1 << partitionOrder; partition++)
        {
            var count = partitionSize - (partition == 0 ? order : 0);
            var parameter = (int)bits.ReadBits(parameterBits);
            if (parameter == escape)
            {
                var raw = (int)bits.ReadBits(5);
                for (var i = 0; i < count; i++)
                {
                    output[index++] = raw == 0 ? 0 : bits.ReadSigned(raw);
                }

                continue;
            }

            for (var i = 0; i < count; i++)
            {
                if (bits.Overrun)
                {
                    return;
                }

                var quotient = bits.ReadUnary();
                var value = (quotient << parameter) | (int)bits.ReadBits(parameter);
                output[index++] = (value >> 1) ^ -(value & 1);
            }
        }
    }

    private void Decorrelate(int assignment, int blockSize)
    {
        var a = _channels[0];
        var b = _channels[1];
        switch (assignment)
        {
            case 8: // left and side
                for (var i = 0; i < blockSize; i++)
                {
                    b[i] = a[i] - b[i];
                }

                break;
            case 9: // side and right
                for (var i = 0; i < blockSize; i++)
                {
                    a[i] += b[i];
                }

                break;
            case 10: // mid and side
                for (var i = 0; i < blockSize; i++)
                {
                    var side = b[i];
                    var mid = (a[i] << 1) | (side & 1);
                    a[i] = (mid + side) >> 1;
                    b[i] = (mid - side) >> 1;
                }

                break;
        }
    }

    private void Interleave(int blockSize, int bps)
    {
        var channels = Channels;
        _pcmLength = blockSize * channels;
        for (var c = 0; c < channels; c++)
        {
            var source = _channels[c];
            for (var i = 0; i < blockSize; i++)
            {
                _pcm[(i * channels) + c] = To16(source[i], bps);
            }
        }
    }

    private static short To16(int sample, int bps)
    {
        if (bps == 16)
        {
            return (short)sample;
        }

        if (bps < 16)
        {
            return (short)(sample << (16 - bps));
        }

        var rounded = (sample + (1 << (bps - 17))) >> (bps - 16);
        return (short)Math.Clamp(rounded, short.MinValue, short.MaxValue);
    }

    private static byte Crc8(ReadOnlySpan<byte> data)
    {
        byte crc = 0;
        foreach (var b in data)
        {
            crc = Crc8Table[crc ^ b];
        }

        return crc;
    }

    private static ushort Crc16(ReadOnlySpan<byte> data)
    {
        ushort crc = 0;
        foreach (var b in data)
        {
            crc = (ushort)((crc << 8) ^ Crc16Table[(crc >> 8) ^ b]);
        }

        return crc;
    }

    private static byte[] BuildCrc8()
    {
        var table = new byte[256];
        for (var i = 0; i < 256; i++)
        {
            var crc = i;
            for (var bit = 0; bit < 8; bit++)
            {
                crc = (crc & 0x80) != 0 ? (crc << 1) ^ 0x07 : crc << 1;
            }

            table[i] = (byte)crc;
        }

        return table;
    }

    private static ushort[] BuildCrc16()
    {
        var table = new ushort[256];
        for (var i = 0; i < 256; i++)
        {
            var crc = i << 8;
            for (var bit = 0; bit < 8; bit++)
            {
                crc = (crc & 0x8000) != 0 ? (crc << 1) ^ 0x8005 : crc << 1;
            }

            table[i] = (ushort)crc;
        }

        return table;
    }
}

/// <summary>A big-endian bit reader over a span. Reading past the end sets <see cref="Overrun"/> and yields zero bits, so a truncated frame decodes harmlessly and is then reported as incomplete.</summary>
internal ref struct FlacBits
{
    private readonly ReadOnlySpan<byte> _data;
    private long _position;

    public FlacBits(ReadOnlySpan<byte> data)
    {
        _data = data;
        _position = 0;
        Overrun = false;
    }

    public bool Overrun { get; private set; }

    /// <summary>The index of the byte the next bit is in (rounded down).</summary>
    public int BytePosition => (int)(_position >> 3);

    public void AlignToByte() => _position = (_position + 7) & ~7L;

    public uint ReadBits(int count)
    {
        ulong result = 0;
        while (count > 0)
        {
            var index = (int)(_position >> 3);
            if (index >= _data.Length)
            {
                Overrun = true;
                _position += count;
                return (uint)(result << count);
            }

            var available = 8 - (int)(_position & 7);
            var take = Math.Min(available, count);
            var bits = (_data[index] >> (available - take)) & ((1 << take) - 1);
            result = (result << take) | (uint)bits;
            _position += take;
            count -= take;
        }

        return (uint)result;
    }

    public int ReadSigned(int count)
    {
        if (count == 0)
        {
            return 0;
        }

        var value = (int)ReadBits(count);
        return count == 32 ? value : (value << (32 - count)) >> (32 - count);
    }

    /// <summary>The number of zero bits before the next one bit (which is consumed).</summary>
    public int ReadUnary()
    {
        var count = 0;
        while (!Overrun && ReadBits(1) == 0)
        {
            count++;
        }

        return count;
    }

    /// <summary>The UTF-8 style number of a frame header (the frame or sample number, up to 36 bits).</summary>
    public long ReadUtf8()
    {
        var first = (int)ReadBits(8);
        var extra = 0;
        var mask = 0x80;
        while ((first & mask) != 0 && extra < 8)
        {
            extra++;
            mask >>= 1;
        }

        if (extra == 1 || extra > 7)
        {
            throw new AudioDecodeException("A FLAC frame header has an invalid frame number.");
        }

        long value = extra == 0 ? first : first & (mask - 1);
        for (var i = 1; i < extra; i++)
        {
            value = (value << 6) | (ReadBits(8) & 0x3F);
        }

        return value;
    }
}
