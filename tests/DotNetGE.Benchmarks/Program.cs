using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using DotNetGE.Benchmarks;

// The benchmark runner (ADR 0027). `--out <file>` writes the medians as JSON for the `benchmarks` lane of eng/Build; `--scene <name>` runs one scene; `--runs <n>` sets the timed runs (default 15).
// Each scene is built untimed for every run, run three times to warm up (JIT, caches), then timed `runs` times; the number reported is the median. The bytes the run allocated on the measuring thread
// (the counter the frame-time harness uses, GC.GetAllocatedBytesForCurrentThread) are medianed the same way, and a scene that does many of one thing (the text layouts) also reports one's share.
const int warmups = 3;
var timedRuns = 15;

string? outFile = null;
string? only = null;
for (var i = 0; i < args.Length; i++)
{
    switch (args[i])
    {
        case "--out" when i + 1 < args.Length:
            outFile = args[++i];
            break;
        case "--scene" when i + 1 < args.Length:
            only = args[++i];
            break;
        case "--runs" when i + 1 < args.Length && int.TryParse(args[i + 1], NumberStyles.None, CultureInfo.InvariantCulture, out var runs) && runs > 0:
            timedRuns = runs;
            i++;
            break;
        default:
            Console.Error.WriteLine($"Unknown argument {args[i]}. Usage: [--out <file>] [--scene <name>] [--runs <n>]");
            return 2;
    }
}

var scenes = Scenes.All.Where(s => only is null || s.Name == only).ToArray();
if (scenes.Length == 0)
{
    Console.Error.WriteLine($"No scene named {only}. Scenes: {string.Join(", ", Scenes.All.Select(s => s.Name))}.");
    return 2;
}

var results = new List<SceneResult>();
foreach (var scene in scenes)
{
    if (scene.Unavailable?.Invoke() is { } reason)
    {
        // Not an error on a developer machine: the scene is left out, and the benchmarks lane reports a required scene that did not report.
        Console.WriteLine($"{scene.Name,-22} skipped: {reason}");
        continue;
    }

    for (var i = 0; i < warmups; i++)
    {
        using var warm = scene.Prepare();
        warm.Run();
    }

    var samples = new double[timedRuns];
    var allocations = new double[timedRuns];
    for (var i = 0; i < timedRuns; i++)
    {
        using var work = scene.Prepare();
        GC.Collect();
        var bytes = GC.GetAllocatedBytesForCurrentThread();
        var start = Stopwatch.GetTimestamp();
        work.Run();
        samples[i] = Stopwatch.GetElapsedTime(start).TotalNanoseconds;
        allocations[i] = GC.GetAllocatedBytesForCurrentThread() - bytes;
    }

    Array.Sort(samples);
    Array.Sort(allocations);
    var result = new SceneResult(scene.Name, samples[timedRuns / 2], samples[0], allocations[timedRuns / 2], scene.Operations, scene.Description);
    results.Add(result);
    var perOperation = scene.Operations > 1 ? $"   per operation {result.MedianNanoseconds / scene.Operations / 1e3,10:0.000} us {result.AllocatedBytes / scene.Operations,12:0} B" : string.Empty;
    Console.WriteLine($"{scene.Name,-22} median {result.MedianNanoseconds / 1e6,10:0.000} ms   min {result.MinNanoseconds / 1e6,10:0.000} ms   allocated {result.AllocatedBytes,12:0} B{perOperation}");
}

if (outFile is not null)
{
    Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outFile))!);
    var json = JsonSerializer.Serialize(
        new
        {
            runtime = Environment.Version.ToString(),
            machine = Environment.MachineName,
            runs = timedRuns,
            results = results.Select(r => new
            {
                name = r.Name,
                medianNanoseconds = Math.Round(r.MedianNanoseconds, 0),
                minNanoseconds = Math.Round(r.MinNanoseconds, 0),
                allocatedBytes = Math.Round(r.AllocatedBytes, 0),
                operations = r.Operations,
                nanosecondsPerOperation = Math.Round(r.MedianNanoseconds / r.Operations, 1),
                allocatedBytesPerOperation = Math.Round(r.AllocatedBytes / r.Operations, 1),
                description = r.Description,
            }),
        },
        new JsonSerializerOptions { WriteIndented = true });
    File.WriteAllText(outFile, json, new System.Text.UTF8Encoding(false));
    Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"Wrote {outFile}."));
}

return 0;

internal sealed record SceneResult(string Name, double MedianNanoseconds, double MinNanoseconds, double AllocatedBytes, int Operations, string Description);
