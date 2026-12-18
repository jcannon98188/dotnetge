using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace DotNetGE.FrameBench;

/// <summary>An allocation budget for one scene, with the reason it is not zero: a warm frame may allocate at most <c>BytesPerFrame + BytesPerEntity * count</c> bytes.</summary>
/// <param name="Scene">The scene.</param>
/// <param name="Backend">The Backend the budget applies to ("cpu", "Vulkan" or "D3D12"), or empty for every Backend.</param>
/// <param name="BytesPerFrame">The allocation of a frame that does not depend on the entity count.</param>
/// <param name="BytesPerEntity">The allocation that grows with the entity count, in bytes for each entity.</param>
/// <param name="Reason">Why the engine allocates this much on the hot path, and what would remove it.</param>
public sealed record AllocationBudget(string Scene, string Backend, long BytesPerFrame, double BytesPerEntity, string Reason)
{
    /// <summary>The most a frame at <paramref name="count"/> may allocate.</summary>
    public long For(int count) => BytesPerFrame + (long)Math.Ceiling(BytesPerEntity * count);
}

/// <summary>The thresholds of the harness, read from <c>eng/frame-bench.json</c>. Every threshold carries its reason, as <c>eng/benchmarks.json</c> does.</summary>
/// <param name="Reason">Why the file exists and what it does not do (it never gates a merge: ADR 0027).</param>
/// <param name="DefaultAllocationBytesPerFrame">The most a frame of any scene may allocate once it is warm, unless a budget below says otherwise.</param>
/// <param name="DefaultAllocationReason">Why that default.</param>
/// <param name="Budgets">The scenes that are allowed to allocate, and how much.</param>
/// <param name="MaxMedianSpreadPercent">The repeat-to-repeat spread above which a result is reported as noisy.</param>
/// <param name="NoiseReason">Why that spread.</param>
/// <param name="RegressionPercent">How much slower than the stored baseline a median frame time may get before the nightly run alerts.</param>
/// <param name="RegressionReason">Why that percentage.</param>
public sealed record BenchConfig(
    string Reason,
    long DefaultAllocationBytesPerFrame,
    string DefaultAllocationReason,
    IReadOnlyList<AllocationBudget> Budgets,
    double MaxMedianSpreadPercent,
    string NoiseReason,
    double RegressionPercent,
    string RegressionReason)
{
    private static readonly JsonSerializerOptions s_options = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
        ReadCommentHandling = JsonCommentHandling.Skip,
    };

    /// <summary>The most a frame of <paramref name="scene"/> on <paramref name="backend"/> at <paramref name="count"/> may allocate, and the reason for the figure.</summary>
    public (long Bytes, string Reason) BudgetFor(string scene, string backend, int count)
    {
        var specific = Budgets.FirstOrDefault(b => b.Scene == scene && string.Equals(b.Backend, backend, StringComparison.Ordinal))
            ?? Budgets.FirstOrDefault(b => b.Scene == scene && b.Backend.Length == 0);
        return specific is null ? (DefaultAllocationBytesPerFrame, DefaultAllocationReason) : (specific.For(count), specific.Reason);
    }

    /// <summary>Reads the file; fails when a threshold has no reason, because a number nobody can justify is the first one to be loosened.</summary>
    public static BenchConfig FromJson(string json)
    {
        var config = JsonSerializer.Deserialize<BenchConfig>(json, s_options) ?? throw new InvalidOperationException("The frame-bench configuration is empty.");
        var missing = new List<string>();
        Need(config.Reason, "reason", missing);
        Need(config.DefaultAllocationReason, "defaultAllocationReason", missing);
        Need(config.NoiseReason, "noiseReason", missing);
        Need(config.RegressionReason, "regressionReason", missing);
        foreach (var budget in config.Budgets)
        {
            Need(budget.Reason, $"the budget for {budget.Scene} {budget.Backend}", missing);
        }

        if (missing.Count > 0)
        {
            throw new InvalidOperationException("The frame-bench configuration gives no reason for: " + string.Join(", ", missing) + ".");
        }

        return config;
    }

    /// <summary>The configuration as indented JSON.</summary>
    public string ToJson() => JsonSerializer.Serialize(this, s_options);

    private static void Need(string? reason, string what, List<string> missing)
    {
        if (string.IsNullOrWhiteSpace(reason))
        {
            missing.Add(what);
        }
    }
}
