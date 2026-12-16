using System;
using DotNetGE.Sampling;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Animation.Cases;

/// <summary>Keyframe sampling (ADR 0028) against the naive glTF reference model, for random tracks and random times, plus a few tracks worked out by hand.</summary>
public static class SamplingCases
{
    private static readonly double Tolerance = Tolerances.Of("keyframe-sample");

    private static void CompareRandomTracks(Interpolation interpolation, bool isRotation)
    {
        var random = new SeededRandom(CaseSeed.Use());
        for (var trial = 0; trial < 150; trial++)
        {
            var data = TrackData.Random(ref random, interpolation, isRotation);
            var track = data.Build();
            var result = new float[data.Components];
            for (var sample = 0; sample < 24; sample++)
            {
                // Before the first key, between keys, exactly on a key and after the last.
                var time = sample < 4
                    ? data.Times[random.NextInt(data.Times.Length)]
                    : (float)Draw.Between(ref random, data.Times[0] - 0.3, data.Times[^1] + 0.3);
                track.Sample(time, result);
                var expected = Reference.Sample(data, time);
                for (var j = 0; j < data.Components; j++)
                {
                    Assert.Near(expected[j], result[j], Tolerance, $"trial {trial}, time {time}, component {j} of a {interpolation} track of {data.Times.Length} keys");
                }
            }
        }
    }

    [Case]
    public static void A_step_track_matches_the_reference_for_random_tracks_and_times() => CompareRandomTracks(Interpolation.Step, isRotation: false);

    [Case]
    public static void A_linear_track_matches_the_reference_for_random_tracks_and_times() => CompareRandomTracks(Interpolation.Linear, isRotation: false);

    [Case]
    public static void A_cubic_spline_track_matches_the_reference_for_random_tracks_and_times() => CompareRandomTracks(Interpolation.CubicSpline, isRotation: false);

    [Case]
    public static void A_linear_rotation_track_matches_the_reference_slerp_for_random_tracks_and_times() => CompareRandomTracks(Interpolation.Linear, isRotation: true);

    [Case]
    public static void A_cubic_spline_rotation_track_matches_the_reference_for_random_tracks_and_times() => CompareRandomTracks(Interpolation.CubicSpline, isRotation: true);

    [Case]
    public static void A_sampled_rotation_is_a_unit_quaternion()
    {
        var random = new SeededRandom(CaseSeed.Use());
        var result = new float[4];
        for (var trial = 0; trial < 100; trial++)
        {
            var data = TrackData.Random(ref random, trial % 2 == 0 ? Interpolation.Linear : Interpolation.CubicSpline, isRotation: true);
            var track = data.Build();
            for (var sample = 0; sample < 12; sample++)
            {
                track.Sample((float)Draw.Between(ref random, data.Times[0], data.Times[^1] + 0.1), result);
                var length = Math.Sqrt(result[0] * result[0] + result[1] * result[1] + result[2] * result[2] + result[3] * result[3]);
                Assert.Near(1.0, length, Tolerance);
            }
        }
    }

    [Case]
    public static void A_track_holds_its_first_value_before_the_first_key_and_its_last_after_the_last()
    {
        var track = new KeyframeTrack([1f, 2f], [10f, 20f], 1, Interpolation.Linear);
        Assert.Equal(10f, track.SampleScalar(-5f));
        Assert.Equal(10f, track.SampleScalar(1f));
        Assert.Equal(20f, track.SampleScalar(2f));
        Assert.Equal(20f, track.SampleScalar(99f));
        Assert.Equal(10f, track.SampleScalar(float.NaN));
        Assert.Equal(15f, track.SampleScalar(1.5f));
    }

    [Case]
    public static void A_cubic_spline_scales_its_tangents_by_the_time_between_keys()
    {
        // Keys at 0 and 2 seconds: value 0 leaving with tangent 1, value 0 arriving with tangent 0. At t = 1 (u = 0.5) the Hermite basis gives h10 = 0.125, so the value is 0.125 * span (2) * 1 = 0.25.
        var track = new KeyframeTrack([0f, 2f], [0f, 0f, 1f, 0f, 0f, 0f], 1, Interpolation.CubicSpline);
        Assert.Near(0.25, track.SampleScalar(1f), Tolerance);

        // Zero tangents between 0 and 1 make the smoothstep 3u^2 - 2u^3: 0.15625 at u = 0.25.
        var smooth = new KeyframeTrack([0f, 1f], [0f, 0f, 0f, 0f, 1f, 0f], 1, Interpolation.CubicSpline);
        Assert.Near(0.15625, smooth.SampleScalar(0.25f), Tolerance);
        Assert.Near(0.5, smooth.SampleScalar(0.5f), Tolerance);
    }

