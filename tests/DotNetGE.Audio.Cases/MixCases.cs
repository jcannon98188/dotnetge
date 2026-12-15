using System;
using System.Linq;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Audio.Cases;

/// <summary>
/// Offline mixing against a reference mix (ADR 0025): the expected samples are computed in the Case from the clip's own samples, the gain and the pan law, in double
/// precision, and compared within the named <c>mix-sample</c> tolerance.
/// </summary>
public static class MixCases
{
    private static readonly double Tolerance = Tolerances.Of("mix-sample");
    private static readonly double Centre = Math.Cos(Math.PI / 4);

    [Case]
    public static void A_centred_mono_Voice_mixes_to_the_reference_within_tolerance()
    {
        var samples = Sound.Sine(4800, 440);
        using var rig = new Rig();
        var parameters = PlayParameters.Default;
        parameters.Gain = 0.8f;
        rig.Service.Play(Sound.Mono(samples), parameters);
        rig.Frame(0);

        var mix = rig.Backend.Render(5000);

        for (var n = 0; n < 5000; n++)
        {
            var expected = n < samples.Length ? samples[n] / 32768.0 * 0.8 * Centre : 0.0;
            Assert.Near(expected, mix[n * 2], Tolerance, "left, frame " + n);
            Assert.Near(expected, mix[(n * 2) + 1], Tolerance, "right, frame " + n);
        }
    }

    [Case]
    public static void Voices_add_and_a_stereo_clip_passes_straight_through()
    {
        using var rig = new Rig();
        rig.Service.Play(Sound.Mono(Sound.Constant(1000, 8192)));
        rig.Service.Play(new AudioClip([16384, -16384, 16384, -16384], 2, AudioFormat.MixRate));
        rig.Frame(0);

        var mix = rig.Backend.Render(2);

        // The mono Voice is 0.25 centred (0.25 * cos 45 degrees on each side); the stereo one is 0.5 left and -0.5 right with no pan law.
        Assert.Near((0.25 * Centre) + 0.5, mix[0], Tolerance);
        Assert.Near((0.25 * Centre) - 0.5, mix[1], Tolerance);
    }

    [Case]
    public static void The_clip_rate_and_the_playback_rate_resample_with_linear_interpolation()
    {
        // A ramp of 100 per frame at 24 kHz plays at half a clip frame per mix frame: mix frame n reads position n / 2.
        using var rig = new Rig(AudioLayout.Mono);
        rig.Service.Play(Sound.Mono(Sound.Ramp(1000, 100), 24000));
        rig.Frame(0);
        var half = rig.Backend.Render(100);
        for (var n = 0; n < 100; n++)
        {
            Assert.Near(n * 0.5 * 100 / 32768.0, half[n], Tolerance, "24 kHz clip, frame " + n);
        }

        // The same ramp at 48 kHz with a pitch of 1.5 reads position n * 1.5.
        using var fast = new Rig(AudioLayout.Mono);
        var parameters = PlayParameters.Default;
        parameters.Pitch = 1.5f;
        fast.Service.Play(Sound.Mono(Sound.Ramp(1000, 100)), parameters);
        fast.Frame(0);
        var quick = fast.Backend.Render(100);
        for (var n = 0; n < 100; n++)
        {
            Assert.Near(n * 1.5 * 100 / 32768.0, quick[n], Tolerance, "pitch 1.5, frame " + n);
        }
    }

    [Case]
    public static void A_looping_Voice_wraps_and_never_finishes()
    {
        using var rig = new Rig(AudioLayout.Mono);
        var parameters = PlayParameters.Default;
        parameters.Loop = true;
        rig.Service.Play(Sound.Mono(Sound.Ramp(10, 1000)), parameters);
        rig.Frame(0);

        var mix = rig.Backend.Render(5000);
        rig.Frame(200);

        for (var n = 0; n < 5000; n++)
        {
            Assert.Near((n % 10) * 1000 / 32768.0, mix[n], Tolerance, "frame " + n);
        }

        Assert.Equal(1, rig.Service.VoiceCount);
        Assert.Equal(0, rig.Service.Events.Count);
    }

