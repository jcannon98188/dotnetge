using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DotNetGE.Audio;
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

    /// <summary>The mix frames of one Fixed Update: the Offline Backend's 48 kHz over the Game's 50 Hz.</summary>
    public const int MixFramesPerFrame = AudioFormat.MixRate / CrateDashHost.Hz;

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

    /// <summary>
    /// Replays a Recording into a Game that plays its cues through an Offline Audio Backend, mixing one Frame's worth of samples (48000 / 50 mix frames) at the start of every Frame, so the PCM
    /// is the session as the player would have heard it. Audio changes nothing the World hash covers, so the checkpoints must still match.
    /// </summary>
    public static ReplayedSound ReplayWithSound(Recording recording)
    {
        using var backend = new OfflineAudioBackend();
        CrateDashHost? host = null;
        var pcm = new List<short>();
        var options = new CrateDashOptions { AudioBackend = backend, OnInput = _ => pcm.AddRange(backend.RenderPcm16(MixFramesPerFrame)) };
        var result = RecordingReplayer.Replay(recording, gameOptions =>
        {
            host = new CrateDashHost(gameOptions, options);
            return host.Game;
        }, CrateDashHost.Components);

        // The replayer has disposed the Game; the Audio Service is the host's own, and the cue counters stay readable.
        var cues = host ?? throw new InvalidOperationException("the replayer made no Game");
        cues.Audio?.Dispose();
        return new ReplayedSound(result, cues.JumpCues, cues.CollectCues, cues.EndCues, pcm.ToArray());
    }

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

    /// <summary>
    /// The audio is part of the replay (ADR 0020, ADR 0033): the committed Recording, replayed into a Game whose cues play through the Offline Backend, still matches every World-hash checkpoint
    /// (the Recording was made without a Backend, and sound is no part of the World), and the session is heard: the bot jumps and collects crates, so the jump and collect cues play, and the round
    /// does not run out in nine seconds, so the end cue does not.
    /// </summary>
    [Case]
    public static void Every_committed_Recording_replays_through_the_Offline_Backend_and_is_heard()
    {
        foreach (var (name, bytes) in Corpus())
        {
            var recording = Recording.FromBytes(bytes);
            var replayed = ReplayWithSound(recording);

            Assert.True(replayed.Result.Succeeded, name + ": " + replayed.Result.Mismatch?.Detail);
            Assert.Equal(recording.Frames.Count, replayed.Result.CheckpointsVerified, name + ": every Frame's checkpoint still matches with sound on");
            Assert.True(replayed.JumpCues >= 1, name + ": the bot jumped, so the jump cue played: " + replayed.JumpCues);
            Assert.True(replayed.CollectCues >= 1, name + ": the bot collected crates, so the collect cue played: " + replayed.CollectCues);
            Assert.Equal(0, replayed.EndCues, name + ": the round (30 s) is not over in the Recording's nine seconds");
            Assert.Equal(recording.Frames.Count * MixFramesPerFrame * 2, replayed.Pcm.Length, name + ": one Frame of stereo samples was mixed for every Frame replayed");
            Assert.True(replayed.Peak > 1000, name + ": the session is audible: peak " + replayed.Peak);
        }
    }

    /// <summary>
    /// What the replay plays is what the session played: the cues a replay counts are the cues the Rig counted when it made the Recording, and the mix is the same samples every time (the Offline
    /// Backend is exactly reproducible, ADR 0025). No sound is heard before the bot's first jump: it presses Space at Frame 10, the cue starts in the mix of the Frame after the Game plays it.
    /// </summary>
    [Case]
    public static void A_replay_is_heard_the_way_the_session_was_and_the_same_every_time()
    {
        using var rig = new Rig();
        Session.Run(rig.Host, rig.Layer, rig.Frame);
        var recording = rig.Record();

        var first = ReplayWithSound(recording);
        var second = ReplayWithSound(recording);

        Assert.True(first.Result.Succeeded, first.Result.Mismatch?.Detail);
        Assert.Equal(rig.Host.JumpCues, first.JumpCues, "the replay jumps as often as the session did");
        Assert.Equal(rig.Host.CollectCues, first.CollectCues, "the replay collects as often as the session did");
        Assert.Equal(rig.Host.EndCues, first.EndCues, "the replay ends the round as often as the session did");
        Assert.True(first.Pcm.AsSpan().SequenceEqual(second.Pcm), "two replays mix the same samples");

        var onsetFrame = first.OnsetFrame();
        Assert.True(onsetFrame >= 10 && onsetFrame <= 13, "the first sound is the jump cue of Frame 10, mixed in the next Frames: it starts in Frame " + onsetFrame);
    }
}

/// <summary>What <see cref="RecordingCases.ReplayWithSound"/> found: the replay's result, how often each cue played, and the PCM the Offline Backend mixed (interleaved stereo, 16 bit).</summary>
public sealed record ReplayedSound(ReplayResult Result, int JumpCues, int CollectCues, int EndCues, short[] Pcm)
{
    /// <summary>The loudest sample, in 16 bit steps.</summary>
    public int Peak
    {
        get
        {
            var peak = 0;
            foreach (var sample in Pcm)
            {
                peak = Math.Max(peak, Math.Abs((int)sample));
            }

            return peak;
        }
    }

    /// <summary>The Frame whose mix holds the first sample that is not silent, or -1 when the session is silent.</summary>
    public int OnsetFrame()
    {
        for (var i = 0; i < Pcm.Length; i++)
        {
            if (Pcm[i] != 0)
            {
                return i / (RecordingCases.MixFramesPerFrame * 2);
            }
        }

        return -1;
    }
}
