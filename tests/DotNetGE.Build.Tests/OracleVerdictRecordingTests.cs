using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace DotNetGE.Build.Tests;

/// <summary>Verdict recordings (ADR 0020): one Oracle run per corpus file, recorded as accept or reject, checked and drift-tested like any other recording.</summary>
[TestClass]
public sealed class OracleVerdictRecordingTests
{
    private const string Version = "2.0.0";

    private sealed class VerdictRunner : IOracleRunner
    {
        public Dictionary<string, int> ExitCodes { get; } = new(StringComparer.Ordinal);

        public List<string[]> Calls { get; } = [];

        public OracleRun Run(string executable, IReadOnlyList<string> args, string workingDirectory)
        {
            Calls.Add(args.ToArray());
            var file = args.Single(a => a.EndsWith(".wgsl", StringComparison.Ordinal));
            Assert.IsTrue(File.Exists(Path.Combine(workingDirectory, file)), "the Oracle runs in the corpus directory");
            return new OracleRun(ExitCodes.GetValueOrDefault(file, 0), "ignored\n");
        }
    }

    private static FakeRepo NewRepo()
    {
        var repo = new FakeRepo();
        repo.Write(OracleManifest.RelativePath, $$"""
            { "oracles": [ { "name": "fake", "tool": "fake tool", "kind": "tool", "version": "{{Version}}", "artifacts": [
              { "platform": "any", "source": "https://example.test/fake.zip", "sha256": "{{new string('a', 64)}}", "archive": "zip", "executable": "bin/fake" } ] } ] }
            """);
        repo.Write(OracleRecordings.RelativePath, """
            { "recordings": [ { "name": "fake-verdicts", "oracle": "fake", "mode": "verdicts", "pattern": "*.wgsl", "args": ["--format", "none", "{input}"], "input": "tests/corpus", "output": "tests/corpus/fake.verdicts.txt" } ] }
            """);
        repo.Write("tests/corpus/b.wgsl", "fn b() {}\n");
        repo.Write("tests/corpus/a.wgsl", "fn a() {}\n");
        repo.Write("tests/corpus/c.wgsl", "fn c() {}\n");
        repo.Write("tests/corpus/notes.txt", "not part of the corpus\n");
        repo.Write("eng/oracles/.cache/fake/.oracle.json", $$"""{ "name": "fake", "version": "{{Version}}", "platform": "any", "sha256": "{{new string('a', 64)}}", "executable": "bin/fake" }""");
        return repo;
    }

    private static string Verdicts(FakeRepo repo) => File.ReadAllText(Path.Combine(repo.Root, "tests", "corpus", "fake.verdicts.txt"));

    [TestMethod]
    public void Record_runs_the_Oracle_once_per_matching_file_in_name_order_and_stores_one_verdict_per_file()
    {
        using var repo = NewRepo();
        var runner = new VerdictRunner();
        runner.ExitCodes["b.wgsl"] = 1;
        runner.ExitCodes["c.wgsl"] = -1073741819;

        var failures = OracleRecordings.Record(repo.Root, null, runner, new StringWriter());

        Assert.AreEqual(0, failures);
        CollectionAssert.AreEqual(new[] { "a.wgsl", "b.wgsl", "c.wgsl" }, runner.Calls.Select(c => c[2]).ToArray());
        CollectionAssert.AreEqual(new[] { "--format", "none" }, runner.Calls[0].Take(2).ToArray());
        Assert.AreEqual("a.wgsl\taccept\nb.wgsl\treject\nc.wgsl\terror\n", Verdicts(repo));
    }

    [TestMethod]
    public void The_check_passes_after_a_record_and_flags_a_changed_added_or_removed_corpus_file()
    {
        using var repo = NewRepo();
        OracleRecordings.Record(repo.Root, null, new VerdictRunner(), new StringWriter());
        Assert.AreEqual(0, OracleRecordings.Check(repo.Root).Count, string.Join("\n", OracleRecordings.Check(repo.Root)));

        repo.Write("tests/corpus/a.wgsl", "fn a() { }\n");
        StringAssert.Contains(OracleRecordings.Check(repo.Root).Single().Message, "input");
        OracleRecordings.Record(repo.Root, null, new VerdictRunner(), new StringWriter());
        Assert.AreEqual(0, OracleRecordings.Check(repo.Root).Count);

        repo.Write("tests/corpus/d.wgsl", "fn d() {}\n");
        StringAssert.Contains(OracleRecordings.Check(repo.Root).Single().Message, "input");
        OracleRecordings.Record(repo.Root, null, new VerdictRunner(), new StringWriter());

        File.Delete(Path.Combine(repo.Root, "tests", "corpus", "b.wgsl"));
        StringAssert.Contains(OracleRecordings.Check(repo.Root).Single().Message, "input");
    }

    [TestMethod]
    public void The_check_flags_a_missing_corpus_directory_and_a_hand_edited_verdict_file()
    {
        using var repo = NewRepo();
        OracleRecordings.Record(repo.Root, null, new VerdictRunner(), new StringWriter());

        repo.Write("tests/corpus/fake.verdicts.txt", "a.wgsl\treject\n");
        StringAssert.Contains(OracleRecordings.Check(repo.Root).Single().Message, "by hand");

        Directory.Delete(Path.Combine(repo.Root, "tests", "corpus"), recursive: true);
        StringAssert.Contains(OracleRecordings.Check(repo.Root).Single().Message, "does not exist");
    }

    [TestMethod]
    public void Drift_names_the_file_whose_live_verdict_flipped()
    {
        using var repo = NewRepo();
        OracleRecordings.Record(repo.Root, null, new VerdictRunner(), new StringWriter());
        var flipped = new VerdictRunner();
        flipped.ExitCodes["b.wgsl"] = 1;
        var output = new StringWriter();

        var failures = OracleRecordings.Drift(repo.Root, null, flipped, isCi: true, output);

        Assert.AreEqual(1, failures);
        StringAssert.Contains(output.ToString(), "drift");
        StringAssert.Contains(output.ToString(), "b.wgsl");
        StringAssert.Contains(output.ToString(), "reject");
    }

    [TestMethod]
    public void Drift_passes_when_every_live_verdict_matches()
    {
        using var repo = NewRepo();
        var runner = new VerdictRunner();
        runner.ExitCodes["c.wgsl"] = 1;
        OracleRecordings.Record(repo.Root, null, runner, new StringWriter());

        Assert.AreEqual(0, OracleRecordings.Drift(repo.Root, null, runner, isCi: true, new StringWriter()));
    }
}
