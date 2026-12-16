#if DOTNETGE_RECORDER
using System;
using System.IO;
using System.Linq;
using CrateDash.Cases;
using DotNetGE.Recordings;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CrateDash.Tests;

[TestClass]
public sealed class CorpusTests
{
    [TestMethod]
    public void The_committed_corpus_is_what_the_recorder_makes_today()
    {
        var generated = CorpusGenerator.Generate();
        var directory = Path.Combine(CorpusGenerator.RepoRoot(), CorpusGenerator.RelativeDirectory.Replace('/', Path.DirectorySeparatorChar));

        if (Environment.GetEnvironmentVariable("DOTNETGE_UPDATE_RECORDINGS") == "1")
        {
            Directory.CreateDirectory(directory);
            foreach (var stale in Directory.EnumerateFiles(directory, "*.dnrec").Where(f => !generated.ContainsKey(Path.GetFileName(f))))
            {
                File.Delete(stale);
            }

            foreach (var (name, bytes) in generated)
            {
                File.WriteAllBytes(Path.Combine(directory, name), bytes);
            }

            return;
        }

        var committed = Directory.Exists(directory) ? Directory.EnumerateFiles(directory, "*.dnrec").Select(Path.GetFileName).Order(StringComparer.Ordinal).ToArray() : [];
        CollectionAssert.AreEqual(generated.Keys.ToArray(), committed, "the corpus files differ from the generator's; run the tests with DOTNETGE_UPDATE_RECORDINGS=1 to rewrite them");
        foreach (var (name, bytes) in generated)
        {
            var onDisk = File.ReadAllBytes(Path.Combine(directory, name));
            Assert.IsTrue(bytes.AsSpan().SequenceEqual(onDisk), $"{name} differs from what the recorder makes now; if the change is deliberate, run the tests with DOTNETGE_UPDATE_RECORDINGS=1 and commit the new corpus");
        }
    }

    [TestMethod]
    public void The_corpus_stays_inside_its_size_budget()
    {
        var total = CorpusGenerator.Generate().Values.Sum(b => (long)b.Length);

        Assert.IsTrue(total <= 64 * 1024, $"the corpus is {total} bytes; the repo check (DNGE0025) allows 256 KiB, and this generator is meant to stay well under it");
    }

    [TestMethod]
    public void The_recorder_and_the_Cases_note_the_same_Frames()
    {
        var recorded = CorpusGenerator.RecordSession();
        var noted = RecordingCases.Capture(out _);

        Assert.AreEqual(recorded.Frames.Count, noted.Frames.Count);
        Assert.IsTrue(recorded.ToBytes().AsSpan().SequenceEqual(noted.ToBytes()), "the Recording the Cases make from outside is byte for byte the one the recorder makes");
    }

    [TestMethod]
    public void The_recorded_session_replays_with_matching_checkpoints()
    {
        var recording = CorpusGenerator.RecordSession();

        var result = RecordingCases.Replay(Recording.FromBytes(recording.ToBytes()));

        Assert.IsTrue(result.Succeeded, result.Mismatch?.Detail);
        Assert.AreEqual(recording.Frames.Count, result.CheckpointsVerified);
    }
}
#endif
