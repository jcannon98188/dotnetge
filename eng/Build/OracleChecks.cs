using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace DotNetGE.Build;

/// <summary>
/// The Merge Gate checks for the Oracle infrastructure (ADRs 0020 and 0029): the manifest is well formed and pins every download by SHA-256
/// (<c>DNGE0020</c>), recordings match their inputs, outputs and Oracle versions (<c>DNGE0021</c>), no file above about 1 MB is committed under
/// <c>tests/</c> (<c>DNGE0022</c>; larger corpora belong in the hash-pinned store, which is the manifest), Git LFS is not used (<c>DNGE0023</c>)
/// tolerance files are well formed (<c>DNGE0024</c>) and the game Recording corpus stays within its total size budget (<c>DNGE0025</c>).
/// </summary>
public static class OracleChecks
{
    /// <summary>The size budget for committed test data: one mebibyte.</summary>
    public const long MaxCommittedBytes = 1024 * 1024;

    /// <summary>The budget for the committed game Recording corpus (tests/recordings/game) as a whole: 256 KiB, so replay regression data stays cheap to clone and to review.</summary>
    public const long MaxRecordingCorpusBytes = 256 * 1024;

    public static IReadOnlyList<Diagnostic> Run(string repo)
    {
        var diagnostics = new List<Diagnostic>();
        var manifestPath = Path.Combine(repo, OracleManifest.RelativePath.Replace('/', Path.DirectorySeparatorChar));
        if (File.Exists(manifestPath))
        {
            diagnostics.AddRange(OracleManifest.Validate(File.ReadAllText(manifestPath)));
        }

        if (diagnostics.Count == 0)
        {
            diagnostics.AddRange(OracleRecordings.Check(repo));
        }

        diagnostics.AddRange(CheckSizeBudget(repo));
        diagnostics.AddRange(CheckRecordingCorpusBudget(repo));
        diagnostics.AddRange(CheckNoLfs(repo));
        diagnostics.AddRange(ToleranceRules.CheckStructure(repo));
        return diagnostics;
    }

    private static IEnumerable<Diagnostic> CheckSizeBudget(string repo)
    {
        var tests = Path.Combine(repo, "tests");
        if (!Directory.Exists(tests))
        {
            yield break;
        }

        foreach (var file in Directory.EnumerateFiles(tests, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
        {
            var relative = Path.GetRelativePath(repo, file).Replace('\\', '/');
            if (relative.Split('/').Any(s => s is "bin" or "obj" or "TestResults"))
            {
                continue;
            }

            var size = new FileInfo(file).Length;
            if (size > MaxCommittedBytes)
            {
                yield return new Diagnostic(
                    "DNGE0022",
                    $"{relative} is {size / 1024} KiB, over the 1 MiB budget for committed test data (ADR 0029). Put it in the hash-pinned store instead: add it to {OracleManifest.RelativePath} (name, version, https source, SHA-256) and fetch it with 'oracles fetch'.",
                    relative);
            }
        }
    }

    private static IEnumerable<Diagnostic> CheckRecordingCorpusBudget(string repo)
    {
        var corpus = Path.Combine(repo, "tests", "recordings", "game");
        if (!Directory.Exists(corpus))
        {
            yield break;
        }

        var total = Directory.EnumerateFiles(corpus, "*", SearchOption.AllDirectories).Sum(f => new FileInfo(f).Length);
        if (total > MaxRecordingCorpusBytes)
        {
            yield return new Diagnostic(
                "DNGE0025",
                $"The game Recording corpus (tests/recordings/game) is {total / 1024} KiB, over its {MaxRecordingCorpusBytes / 1024} KiB budget (ADR 0020, ADR 0029). Trim the corpus to the sessions that each pin a distinct behaviour.",
                "tests/recordings/game");
        }
    }

    private static IEnumerable<Diagnostic> CheckNoLfs(string repo)
    {
        var path = Path.Combine(repo, ".gitattributes");
        if (File.Exists(path) && File.ReadLines(path).Any(l => l.Contains("filter=lfs", StringComparison.Ordinal)))
        {
            yield return new Diagnostic("DNGE0023", "Git LFS is not used (ADR 0029): large corpora go in the hash-pinned store of the Oracle manifest.", ".gitattributes");
        }
    }
}
