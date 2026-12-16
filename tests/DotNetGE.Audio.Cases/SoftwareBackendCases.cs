using System;
using DotNetGE.Hosting;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Audio.Cases;

/// <summary>An Audio Sink the Case drives by hand: it keeps the pull it was started with and lets the Case call it as a device thread would, in blocks of any size.</summary>
internal sealed class ManualSink(int channels = 2, int rate = AudioFormat.MixRate) : IAudioSink
{
    public int ChannelCount => channels;

    public int SampleRate => rate;

    public bool IsOutputDenied { get; set; }

    public bool Disposed { get; private set; }

    public IAudioPull? Pull { get; private set; }

    public void Start(IAudioPull pull)
    {
        if (Pull is not null)
        {
            throw new InvalidOperationException("A Sink starts once.");
        }

        Pull = pull;
    }

    /// <summary>Pulls <paramref name="frames"/> frames in blocks of <paramref name="block"/> and returns them, as a device would.</summary>
    public float[] Take(int frames, int block)
    {
        var output = new float[frames * channels];
        var done = 0;
        while (done < frames)
        {
            var n = Math.Min(block, frames - done);
            Pull!.Pull(output.AsSpan(done * channels, n * channels), n);
            done += n;
        }

        return output;
    }

    public void Dispose() => Disposed = true;
}

/// <summary>An Audio Platform Layer that has a Sink to give (or none): the shape <see cref="AudioBackends.ForPlatform"/> chooses a Backend by.</summary>
internal sealed class SinkLayer(IAudioSink? sink) : IPlatformLayer, IAudioSinkProvider
{
    public int InterfaceVersion => PlatformInterface.Version;

    public PlatformInfo Info { get; } = new("SinkLayer", PlatformKind.Other) { AudioOutput = sink is not null };

    public void Run(Game game)
    {
    }

    public IAudioSink? OpenAudioSink(int channelCount, int sampleRate) => sink;
}

/// <summary>
/// The Software Backend (ADR 0025): the managed mixer behind a Platform Layer's Audio Sink. Each Case plays the device through a hand-driven Sink and compares with
/// what the Offline Backend mixes from the same commands, since the two share the mixer and the Offline mix is the one pinned to a reference by <see cref="MixCases"/>.
/// </summary>
public static class SoftwareBackendCases
{
    private static readonly double Tolerance = Tolerances.Of("mix-sample");

    private static AudioCommand Start(ulong voice, int clip, float left, float right, bool loop = false, long ticks = 0)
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

    [Case]
    public static void The_pulled_mix_equals_the_offline_mix_whatever_the_block_size_of_the_device()
    {
        var clip = Sound.Mono(Sound.Sine(9000, 330));
        var other = new AudioClip(Sound.Ramp(2000, 7), 1, 24000);
        var commands = new[]
        {
            Start(1, 0, 0.6f, 0.3f),
            Start(2, 1, 0.25f, 0.75f, loop: true, ticks: TimeSpan.TicksPerSecond / 100),
        };

        using var offline = new OfflineAudioBackend();
        offline.AddClip(0, clip);
        offline.AddClip(1, other);
        offline.Submit(commands, 0);
        var expected = offline.Render(12000);

        foreach (var block in new[] { 1024, 480, 333, 7 })
        {
            var sink = new ManualSink();
            using var software = new SoftwareAudioBackend(sink);
            software.AddClip(0, clip);
            software.AddClip(1, other);
            software.Submit(commands, 0);
            var actual = sink.Take(12000, block);

            for (var i = 0; i < expected.Length; i++)
            {
                Assert.Near(expected[i], actual[i], Tolerance, "block " + block + ", sample " + i);
            }
        }
    }

