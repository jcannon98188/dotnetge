using System;
using System.Runtime.InteropServices;
using System.Threading;

namespace DotNetGE.Audio;

/// <summary>What one <see cref="AudioCommand"/> asks a Backend to do (ADR 0025).</summary>
[UnstableApi]
public enum AudioCommandKind : byte
{
    /// <summary>Start a Voice of a registered clip, at the mix frame <see cref="AudioCommand.Ticks"/> falls on.</summary>
    StartVoice = 0,

    /// <summary>Stop a Voice at once. A stopped Voice reports no completion.</summary>
    StopVoice = 1,

    /// <summary>Change a running Voice's gains and playback rate; the Backend smooths the change with a linear ramp across one mix block.</summary>
    UpdateVoice = 2,

    /// <summary>Freeze every Voice and the mix clock and output silence until <see cref="ResumeAll"/> (the final <c>Suspending</c> Frame, ADR 0033).</summary>
    PauseAll = 3,

    /// <summary>Undo <see cref="PauseAll"/>: every Voice continues from exactly where it was frozen.</summary>
    ResumeAll = 4,
}

/// <summary>Switches on an <see cref="AudioCommand"/>.</summary>
[Flags]
[UnstableApi]
public enum AudioCommandFlags : byte
{
    /// <summary>No flags.</summary>
    None = 0,

    /// <summary>The Voice loops: it wraps to the start of the clip instead of finishing.</summary>
    Loop = 1,

    /// <summary>The Voice plays a stream: <see cref="AudioCommand.Clip"/> is a stream number, as registered with <see cref="IAudioBackend.AddStream"/>. A stream Voice never loops in the Backend (the service restarts the decoder, so a loop is gapless); it finishes when its queue is completed and drained.</summary>
    Stream = 2,
}

/// <summary>
/// One instruction to an Audio Backend (ADR 0025). The Audio Service sends a Backend one batch of these per Frame. The struct is blittable, with no references:
/// a clip is named by the integer the Backend was given in <see cref="IAudioBackend.AddClip"/>.
/// </summary>
[UnstableApi]
[StructLayout(LayoutKind.Sequential)]
public struct AudioCommand
{
    /// <summary>What to do.</summary>
    public AudioCommandKind Kind;

    /// <summary>Switches; only <see cref="AudioCommandFlags.Loop"/> so far.</summary>
    public AudioCommandFlags Flags;

    /// <summary>The Voice the command is about: a nonzero handle chosen by the Audio Service and unique for the life of the service.</summary>
    public ulong Voice;

    /// <summary>For <see cref="AudioCommandKind.StartVoice"/>: the clip, as registered with <see cref="IAudioBackend.AddClip"/>.</summary>
    public int Clip;

    /// <summary>
    /// The time of the Frame the command belongs to, in <see cref="TimeSpan.Ticks"/> on the Audio Service's clock: the layer clock without the time spent locked or
    /// suspended, starting at zero. A Backend turns it into a mix frame with <see cref="AudioFormat.FramesFromTicks"/>, and a Voice start is scheduled at that sample.
    /// </summary>
    public long Ticks;

    /// <summary>The playback rate as a multiple of the clip's natural rate, above zero.</summary>
    public float Pitch;

    /// <summary>The gain of the Voice on each output channel (Bus gains, ducking, distance and panning already applied by the service).</summary>
    public AudioGains Gains;
}

/// <summary>What an <see cref="AudioCompletion"/> reports.</summary>
[UnstableApi]
public enum AudioCompletionKind : byte
{
    /// <summary>A non-looping Voice played to its end.</summary>
    VoiceFinished = 0,

    /// <summary>The platform started or stopped denying output: <see cref="AudioCompletion.Value"/> is 1 for locked, 0 for unlocked.</summary>
    LockChanged = 1,

    /// <summary>The output device or its layout changed: <see cref="AudioCompletion.Value"/> is the new channel count.</summary>
    DeviceChanged = 2,

    /// <summary>A stream Voice ran out of decoded audio before its stream ended and went silent until more arrived: <see cref="AudioCompletion.Voice"/> is the Voice. One is reported per dry spell.</summary>
    StreamUnderrun = 3,
}

/// <summary>One answer from a Backend, read by the Audio Service at the start of the next Frame.</summary>
[UnstableApi]
[StructLayout(LayoutKind.Sequential)]
public struct AudioCompletion
{
    /// <summary>What happened.</summary>
    public AudioCompletionKind Kind;

    /// <summary>The Voice, for <see cref="AudioCompletionKind.VoiceFinished"/>.</summary>
    public ulong Voice;

    /// <summary>The mix frame the event happened at.</summary>
    public long Frame;

