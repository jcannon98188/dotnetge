using System;
using System.Diagnostics;
using System.IO;
using System.Linq;

namespace DotNetGE.Build;

/// <summary>
/// The benchmarks lane (ADR 0027): runs <c>tests/DotNetGE.Benchmarks</c> in Release, checks that every required scene reported, compares each scene with the stored
/// history and alerts (fails) on a regression over the named percentage, then appends the night's medians to the history. With <c>--history &lt;directory&gt;</c> the
/// history file is <c>history.ndjson</c> in that directory (the workflow checks the orphan <c>benchmarks</c> branch out there); without it the lane only measures.
/// </summary>
public static class BenchmarksLane
{
    public const string Project = "tests/DotNetGE.Benchmarks";

    public static int Run(string repo, string? historyDirectory, TextWriter output, Func<string, string?> environment)
    {
        var results = Path.Combine(repo, "artifacts", "benchmarks", "results.json");
        Directory.CreateDirectory(Path.GetDirectoryName(results)!);
        if (File.Exists(results))
        {
            File.Delete(results);
        }

        if (BuildProgram.Dotnet(repo, output, "run", "--project", Project, "--configuration", "Release", "--", "--out", results) != 0 || !File.Exists(results))
        {
            output.WriteLine("The benchmark runner failed.");
            return 1;
        }

        var config = BenchmarkConfig.Load(repo);
        var run = BenchmarkRun.FromRunnerOutput(File.ReadAllText(results), environment("GITHUB_SHA") ?? Head(repo), DateTimeOffset.UtcNow);
        foreach (var scene in run.MedianNanoseconds.OrderBy(m => m.Key, StringComparer.Ordinal))
        {
            output.WriteLine($"  {scene.Key}: {scene.Value:0} ns");
        }

        var findings = run.Missing().Select(s => new Diagnostic("DNGE0423", $"The benchmark runner reported no scene named {s}; every scene of the ADR 0027 list must run every night.")).ToList();
        if (historyDirectory is not null)
        {
            var history = Path.Combine(historyDirectory, BenchmarkHistory.FileName);
            var previous = File.Exists(history) ? BenchmarkHistory.Parse(File.ReadAllText(history)) : [];
            findings.AddRange(BenchmarkHistory.Compare(config, previous, run));
            Directory.CreateDirectory(historyDirectory);
            File.AppendAllText(history, BenchmarkHistory.Serialize(run) + "\n");
            output.WriteLine($"Appended this run to {history} ({previous.Count + 1} runs).");
        }
        else
        {
            output.WriteLine("No --history directory: measured only, nothing compared or stored.");
        }

        foreach (var finding in findings)
        {
            output.WriteLine(finding);
        }

        output.WriteLine(findings.Count == 0 ? "Benchmarks passed." : $"Benchmarks alert: {findings.Count} finding(s).");
        return findings.Count;
    }

    private static string Head(string repo)
    {
        try
        {
            var psi = new ProcessStartInfo("git", "rev-parse HEAD") { WorkingDirectory = repo, UseShellExecute = false, RedirectStandardOutput = true };
            using var process = Process.Start(psi)!;
            var text = process.StandardOutput.ReadToEnd().Trim();
            process.WaitForExit();
            return process.ExitCode == 0 && text.Length > 0 ? text : "unknown";
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return "unknown";
        }
    }
}
