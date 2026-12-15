using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Recordings.Cases;

/// <summary>
/// The committed Recording corpus (tests/recordings/game, embedded into this assembly so every host has it): Recordings made once and kept, replayed
/// as regression tests, so a change that alters the Game's behaviour, the Snapshot bytes, the World hash or what an older Recording means fails here.
/// </summary>
public static class CorpusCases
{
    private const string Prefix = "corpus/";
    private const string Legacy = "corpus/tally-legacy-v1.dnrec";

    /// <summary>The corpus: each embedded Recording's name and bytes.</summary>
    public static IReadOnlyList<(string Name, byte[] Bytes)> Load()
    {
        var assembly = typeof(CorpusCases).Assembly;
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

    [Case]
    public static void Every_committed_Recording_replays_with_matching_checkpoints()
    {
        var corpus = Load();
        Assert.True(corpus.Count >= 4, $"the corpus holds {corpus.Count} Recordings; run the corpus generator (tests/DotNetGE.Recordings.Tests) after a deliberate change");

        foreach (var (name, bytes) in corpus)
        {
            var recording = Recording.FromBytes(bytes);
            var result = ReplayCases.Replay(recording);

            Assert.True(result.Succeeded, $"{name}: {result.Mismatch?.Detail}");
            Assert.True(recording.Frames.Count > 0, name + " has Frames");
            Assert.Equal(recording.Frames.Count, result.FramesReplayed, name);
            Assert.Equal(recording.Frames.Count, result.CheckpointsVerified, name + ": every Frame has a checkpoint");
        }
    }

    [Case]
    public static void A_Recording_made_with_an_older_record_version_still_replays()
    {
        var bytes = Load().Single(r => r.Name == Legacy).Bytes;

        // The Start record is 24 bytes with its header; the next record is the first Frame, which this file wrote as version 1.
        Assert.Equal(16, bytes[24]);
        Assert.Equal(1, bytes[26]);
        var recording = Recording.FromBytes(bytes);
        var result = ReplayCases.Replay(recording);

        Assert.True(result.Succeeded, result.Mismatch?.Detail);
        Assert.Equal(recording.Frames.Count, result.CheckpointsVerified);
        Assert.True(recording.Frames.All(f => f.Request.Lifecycle == DotNetGE.Hosting.LifecycleState.Active), "version 1 Frames have no lifecycle, so they read as Active");
        Assert.True(recording.Frames.Select(f => f.Request.Surface.Generation).Distinct().Count() > 1, "the Surface generation version 1 did not store is derived from the size changes");
    }

    [Case]
    public static void The_corpus_covers_both_start_states_and_the_lifecycle()
    {
        var recordings = Load().Select(r => Recording.FromBytes(r.Bytes)).ToArray();

        Assert.True(recordings.Any(r => r.Start.HasSnapshot), "a Recording that starts from a Snapshot");
        Assert.True(recordings.Any(r => !r.Start.HasSnapshot), "a Recording that starts from a new Game");
        Assert.True(recordings.Any(r => r.Frames.Any(f => f.Request.Lifecycle == DotNetGE.Hosting.LifecycleState.Suspending)), "a Recording with a suspension");
    }
}
