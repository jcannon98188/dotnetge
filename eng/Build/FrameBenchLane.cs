using System;
using System.IO;

namespace DotNetGE.Build;

/// <summary>
/// The frame-bench lane (showcase-demos/01, ADR 0027): runs the frame-time harness (<c>tests/DotNetGE.FrameBench</c>, through the <c>bench</c> command of its Cases host) in Release on the real GPU, writes
/// <c>artifacts/frame-bench/results.json</c> and <c>results.md</c> with the hardware identity of the machine, and judges the run against <c>eng/frame-bench.json</c>: a warm frame that allocates over its
/// budget, a missing scene and a software adapter fail the lane (<c>DNGE0424</c>); a median frame time over the stored baseline of the same machine, or over the previous run in <c>--history &lt;directory&gt;</c>,
/// is an alert (<c>DNGE0425</c>), never a merge gate (ADR 0027). Without <c>--history</c> the lane only measures and compares with <c>eng/frame-baseline.json</c>.
/// <c>--record</c> writes the run to <c>eng/frame-baseline.json</c> instead of comparing, which is how the stored baseline is renewed.
/// </summary>
public static class FrameBenchLane
{
    public const string Host = "tests/DotNetGE.FrameBench.Cases.Host";

    /// <summary>Exit codes of the host's <c>bench</c> command (see <c>BenchCommand</c>).</summary>
    public const int FailedExit = 1;

    public const int RegressionExit = 3;

    /// <summary>The adapter selection the lane sets, as the Hardware Lane does: a real GPU on every Backend, and a failure when there is none.</summary>
    public static readonly (string Name, string Value)[] Environment =
    [
        ("DOTNETGE_IMAGE_ADAPTER", "hardware"),
        ("DOTNETGE_REQUIRE_VULKAN", "1"),
    ];

    /// <summary>The arguments of the host's <c>bench</c> command for this lane.</summary>
    public static string[] Arguments(string repo, string results, string? historyDirectory, bool record, string commit, string load)
    {
        var markdown = Path.ChangeExtension(results, ".md");
        var arguments = new System.Collections.Generic.List<string>
        {
            "bench",
            "--out", record ? Path.Combine(repo, "eng", "frame-baseline.json") : results,
            "--markdown", markdown,
            "--config", Path.Combine(repo, "eng", "frame-bench.json"),
            "--commit", commit,
            "--load", load,
        };
        if (!record)
        {
            arguments.AddRange(["--baseline", Path.Combine(repo, "eng", "frame-baseline.json")]);
        }

        if (historyDirectory is not null)
        {
            arguments.AddRange(["--history", historyDirectory]);
        }

        return [.. arguments];
    }

    /// <summary>Runs the harness; returns the number of findings (0 when it passed).</summary>
    public static int Run(string repo, string? historyDirectory, bool record, TextWriter output, Func<string, string?> environment)
    {
        var results = Path.Combine(repo, "artifacts", "frame-bench", "results.json");
        Directory.CreateDirectory(Path.GetDirectoryName(results)!);
        foreach (var stale in new[] { results, Path.ChangeExtension(results, ".md") })
        {
            if (File.Exists(stale))
            {
                File.Delete(stale);
            }
        }

        foreach (var (name, value) in Environment)
        {
            System.Environment.SetEnvironmentVariable(name, value);
        }

        var commit = environment("GITHUB_SHA") ?? Proc.Head(repo);
        var load = environment("DOTNETGE_FRAME_BENCH_LOAD") ?? (environment("GITHUB_ACTIONS") == "true" ? "a CI runner: " + (environment("RUNNER_NAME") ?? "unnamed") : "not stated");
        var arguments = Arguments(repo, results, historyDirectory, record, commit, load);
        var exit = Proc.Dotnet(repo, output, ["run", "--project", Host, "--configuration", "Release", "--", .. arguments]);

        if (exit == 0 && !record && !File.Exists(results))
        {
            output.WriteLine(new Diagnostic("DNGE0424", "The frame-time harness wrote no results.json."));
            return 1;
        }

        switch (exit)
        {
            case 0:
                output.WriteLine(record ? "Frame-bench baseline recorded in eng/frame-baseline.json." : "Frame-bench passed.");
                return 0;
            case RegressionExit:
                output.WriteLine(new Diagnostic("DNGE0425", "A median frame time is over the stored result of the same machine by more than eng/frame-bench.json's percentage. An alert, not a merge gate (ADR 0027); the lines above name the scenes."));
                return 1;
            case FailedExit:
                output.WriteLine(new Diagnostic("DNGE0424", "The frame-time harness failed: a warm frame allocated over its budget in eng/frame-bench.json, a scene or count is missing, or an adapter is a software one. The lines above name them."));
                return 1;
            default:
                output.WriteLine(new Diagnostic("DNGE0424", $"The frame-time harness exited {exit} before judging the run."));
                return 1;
        }
    }
}
