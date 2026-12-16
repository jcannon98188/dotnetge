using System;
using System.Threading;
using DotNetGE.Hosting;

namespace DotNetGE.Audio;

/// <summary>
/// The Software Backend (ADR 0025): the managed mixer on a Platform Layer's Audio Sink. The Game thread hands it one command batch per Frame, which it puts on a
/// lock-free single-producer ring; the layer's audio thread then calls <see cref="IAudioPull.Pull"/>, which applies what the ring holds and mixes with the very
/// engine the Offline Backend uses, so the output is the offline mix sample for sample. The pull neither allocates nor takes a lock: every Voice object is made
/// up front, clips are published to the audio thread as an immutable table, and completions leave through a ring of their own. Only the managed mixer code runs
/// on the audio thread (no delegates, no reflection, no dynamic code), which is what the no-JIT stance of ADR 0033 asks of the mixer callback.
/// </summary>
[UnstableApi]
public sealed class SoftwareAudioBackend : IAudioBackend, IAudioPull
{
    private readonly IAudioSink _sink;
    private readonly MixEngine _engine;
    private readonly AudioCompletionQueue _engineCompletions;
    private readonly AudioCommand[] _ring;
    private readonly int _mask;
    private readonly int _channels;
    private AudioClip?[] _clips = [];
    private AudioStreamQueue?[] _streams = [];
    private int _head;
    private int _tail;
    private int _dropped;
    private int _denied;
    private bool _reportedDenied;
    private bool _disposed;

    /// <summary>
    /// Creates a Software Backend that mixes to <paramref name="layout"/> and starts <paramref name="sink"/>, which it then owns: disposing the Backend disposes the Sink.
    /// </summary>
    /// <param name="sink">The Sink to fill; its channel count must be that of <paramref name="layout"/> and its rate <see cref="AudioFormat.MixRate"/>.</param>
    /// <param name="layout">The speaker layout to mix to.</param>
    /// <param name="maxVoices">How many Voices can play at once on the audio thread; a start past it finishes at once.</param>
    /// <param name="commandCapacity">How many commands can wait for the audio thread, a power of two; one Frame's batch past it is dropped and counted.</param>
    /// <exception cref="ArgumentException">The Sink does not match the layout and the mix rate, or the capacity is not a power of two.</exception>
    public SoftwareAudioBackend(IAudioSink sink, AudioLayout layout = AudioLayout.Stereo, int maxVoices = 128, int commandCapacity = 4096)
    {
        ArgumentNullException.ThrowIfNull(sink);
        _channels = AudioFormat.ChannelCount(layout);
        if (sink.ChannelCount != _channels || sink.SampleRate != AudioFormat.MixRate)
        {
            throw new ArgumentException($"The Sink pulls {sink.ChannelCount} channels at {sink.SampleRate} Hz; the Backend mixes {_channels} channels at {AudioFormat.MixRate} Hz.", nameof(sink));
        }

        ArgumentOutOfRangeException.ThrowIfLessThan(maxVoices, 1);
        if (commandCapacity < 2 || (commandCapacity & (commandCapacity - 1)) != 0)
        {
            throw new ArgumentException("The command capacity must be a power of two, at least 2.", nameof(commandCapacity));
        }

        _sink = sink;
        Layout = layout;
        _ring = new AudioCommand[commandCapacity];
        _mask = commandCapacity - 1;
        _engineCompletions = new AudioCompletionQueue();
        _engine = new MixEngine(layout, _engineCompletions, maxVoices);
        Completions = new AudioCompletionQueue { Upstream = _engineCompletions };
        _denied = sink.IsOutputDenied ? 1 : 0;
        sink.Start(this);
    }

    /// <inheritdoc />
    public AudioLayout Layout { get; }

    /// <inheritdoc />
    public AudioCompletionQueue Completions { get; }

    /// <summary>How many commands were dropped because the audio thread had not drained the ring (it was stalled or not running).</summary>
    public int DroppedCommands => Volatile.Read(ref _dropped);

