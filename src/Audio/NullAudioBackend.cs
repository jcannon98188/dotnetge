using System;

namespace DotNetGE.Audio;

/// <summary>
/// The Audio Backend that makes no sound (ADR 0025): a dedicated server, a test or a Game with audio turned off. It discards every Voice's audio but still keeps
/// time, so Voices finish and report completions exactly when a real Backend would, on a virtual clock that follows the Frame times the Audio Service submits.
/// It runs everywhere, which makes it the default Backend when none is configured and the one Cases use to check the service without a device.
/// </summary>
[UnstableApi]
public sealed class NullAudioBackend : IAudioBackend
{
    private readonly MixEngine _engine;

    /// <summary>Creates a Null Backend that reports <paramref name="layout"/>, so the service computes the gains a real device of that layout would get.</summary>
    public NullAudioBackend(AudioLayout layout = AudioLayout.Stereo)
    {
        AudioFormat.ChannelCount(layout);
        Layout = layout;
        Completions = new AudioCompletionQueue();
        _engine = new MixEngine(layout, Completions);
    }

    /// <inheritdoc />
    public AudioLayout Layout { get; }

    /// <inheritdoc />
    public AudioCompletionQueue Completions { get; }

    /// <summary>The virtual mix clock in frames. It follows the submitted Frame times and stands still while locked or paused.</summary>
    public long MixClock => _engine.Clock;

    /// <summary>How many Voices are scheduled or playing.</summary>
    public int VoiceCount => _engine.VoiceCount;

    /// <summary>Starts or stops pretending that the platform denies output (the Audio Lock, ADR 0033), which is reported as a locked or unlocked completion.</summary>
    public void SetOutputDenied(bool denied) => _engine.SetDenied(denied);

    /// <inheritdoc />
    public void AddClip(int clip, AudioClip data)
    {
        ArgumentNullException.ThrowIfNull(data);
        _engine.AddClip(clip, data);
    }

    /// <inheritdoc />
    public void RemoveClip(int clip) => _engine.RemoveClip(clip);

    /// <inheritdoc />
    public AudioStreamQueue? AddStream(int stream, int channels, int sampleRate, int capacityFrames)
    {
        var queue = new AudioStreamQueue(channels, sampleRate, capacityFrames);
        _engine.AddStream(stream, queue);
        return queue;
    }

    /// <inheritdoc />
    public void RemoveStream(int stream) => _engine.RemoveStream(stream);

    /// <inheritdoc />
    public void Submit(ReadOnlySpan<AudioCommand> commands, long ticks)
    {
        var behind = AudioFormat.FramesFromTicks(ticks) - _engine.Clock;
        if (behind > 0)
        {
            _engine.Render(default, (int)Math.Min(behind, int.MaxValue));
        }

        foreach (ref readonly var command in commands)
        {
            _engine.Apply(in command);
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
    }
}
