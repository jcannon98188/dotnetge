using System;
using System.Collections.Generic;
using DotNetGE.Assets;

namespace DotNetGE.Audio;

/// <summary>
/// The Game-thread half of one playing Audio Stream (ADR 0025): it reads ranges of the stream's pack file through the Content Area, decodes them a unit at a time within the
/// per-Frame budget the Audio Service gives it, and writes the PCM to the Backend's queue until about <c>lookahead</c> of audio is ahead of the speakers. It keeps a few
/// checkpoints (a byte position and the little decoder state that carries across it) behind the decoder, so that it can drop every decoded frame it holds on a memory
/// warning and decode them again from the checkpoint when they are wanted. The frames that were played are the only thing it cannot re-create, and it does not keep them.
/// </summary>
internal sealed class StreamPlayer
{
    private enum Recovery : byte
    {
        None,

        /// <summary>A flush of the Backend's queue is on its way: wait for the mixer to drop the frames, then rewind to where it was.</summary>
        Flushing,

        /// <summary>The decoded audio is gone: decode again from the checkpoint at or before the frame the speakers will need next.</summary>
        Rewinding,
    }

    private sealed class Checkpoint
    {
        public long T;
        public int PassPosition;
        public long FilePosition;
        public object? State;
    }

    private readonly AudioStream _stream;
    private readonly AudioStreamQueue _queue;
    private readonly bool _loop;
    private readonly int _chunkBytes;
    private readonly int _lookaheadFrames;
    private readonly int _prebufferFrames;
    private readonly int _checkpointFrames;
    private readonly int _channels;
    private readonly int _unitRoom;
    private readonly List<Checkpoint> _checkpoints = [];

    private StreamDecoder? _decoder;
    private object? _initial;
    private byte[] _window = [];
    private int _windowStart;
    private int _windowEnd;
    private long _filePosition;
    private long _readPosition;
    private IContentRead? _read;
    private int _readLength;
    private long _passBase;
    private int _passPosition;
    private int _skip;
    private long _written;
    private short[] _stage = [];
    private int _stageStart;
    private int _stageEnd;
    private bool _passDone;
    private bool _completed;
    private Recovery _recovery;

    public StreamPlayer(AudioStream stream, AudioStreamQueue queue, bool loop, int chunkBytes, int lookaheadFrames)
    {
        _stream = stream;
        _queue = queue;
        _loop = loop;
        _chunkBytes = Math.Max(chunkBytes, 1024);
        _channels = stream.Channels;
        _lookaheadFrames = Math.Max(lookaheadFrames, 256);
        _prebufferFrames = Math.Min(Math.Max(_lookaheadFrames / 4, 256), stream.FrameCount);
        _checkpointFrames = Math.Max(stream.SampleRate / 4, 1024);
        _decoder = StreamDecoder.Create(stream);
        _initial = _decoder.Save();
        _unitRoom = Math.Max(Math.Min(_decoder.MaxUnitFrames, queue.Capacity - _lookaheadFrames), 1);
        _filePosition = stream.DataStart;
        _readPosition = stream.DataStart;
        _checkpoints.Add(new Checkpoint { T = 0, PassPosition = 0, FilePosition = stream.DataStart, State = _initial });
    }

    /// <summary>True once the decoder gave up (a damaged file or a failed read): the Voice plays what was queued and finishes.</summary>
    public bool Failed { get; private set; }

    /// <summary>True when enough is queued for the Voice to start without an immediate underrun, or the stream is as decoded as it will get.</summary>
    public bool Ready => Failed || _completed || BufferedFrames >= _prebufferFrames;

    /// <summary>The decoded frames held ahead of the speakers: in the Backend's queue and staged for it.</summary>
    public int BufferedFrames => _queue.BufferedFrames + ((_stageEnd - _stageStart) / _channels);

    private long NextT => _passBase + _passPosition;

