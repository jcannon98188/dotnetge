using System;
using System.Collections.Generic;
using System.Formats.Tar;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace DotNetGE.Build.Tests;

/// <summary>The Oracle manifest and the managed fetch script (ADRs 0020 and 0029), driven through a fake downloader so no test needs the network.</summary>
[TestClass]
public sealed class OracleFetchTests
{
    private sealed class FakeDownloader : IOracleDownloader
    {
        public Dictionary<string, byte[]> Content { get; } = [];

        public List<string> Requests { get; } = [];

        public void Download(Uri source, string destinationFile)
        {
            Requests.Add(source.ToString());
            File.WriteAllBytes(destinationFile, Content[source.ToString()]);
        }
    }

    private static string Sha(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));

    private static string Manifest(params string[] entries) => "{ \"oracles\": [" + string.Join(",", entries) + "] }";

    private static string Entry(string name, string kind, string artifacts, string version = "1.0.0") =>
        $$"""{ "name": "{{name}}", "tool": "{{name}} tool", "kind": "{{kind}}", "version": "{{version}}", "artifacts": [{{artifacts}}] }""";

    private static string Artifact(string platform, string url, string sha, string? archive = null, string? file = null, string? executable = null) =>
        "{ \"platform\": \"" + platform + "\", \"source\": \"" + url + "\", \"sha256\": \"" + sha + "\""
        + (archive is null ? string.Empty : ", \"archive\": \"" + archive + "\"")
        + (file is null ? string.Empty : ", \"file\": \"" + file + "\"")
        + (executable is null ? string.Empty : ", \"executable\": \"" + executable + "\"") + " }";

    private static (int Failures, string Output) Fetch(FakeRepo repo, FakeDownloader downloader, string platform = "win-x64", string[]? names = null)
    {
        var output = new StringWriter();
        var failures = OracleFetcher.Fetch(repo.Root, platform, names, downloader, output);
        return (failures, output.ToString());
    }

    private static string CacheFile(FakeRepo repo, params string[] parts) => Path.Combine([repo.Root, "eng", "oracles", ".cache", .. parts]);

    [TestMethod]
    public void Fetch_downloads_a_file_Oracle_verifies_its_hash_and_marks_it_complete()
    {
        using var repo = new FakeRepo();
        var bytes = Encoding.UTF8.GetBytes("hello oracle");
        var downloader = new FakeDownloader { Content = { ["https://example.test/words.txt"] = bytes } };
        repo.Write(OracleManifest.RelativePath, Manifest(Entry("words", "corpus", Artifact("any", "https://example.test/words.txt", Sha(bytes), file: "words.txt"))));

        var (failures, _) = Fetch(repo, downloader);

        Assert.AreEqual(0, failures);
        CollectionAssert.AreEqual(bytes, File.ReadAllBytes(CacheFile(repo, "words", "words.txt")));
        using var marker = JsonDocument.Parse(File.ReadAllText(CacheFile(repo, "words", ".oracle.json")));
        Assert.AreEqual("words", marker.RootElement.GetProperty("name").GetString());
        Assert.AreEqual("1.0.0", marker.RootElement.GetProperty("version").GetString());
        Assert.AreEqual(Sha(bytes), marker.RootElement.GetProperty("sha256").GetString());
    }

    [TestMethod]
    public void Fetch_rejects_a_download_whose_hash_differs_and_installs_nothing()
    {
        using var repo = new FakeRepo();
        var downloader = new FakeDownloader { Content = { ["https://example.test/words.txt"] = Encoding.UTF8.GetBytes("tampered") } };
        var expected = Sha(Encoding.UTF8.GetBytes("hello oracle"));
        repo.Write(OracleManifest.RelativePath, Manifest(Entry("words", "corpus", Artifact("any", "https://example.test/words.txt", expected, file: "words.txt"))));

        var (failures, output) = Fetch(repo, downloader);

        Assert.AreEqual(1, failures);
        StringAssert.Contains(output, "SHA-256 mismatch");
        StringAssert.Contains(output, expected);
        Assert.IsFalse(Directory.Exists(CacheFile(repo, "words")), "a failed download leaves no half-installed Oracle");
    }

    [TestMethod]
    public void Fetch_does_not_download_an_Oracle_that_is_already_cached_at_the_pinned_version_and_hash()
    {
        using var repo = new FakeRepo();
        var bytes = Encoding.UTF8.GetBytes("hello oracle");
        var downloader = new FakeDownloader { Content = { ["https://example.test/words.txt"] = bytes } };
        repo.Write(OracleManifest.RelativePath, Manifest(Entry("words", "corpus", Artifact("any", "https://example.test/words.txt", Sha(bytes), file: "words.txt"))));
        Fetch(repo, downloader);

        var (failures, output) = Fetch(repo, downloader);

        Assert.AreEqual(0, failures);
        Assert.AreEqual(1, downloader.Requests.Count);
        StringAssert.Contains(output, "up to date");
    }

    [TestMethod]
    public void Fetch_replaces_a_cached_Oracle_when_the_manifest_pins_a_new_version()
    {
        using var repo = new FakeRepo();
        var v1 = Encoding.UTF8.GetBytes("one");
        var v2 = Encoding.UTF8.GetBytes("two");
        var downloader = new FakeDownloader { Content = { ["https://example.test/v1"] = v1, ["https://example.test/v2"] = v2 } };
        repo.Write(OracleManifest.RelativePath, Manifest(Entry("words", "corpus", Artifact("any", "https://example.test/v1", Sha(v1), file: "words.txt"))));
        Fetch(repo, downloader);
        repo.Write(OracleManifest.RelativePath, Manifest(Entry("words", "corpus", Artifact("any", "https://example.test/v2", Sha(v2), file: "words.txt"), "2.0.0")));

        var (failures, _) = Fetch(repo, downloader);

        Assert.AreEqual(0, failures);
        Assert.AreEqual("two", File.ReadAllText(CacheFile(repo, "words", "words.txt")));
    }

    [TestMethod]
    public void Fetch_extracts_a_zip_tool_and_records_its_executable_for_the_platform()
    {
        using var repo = new FakeRepo();
        var zip = MakeZip(("bin/tool.exe", "exe"), ("README", "docs"));
        var downloader = new FakeDownloader { Content = { ["https://example.test/tool.zip"] = zip } };
        repo.Write(OracleManifest.RelativePath, Manifest(Entry("tool", "tool", Artifact("win-x64", "https://example.test/tool.zip", Sha(zip), archive: "zip", executable: "bin/tool.exe"))));

        var (failures, _) = Fetch(repo, downloader, "win-x64");

        Assert.AreEqual(0, failures);
        Assert.AreEqual("exe", File.ReadAllText(CacheFile(repo, "tool", "bin", "tool.exe")));
        using var marker = JsonDocument.Parse(File.ReadAllText(CacheFile(repo, "tool", ".oracle.json")));
        Assert.AreEqual("bin/tool.exe", marker.RootElement.GetProperty("executable").GetString());
    }

    [TestMethod]
    public void Fetch_extracts_a_tar_gz_tool()
    {
        using var repo = new FakeRepo();
        var tarGz = MakeTarGz(("bin/tool", "elf"));
        var downloader = new FakeDownloader { Content = { ["https://example.test/tool.tar.gz"] = tarGz } };
        repo.Write(OracleManifest.RelativePath, Manifest(Entry("tool", "tool", Artifact("linux-x64", "https://example.test/tool.tar.gz", Sha(tarGz), archive: "tar.gz", executable: "bin/tool"))));

        var (failures, _) = Fetch(repo, downloader, "linux-x64");

        Assert.AreEqual(0, failures);
        Assert.AreEqual("elf", File.ReadAllText(CacheFile(repo, "tool", "bin", "tool")));
    }

    [TestMethod]
    public void Fetch_picks_the_artifact_for_the_platform_and_skips_an_Oracle_with_none_without_failing()
    {
        using var repo = new FakeRepo();
        var win = Encoding.UTF8.GetBytes("win");
        var downloader = new FakeDownloader { Content = { ["https://example.test/win"] = win } };
        repo.Write(OracleManifest.RelativePath, Manifest(Entry("tool", "corpus", Artifact("win-x64", "https://example.test/win", Sha(win), file: "t.txt"))));

        var (failures, output) = Fetch(repo, downloader, "linux-arm64");

        Assert.AreEqual(0, failures);
        Assert.AreEqual(0, downloader.Requests.Count);
        StringAssert.Contains(output, "no artifact for linux-arm64");
    }

    [TestMethod]
    public void Fetch_with_names_fetches_only_those_and_fails_on_an_unknown_name()
    {
        using var repo = new FakeRepo();
        var a = Encoding.UTF8.GetBytes("a");
        var b = Encoding.UTF8.GetBytes("b");
        var downloader = new FakeDownloader { Content = { ["https://example.test/a"] = a, ["https://example.test/b"] = b } };
        repo.Write(OracleManifest.RelativePath, Manifest(
            Entry("a", "corpus", Artifact("any", "https://example.test/a", Sha(a), file: "a.txt")),
            Entry("b", "corpus", Artifact("any", "https://example.test/b", Sha(b), file: "b.txt"))));

        var (failures, _) = Fetch(repo, downloader, names: ["b"]);
        var (unknownFailures, output) = Fetch(repo, downloader, names: ["nope"]);

        Assert.AreEqual(0, failures);
        Assert.IsFalse(Directory.Exists(CacheFile(repo, "a")));
        Assert.IsTrue(File.Exists(CacheFile(repo, "b", "b.txt")));
        Assert.AreEqual(1, unknownFailures);
        StringAssert.Contains(output, "nope");
    }

    [TestMethod]
    public void The_build_program_runs_oracles_fetch_and_fails_on_an_unknown_oracles_command()
    {
        using var repo = new FakeRepo();
        repo.Write(OracleManifest.RelativePath, Manifest());
        var output = new StringWriter();

        Assert.AreEqual(0, BuildProgram.Run(["oracles", "fetch", "--repo", repo.Root], output), output.ToString());
        Assert.AreEqual(2, BuildProgram.Run(["oracles", "frobnicate", "--repo", repo.Root], new StringWriter()));
    }

    [TestMethod]
    public void The_manifest_check_names_a_bad_hash_a_non_https_source_a_duplicate_and_a_missing_field()
    {
        var good = new string('a', 64);
        var json = Manifest(
            Entry("dup", "corpus", Artifact("any", "https://example.test/a", good, file: "a")),
            Entry("dup", "corpus", Artifact("any", "http://example.test/b", "xyz", file: "b")),
            """{ "name": "bare", "kind": "tool", "version": "1", "artifacts": [] }""");

        var diagnostics = OracleManifest.Validate(json);

        Assert.IsTrue(diagnostics.All(d => d.Id == "DNGE0020"));
        var text = string.Join("\n", diagnostics);
        StringAssert.Contains(text, "duplicate");
        StringAssert.Contains(text, "SHA-256");
        StringAssert.Contains(text, "https");
        StringAssert.Contains(text, "bare");
    }

    [TestMethod]
    public void The_real_manifest_is_valid_and_pins_at_least_one_real_Oracle_by_hash()
    {
        var manifest = OracleManifest.Load(RepoPaths.Root);

        Assert.AreEqual(0, OracleManifest.Validate(File.ReadAllText(Path.Combine(RepoPaths.Root, OracleManifest.RelativePath))).Count);
        Assert.IsTrue(manifest.Entries.Count >= 1);
        Assert.IsTrue(manifest.Entries.SelectMany(e => e.Artifacts).All(a => a.Source.StartsWith("https://", StringComparison.Ordinal) && a.Sha256.Length == 64));
    }

    private static byte[] MakeZip(params (string Path, string Content)[] files)
    {
        using var stream = new MemoryStream();
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var (path, content) in files)
            {
                using var writer = new StreamWriter(zip.CreateEntry(path).Open(), new UTF8Encoding(false));
                writer.Write(content);
            }
        }

        return stream.ToArray();
    }

    private static byte[] MakeTarGz(params (string Path, string Content)[] files)
    {
        using var stream = new MemoryStream();
        using (var gzip = new GZipStream(stream, CompressionLevel.Optimal, leaveOpen: true))
        using (var tar = new TarWriter(gzip, TarEntryFormat.Pax, leaveOpen: false))
        {
            foreach (var (path, content) in files)
            {
                var entry = new PaxTarEntry(TarEntryType.RegularFile, path) { DataStream = new MemoryStream(Encoding.UTF8.GetBytes(content)) };
                tar.WriteEntry(entry);
            }
        }

        return stream.ToArray();
    }
}