    [Case]
    public static void A_Voice_that_finishes_reports_its_completion_to_the_service_side()
    {
        var sink = new ManualSink();
        using var software = new SoftwareAudioBackend(sink);
        software.AddClip(0, Sound.Mono(Sound.Constant(100, 1000)));
        software.Submit([Start(42, 0, 1f, 1f)], 0);

        sink.Take(512, 256);

        Assert.True(software.Completions.TryDequeue(out var completion));
        Assert.Equal(AudioCompletionKind.VoiceFinished, completion.Kind);
        Assert.Equal(42UL, completion.Voice);
        Assert.Equal(100L, completion.Frame);
        Assert.False(software.Completions.TryDequeue(out _));
    }

    [Case]
    public static void A_stopped_Voice_falls_silent_and_reports_nothing()
    {
        var sink = new ManualSink();
        using var software = new SoftwareAudioBackend(sink);
        software.AddClip(0, Sound.Mono(Sound.Constant(48000, 16384)));
        software.Submit([Start(1, 0, 1f, 1f)], 0);
        var first = sink.Take(256, 256);
        software.Submit([new AudioCommand { Kind = AudioCommandKind.StopVoice, Voice = 1 }], 0);
        var after = sink.Take(256, 256);

        Assert.Near(0.5, first[0], Tolerance);
        Assert.Near(0.0, after[0], Tolerance);
        Assert.False(software.Completions.TryDequeue(out _));
    }

    [Case]
    public static void Output_the_platform_denies_is_silent_and_is_reported_as_the_Audio_Lock_in_both_directions()
    {
        var sink = new ManualSink();
        using var software = new SoftwareAudioBackend(sink);
        software.AddClip(0, Sound.Mono(Sound.Constant(48000, 16384)));
        software.Submit([Start(1, 0, 1f, 1f)], 0);
        sink.Take(256, 256);

        sink.IsOutputDenied = true;
        software.Submit([], 0);
        var silent = sink.Take(512, 256);
        Assert.True(software.Completions.TryDequeue(out var locked));
        Assert.Equal(AudioCompletionKind.LockChanged, locked.Kind);
        Assert.Equal(1, locked.Value);
        foreach (var sample in silent)
        {
            Assert.Near(0.0, sample, Tolerance);
        }

        // The Voice stood still while locked: it was 256 frames in, and it is still playing at full level when the lock lifts.
        sink.IsOutputDenied = false;
        software.Submit([], 0);
        var resumed = sink.Take(256, 256);
        Assert.True(software.Completions.TryDequeue(out var unlocked));
        Assert.Equal(AudioCompletionKind.LockChanged, unlocked.Kind);
        Assert.Equal(0, unlocked.Value);
        Assert.Near(0.5, resumed[0], Tolerance);
        Assert.False(software.Completions.TryDequeue(out _));
    }

    [Case]
    public static void A_Sink_that_starts_out_denied_reports_the_lock_on_the_first_Frame_and_stays_silent()
    {
        var sink = new ManualSink { IsOutputDenied = true };
        using var software = new SoftwareAudioBackend(sink);
        software.AddClip(0, Sound.Mono(Sound.Constant(1000, 16384)));
        software.Submit([Start(1, 0, 1f, 1f)], 0);

        var output = sink.Take(256, 128);

        foreach (var sample in output)
        {
            Assert.Near(0.0, sample, Tolerance);
        }

        Assert.True(software.Completions.TryDequeue(out var locked));
        Assert.Equal(AudioCompletionKind.LockChanged, locked.Kind);
        Assert.Equal(1, locked.Value);
        Assert.False(software.Completions.TryDequeue(out _));
    }