    /// <summary>
    /// Does this Frame's decoding: finishes a recovery, hands staged frames to the queue and then decodes units while <paramref name="budget"/> (frames) lasts and the queue
    /// wants more. A unit is decoded whole, so a Frame decodes less than the budget plus one unit.
    /// </summary>
    public void Pump(ref int budget)
    {
        if (Failed)
        {
            return;
        }

        try
        {
            if (_recovery == Recovery.Flushing)
            {
                if (_queue.FlushPending)
                {
                    return;
                }

                _written -= _queue.WrittenFrames - _queue.FlushedAt;
                _completed = false;
                _recovery = Recovery.Rewinding;
            }

            if (_recovery == Recovery.Rewinding)
            {
                Rewind(_written);
                _recovery = Recovery.None;
            }

            Deliver();
            TrimCheckpoints();
            while (budget > 0 && !_completed && _stageEnd == _stageStart)
            {
                if (_passDone)
                {
                    if (!_loop)
                    {
                        Complete();
                        break;
                    }

                    BeginPass();
                    continue;
                }

                if (_queue.BufferedFrames >= _lookaheadFrames || _queue.FreeFrames < _unitRoom)
                {
                    break;
                }

                if (!DecodeUnit(ref budget))
                {
                    break;
                }
            }

            if (_passDone && !_loop && !_completed && _stageEnd == _stageStart)
            {
                Complete();
            }
        }
        catch (AudioDecodeException)
        {
            Fail();
        }
    }

    /// <summary>
    /// Gives back the decoded audio and the decoder's scratch memory, and returns how many decoded frames it dropped. The player decodes them again from a checkpoint when the
    /// queue wants them. <paramref name="started"/> says whether the Backend's mixer has begun to read the queue; if it has, the queued frames are dropped through the mixer.
    /// </summary>
    public int Release(bool started)
    {
        if (Failed)
        {
            return 0;
        }

        var dropped = BufferedFrames;
        var queued = _queue.BufferedFrames;
        if (_completed && (!started || queued == 0))
        {
            // Everything is decoded and in the queue already; only the decoder's scratch can go.
            DropWork();
            return 0;
        }

        _stageStart = 0;
        _stageEnd = 0;
        DropWork();
        if (started && queued > 0)
        {
            _queue.RequestFlush();
            _recovery = Recovery.Flushing;
        }
        else
        {
            _recovery = Recovery.Rewinding;
        }

        return dropped;
    }

    private void DropWork()
    {
        _decoder = null;
        _window = [];
        _windowStart = 0;
        _windowEnd = 0;
        _read = null;
        _stage = [];
        _stageStart = 0;
        _stageEnd = 0;
        if (_recovery == Recovery.None && !_completed)
        {
            _recovery = Recovery.Rewinding;
        }
    }

    private void Fail()
    {
        Failed = true;
        DropWork();
        _recovery = Recovery.None;
        _queue.Complete();
    }

    private void Complete()
    {
        _completed = true;
        _queue.Complete();
        _decoder = null;
        _window = [];
        _windowStart = 0;
        _windowEnd = 0;
        _read = null;
    }

    private void Deliver()
    {
        if (_stageEnd == _stageStart)
        {
            return;
        }

        var written = _queue.TryWrite(_stage.AsSpan(_stageStart, _stageEnd - _stageStart));
        _stageStart += written * _channels;
        _written += written;
        if (_stageStart == _stageEnd)
        {
            _stageStart = 0;
            _stageEnd = 0;
        }
    }

    private bool DecodeUnit(ref int budget)
    {
        var decoder = _decoder ??= CreateDecoder();
        if (decoder.CanCheckpoint && NextT - _checkpoints[^1].T >= _checkpointFrames)
        {
            _checkpoints.Add(new Checkpoint { T = NextT, PassPosition = _passPosition, FilePosition = _filePosition, State = decoder.Save() });
        }

        var atEnd = _read is null && _readPosition >= _stream.FileLength;
        var status = decoder.Next(_window.AsSpan(_windowStart, _windowEnd - _windowStart), atEnd, out var consumed);
        _windowStart += consumed;
        _filePosition += consumed;
        switch (status)
        {
            case StreamStatus.NeedData:
                return Feed();
            case StreamStatus.End:
                _passDone = true;
                return true;
        }

        var pcm = decoder.Pcm;
        var frames = pcm.Length / _channels;
        budget -= frames;
        Decoded += frames;
        var usable = Math.Max(Math.Min(frames, _stream.FrameCount - _passPosition), 0);
        _passPosition += frames;
        if (_passPosition >= _stream.FrameCount)
        {
            _passPosition = _stream.FrameCount;
            _passDone = true;
        }

        var from = Math.Min(_skip, usable);
        _skip -= from;
        var count = usable - from;
        if (count > 0)
        {
            var samples = count * _channels;
            if (_stage.Length < samples)
            {
                _stage = new short[Math.Max(samples, _unitRoom * _channels)];
            }

            pcm.Slice(from * _channels, samples).CopyTo(_stage);
            _stageStart = 0;
            _stageEnd = samples;
            Deliver();
        }

        return true;
    }

