using System;

namespace DotNetGE.Audio;

/// <summary>
/// The Audio Backend that renders on demand (ADR 0025): a managed mixer with no device behind it. Nothing is mixed until a caller asks for frames with
/// <see cref="Render(Span{float}, int)"/>, so a render is exactly reproducible: the same commands and the same render calls give the same samples on every host,
/// however the render is split into calls. It serves tests, bakes of a mix to a file, and any Game that wants to feed its own output (a stream, a video encoder).
/// </summary>
[UnstableApi]
public sealed class OfflineAudioBackend : IAudioBackend
{
    private readonly MixEngine _engine;

    /// <summary>Creates an Offline Backend that mixes to <paramref name="layout"/>.</summary>
    public OfflineAudioBackend(AudioLayout layout = AudioLayout.Stereo)
    {
        Channels = AudioFormat.ChannelCount(layout);
        Layout = layout;
        Completions = new AudioCompletionQueue();
        _engine = new MixEngine(layout, Completions);
    }

    /// <inheritdoc />
    public AudioLayout Layout { get; }

    /// <inheritdoc />
    public AudioCompletionQueue Completions { get; }

    /// <summary>The number of interleaved channels in the output.</summary>
    public int Channels { get; }

    /// <summary>The mix clock in frames: the frames rendered while the Backend was neither paused nor denied output.</summary>
    public long MixClock => _engine.Clock;

    /// <summary>How many Voices are scheduled or playing.</summary>
    public int VoiceCount => _engine.VoiceCount;

    /// <summary>Starts or stops denying output (the Audio Lock, ADR 0033). While denied a render is silent and the mix clock and every Voice stand still.</summary>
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
        foreach (ref readonly var command in commands)
        {
            _engine.Apply(in command);
        }
    }

    /// <summary>Renders <paramref name="frames"/> frames of float samples, interleaved by <see cref="Channels"/>, at <see cref="AudioFormat.MixRate"/>.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The frame count is negative.</exception>
    public float[] Render(int frames)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(frames);
        var output = new float[frames * Channels];
        _engine.Render(output, frames);
        return output;
    }

    /// <summary>Renders into <paramref name="output"/>, which holds <paramref name="frames"/> frames (<c>frames * Channels</c> floats); the samples replace what is there.</summary>
    /// <exception cref="ArgumentException">The buffer is shorter than the frames asked for.</exception>
    public void Render(Span<float> output, int frames)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(frames);
        if (output.Length < frames * Channels)
        {
            throw new ArgumentException("The buffer is shorter than the frames asked for.", nameof(output));
        }

        _engine.Render(output[..(frames * Channels)], frames);
    }

    /// <summary>Renders <paramref name="frames"/> frames and converts them to interleaved 16-bit PCM, rounding to nearest and clamping.</summary>
    public short[] RenderPcm16(int frames)
    {
        var floats = Render(frames);
        var pcm = new short[floats.Length];
        for (var i = 0; i < floats.Length; i++)
        {
            pcm[i] = (short)Math.Clamp(MathF.Round(floats[i] * 32768f), short.MinValue, short.MaxValue);
        }

        return pcm;
    }

    /// <inheritdoc />
    public void Dispose()
    {
    }
}