    [Case]
    public static void Pull_allocates_nothing_once_the_Voices_are_playing()
    {
        var sink = new ManualSink();
        using var software = new SoftwareAudioBackend(sink, maxVoices: 4);
        software.AddClip(0, Sound.Mono(Sound.Sine(480000, 220)));
        software.Submit([Start(1, 0, 0.5f, 0.5f, loop: true), Start(2, 0, 0.2f, 0.4f, loop: true)], 0);
        var buffer = new float[512 * 2];
        sink.Pull!.Pull(buffer, 512);

        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < 200; i++)
        {
            if (i % 50 == 0)
            {
                // Commands applied inside the pull must not allocate either: start, update and stop a Voice.
                software.Submit(
                [
                    Start(10UL + (ulong)i, 0, 0.1f, 0.1f),
                    new AudioCommand { Kind = AudioCommandKind.StopVoice, Voice = 10UL + (ulong)i },
                ], 0);
            }

            sink.Pull.Pull(buffer, 512);
        }

        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(0L, allocated, "bytes allocated by 200 pulls");
    }

    [Case]
    public static void A_start_past_the_Voice_pool_finishes_at_once_instead_of_allocating()
    {
        var sink = new ManualSink();
        using var software = new SoftwareAudioBackend(sink, maxVoices: 2);
        software.AddClip(0, Sound.Mono(Sound.Constant(48000, 100)));
        software.Submit([Start(1, 0, 1f, 1f), Start(2, 0, 1f, 1f), Start(3, 0, 1f, 1f)], 0);

        sink.Take(256, 256);

        Assert.True(software.Completions.TryDequeue(out var refused));
        Assert.Equal(AudioCompletionKind.VoiceFinished, refused.Kind);
        Assert.Equal(3UL, refused.Voice);
        Assert.False(software.Completions.TryDequeue(out _));
    }

    [Case]
    public static void Commands_past_the_ring_are_dropped_and_counted_and_the_rest_still_plays()
    {
        var sink = new ManualSink();
        using var software = new SoftwareAudioBackend(sink, commandCapacity: 4);
        software.AddClip(0, Sound.Mono(Sound.Constant(48000, 16384)));
        software.Submit(
        [
            Start(1, 0, 1f, 1f),
            Start(2, 0, 1f, 1f),
            Start(3, 0, 1f, 1f),
            Start(4, 0, 1f, 1f),
            Start(5, 0, 1f, 1f),
        ], 0);

        Assert.Equal(1, software.DroppedCommands);
        var output = sink.Take(1, 1);
        Assert.Near(2.0, output[0], Tolerance);
    }

    [Case]
    public static void A_clip_that_was_removed_or_never_added_starts_nothing()
    {
        var sink = new ManualSink();
        using var software = new SoftwareAudioBackend(sink);
        software.AddClip(0, Sound.Mono(Sound.Constant(48000, 16384)));
        software.RemoveClip(0);
        software.Submit([Start(1, 0, 1f, 1f), Start(2, 7, 1f, 1f)], 0);

        var output = sink.Take(64, 64);

        foreach (var sample in output)
        {
            Assert.Near(0.0, sample, Tolerance);
        }
    }

    [Case]
    public static void A_Sink_that_does_not_match_the_layout_or_the_mix_rate_is_refused_and_disposing_the_Backend_disposes_the_Sink()
    {
        Assert.Throws<ArgumentException>(() => new SoftwareAudioBackend(new ManualSink(channels: 1)));
        Assert.Throws<ArgumentException>(() => new SoftwareAudioBackend(new ManualSink(rate: 44100)));
        Assert.Throws<ArgumentException>(() => new SoftwareAudioBackend(new ManualSink(), commandCapacity: 6));

        var sink = new ManualSink();
        var software = new SoftwareAudioBackend(sink);
        software.Dispose();
        software.Dispose();
        Assert.True(sink.Disposed);
    }

    [Case]
    public static void The_Backend_for_a_Platform_Layer_is_Software_on_its_Sink_and_Null_without_one()
    {
        var sink = new ManualSink();
        using var withSink = AudioBackends.ForPlatform(new SinkLayer(sink));
        Assert.True(withSink is SoftwareAudioBackend);
        Assert.NotNull(sink.Pull);

        using var failedToOpen = AudioBackends.ForPlatform(new SinkLayer(null));
        Assert.True(failedToOpen is NullAudioBackend);

        using var noDevice = AudioBackends.ForPlatform(new DotNetGE.Platform.Headless.HeadlessPlatformLayer());
        Assert.True(noDevice is NullAudioBackend);
    }
}