    /// <summary>The frames decoded since this was last reset to zero; the Audio Service reads and clears it each Frame.</summary>
    public int Decoded { get; set; }

    // Takes the pending read's bytes into the window, or starts the next read. Returns true when bytes arrived (decode again) or the file has no more.
    private bool Feed()
    {
        if (_read is null)
        {
            if (_readPosition >= _stream.FileLength)
            {
                return true;
            }

            _readLength = (int)Math.Min(_chunkBytes, _stream.FileLength - _readPosition);
            _read = _stream.Area.Read(_stream.Pack, _stream.FileOffset + _readPosition, _readLength);
            _readPosition += _readLength;
        }

        switch (_read.Poll())
        {
            case ContentReadStatus.Pending:
                return false;
            case ContentReadStatus.Failed:
                throw new AudioDecodeException("Reading the Audio Stream failed: " + _read.Error);
        }

        var data = _read.Data;
        if (data.Length != _readLength)
        {
            throw new AudioDecodeException($"Reading the Audio Stream returned {data.Length} bytes of the {_readLength} asked for.");
        }

        _read = null;
        var used = _windowEnd - _windowStart;
        if (_windowStart > 0)
        {
            Buffer.BlockCopy(_window, _windowStart, _window, 0, used);
            _windowStart = 0;
            _windowEnd = used;
        }

        if (_window.Length < used + data.Length)
        {
            Array.Resize(ref _window, Math.Max(used + data.Length, _chunkBytes * 2));
        }

        data.CopyTo(_window, used);
        _windowEnd = used + data.Length;
        return true;
    }

    private StreamDecoder CreateDecoder() => StreamDecoder.Create(_stream);

    // The pass is over and the stream loops: start from the first frame again. The decoder is already warm and the first chunk is read well before it is wanted,
    // because the queue still holds about the lookahead of audio.
    private void BeginPass()
    {
        if (_passPosition == 0)
        {
            throw new AudioDecodeException("The Audio Stream decoded no audio.");
        }

        _passBase += _passPosition;
        _passPosition = 0;
        _passDone = false;
        _decoder ??= CreateDecoder();
        _decoder.Restore(_initial);
        _windowStart = 0;
        _windowEnd = 0;
        _read = null;
        _filePosition = _stream.DataStart;
        _readPosition = _stream.DataStart;
        _checkpoints.Add(new Checkpoint { T = _passBase, PassPosition = 0, FilePosition = _stream.DataStart, State = _initial });
    }

    // Drops the checkpoints that lie behind the latest one the speakers have not passed: it is the one a rewind would use.
    private void TrimCheckpoints()
    {
        var played = _written - _queue.BufferedFrames;
        var keep = 0;
        for (var i = 0; i < _checkpoints.Count && _checkpoints[i].T <= played; i++)
        {
            keep = i;
        }

        if (keep > 0)
        {
            _checkpoints.RemoveRange(0, keep);
        }
    }

    private void Rewind(long target)
    {
        var at = 0;
        for (var i = 0; i < _checkpoints.Count && _checkpoints[i].T <= target; i++)
        {
            at = i;
        }

        var checkpoint = _checkpoints[at];
        _decoder = CreateDecoder();
        _decoder.Restore(checkpoint.State);
        _windowStart = 0;
        _windowEnd = 0;
        _read = null;
        _filePosition = checkpoint.FilePosition;
        _readPosition = checkpoint.FilePosition;
        _passBase = checkpoint.T - checkpoint.PassPosition;
        _passPosition = checkpoint.PassPosition;
        _skip = (int)(target - checkpoint.T);
        _passDone = false;
        _written = target;
    }
}
