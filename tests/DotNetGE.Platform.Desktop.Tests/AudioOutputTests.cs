using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using DotNetGE.Audio;
using DotNetGE.Bindings.Sdl3;
using DotNetGE.Hosting;
using DotNetGE.Platform.Desktop;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace DotNetGE.Platform.Desktop.Tests;

/// <summary>
/// The desktop layer's audio output (ADR 0025, ADR 0033) on SDL3's dummy audio driver, which plays in real time into nowhere, so a CI runner needs no sound card.
/// Nothing can listen to the dummy device, so the Software Backend is started on a Sink that wraps the layer's real one and copies what the Backend mixes at the
/// moment SDL asks for it; that copy is compared with what the Offline Backend mixes from the same commands. A gate keeps the Backend from mixing until the
/// commands are in, so the copy starts at the first mix frame.
/// </summary>
[TestClass]
public sealed class AudioOutputTests
{
    private string _storageRoot = string.Empty;

    [TestInitialize]
    public void Setup()
    {
        Sdl3Requirement.Require();
        _storageRoot = Path.Combine(Path.GetTempPath(), "dngeg-audio-" + Guid.NewGuid().ToString("N"));
    }

    [TestCleanup]
    public void Cleanup()
    {
        if (Directory.Exists(_storageRoot))
        {
            Directory.Delete(_storageRoot, recursive: true);
        }
    }

    private DesktopPlatformLayer NewLayer(string? audioDriver = "dummy") => new(new DesktopOptions
    {
        Title = "DotNetGE audio test",
        InitialWidth = 320,
        InitialHeight = 200,
        VideoDriver = "dummy",
        AudioDriver = audioDriver,
        StorageRoot = _storageRoot,
    });

    private static void WaitFor(Func<bool> condition, string what, int milliseconds = 10000)
    {
        var watch = Stopwatch.StartNew();
        while (!condition())
        {
            if (watch.ElapsedMilliseconds > milliseconds)
            {
                Assert.Fail("Timed out waiting for " + what + ".");
            }

            Thread.Sleep(5);
        }
    }

    [TestMethod]
    public void A_layer_with_an_audio_output_says_so_and_hands_out_a_Sink_in_the_mix_format_that_SDL_pulls_from()
    {
        using var game = new RecordingGame();
        using var layer = NewLayer();
        layer.Attach(game.Game);
        Assert.IsTrue(layer.Info.AudioOutput);

        using var sink = ((IAudioSinkProvider)layer).OpenAudioSink(2, AudioFormat.MixRate);

        Assert.IsNotNull(sink, layer.AudioError);
        Assert.AreEqual(2, sink.ChannelCount);
        Assert.AreEqual(AudioFormat.MixRate, sink.SampleRate);
        Assert.IsFalse(sink.IsOutputDenied);

        var pull = new CountingPull();
        sink.Start(pull);
        WaitFor(() => pull.Frames > 4800, "SDL to pull half a tenth of a second of audio");
        Assert.AreEqual(0, pull.Wrong, "pulls with the wrong shape");
        Assert.IsTrue(((SdlAudioSink)sink).DeliveredFrames > 0, "frames handed to SDL");
        Assert.ThrowsExactly<InvalidOperationException>(() => sink.Start(pull));
    }

