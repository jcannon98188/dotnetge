using System;
using System.Diagnostics;
using DotNetGE.Testing.Cases;

namespace DotNetGE.FrameBench.Cases;

/// <summary>
/// The meter against frames whose cost is known: a frame that allocates a known amount must measure at least that, a frame that allocates nothing must measure exactly zero (so a hot path that allocates is
/// seen and one that does not is not accused), collections are counted, frame times are in milliseconds and one for each frame, and the warm-up is run but never measured.
/// </summary>
public static class MeterCases
{
    private static byte[]? s_sink;

    /// <summary>A frame that allocates a 1 KiB array allocates at least 1024 bytes, every frame, and is over any budget below that.</summary>
    [Case]
    public static void A_frame_that_allocates_is_measured_as_allocating()
    {
        var measurement = FrameMeter.Measure(() => s_sink = new byte[1024], warmupFrames: 5, frames: 50);

        Assert.Equal(50, measurement.AllocatedBytes.Length, "one allocation figure for each frame");
        foreach (var bytes in measurement.AllocatedBytes)
        {
            Assert.True(bytes >= 1024, $"a frame that allocates 1024 bytes measured {bytes}");
        }

        Assert.True(measurement.MaxAllocatedBytes() >= 1024, "the largest frame");
        Assert.True(measurement.MeanAllocatedBytes() >= 1024, "the mean frame");
        Assert.Equal(50, measurement.FramesOverBudget(0), "every frame is over a budget of zero");
        Assert.Equal(0, measurement.FramesOverBudget(1024 + 64), "and none is over a budget that covers the array");
    }

    /// <summary>The harness must not report an allocation the frame did not make: a frame of arithmetic measures exactly zero bytes.</summary>
    [Case]
    public static void A_frame_that_does_not_allocate_is_measured_as_exactly_zero_bytes()
    {
        var total = 0L;
        var measurement = FrameMeter.Measure(() => total += 3, warmupFrames: 5, frames: 200);

        Assert.Equal(0, measurement.MaxAllocatedBytes(), "the largest frame");
        Assert.Equal(0, measurement.FramesOverBudget(0), "frames over a zero budget");
        Assert.Equal(3L * (5 + 200), total, "the frame ran for the warm-up and the measured frames");
    }

    /// <summary>The warm-up frames run, so lazy set-up happens, but their allocation is not counted against the measured frames.</summary>
    [Case]
    public static void Warm_up_frames_run_and_are_not_measured()
    {
        var calls = 0;
        var measurement = FrameMeter.Measure(
            () =>
            {
                calls++;
                if (calls == 1)
                {
                    s_sink = new byte[1_000_000];
                }
            },
            warmupFrames: 3,
            frames: 10);

        Assert.Equal(13, calls, "three warm-up frames and ten measured frames");
        Assert.Equal(10, measurement.FrameMilliseconds.Length, "only the measured frames are recorded");
        Assert.Equal(0, measurement.MaxAllocatedBytes(), "the megabyte the first frame allocated is not in the measured frames");
    }

    /// <summary>A warm-up of a given time keeps running frames until that time has passed, even when the frame count is already met.</summary>
    [Case]
    public static void The_warm_up_lasts_at_least_its_time_as_well_as_its_frames()
    {
        var started = Stopwatch.GetTimestamp();
        var calls = 0;
        _ = FrameMeter.Measure(() => calls++, warmupFrames: 1, frames: 1, warmupMilliseconds: 50);
        var elapsed = Stopwatch.GetElapsedTime(started).TotalMilliseconds;

        Assert.True(elapsed >= 50, $"the warm-up lasted {elapsed:0.#} ms, under the 50 ms asked for");
        Assert.True(calls > 2, "far more than the one warm-up frame ran in 50 ms");
    }

    /// <summary>A frame that forces a generation 0 collection is counted as one, each frame; one that does not collect counts none.</summary>
    [Case]
    public static void Collections_during_the_measured_frames_are_counted()
    {
        var collecting = FrameMeter.Measure(() => GC.Collect(0, GCCollectionMode.Forced, blocking: true), warmupFrames: 2, frames: 10);
        Assert.True(collecting.Gen0Collections >= 10, $"ten forced collections were counted as {collecting.Gen0Collections}");

        var quiet = FrameMeter.Measure(() => { }, warmupFrames: 2, frames: 10);
        Assert.Equal(0, quiet.Gen0Collections, "an empty frame triggers no collection");
        Assert.Equal(0, quiet.Gen2Collections, "and no generation 2 collection");
    }

    /// <summary>A frame that takes at least 2 ms is recorded as at least 2 ms: the times are milliseconds, taken from a monotonic clock, one for each measured frame.</summary>
    [Case]
    public static void Frame_times_are_milliseconds_one_for_each_frame()
    {
        var measurement = FrameMeter.Measure(
            () =>
            {
                var start = Stopwatch.GetTimestamp();
                while (Stopwatch.GetElapsedTime(start).TotalMilliseconds < 2)
                {
                }
            },
            warmupFrames: 1,
            frames: 20);

        Assert.Equal(20, measurement.FrameMilliseconds.Length, "one time for each frame");
        foreach (var ms in measurement.FrameMilliseconds)
        {
            Assert.True(ms >= 2, $"a frame that spun for 2 ms was recorded as {ms} ms");
        }
    }
}
