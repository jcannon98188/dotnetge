using System;
using System.Linq;
using DotNetGE.Hosting;
using DotNetGE.Platform.Headless;
using DotNetGE.Systems;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Audio.Cases;

/// <summary>Pause-all (ADR 0033): the service pauses everything in the final <c>Suspending</c> Frame and resumes on the next Frame, and no audio replays after that Frame.</summary>
public static class PauseCases
{
    private static readonly double Tolerance = Tolerances.Of("mix-sample");

    [Case]
    public static void The_final_Suspending_Frame_ends_its_batch_with_PauseAll_and_the_Resume_Frame_begins_with_ResumeAll()
    {
        var backend = new RecordingBackend(AudioLayout.Mono);
        using var service = new AudioService(backend);
        var parameters = PlayParameters.Default;
        parameters.Loop = true;
        service.Play(Sound.Mono(Sound.Constant(1000, 1000)), parameters);
        service.Update(TimeSpan.FromMilliseconds(0), LifecycleState.Active, null);
        service.Update(TimeSpan.FromMilliseconds(16), LifecycleState.Active, null);

        // A sound requested in the very Frame that suspends is still sent, and PauseAll comes after it.
        service.Play(Sound.Mono(Sound.Constant(1000, 1000)), parameters);
        service.Update(TimeSpan.FromMilliseconds(32), LifecycleState.Suspending, null);
        Assert.True(service.IsPaused);

        var suspending = backend.Batches[2].Commands.Select(c => c.Kind).ToArray();
        Assert.SequenceEqual(new[] { AudioCommandKind.StartVoice, AudioCommandKind.PauseAll }, suspending);

        service.Update(TimeSpan.FromSeconds(60), LifecycleState.Active, null);
        Assert.False(service.IsPaused);
        var resumed = backend.Batches[3].Commands.Select(c => c.Kind).ToArray();
        Assert.SequenceEqual(new[] { AudioCommandKind.ResumeAll }, resumed);

        // The minute the application spent suspended is not audio time.
        Assert.Equal(TimeSpan.FromMilliseconds(32), service.Clock);
        Assert.Equal(backend.Batches[2].Ticks, backend.Batches[3].Ticks);
    }

    [Case]
    public static void No_audio_plays_while_paused_and_none_replays_after_the_resume()
    {
        using var rig = new Rig(AudioLayout.Mono);
        // Sample i is 10 * i, so every output sample says exactly where in the clip it came from.
        var voice = rig.Service.Play(Sound.Mono(Sound.Ramp(2000, 10)));
        rig.Frame(0);
        var before = rig.Backend.Render(1000);
        for (var i = 0; i < 1000; i++)
        {
            Assert.Near(i * 10 / 32768.0, before[i], Tolerance, "before the pause, frame " + i);
        }

        rig.Frame(16, LifecycleState.Suspending);

        var paused = rig.Backend.Render(5000);
        Assert.True(paused.All(s => s == 0f), "silence from the final Frame on");
        Assert.Equal(1000L, rig.Backend.MixClock);

        rig.Frame(60_000);
        var after = rig.Backend.Render(1500);

        // It carries on where it stopped: frame 1000 of the clip, not frame 0 again and not later.
        for (var i = 0; i < 1000; i++)
        {
            Assert.Near((1000 + i) * 10 / 32768.0, after[i], Tolerance, "after the resume, frame " + i);
        }

        Assert.Near(0.0, after[1000], Tolerance, "the clip ended");
        Assert.True(after.Skip(1000).All(s => s == 0f), "and did not start over");

        rig.Frame(60_016);
        Assert.False(rig.Service.IsPlaying(voice));
        Assert.Equal(1, rig.Service.Events.Count(e => e.Kind == AudioEventKind.SoundFinished));
        Assert.True(rig.Backend.Render(2000).All(s => s == 0f));
    }

    [Case]
    public static void A_Voice_that_finished_before_the_suspend_does_not_play_again_on_resume()
    {
        using var rig = new Rig(AudioLayout.Mono);
        rig.Service.Play(Sound.Mono(Sound.Constant(100, 16384)));
        rig.Frame(0);
        Assert.Near(0.5, rig.Backend.Render(200)[99], Tolerance);

        rig.Frame(16, LifecycleState.Suspending);
        rig.Frame(30_000);
        rig.Frame(30_016);

        Assert.True(rig.Backend.Render(2000).All(s => s == 0f), "nothing replays");
        Assert.Equal(0, rig.Service.VoiceCount);
    }

    [Case]
    public static void A_suspend_that_follows_a_lock_pauses_and_resumes_once_and_leaves_the_lock_to_the_platform()
    {
        var backend = new RecordingBackend(AudioLayout.Mono);
        using var service = new AudioService(backend);
        service.Update(TimeSpan.Zero, LifecycleState.Active, null);
        backend.Inner.SetOutputDenied(true);
        service.Update(TimeSpan.FromMilliseconds(16), LifecycleState.Suspending, null);
        service.Update(TimeSpan.FromSeconds(10), LifecycleState.Suspending, null);

        // A second Suspending Frame (a layer that sends two) does not pause twice.
        var pauses = backend.Batches.Sum(b => b.Commands.Count(c => c.Kind == AudioCommandKind.PauseAll));
        Assert.Equal(1, pauses);
        Assert.True(service.IsLocked);
        Assert.True(service.IsPaused);
    }

    [Case]
    public static void A_Game_run_by_the_Headless_layer_pauses_in_the_final_Frame_and_resumes_in_the_first_Frame_after_the_Resumed_event()
    {
        var backend = new RecordingBackend(AudioLayout.Mono);
        using var service = new AudioService(backend);
        Game? game = null;
        game = new Game([new SystemDescriptor("Audio.Update", Phase.Update, (_, _) => service.Update(game!))]);
        using var owned = game;
        var layer = new HeadlessPlatformLayer();
        layer.Run(game);
        var parameters = PlayParameters.Default;
        parameters.Loop = true;
        service.Play(Sound.Mono(Sound.Constant(1000, 1000)), parameters);
        var frame = TimeSpan.FromMilliseconds(16);

        layer.Step(frame);
        layer.Step(frame);
        layer.Suspend();
        var framesBeforeSuspendEnded = backend.Batches.Count;
        layer.Step(frame);
        layer.Step(frame);

        Assert.Equal(3, framesBeforeSuspendEnded);
        Assert.Equal(framesBeforeSuspendEnded, backend.Batches.Count);
        Assert.Equal(AudioCommandKind.PauseAll, backend.Batches[2].Commands[^1].Kind);
        Assert.True(service.IsPaused);

        layer.Resume();
        layer.Step(frame);

        Assert.Equal(4, backend.Batches.Count);
        Assert.Equal(AudioCommandKind.ResumeAll, backend.Batches[3].Commands[0].Kind);
        Assert.False(service.IsPaused);
        Assert.Equal(frame, service.Clock);
    }
}
