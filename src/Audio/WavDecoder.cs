using System;
using System.Buffers.Binary;

namespace DotNetGE.Audio;

/// <summary>
/// The managed WAV decoder (ADR 0025: our own decoders, with native libraries as test oracles only). It reads RIFF/WAVE files holding integer PCM (8, 16, 24 and
/// 32-bit) or IEEE float (32 and 64-bit), including the extensible header, with one or two channels, and produces the 16-bit PCM an <see cref="AudioClip"/> holds.
/// 16-bit files come through bit for bit; wider samples are rounded to the nearest 16-bit value.
/// </summary>
[UnstableApi]
public static class WavDecoder
{
    private const ushort FormatPcm = 1;
    private const ushort FormatFloat = 3;
    private const ushort FormatExtensible = 0xFFFE;

    /// <summary>Decodes a WAV file into an Audio Clip.</summary>
    /// <exception cref="AudioDecodeException">The file is not a WAV file this decoder can read: the message says why.</exception>
    public static AudioClip Decode(ReadOnlySpan<byte> wav)
    {
        if (wav.Length < 12 || !wav[..4].SequenceEqual("RIFF"u8) || !wav.Slice(8, 4).SequenceEqual("WAVE"u8))
        {
            throw new AudioDecodeException("Not a RIFF/WAVE file.");
        }

        var haveFormat = false;
        ushort format = 0;
        ushort channels = 0;
        uint rate = 0;
        ushort bits = 0;
        var offset = 12;
        while (offset + 8 <= wav.Length)
        {
            var id = wav.Slice(offset, 4);
            var size = BinaryPrimitives.ReadUInt32LittleEndian(wav[(offset + 4)..]);
            var body = offset + 8;
            var available = wav.Length - body;

            if (id.SequenceEqual("fmt "u8))
            {
                if (size < 16 || available < 16)
                {
                    throw new AudioDecodeException("The 'fmt ' chunk is too short.");
                }

                format = BinaryPrimitives.ReadUInt16LittleEndian(wav[body..]);
                channels = BinaryPrimitives.ReadUInt16LittleEndian(wav[(body + 2)..]);
                rate = BinaryPrimitives.ReadUInt32LittleEndian(wav[(body + 4)..]);
                bits = BinaryPrimitives.ReadUInt16LittleEndian(wav[(body + 14)..]);
                if (format == FormatExtensible)
                {
                    if (size < 40 || available < 26)
                    {
                        throw new AudioDecodeException("The extensible 'fmt ' chunk is too short.");
                    }

                    format = BinaryPrimitives.ReadUInt16LittleEndian(wav[(body + 24)..]);
                }

                haveFormat = true;
            }
            else if (id.SequenceEqual("data"u8))
            {
                if (!haveFormat)
                {
                    throw new AudioDecodeException("The 'data' chunk comes before the 'fmt ' chunk.");
                }

                // A streamed file may carry a size of 0xFFFFFFFF, or one past the end of a truncated file: the data is whatever is there.
                var length = (int)Math.Min(size, (uint)available);
                return Convert(wav.Slice(body, length), format, channels, rate, bits);
            }

            var next = (long)body + size + (size & 1);
            if (next > wav.Length)
            {
                break;
            }

            offset = (int)next;
        }

        throw new AudioDecodeException(haveFormat ? "The file has no 'data' chunk." : "The file has no 'fmt ' chunk.");
    }

    private static AudioClip Convert(ReadOnlySpan<byte> data, ushort format, ushort channels, uint rate, ushort bits)
    {
        if (channels is < 1 or > 2)
        {
            throw new AudioDecodeException($"The file has {channels} channels; an Audio Clip is mono or stereo and a bake downmixes anything wider.");
        }

        if (rate is 0 or > int.MaxValue)
        {
            throw new AudioDecodeException("The file's sample rate is not usable.");
        }

        var bytesPerSample = bits / 8;
        var supported = format switch
        {
            FormatPcm => bits is 8 or 16 or 24 or 32,
            FormatFloat => bits is 32 or 64,
            _ => false,
        };
        if (!supported)
        {
            throw new AudioDecodeException($"Unsupported WAV sample format (tag {format}, {bits} bits).");
        }

        var count = data.Length / bytesPerSample / channels * channels;
        var samples = new short[count];
        for (var i = 0; i < count; i++)
        {
            var at = data[(i * bytesPerSample)..];
            samples[i] = format == FormatFloat
                ? FromFloat(bits == 32 ? BitConverter.Int32BitsToSingle(BinaryPrimitives.ReadInt32LittleEndian(at)) : (float)BitConverter.Int64BitsToDouble(BinaryPrimitives.ReadInt64LittleEndian(at)))
                : bits switch
                {
                    8 => (short)((at[0] - 128) << 8),
                    16 => BinaryPrimitives.ReadInt16LittleEndian(at),
                    24 => FromLeftAligned((at[0] << 8) | (at[1] << 16) | (at[2] << 24)),
                    _ => FromLeftAligned(BinaryPrimitives.ReadInt32LittleEndian(at)),
                };
        }

        return new AudioClip(samples, channels, (int)rate);
    }

    // A signed 32-bit value with the sample in its top bits (a 24-bit sample is shifted up by 8) reduced to 16 bits: rounded to nearest with halves up, clamped.
    private static short FromLeftAligned(int value)
    {
        var rounded = ((long)value + 0x8000) >> 16;
        return (short)Math.Clamp(rounded, short.MinValue, short.MaxValue);
    }

    private static short FromFloat(float value)
    {
        if (float.IsNaN(value))
        {
            return 0;
        }

        return (short)Math.Clamp(MathF.Round(value * 32768f), short.MinValue, short.MaxValue);
    }
}
