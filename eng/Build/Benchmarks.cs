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
public sealed record BenchmarkConfig(double RegressionPercent, int Window, int MinimumRuns)
{
    public const string RelativePath = "eng/benchmarks.json";

    /// <summary>The scenes a run must report: the wall-clock scenes ADR 0027 names that the engine can run today (text layout joins when the Text package has a public layout API).</summary>
    public static IReadOnlyList<string> RequiredScenes { get; } = ["ecs-iteration", "mixer", "physics2d-step", "gui-layout"];

    public static BenchmarkConfig Parse(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (!root.TryGetProperty("reason", out var reason) || reason.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(reason.GetString()))
            {
                throw new FormatException($"{RelativePath}: a 'reason' recording why the threshold has this value is required.");
            }

            return new BenchmarkConfig(Number(root, "regressionPercent"), (int)Number(root, "window"), (int)Number(root, "minimumRuns"));
        }
        catch (JsonException e)
        {
            throw new FormatException($"{RelativePath} is not valid JSON: {e.Message}", e);
        }
    }

    public static BenchmarkConfig Load(string repo) => Parse(File.ReadAllText(Path.Combine(repo, RelativePath.Replace('/', Path.DirectorySeparatorChar))));

    private static double Number(JsonElement root, string name) =>
        root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetDouble(out var number) && number > 0
            ? number
            : throw new FormatException($"{RelativePath}: '{name}' must be a positive number.");
}

/// <summary>One night's medians: the commit, the UTC time and the median nanoseconds of each scene.</summary>
public sealed record BenchmarkRun(string Commit, string When, IReadOnlyDictionary<string, double> MedianNanoseconds)
{
    /// <summary>Reads the JSON the benchmark runner (<c>tests/DotNetGE.Benchmarks</c>) writes.</summary>
    public static BenchmarkRun FromRunnerOutput(string json, string commit, DateTimeOffset when)
    {
        using var doc = JsonDocument.Parse(json);
        var medians = doc.RootElement.GetProperty("results").EnumerateArray()
            .ToDictionary(r => r.GetProperty("name").GetString()!, r => r.GetProperty("medianNanoseconds").GetDouble(), StringComparer.Ordinal);
        return new BenchmarkRun(commit, when.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture), medians);
    }

    /// <summary>The scenes of <see cref="BenchmarkConfig.RequiredScenes"/> this run did not report.</summary>
    public IReadOnlyList<string> Missing() => BenchmarkConfig.RequiredScenes.Where(s => !MedianNanoseconds.ContainsKey(s)).ToArray();
}

/// <summary>The stored benchmark history: one JSON run per line, in time order, appended each night.</summary>
public static class BenchmarkHistory
{
    public const string FileName = "history.ndjson";

    public static string Serialize(BenchmarkRun run) =>
        JsonSerializer.Serialize(new { commit = run.Commit, when = run.When, medians = run.MedianNanoseconds.OrderBy(m => m.Key, StringComparer.Ordinal).ToDictionary(m => m.Key, m => m.Value) });

    public static IReadOnlyList<BenchmarkRun> Parse(string text) =>
        text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(line =>
        {
            using var doc = JsonDocument.Parse(line);
            var root = doc.RootElement;
            return new BenchmarkRun(
                root.GetProperty("commit").GetString()!,
                root.GetProperty("when").GetString()!,
                root.GetProperty("medians").EnumerateObject().ToDictionary(p => p.Name, p => p.Value.GetDouble(), StringComparer.Ordinal));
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

        return alerts;
    }

    private static double Median(double[] values)
    {
        var sorted = values.Order().ToArray();
        var middle = sorted.Length / 2;
        return sorted.Length % 2 == 1 ? sorted[middle] : (sorted[middle - 1] + sorted[middle]) / 2;
    }
}
