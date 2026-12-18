using DotNetGE.Testing.Cases;

namespace Stress2D.Cases;

/// <summary>
/// The on-screen counter as text (ADR 0045): the entity count, the Particle count, the frame time against the budget, and where the budget breaks. The oracle is the ticket's wording and the text written out by hand here.
/// </summary>
public static class ReadoutCases
{
    private const double Budget = 1000.0 / 60.0;

    private static FrameBudget MeterAt(double ms, int steps = 8)
    {
        var meter = new FrameBudget(steps, Budget, warmupFrames: 1);
        meter.Observe(0, true, ms);
        return meter;
    }

    [Case]
    public static void The_first_line_counts_the_sprites_the_Particles_and_the_bodies()
    {
        var readout = new StressReadout();

        readout.Update(new StressCounts(5, 8, 50_000, 32_768, 1_000, true, false), MeterAt(12.0), StressLadder.Default, StressLadder.Target);

        Assert.Equal("SPRITES 50000  PARTICLES 32768  BODIES 1000", readout.Line(0).ToString());
    }

    [Case]
    public static void The_second_line_shows_the_frame_time_against_the_budget_and_says_ok()
    {
        var readout = new StressReadout();

        readout.Update(new StressCounts(0, 8, 2_000, 2_048, 100, true, false), MeterAt(12.34), StressLadder.Default, StressLadder.Target);

        Assert.Equal("FRAME 12.3 MS  BUDGET 16.7 MS  OK", readout.Line(1).ToString());
    }

    [Case]
    public static void The_second_line_says_over_when_the_frame_time_is_over_the_budget()
    {
        var readout = new StressReadout();

        readout.Update(new StressCounts(6, 8, 75_000, 49_152, 1_500, true, false), MeterAt(21.96), StressLadder.Default, StressLadder.Target);

        Assert.Equal("FRAME 22.0 MS  BUDGET 16.7 MS  OVER", readout.Line(1).ToString());
    }

    [Case]
    public static void The_third_line_says_which_step_the_ladder_is_on_and_whether_it_is_filling_or_holding()
    {
        var readout = new StressReadout();

        readout.Update(new StressCounts(2, 8, 10_000, 8_192, 400, false, false), MeterAt(5.0), StressLadder.Default, StressLadder.Target);
        Assert.Equal("STEP 3/8  FILLING", readout.Line(2).ToString());

        readout.Update(new StressCounts(2, 8, 10_000, 8_192, 400, true, false), MeterAt(5.0), StressLadder.Default, StressLadder.Target);
        Assert.Equal("STEP 3/8  HOLDING", readout.Line(2).ToString());
    }

    [Case]
    public static void The_third_line_shows_when_the_frame_budget_breaks_and_at_how_many_sprites()
    {
        var steps = StressLadder.Default;
        var meter = new FrameBudget(steps.Count, Budget, warmupFrames: 0);
        for (var i = 0; i < 20; i++)
        {
            meter.Observe(0, true, 5.0);
            meter.Observe(0, true, 5.0);
        }

        for (var i = 0; i < 20; i++)
        {
            meter.Observe(1, true, 30.0);
        }

        meter.Observe(2, true, 30.0);
        var readout = new StressReadout();

        readout.Update(new StressCounts(2, 8, 10_000, 8_192, 400, true, false), meter, steps, StressLadder.Target);

        Assert.Equal("STEP 3/8  BROKE AT 5000 SPRITES", readout.Line(2).ToString());
    }

    [Case]
    public static void The_fourth_line_is_empty_until_the_ladder_is_done_and_then_says_whether_the_target_was_met()
    {
        var steps = StressLadder.Default;
        var readout = new StressReadout();
        readout.Update(new StressCounts(7, 8, 100_000, 65_536, 2_000, true, false), MeterAt(5.0), steps, StressLadder.Target);
        Assert.Equal(0, readout.Line(3).Length);

        var met = new FrameBudget(steps.Count, Budget, warmupFrames: 0);
        var missed = new FrameBudget(steps.Count, Budget, warmupFrames: 0);
        var short_ = new FrameBudget(steps.Count, Budget, warmupFrames: 0);
        for (var s = 0; s < steps.Count; s++)
        {
            for (var i = 0; i < 10; i++)
            {
                met.Observe(s, true, 9.0);
                missed.Observe(s, true, s < 5 ? 9.0 : 40.0);
            }
        }

        short_.Observe(0, true, 3.0);
        var done = new StressCounts(7, 8, 100_000, 65_536, 2_000, true, true);

        readout.Update(done, met, steps, StressLadder.Target);
        Assert.Equal("TARGET 50000 SPRITES AT 16.7 MS  MET", readout.Line(3).ToString());
        readout.Update(done, missed, steps, StressLadder.Target);
        Assert.Equal("TARGET 50000 SPRITES AT 16.7 MS  NOT MET", readout.Line(3).ToString());
        readout.Update(done, short_, steps, StressLadder.Target);
        Assert.Equal("TARGET 50000 SPRITES AT 16.7 MS  NOT REACHED", readout.Line(3).ToString());
    }

