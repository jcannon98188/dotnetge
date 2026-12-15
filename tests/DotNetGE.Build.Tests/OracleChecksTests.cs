using System.IO;
using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace DotNetGE.Build.Tests;

/// <summary>The repo checks that guard the Oracle manifest, the recorded-output store and its size budget (ADRs 0020 and 0029).</summary>
[TestClass]
public sealed class OracleChecksTests
{
    private static FakeRepo NewRepo()
    {
        var repo = new FakeRepo();
        repo.WriteAllowList("""{ "projects": {} }""");
        return repo;
    }

    [TestMethod]
    public void A_repo_with_no_Oracle_files_has_nothing_to_report()
    {
        using var repo = NewRepo();

        Assert.AreEqual(0, RepoChecks.Run(repo.Root).Count);
    }

    [TestMethod]
    public void The_check_lane_reports_an_invalid_manifest()
    {
        using var repo = NewRepo();
        repo.Write(OracleManifest.RelativePath, """{ "oracles": [ { "name": "x", "tool": "t", "kind": "corpus", "version": "1", "artifacts": [ { "platform": "any", "source": "http://example.test/x", "sha256": "nope", "file": "x" } ] } ] }""");

        var diagnostics = RepoChecks.Run(repo.Root);

        Assert.IsTrue(diagnostics.Any(d => d.Id == "DNGE0020"), string.Join("\n", diagnostics));
    }

    [TestMethod]
    public void The_check_lane_reports_a_recording_that_was_never_recorded()
    {
        using var repo = NewRepo();
        repo.Write(OracleManifest.RelativePath, """{ "oracles": [] }""");
        repo.Write(OracleRecordings.RelativePath, """{ "recordings": [ { "name": "r", "oracle": "ghost", "args": [], "input": "tests/r/in.txt", "output": "tests/r/out.txt" } ] }""");

        var diagnostics = RepoChecks.Run(repo.Root);

        Assert.IsTrue(diagnostics.Any(d => d.Id == "DNGE0021" && d.Message.Contains("ghost", System.StringComparison.Ordinal)), string.Join("\n", diagnostics));
    }

    [TestMethod]
    public void A_committed_file_over_one_megabyte_in_tests_must_move_to_the_hash_pinned_store()
    {
        using var repo = NewRepo();
        repo.Write("tests/corpus/small.txt", "ok");
        File.WriteAllBytes(Path.Combine(repo.Root, "tests", "corpus", "big.bin"), new byte[1024 * 1024 + 1]);

        var diagnostics = RepoChecks.Run(repo.Root);

        var big = diagnostics.Single();
        Assert.AreEqual("DNGE0022", big.Id);
        StringAssert.Contains(big.Message, "big.bin");
        StringAssert.Contains(big.Message, OracleManifest.RelativePath);
    }

    [TestMethod]
    public void The_game_Recording_corpus_must_stay_within_its_total_budget()
    {
        using var repo = NewRepo();
        for (var i = 0; i < 5; i++)
        {
            repo.Write($"tests/recordings/game/part{i}.dnrec", "x");
            File.WriteAllBytes(Path.Combine(repo.Root, "tests", "recordings", "game", $"part{i}.dnrec"), new byte[60 * 1024]);
        }

        var diagnostics = RepoChecks.Run(repo.Root);

        var over = diagnostics.Single();
        Assert.AreEqual("DNGE0025", over.Id);
        StringAssert.Contains(over.Message, "tests/recordings/game");
    }

    [TestMethod]
    public void A_small_game_Recording_corpus_is_within_budget()
    {
        using var repo = NewRepo();
        repo.Write("tests/recordings/game/small.dnrec", "x");
        File.WriteAllBytes(Path.Combine(repo.Root, "tests", "recordings", "game", "small.dnrec"), new byte[10 * 1024]);

        Assert.AreEqual(0, RepoChecks.Run(repo.Root).Count);
    }

    [TestMethod]
    public void Git_LFS_is_not_used()
    {
        using var repo = NewRepo();
        repo.Write(".gitattributes", "* text=auto\n*.bin filter=lfs diff=lfs merge=lfs -text\n");

        var diagnostics = RepoChecks.Run(repo.Root);

        Assert.AreEqual("DNGE0023", diagnostics.Single().Id);
    }

    [TestMethod]
    public void The_check_lane_reports_a_tolerance_without_a_reason()
    {
        using var repo = NewRepo();
        repo.Write("tests/Physics/tolerances.json", """{ "tolerances": { "manifold.point": { "value": 0.001, "reason": "" } } }""");

        var diagnostics = RepoChecks.Run(repo.Root);

        Assert.AreEqual("DNGE0024", diagnostics.Single().Id);
    }
}
