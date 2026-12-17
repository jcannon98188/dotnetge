using System;
using DotNetGE.Assets;
using DotNetGE.Audio;
using DotNetGE.Ecs;
using DotNetGE.Hosting;
using DotNetGE.Systems;

namespace CrateDash;

/// <summary>What the cue Systems remember between Frames, and how many cues of each kind they have raised: a Resource, so it is in the World, its Snapshots and its hash (ADR 0034).</summary>
[Resource]
public partial struct CueState
{
    /// <summary>The Hero's collected value at the last Frame, so a rise is a collect cue.</summary>
    public int SeenCollected;

    /// <summary>The Hero's jumps at the last Frame.</summary>
    public int SeenJumps;

    /// <summary>The Hero's round state at the last Frame; the end cue plays when it turns from 0 to 1.</summary>
    public int SeenState;

    /// <summary>How many collect cues were raised.</summary>
    public int CollectCues;

    /// <summary>How many jump cues were raised.</summary>
    public int JumpCues;

    /// <summary>How many end-of-round cues were raised.</summary>
    public int EndCues;
}

/// <summary>A sound the Game should make. It carries only which one, so it can be sent, snapshotted and replayed like any other Event.</summary>
[Event]
public partial struct CueEvent
{
    /// <summary>One of <see cref="CrateCues.Collect"/>, <see cref="CrateCues.Jump"/> and <see cref="CrateCues.End"/>.</summary>
    public int Kind;
}

/// <summary>
/// The audio cues of Crate Dash as generated Systems: one notices what the Hero did and raises Events, one plays them through the Audio Service when the Game has one. The Game
/// without audio (a Server, a Recording replay) raises and counts the same cues, which is what makes a replay's cues comparable with the session's.
/// </summary>
public static class CrateCues
{
    /// <summary>The cue of a crate collected.</summary>
    public const int Collect = 0;

    /// <summary>The cue of a jump.</summary>
    public const int Jump = 1;

    /// <summary>The cue of the round ending.</summary>
    public const int End = 2;

    private static readonly AudioClip s_collectClip = Tone(880, 0.12);
    private static readonly AudioClip s_jumpClip = Tone(440, 0.12);
    private static readonly AudioClip s_endClip = Tone(220, 0.4);

    /// <summary>Compares the Hero with how it was at the last Frame and raises a cue for each thing that changed.</summary>
    [System(Phase.Update)]
    public static void Detect(in Hero hero, ref CueState state, EventWriter<CueEvent> cues)
    {
        if (hero.Collected > state.SeenCollected)
        {
            cues.Send(new CueEvent { Kind = Collect });
            state.CollectCues++;
        }

        if (hero.Jumps > state.SeenJumps)
        {
            cues.Send(new CueEvent { Kind = Jump });
            state.JumpCues++;
        }

        if (hero.State == 1 && state.SeenState == 0)
        {
            cues.Send(new CueEvent { Kind = End });
            state.EndCues++;
        }

        state.SeenCollected = hero.Collected;
        state.SeenJumps = hero.Jumps;
        state.SeenState = hero.State;
    }

    /// <summary>Plays the cues raised since it last ran and runs the Audio Service's Frame, when the Game has an Audio Service at all.</summary>
    [System(Phase.Update)]
    [After("CrateDash.CrateCues.Detect")]
    public static void Play(World world, EventReader<CueEvent> cues, ref AudioService? audio, in PlatformService platform, in AssetService? assets)
    {
        if (audio is null)
        {
            return;
        }

        foreach (var cue in cues)
        {
            audio.Play(cue.Kind switch
            {
                Collect => s_collectClip,
                Jump => s_jumpClip,
                _ => s_endClip,
            });
        }

        audio.Assets ??= assets;
        var request = platform.Request;
        audio.Update(request.Timestamp, request.Lifecycle, world);
    }

    /// <summary>A short mono sine tone as a clip.</summary>
    private static AudioClip Tone(double hertz, double seconds)
    {
        const int rate = 48000;
        var samples = new short[(int)(rate * seconds)];
        for (var i = 0; i < samples.Length; i++)
        {
            var fade = 1.0 - ((double)i / samples.Length);
            samples[i] = (short)(Math.Sin(2 * Math.PI * hertz * i / rate) * fade * 12000);
        }

        return new AudioClip(samples, 1, rate);
    }
}
