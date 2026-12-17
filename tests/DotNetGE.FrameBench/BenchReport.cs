using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace DotNetGE.FrameBench;

/// <summary>The settings a run was measured with, stored with its results so a number is never separated from how it was taken.</summary>
/// <param name="WarmupFrames">The fewest frames run and discarded before each repeat is timed (the first pipeline use, and the pools filling).</param>
/// <param name="WarmupMilliseconds">The least time the warm-up runs for, so the runtime has promoted the hot methods to optimised code before anything is timed.</param>
/// <param name="Frames">Frames timed in each repeat.</param>
/// <param name="Repeats">Repeats of each scene and count, each on a freshly built scene: the spread between them is the noise.</param>
public sealed record BenchSettings(int WarmupFrames, int WarmupMilliseconds, int Frames, int Repeats);

/// <summary>One timed window of frames of one scene.</summary>
public sealed record RepeatResult(
    double MedianMs,
    double P95Ms,
    double P99Ms,
    double MaxMs,
    double MeanMs,
    double AllocatedBytesPerFrame,
    long MaxAllocatedBytesInAFrame,
    int Gen0Collections,
    int Gen1Collections,
    int Gen2Collections,
    int Processed,
    string StateHash);

/// <summary>A scene at one entity count: the figures of the repeats combined, and the repeats themselves.</summary>
/// <param name="Count">The entity count.</param>
/// <param name="Processed">What the scene handed to its renderer or simulation in the last frame (sprites drawn, draws, bodies stepped, Entities).</param>
/// <param name="MedianMs">The median over the repeats of each repeat's median frame time.</param>
/// <param name="P95Ms">The median over the repeats of each repeat's 95th percentile frame time.</param>
/// <param name="P99Ms">The median over the repeats of each repeat's 99th percentile frame time.</param>
/// <param name="MaxMs">The slowest frame of any repeat.</param>
/// <param name="AllocatedBytesPerFrame">The median over the repeats of the mean bytes a frame allocated on the thread that runs it.</param>
/// <param name="MaxAllocatedBytesInAFrame">The most any single frame of any repeat allocated.</param>
/// <param name="Gen0Collections">The most generation 0 collections any repeat saw while timed.</param>
/// <param name="Gen1Collections">The most generation 1 collections any repeat saw while timed.</param>
/// <param name="Gen2Collections">The most generation 2 collections any repeat saw while timed.</param>
/// <param name="MedianSpreadPercent">How far apart the repeats' median frame times were: (max - min) / median, in percent. This is the run-to-run noise of the headline number.</param>
/// <param name="P99SpreadPercent">The same for the 99th percentile, which is the noisier figure.</param>
/// <param name="StateHash">The hash of the scene's state after the timed frames; equal on every machine, so a difference means the scene is not the one that was measured.</param>
/// <param name="Repeats">The individual repeats.</param>
public sealed record CountResult(
    int Count,
    int Processed,
    double MedianMs,
    double P95Ms,
    double P99Ms,
    double MaxMs,
    double AllocatedBytesPerFrame,
    long MaxAllocatedBytesInAFrame,
    int Gen0Collections,
    int Gen1Collections,
    int Gen2Collections,
    double MedianSpreadPercent,
    double P99SpreadPercent,
    string StateHash,
    IReadOnlyList<RepeatResult> Repeats);

/// <summary>A scene on one Backend (or on the CPU) at each of its counts.</summary>
/// <param name="Scene">The scene's name.</param>
/// <param name="Backend">"cpu", or the Backend the scene drew with.</param>
/// <param name="Adapter">The adapter the scene ran on, or the CPU's name.</param>
/// <param name="Counts">One result for each entity count.</param>
public sealed record SceneResult(string Scene, string Backend, string Adapter, IReadOnlyList<CountResult> Counts);

/// <summary>Something this run could not measure, listed so that its absence is not mistaken for a pass.</summary>
/// <param name="Target">What could not be measured, such as "linux-x64" or "browser".</param>
/// <param name="Reason">Why not.</param>
public sealed record Unmeasured(string Target, string Reason);

/// <summary>A hot-path allocation or other rule a result broke.</summary>
/// <param name="Scene">The scene.</param>
/// <param name="Backend">The Backend it ran on.</param>
/// <param name="Count">The entity count.</param>
/// <param name="Message">What was found.</param>
public sealed record BenchFinding(string Scene, string Backend, int Count, string Message)
{
    /// <inheritdoc />
    public override string ToString() => $"{Scene} on {Backend} at {Count}: {Message}";
}

/// <summary>Everything one run of the harness measured, with the hardware it measured it on.</summary>
/// <param name="Schema">The version of this file's layout.</param>
/// <param name="Commit">The commit the engine was built from, or empty when not known.</param>
/// <param name="RecordedOn">The UTC date of the run.</param>
/// <param name="Configuration">"Release" or "Debug": a Debug build's numbers are not comparable with a Release one's.</param>
/// <param name="Load">What else was running on the machine, as stated by whoever ran it; empty when nothing was said.</param>
/// <param name="Hardware">The CPU, OS, runtime and GPUs the numbers belong to.</param>
/// <param name="Settings">How many frames and repeats were timed.</param>
/// <param name="Scenes">The results.</param>
/// <param name="Unmeasured">What this run could not measure.</param>
public sealed record BenchReport(
    int Schema,
    string Commit,
    string RecordedOn,
    string Configuration,
    string Load,
    HardwareIdentity Hardware,
    BenchSettings Settings,
    IReadOnlyList<SceneResult> Scenes,
    IReadOnlyList<Unmeasured> Unmeasured)
{
    /// <summary>The version of the layout written by <see cref="ToJson"/>.</summary>
    public const int CurrentSchema = 1;

    private static readonly JsonSerializerOptions s_options = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
    };

    /// <summary>The result of <paramref name="scene"/> on <paramref name="backend"/>, or null.</summary>
    public SceneResult? Find(string scene, string backend) => Scenes.FirstOrDefault(s => s.Scene == scene && s.Backend == backend);

    /// <summary>The report as indented JSON.</summary>
    public string ToJson() => JsonSerializer.Serialize(this, s_options);

    /// <summary>The report as one line of JSON, for a history file with one report on each line.</summary>
    public string ToJsonLine() => JsonSerializer.Serialize(this, s_lineOptions);

    private static readonly JsonSerializerOptions s_lineOptions = new()
    {
        WriteIndented = false,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
    };

    /// <summary>Reads a history file: one report on each line, blank lines ignored, oldest first.</summary>
    public static IReadOnlyList<BenchReport> ParseHistory(string text) =>
        [.. text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(FromJson)];

    /// <summary>Reads a report written by <see cref="ToJson"/>.</summary>
    public static BenchReport FromJson(string json) =>
        JsonSerializer.Deserialize<BenchReport>(json, s_options) ?? throw new InvalidOperationException("The benchmark report is empty.");
}
