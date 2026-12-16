using System;
using System.Threading;

namespace DotNetGE.Audio;

/// <summary>
/// The lock-free ring of 16-bit PCM between the Audio Service's stream decoder and a Backend's mixer (ADR 0025): the Game thread writes decoded chunks and the mix
/// thread reads them. It is single-producer, single-consumer, and neither side ever waits for the other: a writer with no room writes less, and a mixer with
/// nothing to read plays silence and reports an underrun. The frame counters only grow, so a frame has one number for the life of the queue.
/// The producer can ask the consumer to drop everything that is queued (<see cref="RequestFlush"/>); the consumer does so at its next mix and says how much it dropped,
/// which is how the service gives decoded audio back on a memory warning and decodes it again later.
/// </summary>
[UnstableApi]
public sealed class AudioStreamQueue
{
    private readonly short[] _data;
    private readonly int _mask;
    private long _head;
    private long _tail;
    private int _completed;
    private int _flushRequested;
    private int _flushDone;
    private long _flushedHead;

    /// <summary>Creates a queue that holds at least <paramref name="capacityFrames"/> frames of <paramref name="channels"/> interleaved channels (the capacity is rounded up to a power of two).</summary>
    public AudioStreamQueue(int channels, int sampleRate, int capacityFrames)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(channels, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(channels, 2);
        ArgumentOutOfRangeException.ThrowIfLessThan(sampleRate, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(capacityFrames, 2);
        var capacity = (int)System.Numerics.BitOperations.RoundUpToPowerOf2((uint)capacityFrames);
        Channels = channels;
        SampleRate = sampleRate;
        Capacity = capacity;
        _mask = capacity - 1;
        _data = new short[capacity * channels];
    }

    /// <summary>The interleaved channels of the PCM, 1 or 2.</summary>
    public int Channels { get; }

    /// <summary>The sample rate of the PCM in Hz.</summary>
    public int SampleRate { get; }

    /// <summary>The most frames the queue holds at once.</summary>
    public int Capacity { get; }

    /// <summary>The frames the consumer has taken, which only grows.</summary>
    public long ConsumedFrames => Volatile.Read(ref _head);

    /// <summary>The frames the producer has written, which only grows.</summary>
    public long WrittenFrames => Volatile.Read(ref _tail);

    /// <summary>The frames written and not yet consumed.</summary>
    public int BufferedFrames => (int)(Volatile.Read(ref _tail) - Volatile.Read(ref _head));

    /// <summary>How many frames <see cref="TryWrite"/> would take now.</summary>
    public int FreeFrames => Capacity - BufferedFrames;

    /// <summary>True once the producer said the stream ended with <see cref="Complete"/>.</summary>
    public bool IsCompleted => Volatile.Read(ref _completed) != 0;

    /// <summary>True from <see cref="RequestFlush"/> until the consumer has dropped the queued frames.</summary>
    public bool FlushPending => Volatile.Read(ref _flushRequested) != Volatile.Read(ref _flushDone);

    /// <summary>The frame number the consumer was at when it last dropped the queued frames: everything from there to <see cref="WrittenFrames"/> was dropped, and playing continues from the next write.</summary>
    public long FlushedAt => Volatile.Read(ref _flushedHead);

    /// <summary>Writes whole frames of interleaved samples and returns how many frames were taken; fewer than offered when the queue is full. Producer side.</summary>
    public int TryWrite(ReadOnlySpan<short> samples)
    {
        var frames = Math.Min(samples.Length / Channels, FreeFrames);
        if (frames <= 0 || FlushPending)
        {
            return 0;
        }

        var tail = Volatile.Read(ref _tail);
        var start = (int)(tail & _mask);
        var first = Math.Min(frames, Capacity - start);
        samples[..(first * Channels)].CopyTo(_data.AsSpan(start * Channels));
        if (first < frames)
        {
            samples.Slice(first * Channels, (frames - first) * Channels).CopyTo(_data);
        }

        Volatile.Write(ref _tail, tail + frames);
        return frames;
    }

    /// <summary>Says that nothing more will be written: the consumer plays what is queued and then finishes. Producer side.</summary>
    public void Complete() => Volatile.Write(ref _completed, 1);

    /// <summary>Asks the consumer to drop every queued frame at its next mix. Nothing can be written until it has. Producer side.</summary>
    public void RequestFlush() => Volatile.Write(ref _flushRequested, Volatile.Read(ref _flushDone) + 1);

    // Consumer side: the mixer thread's view of the ring.
    internal long Head => _head;

    internal long Tail => Volatile.Read(ref _tail);

    internal short At(long frame, int channel) => _data[(int)(frame & _mask) * Channels + channel];

    internal void Advance(long frames) => Volatile.Write(ref _head, _head + frames);

    /// <summary>Drops the queued frames when a flush was requested; returns true when it did.</summary>
    internal bool ServiceFlush()
    {
        if (Volatile.Read(ref _flushRequested) == _flushDone)
        {
            return false;
        }

        var head = _head;
        Volatile.Write(ref _flushedHead, head);
        Volatile.Write(ref _head, Volatile.Read(ref _tail));
        // A stream that had ended is decoded again from where the mixer was, so it ends again later: only the producer says so, after the flush.
        Volatile.Write(ref _completed, 0);
        Volatile.Write(ref _flushDone, _flushRequested);
        return true;
    }
}
