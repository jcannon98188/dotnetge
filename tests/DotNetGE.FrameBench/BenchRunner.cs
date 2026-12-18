using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;

namespace DotNetGE.FrameBench;

/// <summary>What to run: which scenes on which Backends, and how long.</summary>
/// <param name="Settings">Warm-up frames, timed frames and repeats.</param>
/// <param name="Scenes">The scene names to run, or null for all of them.</param>
/// <param name="Backends">The Backends to run the GPU scenes on, or null for every Backend the machine has an adapter for.</param>
/// <param name="Commit">The commit to record in the report.</param>
/// <param name="Load">What else was running on the machine, to record in the report.</param>
/// <param name="Log">Receives one line as each scene and count finishes; null to stay quiet.</param>
public sealed record BenchRequest(
    BenchSettings Settings,
    IReadOnlyList<string>? Scenes = null,
    IReadOnlyList<BenchBackend>? Backends = null,
    string Commit = "",
    string Load = "",
    Action<string>? Log = null);

/// <summary>Runs the scenes and combines the repeats into a <see cref="BenchReport"/>.</summary>
public static class BenchRunner
{
    /// <summary>The settings of a full run: long enough for a 99th percentile to mean something (300 frames is three frames above it), repeated enough to put a number on the noise.</summary>
    public static BenchSettings FullSettings { get; } = new(WarmupFrames: 60, WarmupMilliseconds: 500, Frames: 300, Repeats: 5);

    /// <summary>Measures every requested scene at each of its counts.</summary>
    public static BenchReport Run(BenchRequest request)
    {
        var scenes = request.Scenes is null ? BenchScenes.All : [.. request.Scenes.Select(n => BenchScenes.Find(n) ?? throw new ArgumentException($"There is no scene named {n}. The scenes are: {string.Join(", ", BenchScenes.Names)}."))];
        var results = new List<SceneResult>();
        var gpus = new List<GpuIdentity>();
        var unmeasured = new List<Unmeasured>();

        foreach (var scene in scenes.Where(s => !s.NeedsGpu))
        {
            results.Add(MeasureScene(scene, null, "cpu", HardwareIdentity.CpuName(), request));
        }

        if (scenes.Any(s => s.NeedsGpu))
        {
            var backends = request.Backends ?? [.. Enum.GetValues<BenchBackend>().Where(GpuContext.HasAdapter)];
            foreach (var kind in Enum.GetValues<BenchBackend>())
            {
                if (!backends.Contains(kind))
                {
                    unmeasured.Add(new Unmeasured($"gpu-{kind.ToString().ToLowerInvariant()}", GpuContext.HasAdapter(kind) ? "Not requested for this run." : "The machine lists no adapter this Backend can use."));
                }
            }

            foreach (var kind in backends)
            {
                using var gpu = GpuContext.Open(kind);
                gpus.Add(gpu.Identity);
                foreach (var scene in scenes.Where(s => s.NeedsGpu))
                {
                    results.Add(MeasureScene(scene, gpu, kind.ToString(), gpu.Adapter.Name, request));
                }
            }
        }

        unmeasured.AddRange(UnmeasuredTargets());
        return new BenchReport(
            BenchReport.CurrentSchema,
            request.Commit,
            DateTime.UtcNow.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
#if DEBUG
            "Debug",
#else
            "Release",
#endif
            request.Load,
            HardwareIdentity.Current(gpus),
            request.Settings,
            results,
            unmeasured);
    }

    /// <summary>Measures one scene at <paramref name="count"/>: <see cref="BenchSettings.Repeats"/> windows of <see cref="BenchSettings.Frames"/> frames, each on a freshly built scene.</summary>
    public static CountResult MeasureCount(BenchScene scene, GpuContext? gpu, int count, BenchSettings settings)
    {
        var repeats = new List<RepeatResult>();
        for (var r = 0; r < settings.Repeats; r++)
        {
            repeats.Add(MeasureOnce(scene, gpu, count, settings));
        }

        return Combine(count, repeats);
    }

