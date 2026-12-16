using System;
using System.Collections.Generic;
using DotNetGE.Sampling;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Animation.Cases;

/// <summary>Loop and time maths (ADR 0028): the timeline of a clip against a reference that walks it, and marker crossings against a reference that checks every instant of a fine grid.</summary>
public static class PlaybackCases
{
    private static readonly double Tolerance = Tolerances.Of("time-math");

    [Case]
    public static void Wrapping_a_clock_matches_a_walk_along_the_timeline_for_random_times_durations_and_modes()
    {
        var random = new SeededRandom(CaseSeed.Use());
        for (var trial = 0; trial < 2000; trial++)
        {
            var duration = Draw.Between(ref random, 0.05, 5);
            var time = Draw.Between(ref random, -1, 40);
            foreach (var mode in new[] { LoopMode.Once, LoopMode.Loop, LoopMode.PingPong })
            {
                var expected = mode switch
                {
                    LoopMode.Once => Reference.Walk(Math.Max(time, 0), duration, PlaybackDirection.Forward, loops: false, out _),
                    LoopMode.Loop => Reference.Walk(Math.Max(time, 0), duration, PlaybackDirection.Forward, loops: true, out _),
                    _ => Reference.Walk(Math.Max(time, 0), duration, PlaybackDirection.PingPong, loops: true, out _),
                };
                Assert.Near(expected, TimeMath.Wrap(time, duration, mode), Tolerance, $"{mode}: time {time}, duration {duration}");
            }
        }
    }

    [Case]
    public static void Wrapping_works_the_values_out_by_hand_and_a_once_clock_finishes_at_the_end()
    {
        Assert.Near(0.25, TimeMath.Wrap(2.25, 1, LoopMode.Loop), Tolerance);
        Assert.Near(0.75, TimeMath.Wrap(1.25, 1, LoopMode.PingPong), Tolerance);
        Assert.Near(0.25, TimeMath.Wrap(2.25, 1, LoopMode.PingPong), Tolerance);
        Assert.Near(1.0, TimeMath.Wrap(9, 1, LoopMode.Once), Tolerance);
        Assert.Near(0.0, TimeMath.Wrap(-3, 1, LoopMode.Loop), Tolerance);
        Assert.False(TimeMath.IsFinished(0.99, 1, LoopMode.Once));
        Assert.True(TimeMath.IsFinished(1, 1, LoopMode.Once));
        Assert.False(TimeMath.IsFinished(100, 1, LoopMode.Loop));
        Assert.False(TimeMath.IsFinished(100, 1, LoopMode.PingPong));
        Assert.Throws<ArgumentOutOfRangeException>(() => TimeMath.Wrap(1, 0, LoopMode.Loop));
        Assert.Throws<ArgumentOutOfRangeException>(() => TimeMath.Wrap(1, double.NaN, LoopMode.Loop));
        Assert.Throws<ArgumentOutOfRangeException>(() => TimeMath.Wrap(1, 1, (LoopMode)9));
    }

    [Case]
    public static void A_playback_position_and_direction_match_a_walk_for_random_clocks()
    {
        var random = new SeededRandom(CaseSeed.Use());
        for (var trial = 0; trial < 2000; trial++)
        {
            var duration = Draw.Between(ref random, 0.05, 5);
            var elapsed = Draw.Between(ref random, 0, 40);
            foreach (var direction in new[] { PlaybackDirection.Forward, PlaybackDirection.Reverse, PlaybackDirection.PingPong })
            {
                foreach (var loops in new[] { false, true })
                {
                    var playback = new Playback(duration, direction, loops);
                    var expected = Reference.Walk(elapsed, duration, direction, loops, out var expectedForward);
                    var actual = playback.Position(elapsed, out var forward);
                    Assert.Near(expected, actual, Tolerance, $"{direction}, loops {loops}: elapsed {elapsed}, duration {duration}");
                    Assert.Equal(expectedForward, forward, $"{direction}, loops {loops}: elapsed {elapsed}, duration {duration}");
                }
            }
        }
    }

