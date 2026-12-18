using System.Collections.Generic;
using System.Linq;
using DotNetGE.Testing.Cases;

namespace Stress2D.Cases;

/// <summary>
/// The frame-time meter (ADR 0045): the demo's claim that a step held the budget or broke it is what these Cases pin, against times they feed it by hand, so every answer is exact and no clock is involved.
/// </summary>
public static class FrameBudgetCases
{
    private const double Budget = 1000.0 / 60.0;

    private static void Feed(FrameBudget meter, int step, int frames, double ms, bool settled = true)
    {
        for (var i = 0; i < frames; i++)
        {
            meter.Observe(step, settled, ms);
        }
    }

    [Case]
    public static void A_ladder_that_fits_the_budget_at_every_step_reports_no_break_and_the_target_met()
    {
        var steps = StressLadder.Default;
        var meter = new FrameBudget(steps.Count, Budget, warmupFrames: 0);
        for (var s = 0; s < steps.Count; s++)
        {
            Feed(meter, s, 100, 10.0);
        }

        meter.Finish();

        Assert.Equal(-1, meter.BrokeAtStep);
        var outcome = meter.Evaluate(StressLadder.Target, steps);
        Assert.True(outcome.Reached);
        Assert.True(outcome.Met);
        Assert.Equal(5, outcome.Step);
        Assert.Near(10.0, outcome.MedianMs, 1e-9);
    }

    [Case]
    public static void The_budget_breaks_at_the_first_step_whose_median_is_over_it()
    {
        var steps = StressLadder.Default;
        var meter = new FrameBudget(steps.Count, Budget, warmupFrames: 0);
        Feed(meter, 0, 100, 4.0);
        Feed(meter, 1, 100, 9.0);
        Feed(meter, 2, 100, 20.0);
        Feed(meter, 3, 100, 31.0);
        meter.Finish();

        Assert.Equal(2, meter.BrokeAtStep);
        Assert.True(meter.Result(1).Held);
        Assert.False(meter.Result(2).Held);
        Assert.False(meter.Result(3).Held);
    }

    [Case]
    public static void A_step_is_judged_by_its_median_so_a_few_slow_frames_do_not_break_it()
    {
        var meter = new FrameBudget(1, Budget, warmupFrames: 0);
        Feed(meter, 0, 90, 10.0);
        Feed(meter, 0, 10, 60.0);
        meter.Finish();

        var result = meter.Result(0);
        Assert.True(result.Held, "nine frames in ten fit: the median does");
        Assert.Near(10.0, result.MedianMs, 1e-9);
        Assert.Near(60.0, result.P95Ms, 1e-9);
        Assert.Equal(-1, meter.BrokeAtStep);
    }

    [Case]
    public static void The_median_and_the_95th_percentile_are_the_middle_and_the_nineteen_twentieths_of_the_sorted_frames()
    {
        var meter = new FrameBudget(1, 1000.0, warmupFrames: 0);
        for (var i = 100; i >= 1; i--)
        {
            meter.Observe(0, true, i);
        }

        meter.Finish();

        var result = meter.Result(0);
        Assert.Equal(100, result.Frames);
        Assert.Near(51.0, result.MedianMs, 1e-9, "the median of 1..100 is the upper middle, the 51st");
        Assert.Near(96.0, result.P95Ms, 1e-9);
    }

    [Case]
    public static void Frames_in_which_a_step_is_still_filling_are_not_counted()
    {
        var meter = new FrameBudget(1, Budget, warmupFrames: 0);
        Feed(meter, 0, 50, 500.0, settled: false);
        Feed(meter, 0, 40, 8.0);
        meter.Finish();

        var result = meter.Result(0);
        Assert.Equal(40, result.Frames);
        Assert.Near(8.0, result.MedianMs, 1e-9);
        Assert.True(result.Held);
    }

    [Case]
    public static void The_warm_up_frames_of_the_run_are_not_counted_at_all()
    {
        var meter = new FrameBudget(2, Budget, warmupFrames: 30);
        Feed(meter, 0, 30, 900.0);
        Feed(meter, 0, 10, 5.0);
        Feed(meter, 1, 10, 6.0);
        meter.Finish();

        Assert.Equal(10, meter.Result(0).Frames);
        Assert.Near(5.0, meter.Result(0).MedianMs, 1e-9);
        Assert.Near(6.0, meter.Result(1).MedianMs, 1e-9);
    }

    [Case]
    public static void A_tolerance_lets_a_median_over_the_budget_hold_and_no_tolerance_does_not()
    {
        var strict = new FrameBudget(1, Budget, warmupFrames: 0);
        var windowed = new FrameBudget(1, Budget, tolerance: 0.1, warmupFrames: 0);
        Feed(strict, 0, 50, 17.5);
        Feed(windowed, 0, 50, 17.5);
        strict.Finish();
        windowed.Finish();

        Assert.False(strict.Result(0).Held, "17.5 ms is over 16.7");
        Assert.True(windowed.Result(0).Held, "17.5 ms is within 10 percent of 16.7 (18.3)");
        Assert.Equal(0, strict.BrokeAtStep);
        Assert.Equal(-1, windowed.BrokeAtStep);
    }

    [Case]
    public static void A_run_that_ends_before_the_step_that_carries_the_target_has_not_reached_it()
    {
        var steps = StressLadder.Default;
        var meter = new FrameBudget(steps.Count, Budget, warmupFrames: 0);
        Feed(meter, 0, 20, 3.0);
        Feed(meter, 1, 20, 3.5);
        meter.Finish();

        var outcome = meter.Evaluate(StressLadder.Target, steps);

        Assert.False(outcome.Reached);
        Assert.False(outcome.Met, "a target that was not reached is never met");
    }

