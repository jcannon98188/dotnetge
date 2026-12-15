using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace DotNetGE.Build.Tests;

/// <summary>Recorded Oracle Outputs, their regeneration tool and the drift check (ADR 0020), driven through a fake Oracle process.</summary>
[TestClass]
public sealed class OracleRecordingTests
{
    private const string Version = "2.0.0";

    private sealed class FakeRunner : IOracleRunner
    {
        public OracleRun Next { get; set; } = new(0, "live output\n");

        public List<(string Executable, string[] Args, string WorkingDirectory)> Calls { get; } = [];

        public OracleRun Run(string executable, IReadOnlyList<string> args, string workingDirectory)
        {
            Calls.Add((executable, args.ToArray(), workingDirectory));
            return Next;
        }
    }

    private static FakeRepo NewRepo(bool installOracle = true)
    {
        var repo = new FakeRepo();
        repo.Write(OracleManifest.RelativePath, $$"""
            { "oracles": [ { "name": "fake", "tool": "fake tool", "kind": "tool", "version": "{{Version}}", "artifacts": [
              { "platform": "any", "source": "https://example.test/fake.zip", "sha256": "{{new string('a', 64)}}", "archive": "zip", "executable": "bin/fake" } ] } ] }
            """);
        repo.Write(OracleRecordings.RelativePath, """
            { "recordings": [ { "name": "fake-sample", "oracle": "fake", "args": ["--check", "{input}"], "input": "tests/recordings/sample.txt", "output": "tests/recordings/sample.out.txt" } ] }
            """);
        repo.Write("tests/recordings/sample.txt", "input text\n");
        if (installOracle)
        {
            repo.Write("eng/oracles/.cache/fake/.oracle.json", $$"""{ "name": "fake", "version": "{{Version}}", "platform": "any", "sha256": "{{new string('a', 64)}}", "executable": "bin/fake" }""");
        }

        return repo;
    }