    [Case]
    public static void A_playback_that_does_not_loop_finishes_after_one_pass_and_holds_its_last_position()
    {
        var forward = new Playback(2, PlaybackDirection.Forward, loops: false);
        Assert.Equal(2.0, forward.Length);
        Assert.False(forward.IsFinished(1.99));
        Assert.True(forward.IsFinished(2));
        Assert.Equal(2.0, forward.Position(50, out _));
        Assert.Equal(2.0, forward.Normalize(50));

        var reverse = new Playback(2, PlaybackDirection.Reverse, loops: false);
        Assert.Equal(0.0, reverse.Position(2, out var movingForward));
        Assert.False(movingForward);
        Assert.Equal(2.0, reverse.Position(0, out _));

        var pingPong = new Playback(2, PlaybackDirection.PingPong, loops: false);
        Assert.Equal(4.0, pingPong.Length);
        Assert.False(pingPong.IsFinished(3.99));
        Assert.True(pingPong.IsFinished(4));
        Assert.Equal(0.0, pingPong.Position(40, out _));

        var looping = new Playback(2, PlaybackDirection.PingPong, loops: true);
        Assert.False(looping.IsFinished(1e9));
        Assert.Equal(1e9, looping.Normalize(1e9));
        Assert.Equal(0.0, looping.Normalize(-5));
    }

