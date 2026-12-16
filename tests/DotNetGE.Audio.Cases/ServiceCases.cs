using System;
using System.Linq;
using System.Numerics;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Audio.Cases;

/// <summary>The Audio Service's decisions (ADR 0025): spatial gains, Voice handles and stealing, and the command batches it sends a Backend.</summary>
public static class ServiceCases
{
    private static readonly double Tolerance = Tolerances.Of("mix-sample");
    private static readonly double DopplerTolerance = Tolerances.Of("doppler-pitch");

    private static PlayParameters Looping()
    {
        var parameters = PlayParameters.Default;
        parameters.Loop = true;
        return parameters;
    }

    [Case]
    public static void A_spatial_Voice_to_the_right_is_attenuated_by_distance_and_panned_hard_right()
    {
        using var rig = new Rig();
        var parameters = Looping();
        parameters.Spatial = true;
        parameters.Position = new Vector3(10, 0, 0);
        rig.Service.Play(Sound.Mono(Sound.Constant(1000, 16384)), parameters);
        rig.Frame(0);

        var mix = rig.Backend.Render(300);

        // Listener at the origin facing -Z with +Y up hears +X on its right. At distance 10 with range 1 and rolloff 1 the gain is 1 / (1 + 9) = 0.1 of the clip's 0.5.
        Assert.Near(0.0, mix[298], Tolerance);
        Assert.Near(0.05, mix[299], Tolerance);
    }

    [Case]
    public static void A_Voice_ahead_and_to_the_right_pans_equal_power_by_the_sine_of_its_azimuth()
    {
        using var rig = new Rig();
        var parameters = Looping();
        parameters.Spatial = true;
        parameters.Position = new Vector3(5, 0, -5);
        rig.Service.Play(Sound.Mono(Sound.Constant(1000, 16384)), parameters);
        rig.Frame(0);

        var mix = rig.Backend.Render(300);

        var distance = Math.Sqrt(50);
        var attenuation = 1.0 / distance;
        var pan = Math.Sin(Math.PI / 4);
        var angle = (pan + 1) * Math.PI / 4;
        Assert.Near(0.5 * attenuation * Math.Cos(angle), mix[298], Tolerance);
        Assert.Near(0.5 * attenuation * Math.Sin(angle), mix[299], Tolerance);
    }

    [Case]
    public static void The_Audio_Listener_set_by_hand_turns_what_is_left_and_right()
    {
        using var rig = new Rig();
        // Facing +X with +Y up puts -Z on the left.
        rig.Service.SetListener(Vector3.Zero, Vector3.UnitX, Vector3.UnitY);
        var parameters = Looping();
        parameters.Spatial = true;
        parameters.Position = new Vector3(0, 0, -10);
        rig.Service.Play(Sound.Mono(Sound.Constant(1000, 16384)), parameters);
        rig.Frame(0);

        var mix = rig.Backend.Render(300);

        Assert.Near(0.05, mix[298], Tolerance);
        Assert.Near(0.0, mix[299], Tolerance);
    }

    [Case]
    public static void A_Voice_dead_ahead_in_5_1_plays_through_the_centre_and_never_the_LFE_with_its_energy_kept()
    {
        var backend = new RecordingBackend(AudioLayout.Surround51);
        using var service = new AudioService(backend);
        var parameters = Looping();
        parameters.Spatial = true;
        parameters.Position = new Vector3(0, 0, -1);
        service.Play(Sound.Mono(Sound.Constant(100, 16384)), parameters);
        service.Update(TimeSpan.Zero, DotNetGE.Hosting.LifecycleState.Active, null);

        var start = backend.Batches[0].Commands.Single(c => c.Kind == AudioCommandKind.StartVoice);

        // Speakers at 0 (centre) and 30 degrees either side take cos^2 weights of 1, 0.75, 0.75; the rears at 110 degrees are behind the lobe and the LFE is skipped.
        var norm = 1.0 / Math.Sqrt(1 + (0.75 * 0.75 * 2));
        Assert.Near(0.75 * norm, start.Gains[0], Tolerance, "front left");
        Assert.Near(0.75 * norm, start.Gains[1], Tolerance, "front right");
        Assert.Near(1.0 * norm, start.Gains[2], Tolerance, "centre");
        Assert.Near(0.0, start.Gains[3], Tolerance, "LFE");
        Assert.Near(0.0, start.Gains[4], Tolerance, "rear left");
        Assert.Near(0.0, start.Gains[5], Tolerance, "rear right");
        var energy = 0.0;
        for (var c = 0; c < 6; c++)
        {
            energy += start.Gains[c] * (double)start.Gains[c];
        }

        Assert.Near(1.0, energy, 1e-5);
    }

