using System;
using System.Collections.Generic;
using System.Diagnostics.Tracing;
using System.Linq;
using System.Threading;

namespace DotNetGE.FrameBench;

/// <summary>
/// An allocation profile of a GPU scene, for finding where an allocation comes from (<c>DOTNETGE_FRAME_ALLOC=1</c>). The runtime raises a GC allocation tick event about every 100 KB it allocates in the small
/// object heap and one for every large object; this listener adds up the bytes of each type named by those events from the frame after the warm-up on, and prints the largest to the error stream when the scene
/// is disposed. It is sampling: a type allocated a few bytes at a time shows up in proportion to its total, and a small total can be missed entirely, so it names the big causes and says nothing about the small
/// ones. It is a profiling aid; it is not written to the result and the scenes do not read it.
/// </summary>
internal sealed class AllocationProfile : EventListener
{
    /// <summary>The frame the profile starts at, after the warm-up that every run takes, so the first frames' one-off allocations are left out.</summary>
    public const int FirstFrame = 120;

    private static readonly bool Enabled = Environment.GetEnvironmentVariable("DOTNETGE_FRAME_ALLOC") == "1";
    private static readonly object Gate = new();
    private static AllocationProfile? s_current;

    private readonly Dictionary<string, (long Bytes, long Ticks, bool Large)> _types = [];
    private readonly Dictionary<(int Depth, int Reason), int> _collections = [];

    /// <summary>Whether the profile is on.</summary>
    public static bool IsOn => Enabled;

    /// <summary>Starts counting from now (a scene calls it at <see cref="FirstFrame"/>).</summary>
    public static void Begin()
    {
        if (!Enabled)
        {
            return;
        }

        lock (Gate)
        {
            s_current?.Dispose();
            s_current = new AllocationProfile();
        }
    }

    /// <summary>Stops counting and prints what was allocated, largest first.</summary>
    public static void End(string scene, int frames)
    {
        AllocationProfile? profile;
        lock (Gate)
        {
            profile = s_current;
            s_current = null;
        }

        if (profile is null)
        {
            return;
        }

        // The events are delivered on another thread a moment after the allocation.
        Thread.Sleep(500);
        profile.Dispose();
        lock (profile._types)
        {
            Console.Error.WriteLine($"alloc {scene}: sampled allocation by type over {frames} frames (GC allocation ticks; large = one tick per large object)");
            foreach (var (name, (bytes, ticks, large)) in profile._types.OrderByDescending(t => t.Value.Bytes).Take(12))
            {
                Console.Error.WriteLine($"  {bytes / (double)frames,12:F0} B/frame  {ticks,6} ticks  {(large ? "large" : "small")}  {name}");
            }

            // The runtime's reason codes: 0 small object heap allocation, 1 induced, 2 low memory, 3 empty, 4 large object heap allocation, 5 out of space (small), 6 out of space (large).
            foreach (var ((depth, reason), count) in profile._collections.OrderBy(c => c.Key))
            {
                Console.Error.WriteLine($"  collections of generation {depth}, reason {reason}: {count}");
            }
        }
    }

    protected override void OnEventSourceCreated(EventSource source)
    {
        if (source.Name == "Microsoft-Windows-DotNETRuntime")
        {
            // Keyword 0x1 is the GC keyword; the allocation tick is a verbose event.
            EnableEvents(source, EventLevel.Verbose, (EventKeywords)0x1);
        }
    }

    protected override void OnEventWritten(EventWrittenEventArgs e)
    {
        if (e.EventName is not null && e.EventName.StartsWith("GCStart", StringComparison.Ordinal) && e.PayloadNames is not null && e.Payload is not null)
        {
            var depth = 0;
            var reason = 0;
            for (var i = 0; i < e.PayloadNames.Count; i++)
            {
                switch (e.PayloadNames[i])
                {
                    case "Depth": depth = Convert.ToInt32(e.Payload[i]); break;
                    case "Reason": reason = Convert.ToInt32(e.Payload[i]); break;
                }
            }

            lock (_types)
            {
                _collections.TryGetValue((depth, reason), out var count);
                _collections[(depth, reason)] = count + 1;
            }

            return;
        }

        if (e.EventName is null || !e.EventName.StartsWith("GCAllocationTick", StringComparison.Ordinal) || e.PayloadNames is null || e.Payload is null)
        {
            return;
        }

        var name = "?";
        long amount = 0;
        var kind = 0;
        for (var i = 0; i < e.PayloadNames.Count; i++)
        {
            switch (e.PayloadNames[i])
            {
                case "TypeName": name = e.Payload[i]?.ToString() ?? "?"; break;
                case "AllocationAmount64": amount = Convert.ToInt64(e.Payload[i]); break;
                case "AllocationKind": kind = Convert.ToInt32(e.Payload[i]); break;
            }
        }

        lock (_types)
        {
            _types.TryGetValue(name, out var seen);
            _types[name] = (seen.Bytes + amount, seen.Ticks + 1, kind == 1);
        }
    }
}
