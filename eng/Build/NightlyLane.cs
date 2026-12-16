using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace DotNetGE.Build;

/// <summary>
/// The nightly lane (ADRs 0020 and 0027), never a merge gate: every Case suite on CoreCLR with fresh random seeds, then the Oracle drift check, which fails when a
/// Recorded Oracle Output no longer matches what the live Oracle says. The seeds come from <c>DOTNETGE_SEED_SALT</c> (see <c>CaseSeed</c>): the Merge Gate
/// derives them from the commit, so they are fixed per commit, and this lane salts them with the run so each night draws new ones. A failing Case prints a
/// one-line rerun command with its seed, and the salt is printed first, so any night can be replayed.
/// </summary>
public static class NightlyLane
{
    public const string SaltVariable = "DOTNETGE_SEED_SALT";
    public const string SeedVariable = "DOTNETGE_SEED";

    /// <summary>The salt for this run: an explicit one (to replay a night), else the Actions run id and attempt, else the time.</summary>
    public static string Salt(Func<string, string?> environment, DateTimeOffset now)
    {
        if (environment(SaltVariable) is { Length: > 0 } explicitSalt)
        {
            return explicitSalt;
        }

        if (environment("GITHUB_RUN_ID") is { Length: > 0 } run)
        {
            return $"nightly-{run}-{environment("GITHUB_RUN_ATTEMPT") ?? "1"}";
        }

        return "nightly-" + now.UtcDateTime.ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture);
    }

    /// <summary>A forced seed makes every Case use it, which is the opposite of fresh seeds.</summary>
    public static Diagnostic? CheckEnvironment(Func<string, string?> environment) =>
        environment(SeedVariable) is { Length: > 0 }
            ? new Diagnostic("DNGE0421", $"{SeedVariable} is set, which forces one seed on every Case. The nightly run exists to draw fresh seeds; unset it (to replay a night, set {SaltVariable} instead).")
            : null;

    /// <summary>Runs the suites on fresh seeds and then the drift check. Returns the number of failures; both always run.</summary>
    public static int Run(string repo, string configuration, TextWriter output, Func<string, string?> environment)
    {
        if (CheckEnvironment(environment) is { } problem)
        {
            output.WriteLine(problem);
            return 1;
        }

        var salt = Salt(environment, DateTimeOffset.UtcNow);
        Environment.SetEnvironmentVariable(SaltVariable, salt);
        output.WriteLine($"Nightly seeds: {SaltVariable}={salt} (replay with this variable set to the same value).");

        var failures = CasesLane.Run(repo, configuration, ["coreclr"], output, artifactsName: "nightly");

        output.WriteLine("== Oracle drift");
        output.Flush();
        failures += OracleRecordings.Drift(repo, null, new ProcessOracleRunner(), OracleCi.IsCi, output);

        output.WriteLine(failures == 0 ? "Nightly lane passed." : $"Nightly lane failed: {failures} failure(s).");
        return failures;
    }
}
