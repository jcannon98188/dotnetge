using System;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Audio.Cases;

/// <summary>The Mixer asset (ADR 0025): a tree of Buses with default gains, mute and ducking, its baked form, and what the Audio Service does with it.</summary>
public static class MixerCases
{
    private static readonly double Tolerance = Tolerances.Of("mix-sample");

    [Case]
    public static void A_Mixer_must_be_a_tree_with_the_master_first_and_unique_names()
    {
        Assert.Throws<ArgumentException>(() => new Mixer([]));
        Assert.Throws<ArgumentException>(() => new Mixer([new MixerBus("Master", parent: 0)]));
        Assert.Throws<ArgumentException>(() => new Mixer([new MixerBus("Master"), new MixerBus("Late", parent: 2), new MixerBus("Other", parent: 0)]));
        Assert.Throws<ArgumentException>(() => new Mixer([new MixerBus("Master"), new MixerBus("Master", parent: 0)]));
        Assert.Throws<ArgumentException>(() => new Mixer([new MixerBus("Master"), new MixerBus("Sfx", parent: 0, duckedBy: 1)]));
        Assert.Throws<ArgumentOutOfRangeException>(() => new MixerBus("Loud", gain: -1f));
        Assert.Throws<ArgumentOutOfRangeException>(() => new MixerBus("Duck", duckGain: 2f));

        var mixer = new Mixer([new MixerBus("Master"), new MixerBus("Sfx", parent: 0, gain: 0.5f)]);
        Assert.Equal(1, mixer.IndexOf("Sfx"));
        Assert.Equal(-1, mixer.IndexOf("Nope"));
    }

    [Case]
    public static void A_baked_Mixer_round_trips_and_a_damaged_one_is_refused()
    {
        var mixer = new Mixer(
        [
            new MixerBus("Master", gain: 0.9f),
            new MixerBus("Music", parent: 0, gain: 0.6f, duckedBy: 2, duckGain: 0.25f),
            new MixerBus("Dialogue", parent: 0, muted: true),
        ]);

        var baked = MixerFormat.Encode(mixer);
        var decoded = MixerFormat.Decode(baked);

        Assert.Equal(3, decoded.Buses.Count);
        for (var i = 0; i < 3; i++)
        {
            var (a, b) = (mixer.Buses[i], decoded.Buses[i]);
            Assert.Equal(a.Name, b.Name);
            Assert.Equal(a.Parent, b.Parent);
            Assert.Equal(a.Gain, b.Gain);
            Assert.Equal(a.Muted, b.Muted);
            Assert.Equal(a.DuckedBy, b.DuckedBy);
            Assert.Equal(a.DuckGain, b.DuckGain);
        }

        Assert.Throws<AudioDecodeException>(() => MixerFormat.Decode(baked.AsSpan(0, baked.Length - 3)));
        Assert.Throws<AudioDecodeException>(() => MixerFormat.Decode(new byte[20]));
    }

    [Case]
    public static void Bus_gain_mute_and_the_parent_chain_scale_what_is_mixed()
    {
        var mixer = new Mixer([new MixerBus("Master"), new MixerBus("Sfx", parent: 0, gain: 0.5f), new MixerBus("Voice", parent: 1, gain: 0.5f)]);
        using var rig = new Rig(AudioLayout.Mono, new AudioOptions { Mixer = mixer });
        var parameters = PlayParameters.Default;
        parameters.Bus = "Voice";
        parameters.Loop = true;
        rig.Service.Play(Sound.Mono(Sound.Constant(4096, 16384)), parameters);
        rig.Frame(0);

        // Half of half of the clip's 0.5.
        Assert.Near(0.125, rig.Backend.Render(1)[0], Tolerance);

        rig.Service.SetBusGain("Sfx", 1f);
        rig.Frame(10);
        var open = rig.Backend.Render(300);
        Assert.Near(0.25, open[299], Tolerance);

        rig.Service.SetBusMuted("Master", true);
        rig.Frame(20);
        var muted = rig.Backend.Render(300);
        Assert.Near(0.0, muted[299], Tolerance);
        Assert.Equal(1f, rig.Service.GetBusGain("Master"));
        Assert.Throws<ArgumentException>(() => rig.Service.SetBusGain("Nope", 1f));
    }

    [Case]
    public static void Ducking_lowers_a_Bus_for_as_long_as_the_ducking_Bus_has_a_Voice()
    {
        var mixer = new Mixer(
        [
            new MixerBus("Master"),
            new MixerBus("Music", parent: 0, duckedBy: 2, duckGain: 0.25f),
            new MixerBus("Dialogue", parent: 0),
        ]);
        using var rig = new Rig(AudioLayout.Mono, new AudioOptions { Mixer = mixer });
        var music = PlayParameters.Default;
        music.Bus = "Music";
        music.Loop = true;
        rig.Service.Play(Sound.Mono(Sound.Constant(4096, 16384)), music);
        rig.Frame(0);
        Assert.Near(0.5, rig.Backend.Render(300)[299], Tolerance);

        // A silent Voice on the Dialogue Bus is enough to duck the music.
        var dialogue = PlayParameters.Default;
        dialogue.Bus = "Dialogue";
        dialogue.Loop = true;
        var talking = rig.Service.Play(Sound.Mono(Sound.Constant(4096, 0)), dialogue);
        rig.Frame(10);
        Assert.Near(0.125, rig.Backend.Render(300)[299], Tolerance);

        rig.Service.Stop(talking);
        rig.Frame(20);
        Assert.Near(0.5, rig.Backend.Render(300)[299], Tolerance);
    }
}
