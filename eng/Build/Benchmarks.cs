using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace DotNetGE.Build;

/// <summary>
/// The regression alert of the nightly wall-clock benchmarks (ADR 0027), read from <c>eng/benchmarks.json</c>: a scene alerts when its median time is more than
/// <see cref="RegressionPercent"/> percent over the median of its last <see cref="Window"/> stored medians, once at least <see cref="MinimumRuns"/> are stored.
/// Hosted runners are too noisy to gate a merge on wall-clock time, so this never blocks one: it runs nightly on the one self-hosted machine.
/// </summary>
public sealed record BenchmarkConfig(double RegressionPercent, int Window, int MinimumRuns, AllocationThreshold? Allocations = null)
{
    public const string RelativePath = "eng/benchmarks.json";

    /// <summary>The scenes a run must report: the wall-clock scenes ADR 0027 names that the engine can run today (the text layout ones need the Lato font from <c>oracles fetch font-lato-regular</c>).</summary>
    public static IReadOnlyList<string> RequiredScenes { get; } =
        ["ecs-iteration", "mixer", "physics2d-step", "gui-layout", "text-layout-short", "text-layout-paragraph", "text-layout-long"];

    public static BenchmarkConfig Parse(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            Reason(root, "");
            return new BenchmarkConfig(Number(root, "regressionPercent"), (int)Number(root, "window"), (int)Number(root, "minimumRuns"), root.TryGetProperty("allocations", out var allocations) ? AllocationThreshold.Parse(allocations) : null);
        }
        catch (JsonException e)
        {
            throw new FormatException($"{RelativePath} is not valid JSON: {e.Message}", e);
        }
    }

    public static BenchmarkConfig Load(string repo) => Parse(File.ReadAllText(Path.Combine(repo, RelativePath.Replace('/', Path.DirectorySeparatorChar))));

    internal static double Number(JsonElement root, string name, string section = "") =>
        root.ValueKind == JsonValueKind.Object && root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetDouble(out var number) && number > 0
            ? number
            : throw new FormatException($"{RelativePath}: '{section}{name}' must be a positive number.");

    internal static void Reason(JsonElement root, string section)
    {
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("reason", out var reason) || reason.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(reason.GetString()))
        {
            throw new FormatException($"{RelativePath}: a '{section}reason' recording why the threshold has this value is required.");
        }
    }
}

/// <summary>
/// The allocation alert of the scenes that report one (a run's allocated bytes are exact for fixed work, so the threshold is tighter than the time one): a scene named in
/// <see cref="Scenes"/> alerts when the bytes it allocates are more than <see cref="RegressionPercent"/> percent over the median of its last window of stored runs.
/// </summary>
public sealed record AllocationThreshold(double RegressionPercent, IReadOnlyList<string> Scenes)
{
    internal static AllocationThreshold Parse(JsonElement element)
    {
        BenchmarkConfig.Reason(element, "allocations.");
        var percent = BenchmarkConfig.Number(element, "regressionPercent", "allocations.");
        if (!element.TryGetProperty("scenes", out var list) || list.ValueKind != JsonValueKind.Array || list.GetArrayLength() == 0 || list.EnumerateArray().Any(s => s.ValueKind != JsonValueKind.String))
        {
            throw new FormatException($"{BenchmarkConfig.RelativePath}: 'allocations.scenes' must be a non-empty list of scene names.");
        }

        return new AllocationThreshold(percent, list.EnumerateArray().Select(s => s.GetString()!).ToArray());
    }
}

/// <summary>One night's medians: the commit, the UTC time, the median nanoseconds of each scene and, for the scenes that report it, the median bytes a run allocated.</summary>
public sealed record BenchmarkRun(string Commit, string When, IReadOnlyDictionary<string, double> MedianNanoseconds, IReadOnlyDictionary<string, double> MedianAllocatedBytes)
{
    /// <summary>A run of scenes that report time only.</summary>
    public BenchmarkRun(string commit, string when, IReadOnlyDictionary<string, double> medianNanoseconds)
        : this(commit, when, medianNanoseconds, new Dictionary<string, double>())
    {
    }

    /// <summary>Reads the JSON the benchmark runner (<c>tests/DotNetGE.Benchmarks</c>) writes.</summary>
    public static BenchmarkRun FromRunnerOutput(string json, string commit, DateTimeOffset when)
    {
        using var doc = JsonDocument.Parse(json);
        var results = doc.RootElement.GetProperty("results").EnumerateArray().ToArray();
        var medians = results.ToDictionary(r => r.GetProperty("name").GetString()!, r => r.GetProperty("medianNanoseconds").GetDouble(), StringComparer.Ordinal);
        var allocated = results.Where(r => r.TryGetProperty("allocatedBytes", out _)).ToDictionary(r => r.GetProperty("name").GetString()!, r => r.GetProperty("allocatedBytes").GetDouble(), StringComparer.Ordinal);
        return new BenchmarkRun(commit, when.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture), medians, allocated);
    }

    /// <summary>The scenes of <see cref="BenchmarkConfig.RequiredScenes"/> this run did not report.</summary>
    public IReadOnlyList<string> Missing() => BenchmarkConfig.RequiredScenes.Where(s => !MedianNanoseconds.ContainsKey(s)).ToArray();
}