    [Case]
    public static void A_stereo_clip_is_balanced_not_positioned()
    {
        using var rig = new Rig();
        var parameters = PlayParameters.Default;
        parameters.Pan = 0.5f;
        rig.Service.Play(new AudioClip([16384, 16384], 2, AudioFormat.MixRate), parameters);
        rig.Frame(0);

        var mix = rig.Backend.Render(1);

        // A balance of 0.5 leaves the right side whole and takes the left to 1 - 0.5.
        Assert.Near(0.25, mix[0], Tolerance);
        Assert.Near(0.5, mix[1], Tolerance);
    }

    [Case]
    public static void With_Doppler_on_an_approaching_source_is_raised_by_the_physical_ratio()
    {
        var backend = new RecordingBackend();
        using var service = new AudioService(backend, new AudioOptions { DopplerFactor = 1f });
        var parameters = Looping();
        parameters.Spatial = true;
        parameters.Position = new Vector3(0, 0, -100);
        parameters.MaxDistance = 1000;
        var voice = service.Play(Sound.Mono(Sound.Constant(100, 16384)), parameters);
        service.Update(TimeSpan.Zero, DotNetGE.Hosting.LifecycleState.Active, null);

        // 10 units in 100 ms is 100 units per second straight at the listener.
        service.SetPosition(voice, new Vector3(0, 0, -90));
        service.Update(TimeSpan.FromMilliseconds(100), DotNetGE.Hosting.LifecycleState.Active, null);

        var update = backend.Batches[1].Commands.Single(c => c.Kind == AudioCommandKind.UpdateVoice);
        Assert.Near(343.0 / (343.0 - 100.0), update.Pitch, DopplerTolerance);
        var start = backend.Batches[0].Commands.Single(c => c.Kind == AudioCommandKind.StartVoice);
        Assert.Equal(1f, start.Pitch);
    }

    [Case]
    public static void Doppler_is_off_by_default()
    {
        var backend = new RecordingBackend();
        using var service = new AudioService(backend);
        var parameters = Looping();
        parameters.Spatial = true;
        parameters.Position = new Vector3(0, 0, -100);
        parameters.MaxDistance = 1000;
        var voice = service.Play(Sound.Mono(Sound.Constant(100, 16384)), parameters);
        service.Update(TimeSpan.Zero, DotNetGE.Hosting.LifecycleState.Active, null);
        service.SetPosition(voice, new Vector3(0, 0, -90));
        service.Update(TimeSpan.FromMilliseconds(100), DotNetGE.Hosting.LifecycleState.Active, null);

        foreach (var command in backend.Batches[1].Commands.Where(c => c.Kind == AudioCommandKind.UpdateVoice))
        {
            Assert.Equal(1f, command.Pitch);
        }
    }