    /// <summary>The kind's value; see <see cref="AudioCompletionKind"/>.</summary>
    public int Value;
}

/// <summary>
/// The lock-free completion queue between a Backend and the Audio Service (ADR 0025): a single-producer, single-consumer ring. The Backend's mix thread enqueues
/// and the Game thread dequeues. When the ring is full the newest completion is dropped and counted, never blocking the mix thread.
/// </summary>
[UnstableApi]
public sealed class AudioCompletionQueue
{
    private readonly AudioCompletion[] _ring;
    private readonly int _mask;
    private int _head;
    private int _tail;
    private int _dropped;

    /// <summary>Creates a queue holding up to <paramref name="capacity"/> completions, which must be a power of two.</summary>
    public AudioCompletionQueue(int capacity = 1024)
    {
        if (capacity < 2 || (capacity & (capacity - 1)) != 0)
        {
            throw new ArgumentOutOfRangeException(nameof(capacity), capacity, "The capacity must be a power of two, at least 2.");
        }

        _ring = new AudioCompletion[capacity];
        _mask = capacity - 1;
    }

    /// <summary>How many completions were dropped because the ring was full.</summary>
    public int DroppedCount => Volatile.Read(ref _dropped);

    /// <summary>Adds a completion. Called by the single producer thread. Returns false, and counts a drop, when the ring is full.</summary>
    public bool TryEnqueue(in AudioCompletion completion)
    {
        var tail = Volatile.Read(ref _tail);
        var head = Volatile.Read(ref _head);
        if (tail - head >= _ring.Length)
        {
            Interlocked.Increment(ref _dropped);
            return false;
        }

        _ring[tail & _mask] = completion;
        Volatile.Write(ref _tail, tail + 1);
        return true;
    }

    /// <summary>
    /// A queue the mix thread produces into, which this queue's consumer drains into this queue before each read: it lets a Backend add completions of its own on
    /// the consumer's thread (the one thread allowed to produce here) while the mix thread keeps a single-producer ring of its own.
    /// </summary>
    internal AudioCompletionQueue? Upstream { get; set; }

    /// <summary>Takes the oldest completion. Called by the single consumer thread. Returns false when the queue is empty.</summary>
    public bool TryDequeue(out AudioCompletion completion)
    {
        if (Upstream is { } upstream)
        {
            while (upstream.TryDequeue(out var forwarded))
            {
                TryEnqueue(in forwarded);
            }
        }

        var head = Volatile.Read(ref _head);
        if (head == Volatile.Read(ref _tail))
        {
            completion = default;
            return false;
        }

        completion = _ring[head & _mask];
        Volatile.Write(ref _head, head + 1);
        return true;
    }
}

/// <summary>
/// The thin interface an Audio Backend implements (ADR 0025). A Backend only mixes: the Audio Service has already resolved every Voice, so a Backend applies the
/// per-channel gains, the playback rate and the loop flag, smooths changes with a short linear ramp across one mix block, and reports answers through
/// <see cref="Completions"/>. The internal mix format is float at <see cref="AudioFormat.MixRate"/>; the Backend negotiates the real device rate and layout.
/// </summary>
[UnstableApi]
public interface IAudioBackend : IDisposable
{
    /// <summary>The speaker layout the Backend mixes to. The service computes gains for it.</summary>
    AudioLayout Layout { get; }

    /// <summary>The queue the Backend writes completions to and the service reads at the start of a Frame.</summary>
    AudioCompletionQueue Completions { get; }

    /// <summary>Makes a clip available to Voices under the number <paramref name="clip"/>, chosen by the service.</summary>
    void AddClip(int clip, AudioClip data);

    /// <summary>Forgets a clip. No Voice is playing it any more.</summary>
    void RemoveClip(int clip);

    /// <summary>
    /// Makes a stream available to Voices under the number <paramref name="stream"/> and returns the queue the service writes its decoded PCM into, which the Backend's mixer
    /// reads. A Backend that cannot stream returns <see langword="null"/> (the default), and the service decodes such a stream whole into a clip instead.
    /// </summary>
    AudioStreamQueue? AddStream(int stream, int channels, int sampleRate, int capacityFrames) => null;

    /// <summary>Forgets a stream. No Voice is playing it any more.</summary>
    void RemoveStream(int stream)
    {
    }

    /// <summary>
    /// Hands the Backend one Frame's batch of commands, possibly empty. <paramref name="ticks"/> is the Frame's time on the Audio Service's clock. A Backend that
    /// owns a device clock ignores it; a Backend that runs on a virtual clock (the Null Backend) advances to it.
    /// </summary>
    void Submit(ReadOnlySpan<AudioCommand> commands, long ticks);
}