    [Case]
    public static void A_one_shot_reports_SoundFinished_at_the_next_Frame_and_goes_silent()
    {
        using var rig = new Rig(AudioLayout.Mono);
        var voice = rig.Service.Play(Sound.Mono(Sound.Constant(100, 16384)));
        rig.Frame(0);

        var mix = rig.Backend.Render(480);
        Assert.Near(0.5, mix[99], Tolerance);
        Assert.Equal(0f, mix[100]);
        Assert.True(rig.Service.IsPlaying(voice), "the service learns of the end at its next Frame");

        rig.Frame(10);

        Assert.False(rig.Service.IsPlaying(voice));
        Assert.Equal(1, rig.Service.Events.Count);
        var finished = rig.Service.Events[0];
        Assert.Equal(AudioEventKind.SoundFinished, finished.Kind);
        Assert.Equal(voice, finished.Voice);
        Assert.Equal(0, rig.Service.VoiceCount);
    }

    [Case]
    public static void A_gain_change_is_a_linear_ramp_across_one_mix_block()
    {
        using var rig = new Rig(AudioLayout.Mono);
        var voice = rig.Service.Play(Sound.Mono(Sound.Constant(4000, 16384)));
        rig.Frame(0);
        Assert.Near(0.5, rig.Backend.Render(100)[99], Tolerance);

        rig.Service.SetGain(voice, 0f);
        rig.Frame(20);
        var mix = rig.Backend.Render(300);

        for (var k = 0; k < AudioFormat.MixBlockFrames; k++)
        {
            Assert.Near(0.5 * (1.0 - (k / (double)AudioFormat.MixBlockFrames)), mix[k], Tolerance, "ramp frame " + k);
        }

        for (var k = AudioFormat.MixBlockFrames; k < 300; k++)
        {
            Assert.Near(0.0, mix[k], Tolerance, "after the ramp, frame " + k);
        }
    }

    [Case]
    public static void The_mix_does_not_depend_on_how_the_render_is_split_into_calls()
    {
        float[] Run(int[] chunks)
        {
            using var rig = new Rig();
            var parameters = PlayParameters.Default;
            parameters.Loop = true;
            parameters.Pitch = 1.37f;
            parameters.Pan = -0.4f;
            rig.Service.Play(Sound.Mono(Sound.Sine(777, 523)), parameters);
            rig.Frame(0);
            var all = new float[3000 * 2];
            var at = 0;
            foreach (var chunk in chunks)
            {
                rig.Backend.Render(all.AsSpan(at * 2, chunk * 2), chunk);
                at += chunk;
            }

            return all;
        }

        var whole = Run([3000]);
        var split = Run([1, 255, 700, 2044]);

        Assert.True(whole.SequenceEqual(split), "bit-identical output however the render is chunked");
        Assert.True(whole.Any(s => s != 0f), "the Voice made sound");
    }

    [Case]
    public static void A_Voice_starts_at_the_sample_its_Frame_time_falls_on()
    {
        using var rig = new Rig(AudioLayout.Mono);
        rig.Frame(0);
        rig.Service.Play(Sound.Mono(Sound.Constant(1000, 16384)));
        rig.Frame(10);

        var mix = rig.Backend.Render(1000);

        // 10 ms at 48 kHz is frame 480.
        Assert.Equal(0f, mix[479]);
        Assert.Near(0.5, mix[480], Tolerance);
        Assert.Equal(480L, AudioFormat.FramesFromTicks(TimeSpan.FromMilliseconds(10).Ticks));
    }

    [Case]
    public static void Rendering_to_16_bit_PCM_is_bit_exact_for_a_unity_gain_mono_Voice()
    {
        short[] samples = [0, 1, -1, 12345, -12345, 32767, -32768, 7];
        using var rig = new Rig(AudioLayout.Mono);
        rig.Service.Play(Sound.Mono(samples));
        rig.Frame(0);

        var pcm = rig.Backend.RenderPcm16(samples.Length);

        Assert.SequenceEqual(samples, pcm);
    }

    [Case]
    public static void Each_layout_renders_its_own_channel_count()
    {
        foreach (var (layout, channels) in new[] { (AudioLayout.Mono, 1), (AudioLayout.Stereo, 2), (AudioLayout.Surround51, 6), (AudioLayout.Surround71, 8) })
        {
            using var rig = new Rig(layout);
            rig.Service.Play(Sound.Mono(Sound.Constant(100, 16384)));
            rig.Frame(0);

            Assert.Equal(channels, rig.Backend.Channels);
            Assert.Equal(channels * 10, rig.Backend.Render(10).Length);
        }
    }
}
