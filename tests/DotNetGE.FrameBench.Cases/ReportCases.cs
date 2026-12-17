using System;
using System.Linq;
using DotNetGE.Testing.Cases;

namespace DotNetGE.FrameBench.Cases;

/// <summary>
/// Combining repeats and judging a report: the spread between repeats is the noise and is computed as specified, a frame that allocates on the hot path is a finding unless a budget with a reason allows it,
/// a threshold without a reason is refused, a result on a software adapter or on another machine is not passed off as a GPU result or compared, and what was not measured is listed.
/// </summary>
public static class ReportCases
{
    internal static readonly HardwareIdentity Machine = new(
        "Test CPU 3.0GHz",
        8,
        "Windows 11",
        "X64",
        ".NET 11",
        [new GpuIdentity("Vulkan", "Test GPU", "Discrete", "1.2.3")]);

    internal static readonly BenchConfig Config = new(
        "test",
        0,
        "nothing should allocate",
        [new AllocationBudget("sprites", "Vulkan", 2048, 0, "the Service's per-frame objects")],
        20,
        "20 percent",
        25,
        "25 percent");

    /// <summary>
    /// Repeats with medians 10, 11 and 12 ms: the median of medians is 11, the spread is (12 - 10) / 11 = 18.18 percent, the worst frame of any repeat is kept (not averaged away), as is the most collections
    /// and the largest single-frame allocation; the allocation figure is the median of the repeats' means.
    /// </summary>
    [Case]
    public static void Repeats_combine_into_a_median_a_spread_and_the_worst_of_the_extremes()
    {
        var combined = BenchRunner.Combine(1000, [Repeat(10, 20, 100, 1, 64), Repeat(12, 30, 300, 4, 512), Repeat(11, 25, 200, 2, 128)]);

        Assert.Near(11, combined.MedianMs, 1e-12, "median of the repeats' medians");
        Assert.Near((12.0 - 10.0) / 11 * 100, combined.MedianSpreadPercent, 1e-9, "spread of the medians: (12 - 10) / 11");
        Assert.Near(30, combined.MaxMs, 1e-12, "the slowest frame of any repeat");
        Assert.Equal(512, combined.MaxAllocatedBytesInAFrame, "the largest allocation of any frame of any repeat");
        Assert.Equal(4, combined.Gen0Collections, "the most collections any repeat saw");
        Assert.Near(200, combined.AllocatedBytesPerFrame, 1e-9, "median of the repeats' mean allocation");
        Assert.Equal(3, combined.Repeats.Count, "the repeats are kept");
    }

    /// <summary>A scene that allocates more than its budget in a warm frame is a finding naming the scene, the Backend, the count and the bytes: a failure, not a figure in a table.</summary>
    [Case]
    public static void A_frame_that_allocates_over_its_budget_is_a_finding()
    {
        var report = Report(Scene("ecs", "cpu", Count(10_000, allocatedBytes: 512)));

        var findings = BenchRunner.AllocationFindings(report, Config);

        Assert.Equal(1, findings.Count, "findings");
        Assert.Equal("ecs", findings[0].Scene, "scene");
        Assert.Equal(10_000, findings[0].Count, "count");
        Assert.True(findings[0].Message.Contains("512", StringComparison.Ordinal), "the message says how many bytes: " + findings[0].Message);
        Assert.True(findings[0].ToString().Contains("cpu", StringComparison.Ordinal), "and where");
    }

    /// <summary>A frame that allocates nothing is not a finding, and neither is one inside a budget that has a reason.</summary>
    [Case]
    public static void A_frame_inside_its_budget_is_not_a_finding()
    {
        var clean = Report(Scene("ecs", "cpu", Count(10_000, allocatedBytes: 0)));
        Assert.Equal(0, BenchRunner.AllocationFindings(clean, Config).Count, "a frame that does not allocate");

        var budgeted = Report(Scene("sprites", "Vulkan", Count(2_000, allocatedBytes: 2048)));
        Assert.Equal(0, BenchRunner.AllocationFindings(budgeted, Config).Count, "a frame at its budget");

        var over = Report(Scene("sprites", "Vulkan", Count(2_000, allocatedBytes: 2049)));
        Assert.Equal(1, BenchRunner.AllocationFindings(over, Config).Count, "a frame one byte over it");

        var otherBackend = Report(Scene("sprites", "D3D12", Count(2_000, allocatedBytes: 100)));
        Assert.Equal(1, BenchRunner.AllocationFindings(otherBackend, Config).Count, "a budget for one Backend does not cover another");
    }