    [Case]
    public static void A_target_whose_step_is_over_the_budget_is_reached_and_not_met()
    {
        var steps = StressLadder.Default;
        var meter = new FrameBudget(steps.Count, Budget, warmupFrames: 0);
        for (var s = 0; s < steps.Count; s++)
        {
            Feed(meter, s, 50, s < 5 ? 8.0 : 25.0);
        }

        meter.Finish();

        var outcome = meter.Evaluate(StressLadder.Target, steps);
        Assert.True(outcome.Reached);
        Assert.False(outcome.Met);
        Assert.Near(25.0, outcome.MedianMs, 1e-9);
        Assert.Equal(5, meter.BrokeAtStep);
    }

    [Case]
    public static void The_running_average_follows_the_frames_and_says_when_it_is_over_the_budget()
    {
        var meter = new FrameBudget(1, Budget, warmupFrames: 1);
        meter.Observe(0, true, 10.0);
        Assert.Near(10.0, meter.SmoothedMs, 1e-9);
        Assert.False(meter.Over);

        for (var i = 0; i < 200; i++)
        {
            meter.Observe(0, true, 30.0);
        }

        Assert.True(meter.SmoothedMs > 29.0, "it settles at the new frame time: " + meter.SmoothedMs);
        Assert.True(meter.Over);
        Assert.Near(30.0, meter.LastMs, 1e-9);

        for (var i = 0; i < 200; i++)
        {
            meter.Observe(0, true, 5.0);
        }

        Assert.False(meter.Over);
    }

    [Case]
    public static void A_step_judged_when_the_demo_moves_on_stays_judged()
    {
        var meter = new FrameBudget(3, Budget, warmupFrames: 0);
        Feed(meter, 0, 20, 5.0);
        Feed(meter, 1, 20, 40.0);
        Assert.Equal(-1, meter.BrokeAtStep);

        Feed(meter, 2, 1, 5.0);

        Assert.Equal(1, meter.BrokeAtStep);
        Assert.Near(5.0, meter.Result(0).MedianMs, 1e-9);
        Assert.False(meter.Result(1).Held, "step 1 was judged as it was left");
        Assert.Equal(20, meter.Result(1).Frames);
    }

    [Case]
    public static void Frames_of_a_step_outside_the_ladder_are_ignored()
    {
        var meter = new FrameBudget(2, Budget, warmupFrames: 0);

        meter.Observe(-1, true, 99.0);
        meter.Observe(2, true, 99.0);
        meter.Finish();

        Assert.Equal(0, meter.Result(0).Frames);
        Assert.Equal(0, meter.Result(1).Frames);
        Assert.Equal(-1, meter.BrokeAtStep);
    }

    [Case]
    public static void The_report_names_every_step_that_ran_where_the_budget_broke_and_whether_the_target_was_met()
    {
        var steps = StressLadder.Default;
        var meter = new FrameBudget(steps.Count, Budget, warmupFrames: 0);
        for (var s = 0; s < steps.Count; s++)
        {
            Feed(meter, s, 20, s < 6 ? 12.0 : 22.0);
        }

        var report = meter.Report(StressLadder.Target, steps);

        Assert.Equal(steps.Count + 2, report.Count);
        Assert.Equal("stress-2d: step 1 of 10: 2000 sprites, 2048 particles, 100 bodies: median 12.00 ms, p95 12.00 ms over 20 frames: held", report[0]);
        Assert.Equal("stress-2d: step 7 of 10: 75000 sprites, 49152 particles, 1500 bodies: median 22.00 ms, p95 22.00 ms over 20 frames: over budget", report[6]);
        Assert.Equal("stress-2d: the 16.7 ms budget broke at step 7 (75000 sprites, 49152 particles, 1500 bodies)", report[^2]);
        Assert.Equal("stress-2d: target 50000 sprites, 32768 particles, 1000 bodies at 16.7 ms: MET (median 12.00 ms at step 6)", report[^1]);
    }

    [Case]
    public static void The_report_says_when_the_target_was_not_met_and_when_it_was_not_reached()
    {
        var steps = StressLadder.Default;
        var over = new FrameBudget(steps.Count, Budget, warmupFrames: 0);
        for (var s = 0; s < steps.Count; s++)
        {
            Feed(over, s, 20, 30.0);
        }

        var notMet = over.Report(StressLadder.Target, steps);
        Assert.Equal("stress-2d: the 16.7 ms budget broke at step 1 (2000 sprites, 2048 particles, 100 bodies)", notMet[^2]);
        Assert.Equal("stress-2d: target 50000 sprites, 32768 particles, 1000 bodies at 16.7 ms: NOT MET (median 30.00 ms at step 6)", notMet[^1]);

        var short_ = new FrameBudget(steps.Count, Budget, warmupFrames: 0);
        Feed(short_, 0, 20, 3.0);
        var notReached = short_.Report(StressLadder.Target, steps);
        Assert.Equal(1 + 2, notReached.Count);
        Assert.True(notReached[^1].EndsWith("not reached (the run ended before the step that carries it)", System.StringComparison.Ordinal), notReached[^1]);
        Assert.Equal("stress-2d: the 16.7 ms budget held at every step that was run", notReached[^2]);
    }
}