    [Case]
    public static void A_Voice_handle_goes_stale_when_the_Voice_ends_and_is_never_taken_for_a_later_one()
    {
        using var rig = new Rig(AudioLayout.Mono, new AudioOptions { MaxVoices = 1 });
        var first = rig.Service.Play(Sound.Mono(Sound.Constant(1000, 1000)));
        Assert.False(first.IsNone);
        Assert.True(rig.Service.IsPlaying(first));
        rig.Frame(0);

        rig.Service.Stop(first);
        var second = rig.Service.Play(Sound.Mono(Sound.Constant(1000, 1000)));
        Assert.False(rig.Service.IsPlaying(first), "the old handle no longer plays");
        Assert.True(rig.Service.IsPlaying(second));
        Assert.NotEqual(first, second);

        // Stopping the old handle must not stop the new Voice that took its slot.
        rig.Service.Stop(first);
        Assert.True(rig.Service.IsPlaying(second));
        rig.Service.Stop(Voice.None);
        Assert.False(rig.Service.IsPlaying(Voice.None));
    }

    [Case]
    public static void A_full_service_steals_the_lowest_priority_and_drops_a_newcomer_that_ranks_lower_than_all()
    {
        using var rig = new Rig(AudioLayout.Mono, new AudioOptions { MaxVoices = 2 });
        PlayParameters Priority(int priority)
        {
            var p = Looping();
            p.Priority = priority;
            return p;
        }

        var clip = Sound.Mono(Sound.Constant(100, 1000));
        var low = rig.Service.Play(clip, Priority(0));
        var high = rig.Service.Play(clip, Priority(5));
        var middle = rig.Service.Play(clip, Priority(3));

        Assert.False(rig.Service.IsPlaying(low), "the lowest priority was stolen");
        Assert.True(rig.Service.IsPlaying(high));
        Assert.True(rig.Service.IsPlaying(middle));

        var dropped = rig.Service.Play(clip, Priority(-1));
        Assert.True(dropped.IsNone, "a newcomer below everything playing is not played");
        Assert.Equal(2, rig.Service.VoiceCount);

        // At equal priority the oldest goes first.
        var also = rig.Service.Play(clip, Priority(3));
        Assert.False(rig.Service.IsPlaying(middle));
        Assert.True(rig.Service.IsPlaying(also));
        Assert.True(rig.Service.IsPlaying(high));
    }

    [Case]
    public static void A_stolen_Voice_that_had_started_is_stopped_in_the_Backend()
    {
        var backend = new RecordingBackend(AudioLayout.Mono);
        using var service = new AudioService(backend, new AudioOptions { MaxVoices = 1 });
        var clip = Sound.Mono(Sound.Constant(1000, 1000));
        var first = service.Play(clip, Looping());
        service.Update(TimeSpan.Zero, DotNetGE.Hosting.LifecycleState.Active, null);

        var second = service.Play(clip, Looping());
        service.Update(TimeSpan.FromMilliseconds(10), DotNetGE.Hosting.LifecycleState.Active, null);

        var kinds = backend.Batches[1].Commands.Select(c => (c.Kind, c.Voice)).ToArray();
        Assert.SequenceEqual(new[] { (AudioCommandKind.StopVoice, first.Value), (AudioCommandKind.StartVoice, second.Value) }, kinds);
        Assert.Equal(1, backend.Inner.VoiceCount);
    }

    [Case]
    public static void Play_plays_nothing_while_a_Prediction_Set_is_being_re_run()
    {
        using var rig = new Rig();
        rig.Service.IsReRun = true;

        var voice = rig.Service.Play(Sound.Mono(Sound.Constant(100, 1000)));

        Assert.True(voice.IsNone);
        Assert.Equal(0, rig.Service.VoiceCount);

        rig.Service.IsReRun = false;
        Assert.False(rig.Service.Play(Sound.Mono(Sound.Constant(100, 1000))).IsNone);
    }

