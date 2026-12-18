using System.Collections.Generic;
using System.Linq;

namespace DotNetGE.FrameBench;

/// <summary>
/// What a run's results amount to. <see cref="Failures"/> are the things that do not depend on the machine's mood (a warm frame over its allocation budget, a missing scene or count, a software
/// adapter) and fail the lane. <see cref="Regressions"/> are frame times over a stored result of the same machine: an alert in the nightly run, never a merge gate (ADR 0027).
/// <see cref="Warnings"/> are results too noisy to trust. <see cref="Notes"/> say what was compared with what, or why nothing was.
/// </summary>
public sealed record BenchVerdict(
    IReadOnlyList<BenchFinding> Failures,
    IReadOnlyList<BenchFinding> Regressions,
    IReadOnlyList<BenchFinding> Warnings,
    IReadOnlyList<string> Notes);

/// <summary>Judges a run against the thresholds, the stored baseline and the history of earlier runs.</summary>
public static class BenchJudge
{
    /// <summary>
    /// Judges <paramref name="current"/>. A result is compared with the stored <paramref name="baseline"/> and with the latest earlier run in <paramref name="history"/>, but only when it
    /// was taken on the same machine, because a frame time across machines is a different machine and not a regression.
    /// </summary>
    public static BenchVerdict Judge(BenchReport current, BenchConfig config, BenchReport? baseline, IReadOnlyList<BenchReport> history)
    {
        var failures = new List<BenchFinding>();
        failures.AddRange(BenchRunner.AllocationFindings(current, config));
        failures.AddRange(BenchRunner.SoftwareAdapters(current));
        failures.AddRange(BenchRunner.Missing(current).Select(m => new BenchFinding(m, string.Empty, 0, "the run has no result for it")));

        var regressions = new List<BenchFinding>();
        var notes = new List<string>();
        Compare("stored baseline", baseline);
        Compare("previous run in the history", history.LastOrDefault(h => BenchCompare.Comparable(h, current, out _)) ?? (history.Count > 0 ? history[^1] : null));

        return new BenchVerdict(failures, regressions, BenchRunner.NoisyResults(current, config), notes);

        void Compare(string what, BenchReport? earlier)
        {
            if (earlier is null)
            {
                notes.Add($"There is no {what} to compare with.");
            }
            else if (!BenchCompare.Comparable(earlier, current, out var why))
            {
                notes.Add($"Not compared with the {what}: {why}.");
            }
            else
            {
                var found = BenchCompare.Regressions(earlier, current, config);
                regressions.AddRange(found.Select(f => f with { Message = $"{f.Message} [against the {what}]" }));
                notes.Add($"Compared with the {what} (commit {Short(earlier.Commit)}): {found.Count} regression(s).");
            }
        }
    }

    private static string Short(string commit) => commit.Length > 8 ? commit[..8] : commit.Length == 0 ? "unknown" : commit;
}