    [Case]
    public static void The_counter_says_whether_the_frame_is_over_the_budget_for_the_picture_to_colour_it()
    {
        var readout = new StressReadout();
        var counts = new StressCounts(0, 8, 2_000, 2_048, 100, true, false);

        readout.Update(counts, MeterAt(12.0), StressLadder.Default, StressLadder.Target);
        Assert.False(readout.FrameOver, "12 ms is inside 16.7");

        readout.Update(counts, MeterAt(22.0), StressLadder.Default, StressLadder.Target);
        Assert.True(readout.FrameOver, "22 ms is over 16.7");
    }

    [Case]
    public static void The_counter_hands_the_picture_the_outcome_of_the_target_as_a_value()
    {
        var steps = StressLadder.Default;
        var readout = new StressReadout();
        var met = new FrameBudget(steps.Count, Budget, warmupFrames: 0);
        var missed = new FrameBudget(steps.Count, Budget, warmupFrames: 0);
        for (var s = 0; s < steps.Count; s++)
        {
            met.Observe(s, true, 9.0);
            missed.Observe(s, true, 40.0);
        }

        readout.Update(new StressCounts(7, 8, 100_000, 65_536, 2_000, true, false), met, steps, StressLadder.Target);
        Assert.Equal(ReadoutOutcome.None, readout.Outcome);

        var done = new StressCounts(7, 8, 100_000, 65_536, 2_000, true, true);
        readout.Update(done, met, steps, StressLadder.Target);
        Assert.Equal(ReadoutOutcome.Met, readout.Outcome);
        readout.Update(done, missed, steps, StressLadder.Target);
        Assert.Equal(ReadoutOutcome.NotMet, readout.Outcome);
        readout.Update(done, MeterAt(3.0), steps, StressLadder.Target);
        Assert.Equal(ReadoutOutcome.NotReached, readout.Outcome);
    }

    [Case]
    public static void A_line_never_runs_past_its_columns()
    {
        var readout = new StressReadout();

        readout.Update(new StressCounts(int.MaxValue - 1, 8, int.MaxValue, int.MaxValue, int.MaxValue, true, false), MeterAt(99_999.0), StressLadder.Default, StressLadder.Target);

        for (var i = 0; i < StressReadout.LineCount; i++)
        {
            Assert.True(readout.Line(i).Length <= StressReadout.Columns, "line " + i + " fits: " + readout.Line(i).Length);
        }

        Assert.True(readout.Line(1).ToString().StartsWith("FRAME 99999.0 MS", System.StringComparison.Ordinal), readout.Line(1).ToString());
    }

    [Case]
    public static void Every_character_of_the_counter_is_one_the_font_draws()
    {
        // The Presentation's font has the digits, the capital letters the counter uses, the point, the colon and the space; a character it lacked would draw as nothing.
        const string Drawn = "0123456789ABCDEFGHIKLMNOPRSTUVY .:/-";
        var steps = StressLadder.Default;
        var meter = new FrameBudget(steps.Count, Budget, warmupFrames: 0);
        for (var s = 0; s < steps.Count; s++)
        {
            for (var i = 0; i < 10; i++)
            {
                meter.Observe(s, true, s < 4 ? 9.0 : 30.0);
            }
        }

        var readout = new StressReadout();
        foreach (var finished in new[] { false, true })
        {
            readout.Update(new StressCounts(7, 8, 100_000, 65_536, 2_000, finished, finished), meter, steps, StressLadder.Target);
            for (var i = 0; i < StressReadout.LineCount; i++)
            {
                foreach (var c in readout.Line(i))
                {
                    Assert.True(Drawn.Contains(c, System.StringComparison.Ordinal), "'" + c + "' of line " + i + " is drawn by the font");
                }
            }
        }
    }
}