    /// <summary>A budget with a per-entity part grows with the count: 100 bytes plus 2 for each entity is 300 at 100 entities and 2100 at 1000.</summary>
    [Case]
    public static void A_budget_can_grow_with_the_entity_count()
    {
        var config = Config with { Budgets = [new AllocationBudget("physics2d", "cpu", 100, 2, "the contact lists")] };

        var inside = Report(Scene("physics2d", "cpu", Count(100, allocatedBytes: 300), Count(1000, allocatedBytes: 2100)));
        Assert.Equal(0, BenchRunner.AllocationFindings(inside, config).Count, "at the budget");

        var over = Report(Scene("physics2d", "cpu", Count(100, allocatedBytes: 301), Count(1000, allocatedBytes: 2101)));
        Assert.Equal(2, BenchRunner.AllocationFindings(over, config).Count, "one byte over at each count");
    }

    /// <summary>A threshold nobody can justify is the first one to be loosened, so a configuration that gives no reason is refused and the error says which.</summary>
    [Case]
    public static void A_threshold_without_a_reason_is_refused()
    {
        var noReason = Config with { Budgets = [new AllocationBudget("ecs", "cpu", 1, 0, "  ")] };

        var error = Assert.Throws<InvalidOperationException>(() => BenchConfig.FromJson(noReason.ToJson()));
        Assert.True(error.Message.Contains("ecs", StringComparison.Ordinal), "the error names the budget: " + error.Message);

        var noNoiseReason = Config with { NoiseReason = string.Empty };
        var second = Assert.Throws<InvalidOperationException>(() => BenchConfig.FromJson(noNoiseReason.ToJson()));
        Assert.True(second.Message.Contains("noiseReason", StringComparison.Ordinal), "the error names the threshold: " + second.Message);

        Assert.Equal(Config.RegressionPercent, BenchConfig.FromJson(Config.ToJson()).RegressionPercent, "a configuration with reasons round-trips");
    }

    /// <summary>A result whose repeats disagree by more than the configured spread is reported as noisy, which is how a number that moves that much between identical runs is kept from passing as a measurement.</summary>
    [Case]
    public static void A_result_whose_repeats_disagree_is_reported_as_noisy()
    {
        var report = Report(Scene("ecs", "cpu", Count(1_000, spread: 5), Count(2_000, spread: 35)));

        var noisy = BenchRunner.NoisyResults(report, Config);

        Assert.Equal(1, noisy.Count, "noisy results");
        Assert.Equal(2_000, noisy[0].Count, "the noisy count");
    }

    /// <summary>A report with nothing in it lists every scene, Backend and count it lacks; a complete one lists none.</summary>
    [Case]
    public static void A_report_missing_a_scene_or_count_says_which()
    {
        var empty = Report();
        var missing = BenchRunner.Missing(empty);
        Assert.True(missing.Contains("ecs/cpu/10000"), "the first count of the ECS scene");
        Assert.True(missing.Contains("physics2d/cpu/4000"), "the last count of the physics scene");
        Assert.True(missing.Contains("sprites/Vulkan/2000"), "a GPU scene on the Backend the machine has");
        Assert.True(missing.Any(m => m.StartsWith("meshes/Vulkan/", StringComparison.Ordinal)), "every GPU scene");

        var scenes = BenchScenes.All.Select(s => Scene(s.Name, s.NeedsGpu ? "Vulkan" : "cpu", [.. s.Counts.Select(c => Count(c))])).ToArray();
        Assert.Equal(0, BenchRunner.Missing(Report(scenes)).Count, "a complete report");
    }