    [Case]
    public static void A_Frame_with_nothing_changed_sends_an_empty_batch_and_a_changed_gain_sends_one_update()
    {
        var backend = new RecordingBackend(AudioLayout.Mono);
        using var service = new AudioService(backend);
        var voice = service.Play(Sound.Mono(Sound.Constant(1000, 1000)), Looping());
        service.Update(TimeSpan.Zero, DotNetGE.Hosting.LifecycleState.Active, null);
        service.Update(TimeSpan.FromMilliseconds(16), DotNetGE.Hosting.LifecycleState.Active, null);

        service.SetGain(voice, 0.25f);
        service.Update(TimeSpan.FromMilliseconds(32), DotNetGE.Hosting.LifecycleState.Active, null);

        Assert.Equal(1, backend.Batches[0].Commands.Length);
        Assert.Equal(AudioCommandKind.StartVoice, backend.Batches[0].Commands[0].Kind);
        Assert.Equal(0, backend.Batches[1].Commands.Length);
        Assert.Equal(1, backend.Batches[2].Commands.Length);
        Assert.Equal(AudioCommandKind.UpdateVoice, backend.Batches[2].Commands[0].Kind);
        Assert.Near(0.25, backend.Batches[2].Commands[0].Gains[0], Tolerance);
        Assert.Equal(TimeSpan.FromMilliseconds(32).Ticks, backend.Batches[2].Ticks);
    }

    [Case]
    public static void Playing_an_unknown_Bus_a_released_clip_or_a_bad_option_fails_loudly()
    {
        using var rig = new Rig();
        var parameters = PlayParameters.Default;
        parameters.Bus = "Nope";
        Assert.Throws<ArgumentException>(() => rig.Service.Play(Sound.Mono(Sound.Constant(10, 1)), parameters));
        Assert.Throws<ArgumentNullException>(() => rig.Service.Play((AudioClip)null!));
        Assert.Throws<ArgumentNullException>(() => rig.Service.Play((AudioStream)null!));
        Assert.Throws<ArgumentOutOfRangeException>(() => new AudioService(new NullAudioBackend(), new AudioOptions { MaxVoices = 0 }));
        Assert.Throws<ArgumentOutOfRangeException>(() => rig.Service.SetBusGain("Master", -1f));
    }

    [Case]
    public static void The_Null_Backend_follows_the_service_clock_discards_audio_and_still_reports_the_end_of_a_one_shot()
    {
        var backend = new NullAudioBackend(AudioLayout.Stereo);
        using var service = new AudioService(backend);
        var voice = service.Play(Sound.Mono(Sound.Constant(4800, 1000)));
        service.Update(TimeSpan.Zero, DotNetGE.Hosting.LifecycleState.Active, null);
        Assert.Equal(1, backend.VoiceCount);

        // 100 ms is 4800 frames, which is exactly the clip's length; the virtual clock then runs 16 ms past its end.
        service.Update(TimeSpan.FromMilliseconds(100), DotNetGE.Hosting.LifecycleState.Active, null);
        Assert.Equal(4800L, backend.MixClock);
        service.Update(TimeSpan.FromMilliseconds(116), DotNetGE.Hosting.LifecycleState.Active, null);
        Assert.Equal(5568L, backend.MixClock);

        // The end is reported through the completion queue and read at the next Frame.
        service.Update(TimeSpan.FromMilliseconds(132), DotNetGE.Hosting.LifecycleState.Active, null);

        Assert.False(service.IsPlaying(voice));
        Assert.Equal(1, service.Events.Count);
        Assert.Equal(AudioEventKind.SoundFinished, service.Events[0].Kind);
        Assert.Equal(0, backend.VoiceCount);
    }

    [Case]
    public static void The_completion_queue_is_a_bounded_ring_that_counts_what_it_drops()
    {
        var queue = new AudioCompletionQueue(4);
        for (var i = 0; i < 6; i++)
        {
            queue.TryEnqueue(new AudioCompletion { Kind = AudioCompletionKind.VoiceFinished, Voice = (ulong)(i + 1) });
        }

        Assert.Equal(2, queue.DroppedCount);
        for (var i = 0; i < 4; i++)
        {
            Assert.True(queue.TryDequeue(out var completion));
            Assert.Equal((ulong)(i + 1), completion.Voice);
        }

        Assert.False(queue.TryDequeue(out _));
    }
}