    [TestMethod]
    public void The_Software_Backend_plays_through_SDL_and_what_it_mixes_is_the_offline_mix()
    {
        var clip = new AudioClip(Tone(14000, 392), 1, AudioFormat.MixRate);
        var other = new AudioClip(Tone(3000, 659), 1, 24000);
        var commands = new[]
        {
            Start(1, 0, 0.5f, 0.25f, loop: false, ticks: 0),
            Start(2, 1, 0.2f, 0.4f, loop: true, ticks: TimeSpan.TicksPerSecond / 50),
        };
        const int frames = 20000;

        using var offline = new OfflineAudioBackend();
        offline.AddClip(0, clip);
        offline.AddClip(1, other);
        offline.Submit(commands, 0);
        var expected = offline.Render(frames);

        using var game = new RecordingGame();
        using var layer = NewLayer();
        layer.Attach(game.Game);
        var real = ((IAudioSinkProvider)layer).OpenAudioSink(2, AudioFormat.MixRate);
        Assert.IsNotNull(real, layer.AudioError);
        var tap = new TappingSink(real, frames);
        using var software = new SoftwareAudioBackend(tap);
        software.AddClip(0, clip);
        software.AddClip(1, other);
        software.Submit(commands, 0);

        tap.OpenGate();
        WaitFor(() => tap.Recorded >= frames, "the recording of " + frames + " frames");

        var actual = tap.Samples;
        var tolerance = 0.000002;
        for (var i = 0; i < expected.Length; i++)
        {
            if (Math.Abs(expected[i] - actual[i]) > tolerance)
            {
                Assert.Fail($"sample {i}: offline {expected[i]}, SDL {actual[i]}");
            }
        }

        Assert.IsTrue(((SdlAudioSink)real).DeliveredFrames >= frames, "SDL took every frame the Backend mixed");
        Assert.IsTrue(software.Completions.TryDequeue(out var done));
        Assert.AreEqual(AudioCompletionKind.VoiceFinished, done.Kind);
        Assert.AreEqual(1UL, done.Voice);
    }

    [TestMethod]
    public void The_pull_stops_while_the_application_is_in_the_background_and_goes_on_after_the_foreground_notice()
    {
        using var game = new RecordingGame();
        using var layer = NewLayer();
        layer.Attach(game.Game);
        using var sink = ((IAudioSinkProvider)layer).OpenAudioSink(2, AudioFormat.MixRate);
        Assert.IsNotNull(sink, layer.AudioError);
        var pull = new CountingPull();
        sink.Start(pull);
        WaitFor(() => pull.Frames > 0, "the first pull");

        Push(SDL_EventType.SDL_EVENT_WILL_ENTER_BACKGROUND);
        Assert.IsTrue(layer.Step());
        Assert.IsTrue(layer.IsSuspended);
        Assert.IsTrue(sink.IsOutputDenied);
        Thread.Sleep(150);
        var frozen = pull.Frames;
        Thread.Sleep(250);
        Assert.AreEqual(frozen, pull.Frames, "frames pulled while backgrounded");

        Push(SDL_EventType.SDL_EVENT_DID_ENTER_FOREGROUND);
        Assert.IsTrue(layer.Step());
        Assert.IsFalse(sink.IsOutputDenied);
        WaitFor(() => pull.Frames > frozen + 2400, "the pull to go on");
    }

    [TestMethod]
    public void A_driver_SDL_does_not_have_means_no_Sink_and_a_reason_never_a_Start_up_Failure()
    {
        using var game = new RecordingGame();
        using var layer = NewLayer("no-such-audio-driver");
        layer.Attach(game.Game);

        var sink = ((IAudioSinkProvider)layer).OpenAudioSink(2, AudioFormat.MixRate);

        Assert.IsNull(sink);
        Assert.IsFalse(string.IsNullOrEmpty(layer.AudioError));
        Assert.IsTrue(layer.Step());

        // The Backend for such a layer is the Null Backend, which plays silently.
        using var backend = AudioBackends.ForPlatform(layer);
        Assert.IsInstanceOfType<NullAudioBackend>(backend);
    }

    [TestMethod]
    public void Disposing_the_layer_closes_the_audio_device_and_the_pull_stops_for_good()
    {
        using var game = new RecordingGame();
        var layer = NewLayer();
        layer.Attach(game.Game);
        var sink = ((IAudioSinkProvider)layer).OpenAudioSink(2, AudioFormat.MixRate);
        Assert.IsNotNull(sink, layer.AudioError);
        var pull = new CountingPull();
        sink.Start(pull);
        WaitFor(() => pull.Frames > 0, "the first pull");

        layer.Dispose();
        var after = pull.Frames;
        Thread.Sleep(200);

        Assert.AreEqual(after, pull.Frames);
        sink.Dispose();
        Assert.Throws<InvalidOperationException>(() => ((IAudioSinkProvider)layer).OpenAudioSink(2, AudioFormat.MixRate));
    }

