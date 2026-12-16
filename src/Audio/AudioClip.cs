using System;
using System.Buffers.Binary;
using DotNetGE.Assets;

namespace DotNetGE.Audio;

/// <summary>
/// A short sound fully decoded to 16-bit PCM in memory (ADR 0025): the Asset an Audio Source or a <c>Play</c> call plays. It is immutable, mono or stereo, and
/// lives in the Asset Service like any Asset, which releases it when nobody holds it any more. A minute of stereo 48 kHz costs about 11.5 MB.
/// </summary>
[UnstableApi]
public sealed class AudioClip
{
    private readonly short[] _samples;

    /// <summary>Creates a clip over <paramref name="samples"/>, interleaved 16-bit PCM, which the clip takes ownership of.</summary>
    /// <param name="samples">The interleaved samples; its length is a whole number of frames.</param>
    /// <param name="channels">One or two.</param>
    /// <param name="sampleRate">The rate of the samples in Hz, at least 1.</param>
    /// <exception cref="ArgumentException">The channel count is not one or two, or the sample count is not a whole number of frames.</exception>
    public AudioClip(short[] samples, int channels, int sampleRate)
    {
        ArgumentNullException.ThrowIfNull(samples);
        if (channels is < 1 or > 2)
        {
            throw new ArgumentException("An Audio Clip is mono or stereo; a bake downmixes anything wider.", nameof(channels));
        }

        ArgumentOutOfRangeException.ThrowIfLessThan(sampleRate, 1);
        if (samples.Length % channels != 0)
        {
            throw new ArgumentException("The sample count is not a whole number of frames.", nameof(samples));
        }

        _samples = samples;
        Channels = channels;
        SampleRate = sampleRate;
    }

    /// <summary>The number of channels, one or two.</summary>
    public int Channels { get; }

    /// <summary>The sample rate of the clip's own samples in Hz.</summary>
    public int SampleRate { get; }

    /// <summary>The number of frames (one sample per channel each).</summary>
    public int FrameCount => _samples.Length / Channels;

    /// <summary>The length of the clip at its natural rate.</summary>
    public TimeSpan Duration => TimeSpan.FromTicks(FrameCount * TimeSpan.TicksPerSecond / SampleRate);

    /// <summary>The interleaved 16-bit samples.</summary>
    public ReadOnlySpan<short> Samples => _samples;

    /// <summary>True once the Asset Service has released the clip because nobody holds it. A released clip must not be played.</summary>
    public bool IsReleased { get; internal set; }
}

/// <summary>
/// The baked form of an Audio Clip (ADR 0025 leaves the byte layout to the implementation): the magic <c>DNGEACL1</c>, the sample rate (u32), the channel
/// count (u16), a reserved u16, the frame count (u32) and then the interleaved 16-bit little-endian samples. A bake step turns a WAV, FLAC or Ogg Vorbis file into this with
/// <see cref="FromWav"/>, <see cref="FromFlac"/> or <see cref="FromVorbis"/>; the runtime reads it with <see cref="Decode"/>.
/// </summary>
[UnstableApi]
public static class AudioClipFormat
{
    /// <summary>The Asset kind a baked Audio Clip is stored under, which <see cref="AudioClipLoader"/> handles.</summary>
    public const string Kind = "audio-clip";

    private const int HeaderLength = 20;
    private static ReadOnlySpan<byte> Magic => "DNGEACL1"u8;

    /// <summary>Decodes the WAV file <paramref name="wav"/> and returns the baked bytes of its clip.</summary>
    /// <exception cref="AudioDecodeException">The file is not a WAV file this build can read.</exception>
    public static byte[] FromWav(ReadOnlySpan<byte> wav) => Encode(WavDecoder.Decode(wav));

    /// <summary>Decodes the FLAC file <paramref name="flac"/> and returns the baked bytes of its clip.</summary>
    /// <exception cref="AudioDecodeException">The file is not a FLAC file this build can read.</exception>
    public static byte[] FromFlac(ReadOnlySpan<byte> flac) => Encode(FlacDecoder.Decode(flac));

