using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using DotNetGE.Assets;

namespace DotNetGE.Audio;

/// <summary>The compression an Audio Stream's file is in.</summary>
internal enum AudioStreamCodec : ushort
{
    Flac = 1,
    Vorbis = 2,
}

/// <summary>
/// The baked form of an Audio Stream (ADR 0025 leaves the byte layout to the implementation): a 32-byte header, then the compressed file itself, so the Content Pack
/// holds it as it is and the stream reads ranges of it as it plays. The header is the magic <c>DNGEAST1</c>, the codec (u16: 1 FLAC, 2 Vorbis), the channel count (u16),
/// the sample rate (u32), the length in frames (u64), the length of the codec headers at the start of the file (u32) and the length of the file (u32), all little-endian.
/// A FLAC file keeps only its STREAMINFO block, since tags and pictures are no use to a stream and the codec headers are read whole. An entry must be stored without
/// compression, so that byte ranges of the file are byte ranges of the pack.
/// </summary>
[UnstableApi]
public static class AudioStreamFormat
{
    /// <summary>The Asset kind a baked Audio Stream is stored under, which <see cref="AudioStreamLoader"/> handles.</summary>
    public const string Kind = "audio-stream";

    /// <summary>
    /// How many bytes from the start of the entry the loader reads: the header and the codec headers. A file whose codec headers (an Ogg Vorbis file's comment and setup
    /// packets) do not fit is refused when it is baked.
    /// </summary>
    public const int HeadLimit = 65536;

    internal const int HeaderLength = 32;

    private static ReadOnlySpan<byte> Magic => "DNGEAST1"u8;

    /// <summary>Bakes a FLAC file into an Audio Stream's bytes. The file is decoded once to check every frame and to count them.</summary>
    /// <exception cref="AudioDecodeException">The file is not a FLAC file this decoder can read, or a frame is damaged.</exception>
    public static byte[] FromFlac(ReadOnlySpan<byte> flac)
    {
        var clip = FlacDecoder.Decode(flac);
        var probe = new FlacFrameDecoder();
        probe.ReadHeader(flac, out var headerLength);

        // The marker, one STREAMINFO block flagged as the last, and then the frames.
        var file = new byte[4 + 4 + 34 + (flac.Length - headerLength)];
        "fLaC"u8.CopyTo(file);
        file[4] = 0x80;
        file[7] = 34;
        flac.Slice(8, 34).CopyTo(file.AsSpan(8));
        flac[headerLength..].CopyTo(file.AsSpan(42));
        return Pack(AudioStreamCodec.Flac, clip.Channels, clip.SampleRate, clip.FrameCount, 42, file);
    }

    /// <summary>Bakes an Ogg Vorbis file into an Audio Stream's bytes. The file is decoded once to check every packet and to count the frames.</summary>
    /// <exception cref="AudioDecodeException">The file is not an Ogg Vorbis file this decoder can read, a page is damaged, or its headers are too large to read in one go.</exception>
    public static byte[] FromVorbis(ReadOnlySpan<byte> ogg)
    {
        var clip = VorbisDecoder.Decode(ogg);
        var reader = new OggPacketReader();
        var packets = new List<byte[]>();
        var headers = 0;
        var offset = 0;
        while (headers < 3)
        {
            packets.Clear();
            if (!reader.TryReadPage(ogg[offset..], packets, out var page))
            {
                throw new AudioDecodeException("The Ogg Vorbis file ends before its three header packets do.");
            }

            offset += page.Length;
            headers += packets.Count;
        }

        if (headers != 3)
        {
            throw new AudioDecodeException("The Ogg Vorbis file has audio on the page that ends its headers, which a stream cannot start from.");
        }

        return Pack(AudioStreamCodec.Vorbis, clip.Channels, clip.SampleRate, clip.FrameCount, offset, ogg);
    }

    /// <summary>Bakes a FLAC or an Ogg Vorbis file, whichever the bytes are.</summary>
    /// <exception cref="AudioDecodeException">The bytes are neither, or the file is damaged.</exception>
    public static byte[] FromFile(ReadOnlySpan<byte> file)
    {
        if (file.Length >= 4 && file[..4].SequenceEqual("fLaC"u8))
        {
            return FromFlac(file);
        }

        if (file.Length >= 4 && file[..4].SequenceEqual("OggS"u8))
        {
            return FromVorbis(file);
        }

        throw new AudioDecodeException("An Audio Stream is baked from a FLAC or an Ogg Vorbis file.");
    }

