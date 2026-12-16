using System;
using DotNetGE.Audio;
using DotNetGE.Input;
using DotNetGE.Testing.Cases;

namespace CrateDash.Cases;

/// <summary>
/// The sound of Crate Dash (ADR 0033): the Game plays a short tone when the Hero jumps, collects a crate or runs out of time, through whatever Audio Backend the Launcher chose. These Cases use
/// the Offline Backend, which mixes to memory, so what the player would hear is a buffer a Case can look at.
/// </summary>
public static class AudioCases
{
    [Case]
    public static void Jumping_plays_the_jump_cue()
    {
        using var backend = new OfflineAudioBackend();
        using var rig = new Rig(o => o.AudioBackend = backend);
        rig.Step(2);
        Assert.Equal(0, rig.Host.JumpCues);

        var start = rig.Layer.Clock.TotalMilliseconds;
        rig.Hold(start, start + 3 * Rig.FrameMs, Keys.Space);
        rig.Step(10);

        Assert.Equal(1, rig.Host.JumpCues);
        Assert.Equal(0, rig.Host.CollectCues);
        Assert.True(backend.VoiceCount >= 1, "the cue is playing");
    }

    [Case]
    public static void The_cue_makes_sound_in_the_mix_and_dies_away()
    {
        using var backend = new OfflineAudioBackend();
        using var rig = new Rig(o => o.AudioBackend = backend);
        rig.Step(2);
        var start = rig.Layer.Clock.TotalMilliseconds;
        rig.Hold(start, start + 3 * Rig.FrameMs, Keys.Space);
        rig.Step(5);

        // The first tenth of a second (4800 frames at 48 kHz) is inside the 0.12 s tone, and half a second on nothing is left of it.
        var early = backend.RenderPcm16(4800);
        var peak = 0;
        foreach (var sample in early)
        {
            peak = Math.Max(peak, Math.Abs((int)sample));
        }

        Assert.True(peak > 1000, "a jump is audible: peak " + peak);
        var later = backend.RenderPcm16(24000);
        var tail = 0;
        for (var i = later.Length - 200; i < later.Length; i++)
        {
            tail = Math.Max(tail, Math.Abs((int)later[i]));
        }

        Assert.Equal(0, tail);
    }

    [Case]
    public static void A_Game_without_a_Backend_still_counts_its_cues_and_makes_no_sound()
    {
        using var rig = new Rig();
        rig.Step(2);
        var start = rig.Layer.Clock.TotalMilliseconds;

        rig.Hold(start, start + 3 * Rig.FrameMs, Keys.Space);
        rig.Step(10);

        Assert.True(rig.Host.Audio is null, "no Backend, no Audio Service");
        Assert.Equal(1, rig.Host.JumpCues);
    }

    [Case]
    public static void The_end_of_the_round_plays_the_end_cue_once()
    {
        using var backend = new OfflineAudioBackend();
        using var rig = new Rig(o => o.AudioBackend = backend);

        rig.Step(CrateRules.RoundTicks + 20);

        Assert.Equal(1, rig.Host.EndCues);
    }
}
