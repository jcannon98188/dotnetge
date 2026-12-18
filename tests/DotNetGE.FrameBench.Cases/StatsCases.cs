using System;
using System.Linq;
using DotNetGE.Testing.Cases;

namespace DotNetGE.FrameBench.Cases;

/// <summary>
/// The statistics of a frame-time run against values worked out by hand with the nearest-rank definition (the value at rank ceil(p/100 * n) of the sorted frame times), which is the one a frame budget is
/// read against: the 99th percentile is a frame that really happened, never an interpolation between two.
/// </summary>
public static class StatsCases
{
    /// <summary>For 1, 2 ... 100 ms in a scrambled order, rank 50 is 50 (the median of an even count is the mean of the middle two: 50.5), rank 95 is 95, rank 99 is 99 and the maximum is 100.</summary>
    [Case]
    public static void Percentiles_are_nearest_rank_of_the_sorted_frame_times()
    {
        var frames = Enumerable.Range(1, 100).Select(i => (double)((i * 37) % 101)).ToArray();
        var stats = FrameStats.Of(frames);

        Assert.Equal(100, stats.Count, "frames");
        Assert.Near(50.5, stats.MedianMs, 1e-12, "median of 1..100");
        Assert.Near(95, stats.P95Ms, 1e-12, "p95 of 1..100 is the 95th frame");
        Assert.Near(99, stats.P99Ms, 1e-12, "p99 of 1..100 is the 99th frame");
        Assert.Near(100, stats.MaxMs, 1e-12, "max of 1..100");
        Assert.Near(1, stats.MinMs, 1e-12, "min of 1..100");
        Assert.Near(50.5, stats.MeanMs, 1e-12, "mean of 1..100");
    }

    /// <summary>With 10 frames, ceil(0.95 * 10) and ceil(0.99 * 10) are both rank 10: the slowest frame is the p95 and the p99, not a value in between.</summary>
    [Case]
    public static void A_short_run_reports_its_slowest_frame_as_the_high_percentiles()
    {
        var stats = FrameStats.Of([3, 1, 2, 9, 4, 5, 6, 7, 8, 40]);

        Assert.Near(40, stats.P95Ms, 1e-12, "p95 of ten frames");
        Assert.Near(40, stats.P99Ms, 1e-12, "p99 of ten frames");
        Assert.Near(5.5, stats.MedianMs, 1e-12, "median of ten frames");
    }

    /// <summary>One frame is every percentile at once, and an odd count's median is the middle frame.</summary>
    [Case]
    public static void One_frame_is_every_percentile_and_an_odd_count_has_a_middle_frame()
    {
        var one = FrameStats.Of([2.5]);
        Assert.Near(2.5, one.MedianMs, 1e-12, "median of one");
        Assert.Near(2.5, one.P99Ms, 1e-12, "p99 of one");
        Assert.Near(2.5, one.MaxMs, 1e-12, "max of one");

        var three = FrameStats.Of([30, 10, 20]);
        Assert.Near(20, three.MedianMs, 1e-12, "median of three");
    }

    /// <summary>Statistics do not reorder the caller's frames: the harness keeps them in the order they ran.</summary>
    [Case]
    public static void Computing_the_statistics_leaves_the_frames_in_the_order_they_ran()
    {
        double[] frames = [5, 1, 4, 2, 3];
        _ = FrameStats.Of(frames);

        Assert.SequenceEqual<double>([5, 1, 4, 2, 3], frames, "the frames after the statistics");
    }

    /// <summary>The spread is (max - min) / median: 9, 10 and 11 differ by 2 about a median of 10, which is 20 percent.</summary>
    [Case]
    public static void The_spread_of_repeats_is_the_range_over_the_median()
    {
        Assert.Near(20, Spread.Percent([11, 9, 10]), 1e-9, "spread of 9, 10, 11");
        Assert.Near(0, Spread.Percent([4, 4, 4]), 1e-12, "identical repeats do not differ");
        Assert.Near(0, Spread.Percent([7]), 1e-12, "one repeat has no spread");
    }
}
