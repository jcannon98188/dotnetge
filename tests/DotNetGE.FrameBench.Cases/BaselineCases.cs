using System;
using System.Linq;
using DotNetGE.Testing.Cases;

namespace DotNetGE.FrameBench.Cases;

/// <summary>
/// The stored files: <c>eng/frame-bench.json</c> (thresholds, each with its reason) and <c>eng/frame-baseline.json</c> (a full run with the hardware it was taken on). The baseline is evidence only if it is
/// complete, taken in a Release build, repeated enough to put a number on its noise, within the allocation budgets it is stored beside, and says what it did not measure.
/// </summary>
public static class BaselineCases
{
    [Case]
    public static void The_thresholds_file_gives_a_reason_for_every_threshold()
    {
        var config = BenchRepo.LoadConfig();

        Assert.True(config.MaxMedianSpreadPercent > 0, "a noise threshold");
        Assert.True(config.RegressionPercent > 0, "a regression threshold");
        Assert.True(config.DefaultAllocationBytesPerFrame >= 0, "the default allocation budget");
        foreach (var budget in config.Budgets)
        {
            Assert.NotNull(BenchScenes.Find(budget.Scene), $"the budget for '{budget.Scene}' names a scene");
            Assert.True(budget.Backend.Length == 0 || budget.Backend is "cpu" or "Vulkan" or "D3D12", $"the budget for {budget.Scene} names a Backend the harness has: '{budget.Backend}'");
        }
    }

    /// <summary>Every scene at all three counts on every Backend the baseline's hardware lists, none missing.</summary>
    [Case]
    public static void The_baseline_has_every_scene_at_every_count()
    {
        var baseline = BenchRepo.LoadBaseline();

        Assert.Equal(BenchReport.CurrentSchema, baseline.Schema, "the layout version");
        Assert.True(baseline.Hardware.Gpus.Count > 0, "the baseline was taken on at least one GPU");
        var missing = BenchRunner.Missing(baseline);
        Assert.True(missing.Count == 0, "the baseline lacks: " + string.Join(", ", missing));
    }

    /// <summary>A number without its machine is not evidence: the CPU, the OS and runtime, and each GPU's adapter, kind and driver are in the file, and the adapters are not software rasterisers.</summary>
    [Case]
    public static void The_baseline_names_the_hardware_it_was_taken_on()
    {
        var hardware = BenchRepo.LoadBaseline().Hardware;

        Assert.False(string.IsNullOrWhiteSpace(hardware.Cpu), "the CPU");
        Assert.True(hardware.LogicalProcessors > 0, "its logical processors");
        Assert.False(string.IsNullOrWhiteSpace(hardware.Os), "the OS");
        Assert.False(string.IsNullOrWhiteSpace(hardware.Runtime), "the runtime");
        foreach (var gpu in hardware.Gpus)
        {
            Assert.False(string.IsNullOrWhiteSpace(gpu.Adapter), $"the {gpu.Backend} adapter");
            Assert.False(string.IsNullOrWhiteSpace(gpu.Driver) || gpu.Driver == "unknown", $"the driver of {gpu.Adapter}");
            Assert.NotEqual("Software", gpu.Kind, $"{gpu.Adapter} is a real GPU: frame times on a rasteriser say nothing about one");
        }

        Assert.Equal(0, BenchRunner.SoftwareAdapters(BenchRepo.LoadBaseline()).Count, "software adapters in the baseline");
    }

    /// <summary>The baseline is a Release run, repeated enough to have a spread, with every count's repeats stored, and the load the machine was under is recorded.</summary>
    [Case]
    public static void The_baseline_is_a_repeated_release_run_with_its_noise()
    {
        var baseline = BenchRepo.LoadBaseline();

        Assert.Equal("Release", baseline.Configuration, "a Debug build's frame times are not comparable");
        Assert.True(baseline.Settings.Repeats >= 3, "at least three repeats, or there is no spread to quote");
        Assert.True(baseline.Settings.Frames >= 100, "enough frames for a 99th percentile");
        Assert.False(string.IsNullOrWhiteSpace(baseline.Load), "the load on the machine is recorded");
        foreach (var count in baseline.Scenes.SelectMany(s => s.Counts))
        {
            Assert.Equal(baseline.Settings.Repeats, count.Repeats.Count, $"repeats stored for {count.Count}");
            Assert.True(count.MedianMs > 0 && count.P95Ms >= count.MedianMs && count.P99Ms >= count.P95Ms && count.MaxMs >= count.P99Ms, $"{count.Count}: median <= p95 <= p99 <= max");
            Assert.True(count.MedianSpreadPercent >= 0, $"{count.Count}: the median's spread is recorded");
            Assert.False(string.IsNullOrEmpty(count.StateHash), $"{count.Count}: the state hash");
        }
    }

    /// <summary>The stored baseline obeys the budgets stored beside it: a warm frame in the baseline that allocated more than its budget would mean the budget was loosened without a reason, or the baseline is stale.</summary>
    [Case]
    public static void The_baseline_is_inside_the_allocation_budgets()
    {
        var findings = BenchRunner.AllocationFindings(BenchRepo.LoadBaseline(), BenchRepo.LoadConfig());

        Assert.True(findings.Count == 0, "the baseline breaks its budgets: " + string.Join("; ", findings));
    }

    /// <summary>What the baseline could not measure is stored with it: another OS, arm64 and the browser appear with a reason.</summary>
    [Case]
    public static void The_baseline_lists_what_it_did_not_measure()
    {
        var unmeasured = BenchRepo.LoadBaseline().Unmeasured;
        var targets = unmeasured.Select(u => u.Target).ToArray();

        Assert.True(targets.Contains("linux-x64") || targets.Contains("windows-x64"), "another OS");
        Assert.True(targets.Contains("linux-arm64"), "arm64 Linux");
        Assert.True(targets.Contains("browser-wasm"), "the browser");
        Assert.True(unmeasured.All(u => !string.IsNullOrWhiteSpace(u.Reason)), "each has a reason");
    }
}