    /// <inheritdoc />
    public void AddClip(int clip, AudioClip data)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(clip);
        ArgumentNullException.ThrowIfNull(data);
        var old = _clips;
        var copy = new AudioClip?[Math.Max(old.Length, clip + 1)];
        Array.Copy(old, copy, old.Length);
        copy[clip] = data;
        Volatile.Write(ref _clips, copy);
    }

    /// <inheritdoc />
    public void RemoveClip(int clip)
    {
        var old = _clips;
        if ((uint)clip >= (uint)old.Length)
        {
            return;
        }

        var copy = (AudioClip?[])old.Clone();
        copy[clip] = null;
        Volatile.Write(ref _clips, copy);
    }

    /// <inheritdoc />
    public AudioStreamQueue? AddStream(int stream, int channels, int sampleRate, int capacityFrames)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(stream);
        var queue = new AudioStreamQueue(channels, sampleRate, capacityFrames);
        var old = _streams;
        var copy = new AudioStreamQueue?[Math.Max(old.Length, stream + 1)];
        Array.Copy(old, copy, old.Length);
        copy[stream] = queue;
        Volatile.Write(ref _streams, copy);
        return queue;
    }

    /// <inheritdoc />
    public void RemoveStream(int stream)
    {
        var old = _streams;
        if ((uint)stream >= (uint)old.Length)
        {
            return;
        }

        var copy = (AudioStreamQueue?[])old.Clone();
        copy[stream] = null;
        Volatile.Write(ref _streams, copy);
    }

    /// <inheritdoc />
    public void Submit(ReadOnlySpan<AudioCommand> commands, long ticks)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ReportDenial();

        var head = Volatile.Read(ref _head);
        var tail = _tail;
        foreach (ref readonly var command in commands)
        {
            if (tail - head >= _ring.Length)
            {
                Interlocked.Increment(ref _dropped);
                continue;
            }

            _ring[tail & _mask] = command;
            tail++;
        }

        Volatile.Write(ref _tail, tail);
    }

    /// <inheritdoc />
    /// <remarks>Runs on the layer's audio thread. It does not allocate or take a lock.</remarks>
    public void Pull(Span<float> samples, int frames)
    {
        _engine.SetDeniedQuietly(Volatile.Read(ref _denied) != 0);

        var head = _head;
        var tail = Volatile.Read(ref _tail);
        if (head != tail)
        {
            var clips = Volatile.Read(ref _clips);
            var streams = Volatile.Read(ref _streams);
            while (head != tail)
            {
                ref readonly var command = ref _ring[head & _mask];
                AudioClip? clip = null;
                AudioStreamQueue? stream = null;
                if (command.Kind == AudioCommandKind.StartVoice)
                {
                    if ((command.Flags & AudioCommandFlags.Stream) != 0)
                    {
                        if ((uint)command.Clip < (uint)streams.Length)
                        {
                            stream = streams[command.Clip];
                        }
                    }
                    else if ((uint)command.Clip < (uint)clips.Length)
                    {
                        clip = clips[command.Clip];
                    }
                }

                _engine.Apply(in command, clip, stream);
                head++;
            }

            Volatile.Write(ref _head, head);
        }

        _engine.Render(samples[..(frames * _channels)], frames);
    }

    /// <summary>Stops the device and releases the Sink.</summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _sink.Dispose();
    }

    // The platform started or stopped denying output: tell the audio thread (it freezes) and the service (it holds sounds).
    private void ReportDenial()
    {
        var denied = _sink.IsOutputDenied;
        if (denied == _reportedDenied)
        {
            return;
        }

        _reportedDenied = denied;
        Volatile.Write(ref _denied, denied ? 1 : 0);
        Completions.TryEnqueue(new AudioCompletion { Kind = AudioCompletionKind.LockChanged, Value = denied ? 1 : 0 });
    }
}

/// <summary>Creates the Audio Backend that suits a Platform Layer (ADR 0025).</summary>
[UnstableApi]
public static class AudioBackends
{
    /// <summary>
    /// The Software Backend on the audio output of <paramref name="layer"/> when it has one, else the Null Backend: a layer without a device, or whose device failed to
    /// open, plays silently and is never a Start-up Failure. The layer must be attached to its Game first.
    /// </summary>
    public static IAudioBackend ForPlatform(IPlatformLayer layer, AudioLayout layout = AudioLayout.Stereo)
    {
        ArgumentNullException.ThrowIfNull(layer);
        if (layer is IAudioSinkProvider provider && provider.OpenAudioSink(AudioFormat.ChannelCount(layout), AudioFormat.MixRate) is { } sink)
        {
            return new SoftwareAudioBackend(sink, layout);
        }

        return new NullAudioBackend(layout);
    }
}
