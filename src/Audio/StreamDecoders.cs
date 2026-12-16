using System;
using System.Collections.Generic;

namespace DotNetGE.Audio;

/// <summary>What <see cref="StreamDecoder.Next"/> found.</summary>
internal enum StreamStatus
{
    /// <summary>A unit decoded: <see cref="StreamDecoder.Pcm"/> holds its frames (a Vorbis packet can complete none).</summary>
    Frames,

    /// <summary>The bytes given do not hold another whole unit; give more.</summary>
    NeedData,

    /// <summary>The stream is over.</summary>
    End,
}

/// <summary>
/// A decoder that works a unit at a time over a window of compressed bytes, so a stream decodes only what it is about to play: a FLAC frame or an Ogg page's Vorbis
/// packets. The caller owns the bytes and the position; <see cref="Next"/> says how many bytes it used. A decoder can save the little state that carries from one unit
/// to the next at a boundary and go back to it, which is how a stream resumes where playback was after it gave its decoded audio back.
/// </summary>
internal abstract class StreamDecoder
{
    /// <summary>The most frames one unit completes, which the stream keeps room for before it decodes.</summary>
    public abstract int MaxUnitFrames { get; }

    /// <summary>The interleaved 16-bit samples of the unit <see cref="Next"/> just decoded.</summary>
    public abstract ReadOnlySpan<short> Pcm { get; }

    /// <summary>True at a unit boundary where <see cref="Save"/> captures everything needed to resume (the caller adds the byte position).</summary>
    public abstract bool CanCheckpoint { get; }

    /// <summary>Decodes the next unit from the start of <paramref name="window"/>. <paramref name="consumed"/> is the bytes used and is valid for every status.</summary>
    /// <param name="window">The compressed bytes from the current position.</param>
    /// <param name="atEnd">True when no bytes follow the window in the file, so a unit that is not whole is a cut-off end.</param>
    /// <param name="consumed">The bytes of the window the decoder is done with.</param>
    public abstract StreamStatus Next(ReadOnlySpan<byte> window, bool atEnd, out int consumed);

    /// <summary>Captures the state that carries between units; only valid when <see cref="CanCheckpoint"/>.</summary>
    public abstract object? Save();

    /// <summary>Goes back to a state <see cref="Save"/> captured; the caller then supplies the bytes from the position it saved.</summary>
    public abstract void Restore(object? state);

    /// <summary>Opens a decoder for <paramref name="stream"/> from its codec headers.</summary>
    public static StreamDecoder Create(AudioStream stream) =>
        stream.Codec switch
        {
            AudioStreamCodec.Flac => new FlacStreamDecoder(stream.CodecHeader),
            AudioStreamCodec.Vorbis => new VorbisStreamDecoder(stream.CodecHeader),
            _ => throw new AudioDecodeException("The Audio Stream has a codec this build cannot play."),
        };
}

internal sealed class FlacStreamDecoder : StreamDecoder
{
    private readonly FlacFrameDecoder _decoder = new();

    public FlacStreamDecoder(byte[] header)
    {
        if (_decoder.ReadHeader(header, out _) != FlacStatus.Ok)
        {
            throw new AudioDecodeException("The FLAC header of the Audio Stream is cut off.");
        }
    }

    public override int MaxUnitFrames => _decoder.MaxBlockSize;

    public override ReadOnlySpan<short> Pcm => _decoder.Pcm;

    public override bool CanCheckpoint => true;

    public override StreamStatus Next(ReadOnlySpan<byte> window, bool atEnd, out int consumed)
    {
        consumed = 0;
        if (window.Length == 0)
        {
            return atEnd ? StreamStatus.End : StreamStatus.NeedData;
        }

        if (_decoder.DecodeFrame(window, out consumed) == FlacStatus.Ok)
        {
            return StreamStatus.Frames;
        }

        consumed = 0;
        return atEnd ? StreamStatus.End : StreamStatus.NeedData;
    }

    // A FLAC frame stands alone: the byte position is the whole state.
    public override object? Save() => null;

    public override void Restore(object? state)
    {
    }
}

internal sealed class VorbisStreamDecoder : StreamDecoder
{
    private sealed class Checkpoint
    {
        public required byte[] Partial;
        public required int PreviousBlock;
        public required float[][] Tails;
    }

    private readonly VorbisPacketDecoder _decoder = new();
    private readonly OggPacketReader _pages = new();
    private readonly List<byte[]> _packets = [];
    private int _next;
    private bool _ended;

    public VorbisStreamDecoder(byte[] header)
    {
        var reader = new OggPacketReader();
        var packets = new List<byte[]>();
        var headers = 0;
        var offset = 0;
        while (headers < 3)
        {
            packets.Clear();
            if (!reader.TryReadPage(header.AsSpan(offset), packets, out var page))
            {
                throw new AudioDecodeException("The Vorbis headers of the Audio Stream are cut off.");
            }

            offset += page.Length;
            foreach (var packet in packets)
            {
                if (headers < 3)
                {
                    _decoder.ReadHeader(headers++, packet);
                }
            }
        }
    }

    public override int MaxUnitFrames => _decoder.MaxFrames;

    public override ReadOnlySpan<short> Pcm => _decoder.Pcm;

    // Between pages, with every packet of the last one decoded.
    public override bool CanCheckpoint => _next >= _packets.Count && !_ended;

    public override StreamStatus Next(ReadOnlySpan<byte> window, bool atEnd, out int consumed)
    {
        consumed = 0;
        while (true)
        {
            while (_next < _packets.Count)
            {
                _decoder.DecodePacket(_packets[_next++]);
                if (_decoder.Pcm.Length > 0)
                {
                    return StreamStatus.Frames;
                }
            }

            _packets.Clear();
            _next = 0;
            if (_ended)
            {
                return StreamStatus.End;
            }

            if (!_pages.TryReadPage(window[consumed..], _packets, out var page))
            {
                return atEnd ? StreamStatus.End : StreamStatus.NeedData;
            }

            consumed += page.Length;
            _ended = page.IsEndOfStream;
        }
    }

    public override object? Save()
    {
        var (previous, tails) = _decoder.SaveOverlap();
        return new Checkpoint { Partial = _pages.SavePartial(), PreviousBlock = previous, Tails = tails };
    }

    public override void Restore(object? state)
    {
        var checkpoint = (Checkpoint)state!;
        _packets.Clear();
        _next = 0;
        _ended = false;
        _pages.RestorePartial(checkpoint.Partial);
        _decoder.RestoreOverlap(checkpoint.PreviousBlock, checkpoint.Tails);
    }
}
