using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using DotNetGE.Benchmarks;

// The benchmark runner (ADR 0027). `--out <file>` writes the medians as JSON for the `benchmarks` lane of eng/Build; `--scene <name>` runs one scene.
// Each scene is built untimed for every run, run three times to warm up (JIT, caches), then timed 15 times; the number reported is the median.
const int warmups = 3;
const int timedRuns = 15;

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
        default:
            Console.Error.WriteLine($"Unknown argument {args[i]}. Usage: [--out <file>] [--scene <name>]");
            return 2;
    }
}

var scenes = Scenes.All.Where(s => only is null || s.Name == only).ToArray();
if (scenes.Length == 0)
{
    Console.Error.WriteLine($"No scene named {only}. Scenes: {string.Join(", ", Scenes.All.Select(s => s.Name))}.");
    return 2;
}

var results = new List<(string Name, double MedianNanoseconds, double MinNanoseconds)>();
foreach (var scene in scenes)
{
    for (var i = 0; i < warmups; i++)
    {
        using var warm = scene.Prepare();
        warm.Run();
    }

    var samples = new double[timedRuns];
    for (var i = 0; i < timedRuns; i++)
    {
        using var work = scene.Prepare();
        GC.Collect();
        var start = Stopwatch.GetTimestamp();
        work.Run();
        samples[i] = Stopwatch.GetElapsedTime(start).TotalNanoseconds;
    }

    Array.Sort(samples);
    var median = samples[timedRuns / 2];
    results.Add((scene.Name, median, samples[0]));
    Console.WriteLine($"{scene.Name,-16} median {median / 1e6,10:0.000} ms   min {samples[0] / 1e6,10:0.000} ms");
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
            }),
        },
        new JsonSerializerOptions { WriteIndented = true });
    File.WriteAllText(outFile, json, new System.Text.UTF8Encoding(false));
    Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"Wrote {outFile}."));
}

return 0;
