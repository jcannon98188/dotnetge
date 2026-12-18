using System;
using DotNetGE.Testing.Cases;

namespace Stress3D.Cases;

/// <summary>
/// What the Launcher's bench reports against the target (ADR 0044): the frame times and allocations of a level reduced to the numbers printed, and the verdict on the target level. The expected values
/// are worked out by hand from small series, not computed the way the code does.
/// </summary>
public static class BenchCases
{
    private static bool Near(double a, double b) => Math.Abs(a - b) < 1e-9;

    [Case]
    public static void A_level_is_summarised_by_its_mean_median_95th_percentile_and_worst_frame()
    {
        // Sorted: 10 20 30 40 50. Mean 150/5 = 30. The median is the middle one, 30. The 95th percentile by nearest rank is the ceil(0.95 * 5) = 5th, 50. The worst is 50.
        var result = BenchStats.Summarize(2, 301, [50.0, 10.0, 30.0, 20.0, 40.0], [0L, 0L, 0L, 0L, 0L]);

        Assert.Equal(5, result.Frames);
        Assert.True(Near(result.MeanMs, 30.0), "the mean");
        Assert.True(Near(result.MedianMs, 30.0), "the median is the middle of an odd count");
        Assert.True(Near(result.P95Ms, 50.0), "nearest rank");
        Assert.True(Near(result.MaxMs, 50.0), "the worst");
        Assert.Equal(2, result.Level);
        Assert.Equal(301, result.Draws);
        Assert.Equal(Levels.Instances(2), result.Instances);
        Assert.Equal(Levels.Characters(2), result.Characters);
    }

    [Case]
    public static void The_median_of_an_even_count_is_the_mean_of_the_two_in_the_middle()
    {
        // Sorted: 10 20 30 40. The middle two are 20 and 30, so 25. The 95th percentile is the ceil(0.95 * 4) = 4th, 40.
        var result = BenchStats.Summarize(0, 10, [40.0, 10.0, 30.0, 20.0], [0L, 0L, 0L, 0L]);

        Assert.True(Near(result.MedianMs, 25.0), "20 and 30");
        Assert.True(Near(result.P95Ms, 40.0), "the last of four");
    }

    [Case]
    public static void The_95th_percentile_of_a_hundred_frames_is_the_95th_and_not_the_worst()
    {
        // 1.0 to 100.0 ms: the 95th of 100 sorted values is 95.0, and the worst is 100.0.
        var frames = new double[100];
        for (var i = 0; i < frames.Length; i++)
        {
            frames[i] = i + 1.0;
        }

        var result = BenchStats.Summarize(0, 0, frames, new long[100]);

        Assert.True(Near(result.P95Ms, 95.0), "nearest rank of 100 frames");
        Assert.True(Near(result.MaxMs, 100.0), "the worst");
    }

    [Case]
    public static void A_levels_allocation_is_its_median_and_its_worst_frame()
    {
        // Allocated per frame: 0, 0, 0, 480, 4096. The median is 0, so a frame that allocates once in a while is not the steady state; the worst is 4096.
        var result = BenchStats.Summarize(0, 0, [16.0, 16.0, 16.0, 16.0, 16.0], [0L, 4096L, 0L, 480L, 0L]);

        Assert.Equal(0L, result.AllocatedMedianBytes);
        Assert.Equal(4096L, result.AllocatedMaxBytes);
    }

    [Case]
    public static void A_level_holds_the_budget_when_its_mean_frame_is_within_the_limit()
    {
        var inside = BenchStats.Summarize(0, 0, [Budget.LimitMs, Budget.LimitMs], [0L, 0L]);
        var over = BenchStats.Summarize(0, 0, [Budget.LimitMs + 0.01, Budget.LimitMs + 0.01], [0L, 0L]);
        var none = BenchStats.Summarize(0, 0, [], []);

        Assert.True(inside.HeldBudget, "exactly the limit is inside");
        Assert.False(over.HeldBudget, "a hundredth of a millisecond over is not");
        Assert.False(none.HeldBudget, "no frames measured is no verdict");
    }

    private static LevelResult[] Levelled(int count, double ms)
    {
        var results = new LevelResult[count];
        for (var level = 0; level < count; level++)
        {
            results[level] = BenchStats.Summarize(level, 100, [ms], [0L]);
        }

        return results;
    }

    [Case]
    public static void The_target_is_met_when_the_target_level_held_the_budget()
    {
        var results = Levelled(Budget.TargetLevel + 1, 16.7);

        Assert.True(BenchStats.TargetMet(results), "every level to the target held 16.7 ms");
        Assert.Equal(-1, BenchStats.FirstBroken(results));
    }

    [Case]
    public static void The_target_is_not_met_when_the_target_level_broke_the_budget_and_the_level_it_broke_at_is_named()
    {
        var results = Levelled(Levels.Count, 16.7);
        results[Budget.TargetLevel] = BenchStats.Summarize(Budget.TargetLevel, 100, [25.0], [0L]);
        results[Budget.TargetLevel + 1] = BenchStats.Summarize(Budget.TargetLevel + 1, 100, [40.0], [0L]);

        Assert.False(BenchStats.TargetMet(results), "the target level took 25 ms");
        Assert.Equal(Budget.TargetLevel, BenchStats.FirstBroken(results));
    }

    [Case]
    public static void The_target_is_not_met_when_the_run_never_got_to_the_target_level()
    {
        var results = Levelled(Budget.TargetLevel, 10.0);

        Assert.False(BenchStats.TargetMet(results), "a run that stopped short has not shown the target");
        Assert.Equal(-1, BenchStats.FirstBroken(results));
    }

    [Case]
    public static void The_budget_breaks_at_the_first_level_over_even_when_a_later_one_is_faster()
    {
        var results = Levelled(Levels.Count, 16.7);
        results[3] = BenchStats.Summarize(3, 100, [30.0], [0L]);
        results[4] = BenchStats.Summarize(4, 100, [12.0], [0L]);

        Assert.Equal(3, BenchStats.FirstBroken(results));
    }
}