    private static string Sha(string text) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));

    private static (int Failures, string Output) Record(FakeRepo repo, FakeRunner runner, string[]? names = null)
    {
        var output = new StringWriter();
        return (OracleRecordings.Record(repo.Root, names, runner, output), output.ToString());
    }

    private static (int Failures, string Output) Drift(FakeRepo repo, FakeRunner runner, bool isCi)
    {
        var output = new StringWriter();
        return (OracleRecordings.Drift(repo.Root, null, runner, isCi, output), output.ToString());
    }

    private static IReadOnlyList<Diagnostic> Check(FakeRepo repo) => OracleRecordings.Check(repo.Root);

    [TestMethod]
    public void Record_runs_the_Oracle_in_the_input_directory_and_stores_normalised_output_with_hashes()
    {
        using var repo = NewRepo();
        var runner = new FakeRunner { Next = new OracleRun(0, "line one\r\nline two\r\n") };

        var (failures, _) = Record(repo, runner);

        Assert.AreEqual(0, failures);
        var call = runner.Calls.Single();
        Assert.AreEqual(Path.Combine(repo.Root, "eng", "oracles", ".cache", "fake", "bin", "fake"), call.Executable);
        CollectionAssert.AreEqual(new[] { "--check", "sample.txt" }, call.Args);
        Assert.AreEqual(Path.Combine(repo.Root, "tests", "recordings"), call.WorkingDirectory);
        Assert.AreEqual("line one\nline two\n", File.ReadAllText(Path.Combine(repo.Root, "tests", "recordings", "sample.out.txt")));
        using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(repo.Root, OracleRecordings.RelativePath.Replace('/', Path.DirectorySeparatorChar))));
        var recorded = doc.RootElement.GetProperty("recordings")[0].GetProperty("recorded");
        Assert.AreEqual(Version, recorded.GetProperty("oracleVersion").GetString());
        Assert.AreEqual(Sha("input text\n"), recorded.GetProperty("inputSha256").GetString());
        Assert.AreEqual(Sha("line one\nline two\n"), recorded.GetProperty("outputSha256").GetString());
        Assert.AreEqual(0, recorded.GetProperty("exitCode").GetInt32());
    }

    [TestMethod]
    public void Record_without_the_Oracle_in_the_cache_fails_and_says_how_to_fetch_it()
    {
        using var repo = NewRepo(installOracle: false);

        var (failures, output) = Record(repo, new FakeRunner());

        Assert.AreEqual(1, failures);
        StringAssert.Contains(output, "oracles fetch");
        Assert.IsFalse(File.Exists(Path.Combine(repo.Root, "tests", "recordings", "sample.out.txt")));
    }

    [TestMethod]
    public void The_check_passes_after_a_record()
    {
        using var repo = NewRepo();
        Record(repo, new FakeRunner());

        Assert.AreEqual(0, Check(repo).Count, string.Join("\n", Check(repo)));
    }

    [TestMethod]
    public void The_check_names_a_recording_that_was_never_recorded()
    {
        using var repo = NewRepo();

        var diagnostics = Check(repo);

        Assert.AreEqual("DNGE0021", diagnostics.Single().Id);
        StringAssert.Contains(diagnostics.Single().Message, "fake-sample");
        StringAssert.Contains(diagnostics.Single().Message, "oracles record");
    }

    [TestMethod]
    public void The_check_rejects_a_hand_edited_output_a_changed_input_and_a_new_Oracle_version_there_is_no_silent_update_path()
    {
        using var repo = NewRepo();
        Record(repo, new FakeRunner());
        var outputPath = "tests/recordings/sample.out.txt";

        repo.Write(outputPath, "edited by hand\n");
        StringAssert.Contains(Check(repo).Single().Message, "output");
        Record(repo, new FakeRunner());

        repo.Write("tests/recordings/sample.txt", "a different input\n");
        StringAssert.Contains(Check(repo).Single().Message, "input");
        Record(repo, new FakeRunner());

        repo.Write(OracleManifest.RelativePath, File.ReadAllText(Path.Combine(repo.Root, OracleManifest.RelativePath.Replace('/', Path.DirectorySeparatorChar))).Replace(Version, "3.0.0", StringComparison.Ordinal));
        StringAssert.Contains(Check(repo).Single().Message, "3.0.0");
    }

    [TestMethod]
    public void The_check_names_a_recording_whose_input_or_output_file_is_missing()
    {
        using var repo = NewRepo();
        Record(repo, new FakeRunner());
        File.Delete(Path.Combine(repo.Root, "tests", "recordings", "sample.out.txt"));

        StringAssert.Contains(Check(repo).Single().Message, "sample.out.txt");
    }

    [TestMethod]
    public void The_check_is_not_confused_by_a_checkout_with_Windows_line_endings()
    {
        using var repo = NewRepo();
        Record(repo, new FakeRunner { Next = new OracleRun(0, "a\nb\n") });
        File.WriteAllText(Path.Combine(repo.Root, "tests", "recordings", "sample.out.txt"), "a\r\nb\r\n");

        Assert.AreEqual(0, Check(repo).Count);
    }

    [TestMethod]
    public void Drift_passes_when_the_live_Oracle_still_produces_the_recorded_output()
    {
        using var repo = NewRepo();
        var runner = new FakeRunner { Next = new OracleRun(0, "stable\n") };
        Record(repo, runner);

        var (failures, output) = Drift(repo, runner, isCi: true);

        Assert.AreEqual(0, failures, output);
    }

    [TestMethod]
    public void Drift_fails_when_the_live_Oracle_output_changed_and_shows_the_first_difference()
    {
        using var repo = NewRepo();
        Record(repo, new FakeRunner { Next = new OracleRun(0, "same\nold value\n") });

        var (failures, output) = Drift(repo, new FakeRunner { Next = new OracleRun(0, "same\nnew value\n") }, isCi: true);

        Assert.AreEqual(1, failures);
        StringAssert.Contains(output, "fake-sample");
        StringAssert.Contains(output, "drift");
        StringAssert.Contains(output, "line 2");
        StringAssert.Contains(output, "old value");
        StringAssert.Contains(output, "new value");
        StringAssert.Contains(output, "oracles record");
    }

    [TestMethod]
    public void Drift_fails_when_only_the_exit_code_changed()
    {
        using var repo = NewRepo();
        Record(repo, new FakeRunner { Next = new OracleRun(0, "x\n") });

        var (failures, output) = Drift(repo, new FakeRunner { Next = new OracleRun(1, "x\n") }, isCi: true);

        Assert.AreEqual(1, failures);
        StringAssert.Contains(output, "exit code");
    }

    [TestMethod]
    public void Drift_ignores_line_ending_differences_between_platforms()
    {
        using var repo = NewRepo();
        Record(repo, new FakeRunner { Next = new OracleRun(0, "a\nb\n") });

        var (failures, _) = Drift(repo, new FakeRunner { Next = new OracleRun(0, "a\r\nb\r\n") }, isCi: true);

        Assert.AreEqual(0, failures);
    }

    [TestMethod]
    public void Drift_with_the_Oracle_missing_is_skipped_loudly_on_a_developer_machine_and_fails_in_CI()
    {
        using var repo = NewRepo();
        Record(repo, new FakeRunner());
        Directory.Delete(Path.Combine(repo.Root, "eng", "oracles", ".cache"), recursive: true);
        var runner = new FakeRunner();

        var (devFailures, devOutput) = Drift(repo, runner, isCi: false);
        var (ciFailures, ciOutput) = Drift(repo, runner, isCi: true);

        Assert.AreEqual(0, devFailures);
        StringAssert.Contains(devOutput, "SKIPPED");
        StringAssert.Contains(devOutput, "oracles fetch");
        Assert.AreEqual(1, ciFailures);
        StringAssert.Contains(ciOutput, "oracles fetch");
        Assert.AreEqual(0, runner.Calls.Count);
    }
}