    private static byte[] Pack(AudioStreamCodec codec, int channels, int rate, int frames, int codecHeaderLength, ReadOnlySpan<byte> file)
    {
        if (HeaderLength + codecHeaderLength > HeadLimit)
        {
            throw new AudioDecodeException($"The codec headers of the file take {codecHeaderLength} bytes; an Audio Stream reads at most {HeadLimit - HeaderLength}. Strip the tags and pictures.");
        }

        var bytes = new byte[HeaderLength + file.Length];
        Magic.CopyTo(bytes);
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(8), (ushort)codec);
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(10), (ushort)channels);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(12), (uint)rate);
        BinaryPrimitives.WriteUInt64LittleEndian(bytes.AsSpan(16), (ulong)frames);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(24), (uint)codecHeaderLength);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(28), (uint)file.Length);
        file.CopyTo(bytes.AsSpan(HeaderLength));
        return bytes;
    }

    internal static AudioStream Parse(IContentArea area, string pack, long offset, int length, ReadOnlySpan<byte> head)
    {
        if (head.Length < HeaderLength || !head[..8].SequenceEqual(Magic))
        {
            throw new AudioDecodeException("The bytes are not a baked Audio Stream (the 'DNGEAST1' magic is missing).");
        }

        var codec = (AudioStreamCodec)BinaryPrimitives.ReadUInt16LittleEndian(head[8..]);
        var channels = BinaryPrimitives.ReadUInt16LittleEndian(head[10..]);
        var rate = BinaryPrimitives.ReadUInt32LittleEndian(head[12..]);
        var frames = BinaryPrimitives.ReadUInt64LittleEndian(head[16..]);
        var codecHeaderLength = BinaryPrimitives.ReadUInt32LittleEndian(head[24..]);
        var fileLength = BinaryPrimitives.ReadUInt32LittleEndian(head[28..]);
        if (codec is not (AudioStreamCodec.Flac or AudioStreamCodec.Vorbis) || channels is < 1 or > 2 || rate is 0 or > int.MaxValue || frames is 0 or > int.MaxValue)
        {
            throw new AudioDecodeException("The baked Audio Stream's header holds a codec, channel count, sample rate or length this build cannot play.");
        }

        if (codecHeaderLength > fileLength || fileLength + HeaderLength != (uint)length || head.Length < HeaderLength + codecHeaderLength)
        {
            throw new AudioDecodeException("The baked Audio Stream's header disagrees with the length of its entry or was read short.");
        }

        return new AudioStream(
            area,
            pack,
            offset + HeaderLength,
            (int)fileLength,
            codec,
            channels,
            (int)rate,
            (int)frames,
            (int)codecHeaderLength,
            head.Slice(HeaderLength, (int)codecHeaderLength).ToArray());
    }
}

/// <summary>
/// A long sound that stays compressed in its Content Pack and is decoded in small chunks just ahead of playback (ADR 0025). Unlike an <see cref="AudioClip"/> it holds
/// no samples: loading one reads a few bytes, and each playing Voice reads its own ranges of the pack through the Content Area, decodes them within the Audio Service's
/// per-Frame budget and keeps about two seconds of decoded audio ahead of the speakers. It lives in the Asset Service like any Asset.
/// </summary>
[UnstableApi]
public sealed class AudioStream
{
    internal AudioStream(IContentArea area, string pack, long fileOffset, int fileLength, AudioStreamCodec codec, int channels, int sampleRate, int frameCount, int dataStart, byte[] codecHeader)
    {
        Area = area;
        Pack = pack;
        FileOffset = fileOffset;
        FileLength = fileLength;
        Codec = codec;
        Channels = channels;
        SampleRate = sampleRate;
        FrameCount = frameCount;
        DataStart = dataStart;
        CodecHeader = codecHeader;
    }

    /// <summary>The channels of the sound, 1 or 2.</summary>
    public int Channels { get; }

    /// <summary>The sample rate in Hz.</summary>
    public int SampleRate { get; }

    /// <summary>The length in frames.</summary>
    public int FrameCount { get; }

    /// <summary>The length in time.</summary>
    public TimeSpan Duration => TimeSpan.FromSeconds(FrameCount / (double)SampleRate);

    /// <summary>True once the Asset Service has released the stream because nobody holds it. A released stream must not be played.</summary>
    public bool IsReleased { get; internal set; }

    internal IContentArea Area { get; }

    internal string Pack { get; }

    /// <summary>Where the compressed file starts in the pack file.</summary>
    internal long FileOffset { get; }

    internal int FileLength { get; }

    internal AudioStreamCodec Codec { get; }

    /// <summary>Where the audio starts in the file: the length of the codec headers.</summary>
    internal int DataStart { get; }

    internal byte[] CodecHeader { get; }

    /// <summary>
    /// Opens a stream over a baked Audio Stream that lives in <paramref name="pack"/> at <paramref name="offset"/> and is <paramref name="length"/> bytes long (<see cref="AudioStreamLoader"/> does
    /// this for the Asset Service). <paramref name="head"/> is the start of the entry, at least its header and the codec headers.
    /// </summary>
    /// <exception cref="AudioDecodeException">The bytes are not a baked Audio Stream, or are cut short.</exception>
    public static AudioStream Open(IContentArea area, string pack, long offset, int length, ReadOnlySpan<byte> head)
    {
        ArgumentNullException.ThrowIfNull(area);
        ArgumentNullException.ThrowIfNull(pack);
        return AudioStreamFormat.Parse(area, pack, offset, length, head);
    }
}

/// <summary>
/// The runtime half of the Audio Stream Asset kind (ADR 0017, ADR 0025): register it with <see cref="AssetService.RegisterLoader{T}"/>. It reads only the head of each entry
/// (<see cref="AudioStreamFormat.HeadLimit"/> bytes at most) and leaves the rest in the Content Pack for the Voices to read as they play. Its entries must be stored without compression.
/// </summary>
[UnstableApi]
public sealed class AudioStreamLoader : AssetLoader<AudioStream>
{
    /// <inheritdoc />
    public override string Kind => AudioStreamFormat.Kind;

    /// <inheritdoc />
    public override int ReadLimit => AudioStreamFormat.HeadLimit;

    /// <inheritdoc />
    public override AudioStream Decode(AssetDecodeContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        return AudioStream.Open(context.ContentArea, context.Content.Pack, context.Content.Offset, context.Content.Length, context.Data);
    }

    /// <inheritdoc />
    public override void Release(AudioStream asset)
    {
        ArgumentNullException.ThrowIfNull(asset);
        asset.IsReleased = true;
    }
}
