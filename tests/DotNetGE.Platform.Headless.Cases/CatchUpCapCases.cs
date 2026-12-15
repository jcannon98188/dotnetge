using System;
using System.Collections.Generic;
using DotNetGE.Hosting;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Platform.Headless.Cases;

/// <summary>The Fixed Update catch-up cap invariant (ADR 0001): a Frame runs at most the cap and the excess time is dropped, not paid back later.</summary>
public static class CatchUpCapCases
{
    [Case]
    public static void A_large_delta_runs_at_most_the_cap_of_Fixed_Updates_and_drops_the_rest()
    {
        using var probe = new Probe(new GameOptions { MaxFixedUpdatesPerFrame = 3 });
        probe.Layer.Step(TimeSpan.Zero);
        probe.Take();

        probe.Layer.Step(TimeSpan.FromSeconds(10));

        Assert.Equal("I F F F U R", probe.Take());
        Assert.Equal(3L, probe.Game.Services.Get<TimeService>().FixedUpdateCount);
    }

    [Case]
    public static void Dropped_time_is_never_paid_back_in_a_later_Frame()
    {
        using var probe = new Probe(new GameOptions { FixedUpdatesPerSecond = 50, MaxFixedUpdatesPerFrame = 3 });
        probe.Layer.Step(TimeSpan.Zero);
        probe.Layer.Step(TimeSpan.FromSeconds(10));
        probe.Take();

        // After the stall the Game owes only what elapses from now on: one 50 Hz step per 20 ms Frame, not the 497 steps the stall skipped.
        for (var i = 0; i < 5; i++)
        {
            probe.Layer.Step(TimeSpan.FromMilliseconds(20));
            Assert.Equal("I F U R", probe.Take(), $"Frame {i} after the stall");
        }
    }

    [Case]
    public static void A_delta_of_exactly_the_cap_runs_the_cap_with_nothing_to_drop_and_alpha_zero()
    {
        // At 50 Hz a step is 20 ms, so 80 ms is exactly the cap of 4 and 100 ms is one step more than the cap.
        using var probe = new Probe(new GameOptions { FixedUpdatesPerSecond = 50, MaxFixedUpdatesPerFrame = 4 });
        var time = probe.Game.Services.Get<TimeService>();
        probe.Layer.Step(TimeSpan.Zero);
        probe.Take();

        probe.Layer.Step(TimeSpan.FromMilliseconds(80));
        Assert.Equal("I F F F F U R", probe.Take());
        Assert.Near(0.0, time.InterpolationAlpha, 1e-9);

        probe.Layer.Step(TimeSpan.FromMilliseconds(100));
        Assert.Equal("I F F F F U R", probe.Take());
        Assert.Near(0.0, time.InterpolationAlpha, 1e-9);

        probe.Layer.Step(TimeSpan.FromMilliseconds(20));
        Assert.Equal("I F U R", probe.Take(), "the fifth step of the 100 ms Frame was dropped, not owed");
    }

    [Case]
    public static void Time_below_one_step_is_kept_and_reported_as_the_Interpolation_Alpha()
    {
        using var probe = new Probe(new GameOptions { FixedUpdatesPerSecond = 50 });
        var time = probe.Game.Services.Get<TimeService>();
        probe.Layer.Step(TimeSpan.Zero);

        probe.Layer.Step(TimeSpan.FromMilliseconds(10));
        Assert.Equal(0L, time.FixedUpdateCount);
        Assert.Near(0.5, time.InterpolationAlpha, 1e-6);

        probe.Layer.Step(TimeSpan.FromMilliseconds(10));
        Assert.Equal(1L, time.FixedUpdateCount);
        Assert.Near(0.0, time.InterpolationAlpha, 1e-6);
    }

    [Case]
    public static void The_stalled_Frame_keeps_the_fraction_of_a_step_it_could_not_run_but_not_the_whole_steps()
    {
        using var probe = new Probe(new GameOptions { FixedUpdatesPerSecond = 50, MaxFixedUpdatesPerFrame = 2 });
        var time = probe.Game.Services.Get<TimeService>();
        probe.Layer.Step(TimeSpan.Zero);

        // 205 ms is 10.25 steps' worth at 50 Hz: two run, eight whole steps are dropped, a quarter step stays.
        probe.Layer.Step(TimeSpan.FromMilliseconds(205));

        Assert.Equal(2L, time.FixedUpdateCount);
        Assert.Near(0.25, time.InterpolationAlpha, 1e-9);
    }

    [Case]
    public static void For_any_sequence_of_deltas_no_Frame_exceeds_the_cap_and_the_Game_matches_a_naive_step_by_step_model()
    {
        foreach (var seed in new[] { 1, 2, 3, 17, 4242, 20260101 })
        {
            var rng = new Lcg((uint)seed);
            var cap = 1 + (int)(rng.Next() % 6);
            var hz = new[] { 30, 60, 120, 144 }[rng.Next() % 4];
            using var probe = new Probe(new GameOptions { FixedUpdatesPerSecond = hz, MaxFixedUpdatesPerFrame = cap });
            var time = probe.Game.Services.Get<TimeService>();
            var model = new NaiveFixedStepModel(hz, cap);

            probe.Layer.Step(TimeSpan.Zero);
            probe.Take();
            for (var frame = 0; frame < 200; frame++)
            {
                // Mostly ordinary Frames of 1 to 40 ms, with an occasional stall of up to 3 s.
                var ticks = rng.Next() % 25 == 0 ? (long)(rng.Next() % 30_000_000) : 10_000L + (rng.Next() % 400_000);
                var before = time.FixedUpdateCount;

                probe.Layer.Step(TimeSpan.FromTicks(ticks));
                probe.Take();
                var ran = (int)(time.FixedUpdateCount - before);

                var expected = model.Advance(ticks);
                Assert.True(ran <= cap, $"seed {seed} frame {frame}: ran {ran} Fixed Updates, cap {cap}");
                Assert.Equal(expected, ran, $"seed {seed} frame {frame} (hz {hz}, cap {cap}, delta {ticks} ticks)");
                Assert.True(time.InterpolationAlpha >= 0 && time.InterpolationAlpha < 1, $"seed {seed} frame {frame}: alpha {time.InterpolationAlpha}");
            }
        }
    }

    /// <summary>The deliberately naive Oracle: it owes time in ticks times Hz and pays one step at a time in a loop, dropping what the cap leaves.</summary>
    private sealed class NaiveFixedStepModel(int hz, int cap)
    {
        private long _owed;

        public int Advance(long ticks)
        {
            _owed += ticks * hz;
            var ran = 0;
            while (_owed >= TimeSpan.TicksPerSecond && ran < cap)
            {
                _owed -= TimeSpan.TicksPerSecond;
                ran++;
            }

            while (_owed >= TimeSpan.TicksPerSecond)
            {
                _owed -= TimeSpan.TicksPerSecond;
            }

            return ran;
        }
    }

    private sealed class Lcg(uint seed)
    {
        private uint _state = seed;

        public uint Next()
        {
            _state = unchecked((_state * 1664525u) + 1013904223u);
            return _state >> 8;
        }
    }
}