    [TestMethod]
    public void A_second_Sink_from_one_layer_and_a_channel_count_below_one_are_refused()
    {
        using var game = new RecordingGame();
        using var layer = NewLayer();
        layer.Attach(game.Game);
        var provider = (IAudioSinkProvider)layer;

        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => provider.OpenAudioSink(0, AudioFormat.MixRate));
        using var first = provider.OpenAudioSink(2, AudioFormat.MixRate);
        Assert.IsNotNull(first, layer.AudioError);
        Assert.ThrowsExactly<InvalidOperationException>(() => provider.OpenAudioSink(2, AudioFormat.MixRate));
    }

    private static unsafe void Push(SDL_EventType type)
    {
        var e = new SDL_Event();
        e.common.type = (uint)type;
        Sdl3.SDL_PushEvent(&e);
    }

    private static short[] Tone(int frames, double hz)
    {
        var samples = new short[frames];
        for (var i = 0; i < frames; i++)
        {
            samples[i] = (short)Math.Round(Math.Sin(2 * Math.PI * hz * i / AudioFormat.MixRate) * 0.6 * 32767);
        }

        return samples;
    }

    private static AudioCommand Start(ulong voice, int clip, float left, float right, bool loop, long ticks)
    {
        var command = new AudioCommand
        {
            Kind = AudioCommandKind.StartVoice,
            Voice = voice,
            Clip = clip,
            Ticks = ticks,
            Pitch = 1f,
            Flags = loop ? AudioCommandFlags.Loop : AudioCommandFlags.None,
        };
        command.Gains[0] = left;
        command.Gains[1] = right;
        return command;
    }

    /// <summary>Counts the frames SDL asks for and checks the shape of each request; it makes a quiet tone.</summary>
    private sealed class CountingPull : IAudioPull
    {
        private long _frames;
        private int _wrong;

        public long Frames => Interlocked.Read(ref _frames);

        public int Wrong => Volatile.Read(ref _wrong);

        public void Pull(Span<float> samples, int frames)
        {
            if (frames <= 0 || samples.Length != frames * 2)
            {
                Interlocked.Increment(ref _wrong);
            }

            samples.Clear();
            Interlocked.Add(ref _frames, frames);
        }
    }

    /// <summary>
    /// Wraps the layer's Sink: the Backend starts it, and SDL's pull goes through <see cref="Tap"/>, which stays silent until <see cref="OpenGate"/> and then
    /// copies the first <c>capacity</c> frames the Backend mixes.
    /// </summary>
    private sealed class TappingSink(IAudioSink inner, int capacity) : IAudioSink
    {
        private int _gate;
        private int _recorded;

        public float[] Samples { get; } = new float[capacity * 2];

        public int Recorded => Volatile.Read(ref _recorded);

        public int ChannelCount => inner.ChannelCount;

        public int SampleRate => inner.SampleRate;

        public bool IsOutputDenied => inner.IsOutputDenied;

        public void OpenGate() => Volatile.Write(ref _gate, 1);

        public void Start(IAudioPull pull) => inner.Start(new Tap(this, pull));

        public void Dispose() => inner.Dispose();

        private sealed class Tap(TappingSink owner, IAudioPull pull) : IAudioPull
        {
            public void Pull(Span<float> samples, int frames)
            {
                if (Volatile.Read(ref owner._gate) == 0)
                {
                    samples[..(frames * 2)].Clear();
                    return;
                }

                pull.Pull(samples, frames);
                var recorded = owner._recorded;
                var take = Math.Min(frames, (owner.Samples.Length / 2) - recorded);
                if (take > 0)
                {
                    samples[..(take * 2)].CopyTo(owner.Samples.AsSpan(recorded * 2));
                    Volatile.Write(ref owner._recorded, recorded + take);
                }
            }
        }
    }
}