/// <summary>The stored benchmark history: one JSON run per line, in time order, appended each night.</summary>
public static class BenchmarkHistory
{
    public const string FileName = "history.ndjson";

    /// <summary>One history line. The <c>allocations</c> member is written only for a run that has some, so a night of time-only scenes serialises as it always did.</summary>
    public static string Serialize(BenchmarkRun run)
    {
        var medians = run.MedianNanoseconds.OrderBy(m => m.Key, StringComparer.Ordinal).ToDictionary(m => m.Key, m => m.Value);
        if (run.MedianAllocatedBytes.Count == 0)
        {
            return JsonSerializer.Serialize(new { commit = run.Commit, when = run.When, medians });
        }

        var allocations = run.MedianAllocatedBytes.OrderBy(m => m.Key, StringComparer.Ordinal).ToDictionary(m => m.Key, m => m.Value);
        return JsonSerializer.Serialize(new { commit = run.Commit, when = run.When, medians, allocations });
    }

    public static IReadOnlyList<BenchmarkRun> Parse(string text) =>
        text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(line =>
        {
            using var doc = JsonDocument.Parse(line);
            var root = doc.RootElement;
            return new BenchmarkRun(
                root.GetProperty("commit").GetString()!,
                root.GetProperty("when").GetString()!,
                root.GetProperty("medians").EnumerateObject().ToDictionary(p => p.Name, p => p.Value.GetDouble(), StringComparer.Ordinal),
                root.TryGetProperty("allocations", out var allocations)
                    ? allocations.EnumerateObject().ToDictionary(p => p.Name, p => p.Value.GetDouble(), StringComparer.Ordinal)
                    : new Dictionary<string, double>());
        }).ToArray();

    /// <summary>The alerts for <paramref name="current"/> against <paramref name="history"/>: one for each scene over the threshold of the median of its last window.</summary>
    public static IReadOnlyList<Diagnostic> Compare(BenchmarkConfig config, IReadOnlyList<BenchmarkRun> history, BenchmarkRun current)
    {
        var alerts = new List<Diagnostic>();
        foreach (var (scene, now) in current.MedianNanoseconds.OrderBy(m => m.Key, StringComparer.Ordinal))
        {
            var past = history.Where(r => r.MedianNanoseconds.ContainsKey(scene)).Select(r => r.MedianNanoseconds[scene]).TakeLast(config.Window).ToArray();
            if (past.Length < config.MinimumRuns)
            {
                continue;
            }

            var baseline = Median(past);
            var percent = (now - baseline) / baseline * 100;
            if (percent > config.RegressionPercent)
            {
                alerts.Add(new Diagnostic("DNGE0422", string.Create(
                    CultureInfo.InvariantCulture,
                    $"Benchmark {scene} took {now:0} ns, {percent:0.#} percent over the median {baseline:0} ns of its last {past.Length} runs; the alert is at {config.RegressionPercent:0.#} percent ({BenchmarkConfig.RelativePath}, ADR 0027).")));
            }
        }

        if (config.Allocations is { } allocations)
        {
            foreach (var scene in allocations.Scenes.Order(StringComparer.Ordinal))
            {
                if (!current.MedianAllocatedBytes.TryGetValue(scene, out var now))
                {
                    continue;
                }

                var past = history.Where(r => r.MedianAllocatedBytes.ContainsKey(scene)).Select(r => r.MedianAllocatedBytes[scene]).TakeLast(config.Window).ToArray();
                if (past.Length < config.MinimumRuns)
                {
                    continue;
                }

                var baseline = Median(past);
                var percent = baseline > 0 ? (now - baseline) / baseline * 100 : (now > 0 ? double.PositiveInfinity : 0);
                if (percent > allocations.RegressionPercent)
                {
                    alerts.Add(new Diagnostic("DNGE0422", string.Create(
                        CultureInfo.InvariantCulture,
                        $"Benchmark {scene} allocated {now:0} bytes a run, {(double.IsInfinity(percent) ? "from nothing" : $"{percent:0.#} percent over")} the median {baseline:0} bytes of its last {past.Length} runs; the allocation alert is at {allocations.RegressionPercent:0.#} percent ({BenchmarkConfig.RelativePath}, ADR 0027).")));
                }
            }
        }

        return alerts;
    }

    private static double Median(double[] values)
    {
        var sorted = values.Order().ToArray();
        var middle = sorted.Length / 2;
        return sorted.Length % 2 == 1 ? sorted[middle] : (sorted[middle - 1] + sorted[middle]) / 2;
    }
}