    /// <summary>Decodes the Ogg Vorbis file <paramref name="vorbis"/> and returns the baked bytes of its clip.</summary>
    /// <exception cref="AudioDecodeException">The file is not an Ogg Vorbis file this build can read.</exception>
    public static byte[] FromVorbis(ReadOnlySpan<byte> vorbis) => Encode(VorbisDecoder.Decode(vorbis));

    /// <summary>The baked bytes of <paramref name="clip"/>.</summary>
    public static byte[] Encode(AudioClip clip)
    {
        ArgumentNullException.ThrowIfNull(clip);
        var samples = clip.Samples;
        var bytes = new byte[HeaderLength + (samples.Length * sizeof(short))];
        Magic.CopyTo(bytes);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(8), (uint)clip.SampleRate);
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(12), (ushort)clip.Channels);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(16), (uint)clip.FrameCount);
        for (var i = 0; i < samples.Length; i++)
        {
            BinaryPrimitives.WriteInt16LittleEndian(bytes.AsSpan(HeaderLength + (i * sizeof(short))), samples[i]);
        }

        return bytes;
    }

    /// <summary>
    /// Reads a clip from baked bytes. A plain WAV file (it starts with <c>RIFF</c>), FLAC file (<c>fLaC</c>) or Ogg Vorbis file (<c>OggS</c>) is accepted too, so a
    /// Game can pack a short sound as it is and decode it when it loads.
    /// </summary>
    /// <exception cref="AudioDecodeException">The bytes are neither a baked clip nor a readable WAV, FLAC or Ogg Vorbis file.</exception>
    public static AudioClip Decode(ReadOnlySpan<byte> data)
    {
        if (data.Length >= 4)
        {
            if (data[..4].SequenceEqual("RIFF"u8))
            {
                return WavDecoder.Decode(data);
            }

            if (data[..4].SequenceEqual("fLaC"u8))
            {
                return FlacDecoder.Decode(data);
            }

            if (data[..4].SequenceEqual("OggS"u8))
            {
                return VorbisDecoder.Decode(data);
            }
        }

        if (data.Length < HeaderLength || !data[..8].SequenceEqual(Magic))
        {
            throw new AudioDecodeException("The bytes are not a baked Audio Clip.");
        }

        var rate = BinaryPrimitives.ReadUInt32LittleEndian(data[8..]);
        var channels = BinaryPrimitives.ReadUInt16LittleEndian(data[12..]);
        var frames = BinaryPrimitives.ReadUInt32LittleEndian(data[16..]);
        if (rate is 0 or > int.MaxValue || channels is < 1 or > 2)
        {
            throw new AudioDecodeException("The baked Audio Clip has an unsupported rate or channel count.");
        }

        var count = (long)frames * channels;
        if (count > int.MaxValue || data.Length - HeaderLength != count * sizeof(short))
        {
            throw new AudioDecodeException("The baked Audio Clip's sample data does not match its header.");
        }

        var samples = new short[count];
        for (var i = 0; i < samples.Length; i++)
        {
            samples[i] = BinaryPrimitives.ReadInt16LittleEndian(data[(HeaderLength + (i * sizeof(short)))..]);
        }

        return new AudioClip(samples, channels, (int)rate);
    }
}

/// <summary>
/// The runtime half of the Audio Clip Asset kind (ADR 0017): register it with <see cref="AssetService.RegisterLoader{T}"/> and clips load, count their holders
/// and release like any Asset.
/// </summary>
[UnstableApi]
public sealed class AudioClipLoader : AssetLoader<AudioClip>
{
    /// <inheritdoc />
    public override string Kind => AudioClipFormat.Kind;

    /// <inheritdoc />
    public override AudioClip Decode(AssetDecodeContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        return AudioClipFormat.Decode(context.Data);
    }

    /// <inheritdoc />
    public override void Release(AudioClip asset)
    {
        ArgumentNullException.ThrowIfNull(asset);
        asset.IsReleased = true;
    }
}

/// <summary>Thrown when audio data cannot be decoded; the Asset Service turns it into a <see cref="AssetFailure.DecodeFailed"/> Asset.</summary>
[UnstableApi]
public sealed class AudioDecodeException : Exception
{
    /// <summary>Creates the exception with a sentence naming what was wrong.</summary>
    public AudioDecodeException(string message)
        : base(message)
    {
    }
}
