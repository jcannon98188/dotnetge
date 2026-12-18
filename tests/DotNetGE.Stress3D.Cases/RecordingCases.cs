using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DotNetGE.Platform.Headless;
using DotNetGE.Recordings;
using DotNetGE.Testing.Cases;

namespace Stress3D.Cases;

/// <summary>
/// Recordings of the 3D stress sample (ADR 0020, ADR 0044): a scripted session that steps the scale up and down turns into a Recording from outside, replays on a fresh Game with every World-hash
/// checkpoint matching, and a Game that does not behave the same is caught. The committed Recording corpus (tests/recordings/stress-3d, embedded so every host has it) is what the Merge Gate
/// replays on CoreCLR, NativeAOT and Mono WASM; the image Cases replay the same Recording to draw fixed Frames of it on every Backend.
/// </summary>
public static class RecordingCases
{
    private const string Prefix = "corpus/";

    /// <summary>The committed corpus: each embedded Recording's name and bytes.</summary>
    public static IReadOnlyList<(string Name, byte[] Bytes)> Corpus()
    {
        var assembly = typeof(RecordingCases).Assembly;
        var corpus = new List<(string, byte[])>();
        foreach (var name in assembly.GetManifestResourceNames().Where(n => n.StartsWith(Prefix, StringComparison.Ordinal)).Order(StringComparer.Ordinal))
        {
            using var stream = assembly.GetManifestResourceStream(name) ?? throw new InvalidOperationException(name);
            using var memory = new MemoryStream();
            stream.CopyTo(memory);
            corpus.Add((name, memory.ToArray()));
        }

        return corpus;
    }

    /// <summary>Replays a Recording into a fresh Game built the way a Launcher builds it, with the Input bridge on or off.</summary>
    public static ReplayResult Replay(Recording recording, bool localInput = true) =>
        RecordingReplayer.Replay(recording, options => new StressHost(options, new StressOptions { LocalInput = localInput }).Game, StressHost.Components);

    /// <summary>Plays the session on a Rig and returns what it noted.</summary>
    public static Recording Capture(out Stage finalStage) => Capture(out finalStage, out _);

    /// <summary>Plays the session on a Rig and returns what it noted, the Stage it ended on and how many Fixed Updates the Game ran.</summary>
    public static Recording Capture(out Stage finalStage, out long fixedUpdates)
    {
        using var rig = new Rig();
        Session.Run(rig.Host, rig.Layer, rig.Frame);
        finalStage = rig.World.GetResource<Stage>();
        fixedUpdates = rig.Game.Services.Get<DotNetGE.Hosting.TimeService>().FixedUpdateCount;
        return rig.Record();
    }

    [Case]
    public static void A_scripted_session_replays_with_matching_World_hash_checkpoints()
    {
        var recording = Capture(out _);

        Assert.Equal(Session.Frames, recording.Frames.Count);
        Assert.True(recording.Frames.All(f => f.WorldHash is not null), "every Frame carries a checkpoint");
        var result = Replay(recording);

        Assert.True(result.Succeeded, result.Mismatch?.Detail);
        Assert.Equal(Session.Frames, result.FramesReplayed);
        Assert.Equal(Session.Frames, result.CheckpointsVerified);
    }

    [Case]
    public static void The_session_steps_the_scale_up_three_times_and_down_once()
    {
        Capture(out var stage, out var fixedUpdates);

        Assert.Equal(Session.FinalLevel, stage.Level, "the session ends on level 2: up to 3 and one step back");
        Assert.Equal(Session.UpAt.Length + 1, stage.Changes, "three steps up and one down");
        Assert.Equal(Levels.Props(Session.FinalLevel), stage.PropsBuilt, "the props of the level it ends on");
        Assert.Equal(Levels.Characters(Session.FinalLevel), stage.WalkersBuilt, "the characters of the level it ends on");
        Assert.Equal((int)fixedUpdates, stage.Tick, "the Stage counts the Game's Fixed Updates");
    }

    [Case]
    public static void A_Recording_survives_its_bytes_and_still_replays()
    {
        var recording = Recording.FromBytes(Capture(out _).ToBytes());

        var result = Replay(recording);

        Assert.True(result.Succeeded, result.Mismatch?.Detail);
        Assert.Equal(Session.Frames, result.CheckpointsVerified);
    }

    [Case]
    public static void A_Game_that_ignores_the_player_is_caught_by_the_checkpoints()
    {
        var recording = Capture(out _);

        // The same Frames into a Game whose scale nobody steps: the recorded keys no longer change the level, so a World hash differs.
        var result = Replay(recording, localInput: false);

        Assert.False(result.Succeeded, "a Game that behaves differently must not replay clean");
        Assert.True(result.Mismatch is not null, "and the replay says where");
    }

    [Case]
    public static void Every_committed_Recording_replays_with_matching_checkpoints()
    {
        var corpus = Corpus();
        Assert.True(corpus.Count >= 1, "the corpus holds " + corpus.Count + " Recordings; run the corpus generator (tests/DotNetGE.Stress3D.Tests) after a deliberate change");

        foreach (var (name, bytes) in corpus)
        {
            var recording = Recording.FromBytes(bytes);
            var result = Replay(recording);

            Assert.True(result.Succeeded, name + ": " + result.Mismatch?.Detail);
            Assert.True(recording.Frames.Count > 0, name + " has Frames");
            Assert.Equal(recording.Frames.Count, result.FramesReplayed, name);
            Assert.Equal(recording.Frames.Count, result.CheckpointsVerified, name + ": every Frame has a checkpoint");
        }
    }
}
