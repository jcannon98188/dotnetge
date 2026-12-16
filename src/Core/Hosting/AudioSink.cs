using System;

namespace DotNetGE.Hosting;

/// <summary>
/// The Audio Sink a Platform Layer with a real audio device supplies (ADR 0025, ADR 0016): the device pulls float PCM from a <see cref="IAudioPull"/> on the
/// layer's audio thread, which is not the Game thread. The pull must not allocate or take a lock, and the Sink never touches the World, so the one-Game-thread
/// rule of ADR 0016 holds. The Core knows nothing of audio beyond this shape: the Audio package fills the Sink with its Software Backend.
/// </summary>
[UnstableApi]
public interface IAudioSink : IDisposable
{
    /// <summary>The number of interleaved channels the Sink pulls, as asked for when it was opened.</summary>
    int ChannelCount { get; }

    /// <summary>The rate in Hz of the frames the Sink pulls, as asked for when it was opened. The Sink converts to and from the real device on its own side.</summary>
    int SampleRate { get; }

    /// <summary>
    /// True while the platform denies output (the Audio Lock, ADR 0033): the device was removed, or the application is in the background. It is read from the
    /// Game thread; the pull may stop being called while it is true.
    /// </summary>
    bool IsOutputDenied { get; }

    /// <summary>Starts the device: from now on <paramref name="pull"/> is called on the audio thread whenever the device wants frames. A Sink starts once.</summary>
    /// <exception cref="InvalidOperationException">The Sink was started already.</exception>
    void Start(IAudioPull pull);
}

/// <summary>The side of an <see cref="IAudioSink"/> that produces the audio: the Software Backend of the Audio package.</summary>
[UnstableApi]
public interface IAudioPull
{
    /// <summary>
    /// Fills <paramref name="samples"/> with <paramref name="frames"/> interleaved float frames at the Sink's rate and channel count, replacing what is there.
    /// Called on the audio thread: it must not allocate, take a lock or wait.
    /// </summary>
    void Pull(Span<float> samples, int frames);
}

/// <summary>
/// Implemented by a Platform Layer that has a real audio device: it hands out the layer's one <see cref="IAudioSink"/>. A layer that does not implement it (or
/// whose <see cref="PlatformInfo.AudioOutput"/> is false) plays silently, and the Audio package stays on the Null or Offline Backend (ADR 0025).
/// </summary>
[UnstableApi]
public interface IAudioSinkProvider
{
    /// <summary>
    /// Opens the layer's audio output for <paramref name="channelCount"/> channels at <paramref name="sampleRate"/> Hz, or returns null when there is no device or
    /// it failed to open: a missing device is never a Start-up Failure (ADR 0025). The layer must be attached to its Game first.
    /// </summary>
    IAudioSink? OpenAudioSink(int channelCount, int sampleRate);
}