    /// <summary>A baseline from another adapter or driver is not comparable, so a different machine is not called a regression.</summary>
    [Case]
    public static void A_baseline_from_another_machine_is_not_compared()
    {
        var baseline = Report(Scene("ecs", "cpu", Count(1_000, medianMs: 1)));
        var sameMachine = Report(Scene("ecs", "cpu", Count(1_000, medianMs: 2)));
        Assert.True(BenchCompare.Comparable(baseline, sameMachine, out _), "the same machine is comparable");

        var otherGpu = sameMachine with { Hardware = Machine with { Gpus = [new GpuIdentity("Vulkan", "Other GPU", "Discrete", "1.2.3")] } };
        Assert.False(BenchCompare.Comparable(baseline, otherGpu, out var why), "another adapter");
        Assert.True(why.Contains("Other GPU", StringComparison.Ordinal), "the reason names it: " + why);

        var otherDriver = sameMachine with { Hardware = Machine with { Gpus = [new GpuIdentity("Vulkan", "Test GPU", "Discrete", "9.9.9")] } };
        Assert.False(BenchCompare.Comparable(baseline, otherDriver, out _), "another driver");

        var otherCpu = sameMachine with { Hardware = Machine with { Cpu = "Other CPU" } };
        Assert.False(BenchCompare.Comparable(baseline, otherCpu, out _), "another CPU");

        Assert.False(BenchCompare.Comparable(baseline, sameMachine with { Configuration = "Debug" }, out _), "a Debug run against a Release baseline");
    }

    /// <summary>A median 30 percent over the baseline's alerts at the 25 percent threshold; 10 percent over does not; and 30 percent over a baseline that itself varied by 40 percent does not either, because that is noise.</summary>
    [Case]
    public static void A_slowdown_over_the_threshold_and_the_baselines_own_noise_is_a_regression()
    {
        var baseline = Report(Scene("ecs", "cpu", Count(1_000, medianMs: 10, spread: 3)));

        Assert.Equal(1, BenchCompare.Regressions(baseline, Report(Scene("ecs", "cpu", Count(1_000, medianMs: 13))), Config).Count, "30 percent slower");
        Assert.Equal(0, BenchCompare.Regressions(baseline, Report(Scene("ecs", "cpu", Count(1_000, medianMs: 11))), Config).Count, "10 percent slower");
        Assert.Equal(0, BenchCompare.Regressions(baseline, Report(Scene("ecs", "cpu", Count(1_000, medianMs: 7))), Config).Count, "faster");

        var noisy = Report(Scene("ecs", "cpu", Count(1_000, medianMs: 10, spread: 40)));
        Assert.Equal(0, BenchCompare.Regressions(noisy, Report(Scene("ecs", "cpu", Count(1_000, medianMs: 13))), Config).Count, "30 percent slower than a baseline that moved 40 percent");
    }

    /// <summary>Anything this harness cannot measure is listed, not left out: the platforms it was not run on (except the one it is on), the browser, and the other runtimes.</summary>
    [Case]
    public static void What_cannot_be_measured_here_is_listed()
    {
        var targets = BenchRunner.UnmeasuredTargets().Select(u => u.Target).ToArray();

        Assert.True(targets.Contains("browser-wasm"), "the browser");
        Assert.True(targets.Contains("nativeaot"), "NativeAOT");
        var here = BenchRunner.Platform();
        foreach (var platform in new[] { "windows-x64", "windows-arm64", "linux-x64", "linux-arm64", "macos-arm64" })
        {
            Assert.Equal(platform != here, targets.Contains(platform), $"{platform} is listed unless it is the platform the run is on ({here})");
        }

        foreach (var entry in BenchRunner.UnmeasuredTargets())
        {
            Assert.False(string.IsNullOrWhiteSpace(entry.Reason), $"{entry.Target} gives a reason");
        }
    }

