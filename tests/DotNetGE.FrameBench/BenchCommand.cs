using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace DotNetGE.FrameBench;

/// <summary>
/// The <c>bench</c> command of the Cases host: measures the scenes and writes the report. Usage:
/// <c>bench [--out FILE] [--markdown FILE] [--config FILE [--baseline FILE] [--history DIR]] [--scenes a,b] [--backends vulkan,d3d12] [--frames N] [--warmup N] [--warmup-ms N] [--repeats N] [--commit SHA] [--load TEXT] [--quick]</c>.
/// <c>--quick</c> takes a short run (a few frames and repeats) that shows the harness works and measures nothing worth storing. With <c>--config</c> the run is judged (<see cref="BenchJudge"/>) and the exit
/// code says how: 0, <see cref="FailedExitCode"/> for a failure (allocation over budget, a missing result, a software adapter), <see cref="RegressionExitCode"/> for an alert only. <c>--history</c> appends the run to
/// <see cref="HistoryFileName"/> in that directory and compares with the earlier runs there.
/// </summary>
public static class BenchCommand
{
    /// <summary>Runs the command; returns the process exit code (0 when the report was written, 2 on a usage error).</summary>
    public static int Run(IReadOnlyList<string> args, TextWriter output)
    {
        string? json = null;
        string? markdown = null;
        string? commit = null;
        string? configPath = null;
        string? baselinePath = null;
        string? historyDirectory = null;
        string load = string.Empty;
        string[]? scenes = null;
        BenchBackend[]? backends = null;
        var settings = BenchRunner.FullSettings;
        try
        {
            for (var i = 0; i < args.Count; i++)
            {
                switch (args[i])
                {
                    case "--config": configPath = Next(args, ref i); break;
                    case "--baseline": baselinePath = Next(args, ref i); break;
                    case "--history": historyDirectory = Next(args, ref i); break;
                    case "--out": json = Next(args, ref i); break;
                    case "--markdown": markdown = Next(args, ref i); break;
                    case "--commit": commit = Next(args, ref i); break;
                    case "--load": load = Next(args, ref i); break;
                    case "--scenes": scenes = Next(args, ref i).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries); break;
                    case "--backends": backends = [.. Next(args, ref i).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(ParseBackend)]; break;
                    case "--frames": settings = settings with { Frames = Positive(Next(args, ref i), "--frames") }; break;
                    case "--warmup": settings = settings with { WarmupFrames = Positive(Next(args, ref i), "--warmup") }; break;
                    case "--repeats": settings = settings with { Repeats = Positive(Next(args, ref i), "--repeats") }; break;
                    case "--warmup-ms": settings = settings with { WarmupMilliseconds = Positive(Next(args, ref i), "--warmup-ms") }; break;
                    case "--quick": settings = new BenchSettings(WarmupFrames: 10, WarmupMilliseconds: 0, Frames: 30, Repeats: 2); break;
                    default: throw new ArgumentException($"Unknown argument {args[i]}.");
                }
            }
        }
        catch (ArgumentException e)
        {
            output.WriteLine($"error: {e.Message}");
            output.WriteLine("usage: bench [--out FILE] [--markdown FILE] [--config FILE [--baseline FILE] [--history DIR]] [--scenes a,b] [--backends vulkan,d3d12] [--frames N] [--warmup N] [--warmup-ms N] [--repeats N] [--commit SHA] [--load TEXT] [--quick]");
            return 2;
        }

        output.WriteLine($"Frame-time harness: {settings.Repeats} repeats of {settings.Frames} frames after at least {settings.WarmupFrames} warm-up frames and {settings.WarmupMilliseconds} ms; scenes: {string.Join(", ", scenes ?? BenchScenes.Names.ToArray())}.");
        foreach (var kind in backends ?? Enum.GetValues<BenchBackend>())
        {
            if (GpuContext.HasAdapter(kind))
            {
                // The Hardware Lane reads "Image adapter: NAME (Kind)." to learn what a host ran on.
                output.WriteLine($"{(kind == BenchBackend.Vulkan ? "Image" : "Direct3D 12 image")} adapter: {GpuContext.Describe(kind)}.");
            }
        }

