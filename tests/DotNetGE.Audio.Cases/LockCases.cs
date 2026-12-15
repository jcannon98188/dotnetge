using System;
using System.Linq;
using DotNetGE.Hosting;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Audio.Cases;

/// <summary>The Audio Lock (ADR 0025, ADR 0033): output the platform denies stops the service's clock, holds new sounds and reports <c>AudioLockChanged</c>.</summary>
public static class LockCases
{
    private static readonly double Tolerance = Tolerances.Of("mix-sample");

    private static void Frame(AudioService service, double ms) => service.Update(TimeSpan.FromMilliseconds(ms), LifecycleState.Active, null);

    private static PlayParameters Looping()
    {
        var parameters = PlayParameters.Default;
        parameters.Loop = true;
        return parameters;
    }

    [Case]
    public static void AudioLockChanged_fires_when_the_platform_denies_output_and_again_when_it_is_granted()
    {
        using var rig = new Rig();
        rig.Frame(0);
        Assert.False(rig.Service.IsLocked);

        rig.Backend.SetOutputDenied(true);
        rig.Frame(16);

        Assert.True(rig.Service.IsLocked);
        Assert.Equal(1, rig.Service.Events.Count);
        Assert.Equal(AudioEventKind.AudioLockChanged, rig.Service.Events[0].Kind);
        Assert.True(rig.Service.Events[0].Locked);

        rig.Frame(32);
        Assert.Equal(0, rig.Service.Events.Count);

        rig.Backend.SetOutputDenied(false);
        rig.Frame(48);

        Assert.False(rig.Service.IsLocked);
        Assert.Equal(1, rig.Service.Events.Count);
        Assert.Equal(AudioEventKind.AudioLockChanged, rig.Service.Events[0].Kind);
        Assert.False(rig.Service.Events[0].Locked);
    }

    [Case]
    public static void Denying_output_that_is_already_denied_reports_nothing_new()
    {
        using var rig = new Rig();
        rig.Frame(0);
        rig.Backend.SetOutputDenied(true);
        rig.Backend.SetOutputDenied(true);
        rig.Frame(16);

        Assert.Equal(1, rig.Service.Events.Count(e => e.Kind == AudioEventKind.AudioLockChanged));
    }

    [Case]
    public static void While_locked_the_service_clock_stands_still_and_the_Backend_mixes_nothing()
    {
        using var rig = new Rig(AudioLayout.Mono);
        rig.Service.Play(Sound.Mono(Sound.Constant(48000, 16384)), Looping());
        rig.Frame(0);
        rig.Frame(10);
        Assert.Equal(TimeSpan.FromMilliseconds(10), rig.Service.Clock);
        Assert.Near(0.5, rig.Backend.Render(100)[99], Tolerance);

        rig.Backend.SetOutputDenied(true);
        rig.Frame(20);
        rig.Frame(500);
        rig.Frame(900);

        // The lock was seen at the 20 ms Frame: that Frame's time was spent denied, so the clock stopped where it was at 10 ms.
        Assert.Equal(TimeSpan.FromMilliseconds(10), rig.Service.Clock);
        var silent = rig.Backend.Render(500);
        Assert.True(silent.All(s => s == 0f), "denied output is silence");
        Assert.Equal(100L, rig.Backend.MixClock);

        rig.Backend.SetOutputDenied(false);
        rig.Frame(1000);
        Assert.Equal(TimeSpan.FromMilliseconds(10), rig.Service.Clock);
        rig.Frame(1010);
        Assert.Equal(TimeSpan.FromMilliseconds(20), rig.Service.Clock);
        Assert.Near(0.5, rig.Backend.Render(10)[9], Tolerance);
    }

    [Case]
    public static void Sounds_played_while_locked_are_held_and_a_loop_starts_when_the_lock_lifts()
    {
        var backend = new RecordingBackend(AudioLayout.Mono);
        using var service = new AudioService(backend);
        Frame(service, 0);
        backend.Inner.SetOutputDenied(true);
        Frame(service, 10);

        var loop = service.Play(Sound.Mono(Sound.Constant(1000, 1000)), Looping());
        Frame(service, 20);
        Frame(service, 2000);

        Assert.True(service.IsPlaying(loop), "a held Voice is still a Voice");
        Assert.Equal(1, service.VoiceCount);
        Assert.False(backend.Batches.Any(b => b.Commands.Any(c => c.Kind == AudioCommandKind.StartVoice)), "nothing reached the Backend while locked");

        backend.Inner.SetOutputDenied(false);
        Frame(service, 2010);

        var start = backend.Batches[^1].Commands.Single(c => c.Kind == AudioCommandKind.StartVoice);
        Assert.Equal(loop.Value, start.Voice);
        Assert.Equal(AudioCommandFlags.Loop, start.Flags);
        Assert.Equal(service.Clock.Ticks, backend.Batches[^1].Ticks);
    }

    [Case]
    public static void A_one_shot_held_longer_than_the_limit_is_dropped_at_the_unlock_and_a_younger_one_starts()
    {
        var backend = new RecordingBackend(AudioLayout.Mono);
        using var service = new AudioService(backend);
        Frame(service, 0);
        backend.Inner.SetOutputDenied(true);
        Frame(service, 10);

        var old = service.Play(Sound.Mono(Sound.Constant(1000, 1000)));
        Frame(service, 100);
        Frame(service, 400);
        var young = service.Play(Sound.Mono(Sound.Constant(1000, 1000)));
        Frame(service, 450);

        // 500 ms: the old one has waited 400 ms against the 250 ms limit, the young one 100 ms.
        backend.Inner.SetOutputDenied(false);
        Frame(service, 500);

        Assert.False(service.IsPlaying(old), "dropped");
        Assert.True(service.IsPlaying(young));
        var starts = backend.Batches[^1].Commands.Where(c => c.Kind == AudioCommandKind.StartVoice).Select(c => c.Voice).ToArray();
        Assert.SequenceEqual(new[] { young.Value }, starts);
    }

    [Case]
    public static void The_one_shot_age_limit_is_an_option()
    {
        var backend = new RecordingBackend(AudioLayout.Mono);
        using var service = new AudioService(backend, new AudioOptions { LockedOneShotMaxAge = TimeSpan.FromSeconds(10) });
        Frame(service, 0);
        backend.Inner.SetOutputDenied(true);
        Frame(service, 10);
        var voice = service.Play(Sound.Mono(Sound.Constant(1000, 1000)));
        backend.Inner.SetOutputDenied(false);
        Frame(service, 5000);

        Assert.True(service.IsPlaying(voice), "held for 5 s, within the 10 s this service allows");
        Assert.True(backend.Batches[^1].Commands.Any(c => c.Kind == AudioCommandKind.StartVoice));
    }

    [Case]
    public static void A_device_change_reaches_the_Game_as_an_event_with_the_new_channel_count()
    {
        var backend = new OfflineAudioBackend(AudioLayout.Stereo);
        using var service = new AudioService(backend);
        Frame(service, 0);

        backend.Completions.TryEnqueue(new AudioCompletion { Kind = AudioCompletionKind.DeviceChanged, Value = 6 });
        Frame(service, 16);

        Assert.Equal(1, service.Events.Count);
        Assert.Equal(AudioEventKind.AudioDeviceChanged, service.Events[0].Kind);
        Assert.Equal(6, service.Events[0].Channels);
    }
}