    /// <summary>A report survives a round trip through JSON with its hardware identity, its settings, every repeat and its list of what was not measured.</summary>
    [Case]
    public static void A_report_round_trips_through_json_with_its_hardware_identity()
    {
        var original = Report(Scene("ecs", "cpu", Count(1_000, medianMs: 3.25, spread: 4))) with { Commit = "abc123", Load = "other builds running" };

        var read = BenchReport.FromJson(original.ToJson());

        Assert.Equal("abc123", read.Commit, "commit");
        Assert.Equal("other builds running", read.Load, "load");
        Assert.Equal("Test CPU 3.0GHz", read.Hardware.Cpu, "CPU");
        Assert.Equal("Test GPU", read.Hardware.Gpus[0].Adapter, "adapter");
        Assert.Equal("1.2.3", read.Hardware.Gpus[0].Driver, "driver");
        Assert.Equal(original.Settings, read.Settings, "settings");
        Assert.Near(3.25, read.Scenes[0].Counts[0].MedianMs, 1e-12, "median");
        Assert.Equal(original.Scenes[0].Counts[0].Repeats.Count, read.Scenes[0].Counts[0].Repeats.Count, "repeats");
        Assert.Equal(original.Unmeasured.Count, read.Unmeasured.Count, "what was not measured");
    }

    /// <summary>The Markdown of a report names the adapter and driver and the CPU, has a row for every count with the median, p95, p99, max, allocation, collections and spread, and lists what was not measured.</summary>
    [Case]
    public static void The_results_page_names_the_hardware_and_lists_what_was_not_measured()
    {
        var markdown = BenchCompare.Markdown(Report(Scene("ecs", "cpu", Count(10_000, medianMs: 1.5, allocatedBytes: 0))));

        foreach (var expected in new[] { "Test GPU", "1.2.3", "Test CPU 3.0GHz", "### ecs (cpu", "10,000", "1.500", "Median ms", "p99 ms", "Alloc B/frame", "GC 0/1/2", "Median spread %", "### Not measured", "browser-wasm" })
        {
            Assert.True(markdown.Contains(expected, StringComparison.Ordinal), $"the page contains '{expected}'");
        }
    }

    /// <summary>A run on a software rasteriser is reported as one: its frame times say nothing about a GPU.</summary>
    [Case]
    public static void A_software_adapter_is_reported_as_not_a_gpu()
    {
        var software = Report() with { Hardware = Machine with { Gpus = [new GpuIdentity("Vulkan", "llvmpipe", "Software", "0.0")] } };

        Assert.Equal(1, BenchRunner.SoftwareAdapters(software).Count, "findings for a software adapter");
        Assert.Equal(0, BenchRunner.SoftwareAdapters(Report()).Count, "and none for a discrete one");
    }

    internal static BenchReport Report(params SceneResult[] scenes) => new(
        BenchReport.CurrentSchema,
        string.Empty,
        "2026-01-01",
        "Release",
        string.Empty,
        Machine,
        new BenchSettings(10, 0, 20, 3),
        scenes,
        BenchRunner.UnmeasuredTargets());

    internal static SceneResult Scene(string name, string backend, params CountResult[] counts) => new(name, backend, backend == "cpu" ? Machine.Cpu : "Test GPU", counts);

    internal static CountResult Count(int count, double medianMs = 1, double spread = 1, long allocatedBytes = 0) => new(
        count,
        count,
        medianMs,
        medianMs * 1.1,
        medianMs * 1.2,
        medianMs * 2,
        allocatedBytes,
        allocatedBytes,
        0,
        0,
        0,
        spread,
        spread,
        "0000000000000000",
        [Repeat(medianMs, medianMs * 2, allocatedBytes, 0, allocatedBytes)]);

    private static RepeatResult Repeat(double medianMs, double maxMs, double meanAllocatedBytes, int gen0, long maxAllocatedBytes) =>
        new(medianMs, medianMs * 1.1, medianMs * 1.2, maxMs, medianMs, meanAllocatedBytes, maxAllocatedBytes, gen0, 0, 0, 100, "0000000000000000");
}