        output.Flush();
        var report = BenchRunner.Run(new BenchRequest(settings, scenes, backends, commit ?? string.Empty, load, line =>
        {
            output.WriteLine(line);
            output.Flush();
        }));

        if (json is not null)
        {
            Write(json, report.ToJson() + "\n");
            output.WriteLine($"Wrote {json}.");
        }

        if (markdown is not null)
        {
            Write(markdown, BenchCompare.Markdown(report));
            output.WriteLine($"Wrote {markdown}.");
        }

        foreach (var u in report.Unmeasured)
        {
            output.WriteLine($"Not measured: {u.Target}: {u.Reason}");
        }

        return configPath is null ? 0 : Judge(report, configPath, baselinePath, historyDirectory, output);
    }

    /// <summary>Exit code of a run with findings that do not depend on the machine's mood: a warm frame over its allocation budget, a missing result, a software adapter.</summary>
    public const int FailedExitCode = 1;

    /// <summary>Exit code of a run whose only findings are frame times over a stored result of the same machine: an alert, never a merge gate.</summary>
    public const int RegressionExitCode = 3;

    private static int Judge(BenchReport report, string configPath, string? baselinePath, string? historyDirectory, TextWriter output)
    {
        var config = BenchConfig.FromJson(File.ReadAllText(configPath));
        var baseline = baselinePath is not null && File.Exists(baselinePath) ? BenchReport.FromJson(File.ReadAllText(baselinePath)) : null;
        var historyFile = historyDirectory is null ? null : Path.Combine(historyDirectory, HistoryFileName);
        var history = historyFile is not null && File.Exists(historyFile) ? BenchReport.ParseHistory(File.ReadAllText(historyFile)) : [];
        var verdict = BenchJudge.Judge(report, config, baseline, history);

        foreach (var note in verdict.Notes)
        {
            output.WriteLine(note);
        }

        foreach (var warning in verdict.Warnings)
        {
            output.WriteLine($"Noisy: {warning}");
        }

        foreach (var regression in verdict.Regressions)
        {
            output.WriteLine($"Regression: {regression}");
        }

        foreach (var failure in verdict.Failures)
        {
            output.WriteLine($"Failure: {failure}");
        }

        if (historyFile is not null)
        {
            Directory.CreateDirectory(historyDirectory!);
            File.AppendAllText(historyFile, report.ToJsonLine() + "\n");
            output.WriteLine($"Appended this run to {historyFile} ({history.Count + 1} runs).");
        }

        output.WriteLine($"Frame-time harness: {verdict.Failures.Count} failure(s), {verdict.Regressions.Count} regression alert(s), {verdict.Warnings.Count} noisy result(s).");
        return verdict.Failures.Count > 0 ? FailedExitCode : verdict.Regressions.Count > 0 ? RegressionExitCode : 0;
    }

    /// <summary>The name of the history file in the history directory: one report on each line.</summary>
    public const string HistoryFileName = "frame-history.ndjson";

    private static string Next(IReadOnlyList<string> args, ref int i) =>
        i + 1 < args.Count ? args[++i] : throw new ArgumentException($"{args[i]} needs a value.");

    private static int Positive(string text, string name) =>
        int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var value) && value > 0 ? value : throw new ArgumentException($"{name} needs a positive whole number, not '{text}'.");

    private static BenchBackend ParseBackend(string text) =>
        Enum.TryParse<BenchBackend>(text, ignoreCase: true, out var kind) ? kind : throw new ArgumentException($"There is no Backend named {text}; use vulkan or d3d12.");

    private static void Write(string path, string text)
    {
        var full = Path.GetFullPath(path);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllText(full, text);
    }
}
