#if DOTNETGE_RECORDER
using System;
using System.IO;
using System.Linq;
using DotNetGE.Recordings.Cases;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace DotNetGE.Recordings.Tests;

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
    public void The_legacy_Recording_is_read_by_the_current_reader_with_derived_values()
    {
        var legacy = CorpusGenerator.Generate()["tally-legacy-v1.dnrec"];

        Assert.AreEqual(16, legacy[24], "the first Frame record");
        Assert.AreEqual(1, legacy[26], "written as Frame version 1");
        var recording = Recording.FromBytes(legacy);
        Assert.IsTrue(ReplayCases.Replay(recording).Succeeded);
        Assert.AreEqual(1u, recording.Frames[0].Request.Surface.Generation);
        Assert.AreEqual(2u, recording.Frames[^1].Request.Surface.Generation, "one Surface change in the session");
        Assert.AreEqual(2, recording.Frames.Select(f => f.Request.Surface.Generation).Distinct().Count());
    }
}
#endif
