using System;
using System.Linq;
using DotNetGE.Platform.Headless;
using DotNetGE.Recordings;
using DotNetGE.Testing.Cases;

namespace Stress2D.Cases;

/// <summary>
/// The scripted Recording of the stress demo (ADR 0020, ADR 0045): a session on the small ladder turns into a Recording from outside, replays on a fresh Game with every World-hash checkpoint matching, survives its bytes,
/// and a Game that does not behave the same is caught. The final hash is pinned: the same value on CoreCLR, NativeAOT and Mono WASM is what "replays deterministically" means for a Game whose Systems move thousands of
/// sprites and step a physics pile in single precision floating point.
/// </summary>
public static class RecordingCases
{
    /// <summary>The Frames of the session: the three steps of the scripted ladder and a few Frames more.</summary>
    public const int Frames = Rig.StepTicks * 3 + 10;

    /// <summary>The hash of the World after the session, as the first run of it on CoreCLR recorded. A change to the Game's rules or to the physics changes it; change it only deliberately.</summary>
    public const ulong FinalHash = 852391615956374741UL;

    /// <summary>Replays a Recording into a fresh Game built the way a Launcher builds it.</summary>
    public static ReplayResult Replay(Recording recording, Action<StressOptions>? configure = null) =>
        RecordingReplayer.Replay(recording, options => new StressHost(options, Rig.Options(configure)).Game, StressHost.Components);

    /// <summary>Plays the session on a Rig and returns what it noted.</summary>
    public static Recording Capture(out ulong finalHash)
    {
        using var rig = new Rig();
        rig.Step(Frames);
        finalHash = WorldHash.Of(rig.Game);
        return rig.Record();
    }

    [Case]
    public static void A_scripted_session_replays_with_matching_World_hash_checkpoints()
    {
        var recording = Capture(out _);

        Assert.Equal(Frames, recording.Frames.Count);
        Assert.True(recording.Frames.All(f => f.WorldHash is not null), "every Frame carries a checkpoint");
        var result = Replay(recording);

        Assert.True(result.Succeeded, result.Mismatch?.Detail);
        Assert.Equal(Frames, result.FramesReplayed);
        Assert.Equal(Frames, result.CheckpointsVerified);
    }

    [Case]
    public static void The_session_climbs_the_whole_ladder_and_the_World_hash_changes_as_it_does()
    {
        var recording = Capture(out _);

        var distinct = recording.Frames.Select(f => f.WorldHash).Distinct().Count();

        Assert.True(distinct > Frames * 9 / 10, "the World is different in nearly every Frame (sprites fly, bodies fall): " + distinct + " of " + Frames);
    }

    [Case]
    public static void A_Recording_survives_its_bytes_and_still_replays()
    {
        var recording = Recording.FromBytes(Capture(out _).ToBytes());

        var result = Replay(recording);

        Assert.True(result.Succeeded, result.Mismatch?.Detail);
        Assert.Equal(Frames, result.CheckpointsVerified);
    }

    [Case]
    public static void A_Game_with_another_seed_is_caught_by_the_checkpoints()
    {
        var recording = Capture(out _);

        var result = Replay(recording, o => o.Seed = 99);

        Assert.False(result.Succeeded, "a Game that places its sprites elsewhere must not replay clean");
        Assert.True(result.Mismatch is not null, "and the replay says where");
    }

    [Case]
    public static void A_Game_with_another_ladder_is_caught_by_the_checkpoints()
    {
        var recording = Capture(out _);

        var result = Replay(recording, o => o.Steps = [new StressStep(41, 0, 6), .. StressLadder.Scripted.Skip(1)]);

        Assert.False(result.Succeeded, "one more sprite in the first step is a different World");
        Assert.True(result.Mismatch is not null);
    }

    [Case]
    public static void Two_sessions_note_the_same_Recording()
    {
        var first = Capture(out var firstHash);
        var second = Capture(out var secondHash);

        Assert.Equal(firstHash, secondHash);
        Assert.True(first.ToBytes().AsSpan().SequenceEqual(second.ToBytes()), "the same Frames and the same checkpoints, byte for byte");
    }

    [Case]
    public static void The_final_World_hash_is_the_one_every_host_gets()
    {
        Capture(out var hash);

        Assert.Equal(FinalHash, hash, "the hash after the scripted session; if the Game changed on purpose, record the new value from a CoreCLR run");
    }

    [Case]
    public static void The_last_checkpoint_of_the_Recording_is_the_final_hash()
    {
        var recording = Capture(out var hash);

        Assert.Equal(hash, recording.Frames[^1].WorldHash);
    }
}
