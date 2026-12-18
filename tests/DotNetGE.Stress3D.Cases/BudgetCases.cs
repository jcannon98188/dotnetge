using System;
using DotNetGE.Testing.Cases;

namespace Stress3D.Cases;

/// <summary>
/// The frame budget and the meter that shows when it breaks (ADR 0044): the on-screen counter's verdict is a pure function of the frame times it is fed, so it is held here, away from any
/// window. The numbers are the demo's contract: 60 Hz is 16.67 ms, and the budget is broken when the mean of the last thirty frames is more than a millisecond over it.
/// </summary>
public static class BudgetCases
{
    private static FrameMeter Fed(double ms, int frames)
    {
        var meter = new FrameMeter();
        for (var i = 0; i < frames; i++)
        {
            meter.Record(ms);
        }

        return meter;
    }

    [Case]
    public static void The_budget_is_sixty_hertz_with_a_millisecond_of_tolerance()
    {
        Assert.True(Math.Abs(Budget.FrameMs - (1000.0 / 60.0)) < 1e-9, "a frame is a sixtieth of a second");
        Assert.True(Math.Abs(Budget.LimitMs - (Budget.FrameMs + 1.0)) < 1e-9, "the limit is a millisecond over");
    }

    [Case]
    public static void A_meter_with_no_frames_reports_nothing_and_is_not_broken()
    {
        var meter = new FrameMeter();

        Assert.Equal(0, meter.Count);
        Assert.True(meter.MeanMs == 0.0, "no mean yet");
        Assert.False(meter.Broken, "no frames cannot break a budget");
    }

    [Case]
    public static void Frames_on_budget_are_not_broken_and_their_mean_is_reported()
    {
        var meter = Fed(16.7, FrameMeter.Window);

        Assert.True(Math.Abs(meter.MeanMs - 16.7) < 1e-9, "the mean of equal frames is the frame");
        Assert.True(Math.Abs(meter.WorstMs - 16.7) < 1e-9, "and so is the worst");
        Assert.False(meter.Broken, "16.7 ms is inside the limit");
    }

    [Case]
    public static void Frames_over_the_limit_break_the_budget()
    {
        var meter = Fed(Budget.LimitMs + 0.5, FrameMeter.Window);

        Assert.True(meter.Broken, "a steady 18.2 ms is under 55 frames a second");
    }

    [Case]
    public static void One_slow_frame_among_good_ones_does_not_break_the_budget_but_is_the_worst()
    {
        var meter = Fed(16.6, FrameMeter.Window - 1);
        meter.Record(40.0);

        Assert.False(meter.Broken, "a single hitch moves the mean by under a millisecond");
        Assert.True(Math.Abs(meter.WorstMs - 40.0) < 1e-9, "but it is the worst");
    }

    [Case]
    public static void The_meter_forgets_frames_older_than_its_window()
    {
        var meter = Fed(30.0, FrameMeter.Window);
        Assert.True(meter.Broken, "slow to start with");

        for (var i = 0; i < FrameMeter.Window; i++)
        {
            meter.Record(16.0);
        }

        Assert.Equal(FrameMeter.Window, meter.Count);
        Assert.True(Math.Abs(meter.MeanMs - 16.0) < 1e-9, "only the last window is in the mean");
        Assert.False(meter.Broken, "and the budget is whole again");
    }

    [Case]
    public static void A_meter_waits_for_half_a_window_before_it_says_the_budget_is_broken()
    {
        var meter = Fed(100.0, (FrameMeter.Window / 2) - 1);

        Assert.False(meter.Broken, "the first frames after a level change are not a verdict");
        meter.Record(100.0);
        Assert.True(meter.Broken, "half a window of slow frames is");
    }

    [Case]
    public static void Resetting_a_meter_clears_it()
    {
        var meter = Fed(50.0, FrameMeter.Window);

        meter.Reset();

        Assert.Equal(0, meter.Count);
        Assert.False(meter.Broken, "a fresh start");
        Assert.True(meter.WorstMs == 0.0, "nothing worst");
    }

    [Case]
    public static void The_target_is_sixteen_thousand_instances_with_a_crowd_of_192_at_sixty_hertz()
    {
        // The numbers of ADR 0044, set from the recorded baseline (docs/engine/performance.md) before the demo was measured: a change to them is a change of the target and is made in the ADR.
        Assert.Equal(5, Budget.TargetLevel);
        Assert.Equal(16000, Levels.Instances(Budget.TargetLevel));
        Assert.Equal(192, Levels.Characters(Budget.TargetLevel));
    }
}