    [Case]
    public static void A_step_track_changes_value_on_the_key_and_not_before()
    {
        var track = new KeyframeTrack([0f, 1f, 2f], [1f, 2f, 3f], 1, Interpolation.Step);
        Assert.Equal(1f, track.SampleScalar(0.999f));
        Assert.Equal(2f, track.SampleScalar(1f));
        Assert.Equal(2f, track.SampleScalar(1.999f));
        Assert.Equal(3f, track.SampleScalar(2f));
    }

    [Case]
    public static void A_rotation_blends_on_the_shortest_arc()
    {
        // 90 degrees about Z is (0, 0, sin 45, cos 45); its negation is the same rotation. Halfway from the identity is 45 degrees about Z whichever sign the key carries.
        var s = (float)Math.Sin(Math.PI / 4);
        var c = (float)Math.Cos(Math.PI / 4);
        foreach (var sign in new[] { 1f, -1f })
        {
            var track = new KeyframeTrack([0f, 1f], [0f, 0f, 0f, 1f, 0f, 0f, sign * s, sign * c], 4, Interpolation.Linear, isRotation: true);
            var q = new float[4];
            track.Sample(0.5f, q);
            Assert.Near(0.0, q[0], Tolerance);
            Assert.Near(0.0, q[1], Tolerance);
            Assert.Near(Math.Sin(Math.PI / 8), q[2], Tolerance);
            Assert.Near(Math.Cos(Math.PI / 8), q[3], Tolerance);
        }
    }

    [Case]
    public static void A_vector_track_fills_every_component_and_a_short_result_is_refused()
    {
        var track = new KeyframeTrack([0f, 1f], [0f, 10f, 100f, 1f, 20f, 200f], 3, Interpolation.Linear);
        var v = new float[3];
        track.Sample(0.5f, v);
        Assert.Equal(0.5f, v[0]);
        Assert.Equal(15f, v[1]);
        Assert.Equal(150f, v[2]);
        Assert.Throws<ArgumentException>(() => track.Sample(0.5f, new float[2]));
        Assert.Throws<InvalidOperationException>(() => track.SampleScalar(0.5f));
    }

    [Case]
    public static void A_track_refuses_keys_that_are_out_of_order_or_the_wrong_size()
    {
        Assert.Throws<ArgumentException>(() => new KeyframeTrack([], [], 1, Interpolation.Linear));
        Assert.Throws<ArgumentException>(() => new KeyframeTrack([0f, 0f], [1f, 2f], 1, Interpolation.Linear));
        Assert.Throws<ArgumentException>(() => new KeyframeTrack([1f, 0f], [1f, 2f], 1, Interpolation.Linear));
        Assert.Throws<ArgumentException>(() => new KeyframeTrack([0f, float.NaN], [1f, 2f], 1, Interpolation.Linear));
        Assert.Throws<ArgumentException>(() => new KeyframeTrack([0f, 1f], [1f], 1, Interpolation.Linear));
        Assert.Throws<ArgumentException>(() => new KeyframeTrack([0f, 1f], [1f, 2f], 1, Interpolation.CubicSpline));
        Assert.Throws<ArgumentException>(() => new KeyframeTrack([0f, 1f], [1f, float.PositiveInfinity], 1, Interpolation.Linear));
        Assert.Throws<ArgumentException>(() => new KeyframeTrack([0f], [0f, 0f, 1f], 3, Interpolation.Linear, isRotation: true));
        Assert.Throws<ArgumentOutOfRangeException>(() => new KeyframeTrack([0f], [0f], 0, Interpolation.Linear));
        Assert.Throws<ArgumentOutOfRangeException>(() => new KeyframeTrack([0f], new float[17], 17, Interpolation.Linear));
    }
}
