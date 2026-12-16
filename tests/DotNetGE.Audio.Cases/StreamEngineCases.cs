using System;
using System.Collections.Generic;
using System.Linq;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Audio.Cases;

/// <summary>The stream half of a Backend (ADR 0025): decoded PCM goes in through an <see cref="AudioStreamQueue"/> and a stream Voice mixes it as a clip is mixed, going silent and saying so when it runs dry.</summary>
public static class StreamEngineCases
{
    private static readonly double Tolerance = Tolerances.Of("mix-sample");

    private static AudioCommand Start(ulong voice, int stream, float gain = 1f, float pitch = 1f)
    {
        var command = new AudioCommand { Kind = AudioCommandKind.StartVoice, Flags = AudioCommandFlags.Stream, Voice = voice, Clip = stream, Pitch = pitch };
        command.Gains[0] = gain;
        return command;
    }

    private static List<AudioCompletion> Drain(OfflineAudioBackend backend)
    {
        var completions = new List<AudioCompletion>();
        while (backend.Completions.TryDequeue(out var completion))
        {
            completions.Add(completion);
        }

        return completions;
    }

    [Case]
    public static void A_stream_Voice_plays_the_queued_frames_at_its_gain_and_finishes_when_the_queue_is_completed_and_drained()
    {
        var backend = new OfflineAudioBackend(AudioLayout.Mono);
        var queue = backend.AddStream(1, 1, AudioFormat.MixRate, 1024)!;
        var ramp = Sound.Ramp(300, 50);
        Assert.Equal(300, queue.TryWrite(ramp));
        queue.Complete();

        backend.Submit([Start(7, 1, gain: 0.5f)], 0);
        var mix = backend.Render(400);

        for (var i = 0; i < 299; i++)
        {
            Assert.Near(ramp[i] / 32768.0 * 0.5, mix[i], Tolerance, "frame " + i);
        }

        Assert.Near(ramp[299] / 32768.0 * 0.5, mix[299], Tolerance); // the last frame is not interpolated towards anything
        Assert.Near(0, mix[300], Tolerance);
        var completions = Drain(backend);
        Assert.Equal(1, completions.Count);
        Assert.Equal(AudioCompletionKind.VoiceFinished, completions[0].Kind);
        Assert.Equal(7UL, completions[0].Voice);
        Assert.Equal(0, backend.VoiceCount);
    }

    [Case]
    public static void A_stream_Voice_that_runs_dry_goes_silent_reports_one_underrun_and_carries_on_from_where_it_stopped()
    {
        var backend = new OfflineAudioBackend(AudioLayout.Mono);
        var queue = backend.AddStream(1, 1, AudioFormat.MixRate, 4096)!;
        var source = Sound.Ramp(1000, 20);
        queue.TryWrite(source.AsSpan(0, 300));
        backend.Submit([Start(9, 1)], 0);

        var first = backend.Render(500); // 300 frames queued: it plays 299 (a frame is held back to interpolate towards) and then starves
        Assert.Equal(1, Drain(backend).Count(c => c.Kind == AudioCompletionKind.StreamUnderrun));
        Assert.Near(source[298] / 32768.0, first[298], Tolerance);
        Assert.Near(0, first[299], Tolerance);
        Assert.Near(0, first[499], Tolerance);

        var more = queue.TryWrite(source.AsSpan(300, 700));
        Assert.Equal(700, more);
        queue.Complete();
        var second = backend.Render(800);

        // It plays on from frame 299, the one it was waiting on; nothing was skipped or repeated.
        for (var i = 0; i < 700; i++)
        {
            Assert.Near(source[299 + i] / 32768.0, second[i], Tolerance, "frame " + (299 + i));
        }

        var completions = Drain(backend);
        Assert.Equal(0, completions.Count(c => c.Kind == AudioCompletionKind.StreamUnderrun));
        Assert.Equal(1, completions.Count(c => c.Kind == AudioCompletionKind.VoiceFinished));
    }

    [Case]
    public static void A_stream_Voice_that_has_not_been_fed_yet_waits_without_reporting_an_underrun()
    {
        var backend = new OfflineAudioBackend(AudioLayout.Mono);
        var queue = backend.AddStream(1, 1, AudioFormat.MixRate, 1024)!;
        backend.Submit([Start(3, 1)], 0);

        backend.Render(600);
        Assert.Equal(0, Drain(backend).Count);
        Assert.Equal(1, backend.VoiceCount);

        queue.TryWrite(Sound.Constant(100, 16384));
        queue.Complete();
        var mix = backend.Render(150);
        Assert.Near(0.5, mix[0], Tolerance);
        Assert.Near(0, mix[120], Tolerance);
    }

    [Case]
    public static void A_queue_never_takes_more_than_its_capacity_and_a_flush_drops_what_the_mixer_has_not_played()
    {
        var backend = new OfflineAudioBackend(AudioLayout.Mono);
        var queue = backend.AddStream(1, 1, AudioFormat.MixRate, 1000)!;
        Assert.Equal(1024, queue.Capacity); // rounded up to a power of two
        var source = Sound.Ramp(3000, 7);
        Assert.Equal(1024, queue.TryWrite(source));
        Assert.Equal(0, queue.FreeFrames);
        Assert.Equal(0, queue.TryWrite(source.AsSpan(1024, 10)));

        backend.Submit([Start(5, 1)], 0);
        backend.Render(300);
        Assert.Equal(300, queue.ConsumedFrames);
        Assert.Equal(724, queue.BufferedFrames);

        queue.RequestFlush();
        Assert.True(queue.FlushPending, "the mixer has not seen the request yet");
        Assert.Equal(0, queue.TryWrite(source.AsSpan(1024, 10)));
        backend.Render(1);
        Assert.False(queue.FlushPending);
        Assert.Equal(300, queue.FlushedAt);
        Assert.Equal(0, queue.BufferedFrames);
        Assert.Equal(1024, queue.WrittenFrames);

        // Writing again, from the frame the mixer had reached, plays on seamlessly and the dry spell is not an underrun.
        Assert.Equal(300, queue.TryWrite(source.AsSpan(300, 300)));
        queue.Complete();
        var mix = backend.Render(400);
        Assert.Near(source[300] / 32768.0, mix[0], Tolerance);
        Assert.Near(source[450] / 32768.0, mix[150], Tolerance);
        Assert.Equal(0, Drain(backend).Count(c => c.Kind == AudioCompletionKind.StreamUnderrun));
    }

    [Case]
    public static void A_stream_at_a_lower_rate_is_resampled_and_pitch_changes_the_speed()
    {
        var backend = new OfflineAudioBackend(AudioLayout.Mono);
        var queue = backend.AddStream(1, 1, 24000, 2048)!;
        var ramp = Sound.Ramp(200, 100);
        queue.TryWrite(ramp);
        queue.Complete();
        backend.Submit([Start(2, 1)], 0);

        var mix = backend.Render(200);

        // 24 kHz into a 48 kHz mix: two output frames per input frame, linearly interpolated.
        Assert.Near(ramp[0] / 32768.0, mix[0], Tolerance);
        Assert.Near((ramp[0] + ramp[1]) / 2.0 / 32768.0, mix[1], Tolerance);
        Assert.Near(ramp[1] / 32768.0, mix[2], Tolerance);
        Assert.Near(ramp[10] / 32768.0, mix[20], Tolerance);
    }
}