    private static void CompareCrossings(PlaybackDirection direction, bool loops)
    {
        var random = new SeededRandom(CaseSeed.Use());
        for (var trial = 0; trial < 400; trial++)
        {
            // Whole numbers of 1/64 s for the clip and the marker, so every instant a marker can be at is on the reference's grid; the window itself is any pair of times.
            var steps = 1 + random.NextInt(24);
            var duration = steps / (double)Reference.GridPerSecond;
            var marker = random.NextInt(steps + 1) / (double)Reference.GridPerSecond;
            var playback = new Playback(duration, direction, loops);
            var previous = Draw.Chance(ref random, 0.25) ? 0 : (Draw.Chance(ref random, 0.5) ? random.NextInt(400) / (double)Reference.GridPerSecond : Draw.Between(ref random, 0, 4 * playback.Length));
            var current = previous + (Draw.Chance(ref random, 0.3) ? random.NextInt(200) / (double)Reference.GridPerSecond : Draw.Between(ref random, 0, 3 * playback.Length));
            var includeStart = Draw.Chance(ref random, 0.5);

            var expected = Reference.Instants(playback, marker, previous, current, includeStart);
            var actual = new List<double>();
            playback.AppendCrossings(marker, previous, current, includeStart, actual);
            var context = $"{direction}, loops {loops}: duration {steps}/64, marker {marker}, window {(includeStart ? "[" : "(")}{previous}, {current}]";
            Assert.SequenceEqual(expected, actual, context);
        }
    }

    [Case]
    public static void Forward_marker_crossings_match_the_grid_reference_with_and_without_looping()
    {
        CompareCrossings(PlaybackDirection.Forward, loops: true);
        CompareCrossings(PlaybackDirection.Forward, loops: false);
    }

    [Case]
    public static void Reverse_marker_crossings_match_the_grid_reference_with_and_without_looping()
    {
        CompareCrossings(PlaybackDirection.Reverse, loops: true);
        CompareCrossings(PlaybackDirection.Reverse, loops: false);
    }

    [Case]
    public static void Ping_pong_marker_crossings_match_the_grid_reference_with_and_without_looping()
    {
        CompareCrossings(PlaybackDirection.PingPong, loops: true);
        CompareCrossings(PlaybackDirection.PingPong, loops: false);
    }

    [Case]
    public static void Consecutive_windows_cross_every_marker_exactly_once()
    {
        var random = new SeededRandom(CaseSeed.Use());
        foreach (var direction in new[] { PlaybackDirection.Forward, PlaybackDirection.Reverse, PlaybackDirection.PingPong })
        {
            foreach (var loops in new[] { false, true })
            {
                for (var trial = 0; trial < 100; trial++)
                {
                    var playback = new Playback(Draw.Between(ref random, 0.1, 3), direction, loops);
                    var marker = Draw.Between(ref random, 0, playback.Duration);
                    var whole = new List<double>();
                    playback.AppendCrossings(marker, 0, 12, includeStart: true, whole);

                    // The same stretch of the clock cut into random frames, as a Game's Frames cut it.
                    var pieces = new List<double>();
                    var at = 0.0;
                    var first = true;
                    while (at < 12)
                    {
                        var next = Math.Min(12, at + Draw.Between(ref random, 0.001, 0.9));
                        playback.AppendCrossings(marker, at, next, first, pieces);
                        first = false;
                        at = next;
                    }

                    Assert.SequenceEqual(whole, pieces, $"{direction}, loops {loops}, marker {marker}, duration {playback.Duration}");
                }
            }
        }
    }

    [Case]
    public static void A_looping_forward_clip_crosses_its_marker_once_per_pass_including_the_wrap()
    {
        var playback = new Playback(1, PlaybackDirection.Forward, loops: true);
        var crossings = new List<double>();
        playback.AppendCrossings(0.25, 0.9, 2.3, includeStart: false, crossings);
        Assert.SequenceEqual(new[] { 1.25, 2.25 }, crossings);

        // A marker at the end is crossed as each pass ends, and one at the start as each pass begins.
        crossings.Clear();
        playback.AppendCrossings(1, 0, 3, includeStart: true, crossings);
        Assert.SequenceEqual(new[] { 1.0, 2.0, 3.0 }, crossings);
        crossings.Clear();
        playback.AppendCrossings(0, 0, 3, includeStart: true, crossings);
        Assert.SequenceEqual(new[] { 0.0, 1.0, 2.0, 3.0 }, crossings);
        crossings.Clear();
        playback.AppendCrossings(0, 0, 3, includeStart: false, crossings);
        Assert.SequenceEqual(new[] { 1.0, 2.0, 3.0 }, crossings);
    }

    [Case]
    public static void A_ping_pong_clip_crosses_an_inner_marker_twice_per_round_trip_and_a_turning_marker_once()
    {
        var playback = new Playback(1, PlaybackDirection.PingPong, loops: true);
        var crossings = new List<double>();
        playback.AppendCrossings(0.25, 0, 4, includeStart: true, crossings);
        Assert.SequenceEqual(new[] { 0.25, 1.75, 2.25, 3.75 }, crossings);

        crossings.Clear();
        playback.AppendCrossings(1, 0, 4, includeStart: true, crossings);
        Assert.SequenceEqual(new[] { 1.0, 3.0 }, crossings);
    }

    [Case]
    public static void A_reverse_clip_crosses_a_marker_as_the_clock_comes_down_to_it()
    {
        var playback = new Playback(2, PlaybackDirection.Reverse, loops: false);
        var crossings = new List<double>();
        playback.AppendCrossings(0.5, 0, 10, includeStart: true, crossings);
        Assert.SequenceEqual(new[] { 1.5 }, crossings);

        // The clock stops at the end of the pass, so a window past it adds nothing.
        crossings.Clear();
        playback.AppendCrossings(0.5, 1.6, 10, includeStart: false, crossings);
        Assert.Equal(0, crossings.Count);
    }

    [Case]
    public static void A_playback_refuses_a_duration_that_is_not_above_zero_and_finite_and_an_undefined_direction()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new Playback(0, PlaybackDirection.Forward, true));
        Assert.Throws<ArgumentOutOfRangeException>(() => new Playback(-1, PlaybackDirection.Forward, true));
        Assert.Throws<ArgumentOutOfRangeException>(() => new Playback(double.NaN, PlaybackDirection.Forward, true));
        Assert.Throws<ArgumentOutOfRangeException>(() => new Playback(double.PositiveInfinity, PlaybackDirection.Forward, true));
        Assert.Throws<ArgumentOutOfRangeException>(() => new Playback(1, (PlaybackDirection)7, true));
        Assert.Throws<ArgumentNullException>(() => new Playback(1, PlaybackDirection.Forward, true).AppendCrossings(0, 0, 1, true, null!));
    }
}
