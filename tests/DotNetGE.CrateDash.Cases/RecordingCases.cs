using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DotNetGE.Ecs;
using DotNetGE.Platform.Headless;
using DotNetGE.Recordings;
using DotNetGE.Testing.Cases;

namespace CrateDash.Cases;

/// <summary>
/// Recordings of Crate Dash (ADR 0020): a scripted session turns into a Recording from outside, replays on a fresh Game with every World-hash checkpoint matching, and a Game that does not
/// behave the same is caught. The committed Recording corpus (tests/recordings/crate-dash, embedded so every host has it) is what the Merge Gate replays on CoreCLR, NativeAOT and Mono WASM.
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
        RecordingReplayer.Replay(recording, options => new CrateDashHost(options, new CrateDashOptions { LocalInput = localInput }).Game, CrateDashHost.Components);

    /// <summary>Plays the session on a Rig and returns what it noted.</summary>
    public static Recording Capture(out Hero finalHero)
    {
        using var rig = new Rig();
        Session.Run(rig.Host, rig.Layer, rig.Frame);
        finalHero = rig.World.Get<Hero>(rig.Host.FindHero());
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
    public static void The_session_plays_the_Game_it_collects_jumps_and_restarts()
    {
        Capture(out var hero);

        // The restart click lands at tick 300 of 450, so the Hero was restarted once and has played 150 or so ticks of the second round since.
        Assert.Equal(1, hero.Restarts);
        Assert.True(hero.Ticks > 100 && hero.Ticks < 160, "the second round began at the click: " + hero.Ticks + " ticks");
        Assert.True(hero.Jumps >= 1, "the bot jumped");
        Assert.True(hero.Collected > 0, "the bot collected crates after the restart: " + hero.Collected);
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

        // The same Frames into a Game whose Hero nobody drives: the recorded keys no longer move it, so a World hash differs.
        var result = Replay(recording, localInput: false);

        Assert.False(result.Succeeded, "a Game that behaves differently must not replay clean");
        Assert.True(result.Mismatch is not null, "and the replay says where");
    }

    [Case]
    public static void Every_committed_Recording_replays_with_matching_checkpoints()
    {
        var corpus = Corpus();
        Assert.True(corpus.Count >= 1, "the corpus holds " + corpus.Count + " Recordings; run the corpus generator (tests/DotNetGE.CrateDash.Tests) after a deliberate change");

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
