using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace DotNetGE.FrameBench;

/// <summary>Compares a run with the stored baseline, and renders a report as the Markdown of the results page.</summary>
public static class BenchCompare
{
    /// <summary>
    /// True when <paramref name="current"/> was taken on the machine the baseline was: the same CPU, the same OS and architecture, a GPU of each Backend of the same name, and the same configuration.
    /// A frame time compared across machines is not a regression or an improvement, only a different machine.
    /// </summary>
    public static bool Comparable(BenchReport baseline, BenchReport current, out string why)
    {
        if (baseline.Configuration != current.Configuration)
        {
            why = $"the baseline is a {baseline.Configuration} run and this one is {current.Configuration}";
            return false;
        }

        if (baseline.Hardware.Cpu != current.Hardware.Cpu || baseline.Hardware.Os != current.Hardware.Os || baseline.Hardware.Architecture != current.Hardware.Architecture)
        {
            why = $"the baseline was taken on {baseline.Hardware.Cpu} ({baseline.Hardware.Os}, {baseline.Hardware.Architecture}), this run is on {current.Hardware.Cpu} ({current.Hardware.Os}, {current.Hardware.Architecture})";
            return false;
        }

        foreach (var gpu in current.Hardware.Gpus)
        {
            var before = baseline.Hardware.Gpus.FirstOrDefault(g => g.Backend == gpu.Backend);
            if (before is not null && (before.Adapter != gpu.Adapter || before.Driver != gpu.Driver))
            {
                why = $"the {gpu.Backend} baseline was taken on {before.Adapter} driver {before.Driver}, this run is on {gpu.Adapter} driver {gpu.Driver}";
                return false;
            }
        }

        why = string.Empty;
        return true;
    }

    /// <summary>
    /// The results whose median frame time is more than <see cref="BenchConfig.RegressionPercent"/> above the baseline's, by more than the baseline's own spread (so noise is not called a regression), for scenes both runs have.
    /// Never a gate (ADR 0027): the nightly run alerts on these.
    /// </summary>
    public static IReadOnlyList<BenchFinding> Regressions(BenchReport baseline, BenchReport current, BenchConfig config)
    {
        var findings = new List<BenchFinding>();
        foreach (var scene in current.Scenes)
        {
            var before = baseline.Find(scene.Scene, scene.Backend);
            if (before is null)
            {
                continue;
            }

            foreach (var count in scene.Counts)
            {
                var old = before.Counts.FirstOrDefault(c => c.Count == count.Count);
                if (old is null || old.MedianMs <= 0)
                {
                    continue;
                }

                var change = (count.MedianMs - old.MedianMs) / old.MedianMs * 100;
                if (change > config.RegressionPercent && change > old.MedianSpreadPercent)
                {
                    findings.Add(new BenchFinding(scene.Scene, scene.Backend, count.Count, $"median frame time {count.MedianMs:0.000} ms is {change:0.#} percent over the baseline's {old.MedianMs:0.000} ms (alert at {config.RegressionPercent:0.#} percent and over the baseline's own {old.MedianSpreadPercent:0.#} percent spread)"));
                }
            }
        }

        return findings;
    }

    /// <summary>The Markdown tables of a report: one for each scene and Backend, one row for each count, then the hardware, the noise and what was not measured.</summary>
    public static string Markdown(BenchReport report)
    {
        var text = new StringBuilder();
        var inv = CultureInfo.InvariantCulture;
        text.AppendLine(inv, $"Recorded {report.RecordedOn}{(report.Commit.Length > 0 ? " at commit " + report.Commit : string.Empty)}, a {report.Configuration} build, {report.Settings.Repeats} repeats of {report.Settings.Frames} frames, each on a freshly built scene and after at least {report.Settings.WarmupFrames} warm-up frames and {report.Settings.WarmupMilliseconds} ms.");
        text.AppendLine();
        if (report.Load.Length > 0)
        {
            text.AppendLine(inv, $"Machine load: {report.Load}");
            text.AppendLine();
        }

        text.AppendLine("### Hardware");
        text.AppendLine();
        text.AppendLine(inv, $"- CPU: {report.Hardware.Cpu}, {report.Hardware.LogicalProcessors} logical processors");
        text.AppendLine(inv, $"- OS: {report.Hardware.Os} ({report.Hardware.Architecture}), {report.Hardware.Runtime}");
        foreach (var gpu in report.Hardware.Gpus)
        {
            text.AppendLine(inv, $"- GPU on {gpu.Backend}: {gpu.Adapter} ({gpu.Kind}), driver {gpu.Driver}");
        }

        text.AppendLine();
        foreach (var scene in report.Scenes)
        {
            text.AppendLine(inv, $"### {scene.Scene} ({scene.Backend}, {scene.Adapter})");
            text.AppendLine();
            text.AppendLine("| Entities | Processed | Median ms | p95 ms | p99 ms | Max ms | Alloc B/frame | Max alloc B | GC 0/1/2 | Median spread % | p99 spread % |");
            text.AppendLine("| ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | :---: | ---: | ---: |");
            foreach (var c in scene.Counts)
            {
                text.AppendLine(inv, $"| {c.Count:N0} | {c.Processed:N0} | {c.MedianMs:0.000} | {c.P95Ms:0.000} | {c.P99Ms:0.000} | {c.MaxMs:0.000} | {c.AllocatedBytesPerFrame:0.#} | {c.MaxAllocatedBytesInAFrame} | {c.Gen0Collections}/{c.Gen1Collections}/{c.Gen2Collections} | {c.MedianSpreadPercent:0.#} | {c.P99SpreadPercent:0.#} |");
            }

            text.AppendLine();
        }

        text.AppendLine("### Not measured");
        text.AppendLine();
        foreach (var u in report.Unmeasured)
        {
            text.AppendLine(inv, $"- {u.Target}: {u.Reason}");
        }

        return text.ToString();
    }
}