    /// <summary>One window of frames of a freshly built scene.</summary>
    public static RepeatResult MeasureOnce(BenchScene scene, GpuContext? gpu, int count, BenchSettings settings)
    {
        using var built = scene.Build(gpu, count);
        var measurement = FrameMeter.Measure(built.Frame, settings.WarmupFrames, settings.Frames, settings.WarmupMilliseconds);
        var stats = FrameStats.Of(measurement.FrameMilliseconds);
        return new RepeatResult(
            stats.MedianMs,
            stats.P95Ms,
            stats.P99Ms,
            stats.MaxMs,
            stats.MeanMs,
            measurement.MeanAllocatedBytes(),
            measurement.MaxAllocatedBytes(),
            measurement.Gen0Collections,
            measurement.Gen1Collections,
            measurement.Gen2Collections,
            built.Processed,
            built.StateHash().ToString("x16", CultureInfo.InvariantCulture));
    }

    /// <summary>Combines the repeats of one count: medians of the figures that are medians, the worst of the maxima and the collections, and the spread between the repeats as the noise.</summary>
    public static CountResult Combine(int count, IReadOnlyList<RepeatResult> repeats)
    {
        var medians = repeats.Select(r => r.MedianMs).ToArray();
        var p99s = repeats.Select(r => r.P99Ms).ToArray();
        return new CountResult(
            count,
            repeats[^1].Processed,
            MedianOf(medians),
            MedianOf(repeats.Select(r => r.P95Ms).ToArray()),
            MedianOf(p99s),
            repeats.Max(r => r.MaxMs),
            MedianOf(repeats.Select(r => r.AllocatedBytesPerFrame).ToArray()),
            repeats.Max(r => r.MaxAllocatedBytesInAFrame),
            repeats.Max(r => r.Gen0Collections),
            repeats.Max(r => r.Gen1Collections),
            repeats.Max(r => r.Gen2Collections),
            Spread.Percent(medians),
            Spread.Percent(p99s),
            repeats[^1].StateHash,
            repeats);
    }

    /// <summary>The platforms and hosts this run could not measure, each with the reason. A baseline taken on Windows says nothing about Linux, arm64 or a browser, and says so.</summary>
    public static IReadOnlyList<Unmeasured> UnmeasuredTargets()
    {
        var here = Platform();
        var list = new List<Unmeasured>();
        foreach (var target in new[] { "windows-x64", "windows-arm64", "linux-x64", "linux-arm64", "macos-arm64" })
        {
            if (target != here)
            {
                list.Add(new Unmeasured(target, $"This run was on {here}; a frame time belongs to the machine that produced it, and no run of this harness has been made on {target}."));
            }
        }

        list.Add(new Unmeasured("gpu-time", "A frame's time here is the CPU's wall time for the whole frame, including any wait the Backend does for the GPU; the GPU's own time for the passes is not read (no timestamp queries), so a scene that is GPU-bound shows as a long frame and not as a long pass."));
        list.Add(new Unmeasured("present", "The scenes draw into an offscreen target and never present, so the time a swapchain, a compositor or a vertical sync adds to a real window's frame is not in any number."));
        list.Add(new Unmeasured("browser-wasm", "The browser hosts run the portable Cases only: the harness has no WebGPU frame-time path, and a browser's frame pacing (requestAnimationFrame, a background tab) is not the engine's."));
        list.Add(new Unmeasured("nativeaot", "The harness runs on CoreCLR (it compiles WGSL at run time, which is build tooling); NativeAOT CPU timings of the ECS and Physics 2D scenes are not measured."));
        list.Add(new Unmeasured("mono-wasm", "The ECS and Physics 2D scenes run in the browser's Mono runtime in the portable Cases but are not timed there."));
        return list;
    }

    /// <summary>The runtime platform as "windows-x64", "linux-arm64" and so on.</summary>
    public static string Platform()
    {
        var os = RuntimeInformation.IsOSPlatform(OSPlatform.Windows) ? "windows"
            : RuntimeInformation.IsOSPlatform(OSPlatform.Linux) ? "linux"
            : RuntimeInformation.IsOSPlatform(OSPlatform.OSX) ? "macos"
            : "other";
        return os + "-" + RuntimeInformation.OSArchitecture.ToString().ToLowerInvariant();
    }

    /// <summary>The frames that allocated more than the budget of their scene. A frame that allocates on the hot path is a failure here, not a number in a table.</summary>
    public static IReadOnlyList<BenchFinding> AllocationFindings(BenchReport report, BenchConfig config) =>
        [.. report.Scenes.SelectMany(scene => AllocationFindings(scene, config))];

