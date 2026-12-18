using System;
using System.Diagnostics;

namespace DotNetGE.FrameBench;

/// <summary>What one run of frames measured: the time of each frame, the bytes each one allocated on the measuring thread, and the garbage collections that happened during the run.</summary>
public sealed class FrameMeasurement
{
    public FrameMeasurement(double[] frameMilliseconds, long[] allocatedBytes, int gen0, int gen1, int gen2)
    {
        FrameMilliseconds = frameMilliseconds;
        AllocatedBytes = allocatedBytes;
        Gen0Collections = gen0;
        Gen1Collections = gen1;
        Gen2Collections = gen2;
    }

    /// <summary>The wall-clock time of each frame in milliseconds.</summary>
    public double[] FrameMilliseconds { get; }

    /// <summary>The bytes each frame allocated on the thread that ran it (<see cref="GC.GetAllocatedBytesForCurrentThread"/>).</summary>
    public long[] AllocatedBytes { get; }

    /// <summary>Generation 0 collections during the run. A generation 1 or 2 collection also counts here (the runtime counts a collection of an older generation in every younger one), so read the three as nested.</summary>
    public int Gen0Collections { get; }

    /// <summary>Generation 1 collections during the run (including those that were generation 2).</summary>
    public int Gen1Collections { get; }

    /// <summary>Generation 2 collections during the run.</summary>
    public int Gen2Collections { get; }

    /// <summary>The frames that allocated more than <paramref name="budgetBytes"/>.</summary>
    public int FramesOverBudget(long budgetBytes)
    {
        var over = 0;
        foreach (var bytes in AllocatedBytes)
        {
            if (bytes > budgetBytes)
            {
                over++;
            }
        }

        return over;
    }

    /// <summary>The most any one frame allocated.</summary>
    public long MaxAllocatedBytes()
    {
        long max = 0;
        foreach (var bytes in AllocatedBytes)
        {
            max = Math.Max(max, bytes);
        }

        return max;
    }

    /// <summary>The mean bytes a frame allocated.</summary>
    public double MeanAllocatedBytes()
    {
        double sum = 0;
        foreach (var bytes in AllocatedBytes)
        {
            sum += bytes;
        }

        return AllocatedBytes.Length == 0 ? 0 : sum / AllocatedBytes.Length;
    }
}

/// <summary>
/// Runs a frame many times and records what it cost. Everything the measurement itself needs is allocated before the first frame, so a frame that allocates nothing measures as exactly zero bytes. Allocation
/// is counted on the calling thread only: a frame that hands work to another thread and allocates there is not seen, which the harness's scenes do not do (the ECS scenes run on the serial executor).
/// </summary>
public static class FrameMeter
{
    /// <summary>
    /// Runs frames that are not measured (JIT, lazily built caches, the Device's first frames) until both <paramref name="warmupFrames"/> frames and <paramref name="warmupMilliseconds"/> milliseconds have passed,
    /// settles the collector, then runs and measures <paramref name="frames"/> frames. The time floor matters: the runtime promotes a hot method from its first, unoptimised code to optimised code on a timer
    /// (100 ms by default), so a short scene warmed up for a fixed number of frames would be measured partly in unoptimised code.
    /// </summary>
    public static FrameMeasurement Measure(Action frame, int warmupFrames, int frames, int warmupMilliseconds = 0)
    {
        ArgumentNullException.ThrowIfNull(frame);
        ArgumentOutOfRangeException.ThrowIfNegative(warmupFrames);
        ArgumentOutOfRangeException.ThrowIfNegative(warmupMilliseconds);
        ArgumentOutOfRangeException.ThrowIfLessThan(frames, 1);

        var warmupStart = Stopwatch.GetTimestamp();
        for (var i = 0; i < warmupFrames || Stopwatch.GetElapsedTime(warmupStart).TotalMilliseconds < warmupMilliseconds; i++)
        {
            frame();
        }

        var times = new double[frames];
        var allocated = new long[frames];
        GC.Collect();
        GC.WaitForPendingFinalizers();
        var gen0 = GC.CollectionCount(0);
        var gen1 = GC.CollectionCount(1);
        var gen2 = GC.CollectionCount(2);
        var toMilliseconds = 1000.0 / Stopwatch.Frequency;
        for (var i = 0; i < frames; i++)
        {
            var bytesBefore = GC.GetAllocatedBytesForCurrentThread();
            var start = Stopwatch.GetTimestamp();
            frame();
            var end = Stopwatch.GetTimestamp();
            var bytesAfter = GC.GetAllocatedBytesForCurrentThread();
            times[i] = (end - start) * toMilliseconds;
            allocated[i] = bytesAfter - bytesBefore;
        }

        return new FrameMeasurement(times, allocated, GC.CollectionCount(0) - gen0, GC.CollectionCount(1) - gen1, GC.CollectionCount(2) - gen2);
    }
}
