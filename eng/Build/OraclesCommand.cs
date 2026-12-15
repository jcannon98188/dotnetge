using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace DotNetGE.Build;

/// <summary>
/// <c>build oracles &lt;command&gt;</c> (ADRs 0020 and 0029): the managed Oracle tooling that sits beside the repo checks.
/// </summary>
public static class OraclesCommand
{
    public const string Usage = """
        Usage: build oracles <command> [name...] [--repo <path>]

          fetch               Download the Oracles in eng/oracles/manifest.json for this platform into the git-ignored cache
                              eng/oracles/.cache, verifying each SHA-256 first. Already-fetched Oracles are left alone.
          record              Regenerate Recorded Oracle Outputs (eng/oracles/recordings.json) from the live Oracles in the cache.
                              This is the only way to change a recording. Review the diff.
          drift               The scheduled drift check: rerun each live Oracle and fail when a recording has drifted. A missing
                              Oracle is skipped loudly on a developer machine and fails when CI=true.
          check-tolerances    Fail when a tolerance file loosened a tolerance without a recorded reason: --base <git ref>.
        """;

    public static int Run(string[] args, TextWriter output, IOracleDownloader? downloader = null, IOracleRunner? runner = null)
    {
        if (args.Length == 0)
        {
            output.WriteLine(Usage);
            return 2;
        }

        var command = args[0];
        var (repoArg, baseRef, positional, error) = Split(args[1..]);
        if (error is not null)
        {
            output.WriteLine(error);
            output.WriteLine(Usage);
            return 2;
        }

        var repo = Path.GetFullPath(repoArg ?? BuildProgram.FindRepoRoot());
        IReadOnlyCollection<string>? names = positional.Count == 0 ? null : positional;
        switch (command)
        {
            case "fetch":
                return OracleFetcher.Fetch(repo, OracleFetcher.CurrentPlatform(), names, downloader ?? new HttpOracleDownloader(), output) == 0 ? 0 : 1;
            case "record":
                return OracleRecordings.Record(repo, names, runner ?? new ProcessOracleRunner(), output) == 0 ? 0 : 1;
            case "drift":
                return OracleRecordings.Drift(repo, names, runner ?? new ProcessOracleRunner(), OracleCi.IsCi, output) == 0 ? 0 : 1;
            case "check-tolerances":
                if (baseRef is null)
                {
                    output.WriteLine("check-tolerances needs --base <git ref>.");
                    return 2;
                }

                return ToleranceRules.CheckAgainst(repo, baseRef, output) == 0 ? 0 : 1;
            default:
                output.WriteLine("Unknown oracles command: " + command);
                output.WriteLine(Usage);
                return 2;
        }
    }

    private static (string? Repo, string? BaseRef, List<string> Positional, string? Error) Split(string[] args)
    {
        string? repo = null;
        string? baseRef = null;
        var positional = new List<string>();
        for (var i = 0; i < args.Length; i++)
        {
            if (args[i] == "--repo" && i + 1 < args.Length)
            {
                repo = args[++i];
            }
            else if (args[i] == "--base" && i + 1 < args.Length)
            {
                baseRef = args[++i];
            }
            else if (args[i].StartsWith('-'))
            {
                return (null, null, positional, "Unknown argument: " + args[i]);
            }
            else
            {
                positional.Add(args[i]);
            }
        }

        return (repo, baseRef, positional, null);
    }
}

/// <summary>Whether the build runs under CI (GitHub Actions sets <c>CI=true</c>).</summary>
public static class OracleCi
{
    public static bool IsCi => Environment.GetEnvironmentVariable("CI") is { } value && (value.Equals("true", StringComparison.OrdinalIgnoreCase) || value == "1");
}