    /// <summary>The counts of one scene whose warm frames allocated more than the scene's budget.</summary>
    public static IReadOnlyList<BenchFinding> AllocationFindings(SceneResult scene, BenchConfig config)
    {
        var findings = new List<BenchFinding>();
        foreach (var count in scene.Counts)
        {
            var (budget, reason) = config.BudgetFor(scene.Scene, scene.Backend, count.Count);
            if (count.MaxAllocatedBytesInAFrame > budget)
            {
                findings.Add(new BenchFinding(
                    scene.Scene,
                    scene.Backend,
                    count.Count,
                    $"a warm frame allocated {count.MaxAllocatedBytesInAFrame} bytes (mean {count.AllocatedBytesPerFrame:0.#}), over the budget of {budget} ({reason})"));
            }
        }

        return findings;
    }

    /// <summary>The results whose repeats disagreed by more than the configured spread: reported as noisy, because a number that moves that much between identical runs cannot show a regression.</summary>
    public static IReadOnlyList<BenchFinding> NoisyResults(BenchReport report, BenchConfig config) =>
        [.. report.Scenes.SelectMany(s => s.Counts.Where(c => c.MedianSpreadPercent > config.MaxMedianSpreadPercent).Select(c =>
            new BenchFinding(s.Scene, s.Backend, c.Count, $"the median frame time moved {c.MedianSpreadPercent:0.#} percent between {report.Settings.Repeats} identical runs, over {config.MaxMedianSpreadPercent:0.#}"))) ];

    /// <summary>The results on a software adapter, which measure a rasteriser, not a GPU.</summary>
    public static IReadOnlyList<BenchFinding> SoftwareAdapters(BenchReport report) =>
        [.. report.Hardware.Gpus.Where(g => string.Equals(g.Kind, "Software", StringComparison.OrdinalIgnoreCase))
            .Select(g => new BenchFinding("gpu", g.Backend, 0, $"the adapter is the software rasteriser {g.Adapter}, so its frame times say nothing about a GPU"))];

    /// <summary>The scenes and counts a complete report must have, as "scene/backend/count": every CPU scene, and every GPU scene on each Backend that was measured.</summary>
    public static IReadOnlyList<string> Missing(BenchReport report)
    {
        var backends = report.Hardware.Gpus.Select(g => g.Backend).Distinct().ToArray();
        var missing = new List<string>();
        foreach (var scene in BenchScenes.All)
        {
            foreach (var backend in scene.NeedsGpu ? backends : ["cpu"])
            {
                var result = report.Find(scene.Name, backend);
                foreach (var count in scene.Counts)
                {
                    if (result?.Counts.Any(c => c.Count == count) != true)
                    {
                        missing.Add($"{scene.Name}/{backend}/{count}");
                    }
                }
            }
        }

        if (backends.Length == 0 && BenchScenes.All.Any(s => s.NeedsGpu))
        {
            missing.Add("a GPU scene on any Backend");
        }

        return missing;
    }

    private static SceneResult MeasureScene(BenchScene scene, GpuContext? gpu, string backend, string adapter, BenchRequest request)
    {
        var counts = new List<CountResult>();
        foreach (var count in scene.Counts)
        {
            var result = MeasureCount(scene, gpu, count, request.Settings);
            counts.Add(result);
            request.Log?.Invoke(string.Create(
                CultureInfo.InvariantCulture,
                $"{scene.Name,-10} {backend,-6} {count,8}: median {result.MedianMs,8:0.000} ms  p95 {result.P95Ms,8:0.000}  p99 {result.P99Ms,8:0.000}  max {result.MaxMs,8:0.000}  alloc {result.AllocatedBytesPerFrame,10:0.#} B/frame  gc {result.Gen0Collections}/{result.Gen1Collections}/{result.Gen2Collections}  spread {result.MedianSpreadPercent:0.#}%"));
        }

        return new SceneResult(scene.Name, backend, adapter, counts);
    }

    private static double MedianOf(double[] values)
    {
        var sorted = (double[])values.Clone();
        Array.Sort(sorted);
        return FrameStats.Median(sorted);
    }
}
