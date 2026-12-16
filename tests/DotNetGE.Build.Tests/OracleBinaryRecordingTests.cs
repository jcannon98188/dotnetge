using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace DotNetGE.Build.Tests;

/// <summary>Binary recordings (ADR 0020): an Oracle whose standard output is bytes (decoded PCM) over a binary input, stored and hashed exactly, with no line-ending or text handling.</summary>
[TestClass]
public sealed class OracleBinaryRecordingTests
{
    private const string Version = "2.0.0";

    private static readonly byte[] Pcm = [0x00, 0x0D, 0x0A, 0xFF, 0x80, 0x0D, 0x0A];

    private sealed class BytesRunner : IOracleRunner
    {
        public byte[] Next { get; set; } = Pcm;

        public int ExitCode { get; set; }

        public OracleRun Run(string executable, IReadOnlyList<string> args, string workingDirectory) => new(ExitCode, string.Empty, Next);
    }

    private static FakeRepo NewRepo()
    {
        var repo = new FakeRepo();
        repo.Write(OracleManifest.RelativePath, $$"""
            { "oracles": [ { "name": "fake", "tool": "fake tool", "kind": "tool", "version": "{{Version}}", "artifacts": [
              { "platform": "any", "source": "https://example.test/fake.zip", "sha256": "{{new string('a', 64)}}", "archive": "zip", "executable": "bin/fake" } ] } ] }
            """);
        repo.Write(OracleRecordings.RelativePath, """
            { "recordings": [ { "name": "fake-pcm", "oracle": "fake", "mode": "binary", "args": ["-i", "{input}", "-f", "s16le", "-"], "input": "tests/recordings/clip.bin", "output": "tests/recordings/clip.pcm" } ] }
            """);
        File.WriteAllBytes(Path.Combine(repo.Root, "tests", "recordings", "clip.bin").EnsureDirectory(), [1, 0x0D, 0x0A, 2, 0xFF]);
        repo.Write("eng/oracles/.cache/fake/.oracle.json", $$"""{ "name": "fake", "version": "{{Version}}", "platform": "any", "sha256": "{{new string('a', 64)}}", "executable": "bin/fake" }""");
        return repo;
    }

    private static string OutputPath(FakeRepo repo) => Path.Combine(repo.Root, "tests", "recordings", "clip.pcm");

    [TestMethod]
    public void Record_stores_the_output_bytes_exactly_and_the_check_passes()
    {
        using var repo = NewRepo();

        var failures = OracleRecordings.Record(repo.Root, null, new BytesRunner(), new StringWriter());

        Assert.AreEqual(0, failures);
        CollectionAssert.AreEqual(Pcm, File.ReadAllBytes(OutputPath(repo)));
        Assert.AreEqual(0, OracleRecordings.Check(repo.Root).Count, string.Join("\n", OracleRecordings.Check(repo.Root)));
        StringAssert.Contains(File.ReadAllText(Path.Combine(repo.Root, "eng", "oracles", "recordings.json")), Convert.ToHexStringLower(SHA256.HashData(Pcm)));
    }

    [TestMethod]
    public void The_check_flags_a_changed_byte_in_the_output_and_in_the_input()
    {
        using var repo = NewRepo();
        OracleRecordings.Record(repo.Root, null, new BytesRunner(), new StringWriter());

        var edited = (byte[])Pcm.Clone();
        edited[3] = 0xFE;
        File.WriteAllBytes(OutputPath(repo), edited);
        StringAssert.Contains(OracleRecordings.Check(repo.Root).Single().Message, "by hand");

        File.WriteAllBytes(OutputPath(repo), Pcm);
        File.WriteAllBytes(Path.Combine(repo.Root, "tests", "recordings", "clip.bin"), [1, 0x0A, 2, 0xFF]);
        StringAssert.Contains(OracleRecordings.Check(repo.Root).Single().Message, "input");
    }

    [TestMethod]
    public void Drift_compares_bytes_and_fails_on_a_single_changed_byte()
    {
        using var repo = NewRepo();
        OracleRecordings.Record(repo.Root, null, new BytesRunner(), new StringWriter());

        var same = new StringWriter();
        Assert.AreEqual(0, OracleRecordings.Drift(repo.Root, null, new BytesRunner(), true, same), same.ToString());

        var changed = (byte[])Pcm.Clone();
        changed[6] = 0x0B;
        var output = new StringWriter();
        Assert.AreEqual(1, OracleRecordings.Drift(repo.Root, null, new BytesRunner { Next = changed }, true, output));
        StringAssert.Contains(output.ToString(), "drifted");
        StringAssert.Contains(output.ToString(), "byte 6");
    }
}

internal static class PathExtensions
{
    public static string EnsureDirectory(this string filePath)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(filePath)!);
        return filePath;
    }
}
