using System;
using System.Collections.Generic;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Physics2D.Cases;

/// <summary>Box2D v3.1.1 convex hulls, segment and GJK distance, pair shape casts, sweeps and time of impact replayed against recorded Box2D outputs (ADR 0020).</summary>
public static class Box2DHullDistanceCases
{
    [Case(Name = "box2d-hull")]
    public static void Convex_hulls_and_polygons_built_from_them_match_the_recorded_Box2D_outputs()
    {
        var tol = Recordings.Tolerance("box2d-exact");
        var seen = 0;
        var nonEmpty = 0;
        var polygons = 0;
        foreach (var row in Recordings.Load("hull.txt"))
        {
            var count = row.I();
            var points = new Vec2[count];
            for (var i = 0; i < count; ++i)
            {
                points[i] = row.V();
            }

            row.Marker(">");
            var expectedCount = row.I();
            var expected = new Vec2[expectedCount];
            for (var i = 0; i < expectedCount; ++i)
            {
                expected[i] = row.V();
            }

            var expectedValid = row.B();
            var hull = HullFunctions.ComputeHull(points, count);
            Cmp.I(row, "hull count", expectedCount, hull.Count);
            for (var i = 0; i < expectedCount && i < hull.Count; ++i)
            {
                Cmp.V(row, "hull point" + i, expected[i], hull.Points[i], tol);
            }

            Assert.Equal(expectedValid, HullFunctions.ValidateHull(hull), row.Where + " valid");
            seen++;
            if (hull.Count > 0)
            {
                nonEmpty++;
            }

            if (!row.AtEnd)
            {
                row.Marker(">");
                var radius = row.F();
                var pos = row.V();
                var rot = row.R();
                var expected0 = row.Poly();
                var expected1 = row.Poly();
                var expected2 = row.Poly();
                Cmp.Poly(row, "polygon", expected0, GeometryFunctions.MakePolygon(hull, radius), tol);
                Cmp.Poly(row, "offset polygon", expected1, GeometryFunctions.MakeOffsetPolygon(hull, pos, rot), tol);
                Cmp.Poly(row, "offset rounded polygon", expected2, GeometryFunctions.MakeOffsetRoundedPolygon(hull, pos, rot, radius), tol);
                polygons++;
            }
        }

        Assert.True(seen >= 500, "expected hull records, found " + seen);
        Assert.True(nonEmpty > 200, "the corpus should contain many valid hulls, found " + nonEmpty);
        Assert.True(polygons > 50, "the corpus should contain polygons built from hulls, found " + polygons);
    }

    [Case(Name = "box2d-segment-distance")]
    public static void Segment_distance_matches_the_recorded_Box2D_outputs()
    {
        var tol = Recordings.Tolerance("box2d-exact");
        var seen = 0;
        foreach (var row in Recordings.Load("distance.txt"))
        {
            if (row.Tag != "segdist")
            {
                continue;
            }

            var p1 = row.V();
            var q1 = row.V();
            var p2 = row.V();
            var q2 = row.V();
            row.Marker(">");
            var closest1 = row.V();
            var closest2 = row.V();
            var fraction1 = row.F();
            var fraction2 = row.F();
            var distanceSquared = row.F();
            var actual = DistanceFunctions.SegmentDistance(p1, q1, p2, q2);
            Cmp.V(row, "closest1", closest1, actual.Closest1, tol);
            Cmp.V(row, "closest2", closest2, actual.Closest2, tol);
            Cmp.F(row, "fraction1", fraction1, actual.Fraction1, tol);
            Cmp.F(row, "fraction2", fraction2, actual.Fraction2, tol);
            Cmp.F(row, "distanceSquared", distanceSquared, actual.DistanceSquared, tol);
            seen++;
        }

        Assert.True(seen >= 1000, "expected segment distance records, found " + seen);
    }

    [Case(Name = "box2d-make-offset-proxy")]
    public static void Offset_proxies_match_the_recorded_Box2D_outputs()
    {
        var tol = Recordings.Tolerance("box2d-exact");
        var seen = 0;
        foreach (var row in Recordings.Load("distance.txt"))
        {
            if (row.Tag != "makeoffsetproxy")
            {
                continue;
            }

            var count = row.I();
            var radius = row.F();
            var points = new Vec2[count];
            for (var i = 0; i < count; ++i)
            {
                points[i] = row.V();
            }

            var pos = row.V();
            var rot = row.R();
            row.Marker(">");
            var expected = row.Proxy();
            var actual = DistanceFunctions.MakeOffsetProxy(points, count, radius, pos, rot);
            Cmp.Proxy(row, "proxy", expected, actual, tol);
            seen++;
        }

        Assert.True(seen >= 50, "expected offset proxy records, found " + seen);
    }

    [Case(Name = "box2d-shape-distance")]
    public static void GJK_shape_distance_and_simplex_cache_match_the_recorded_Box2D_outputs()
    {
        var tol = Recordings.Tolerance("box2d-exact");
        var seen = 0;
        var separated = 0;
        foreach (var row in Recordings.Load("shapedist.txt"))
        {
            var input = new DistanceInput { UseRadii = row.B(), ProxyA = row.Proxy(), ProxyB = row.Proxy(), TransformA = row.X(), TransformB = row.X() };
            var cache = row.Cache();
            row.Marker(">");
            var pointA = row.V();
            var pointB = row.V();
            var normal = row.V();
            var distance = row.F();
            var iterations = row.I();
            var simplexCount = row.I();
            var expectedCache = row.Cache();
            var actual = DistanceFunctions.ShapeDistance(input, ref cache);
            Cmp.V(row, "pointA", pointA, actual.PointA, tol);
            Cmp.V(row, "pointB", pointB, actual.PointB, tol);
            Cmp.V(row, "normal", normal, actual.Normal, tol);
            Cmp.F(row, "distance", distance, actual.Distance, tol);
            Cmp.I(row, "iterations", iterations, actual.Iterations);
            Cmp.I(row, "simplexCount", simplexCount, actual.SimplexCount);
            Cmp.Cache(row, "cache", expectedCache, cache);
            seen++;
            if (distance > 0.0f)
            {
                separated++;
            }
        }

        Assert.True(seen >= 600, "expected shape distance records, found " + seen);
        Assert.True(separated > 200 && separated < seen - 50, "the corpus should mix separated and overlapping pairs, separated " + separated + " of " + seen);
    }

    [Case(Name = "box2d-shape-cast-pair")]
    public static void Pair_shape_casts_match_the_recorded_Box2D_outputs()
    {
        var tol = Recordings.Tolerance("box2d-exact");
        var seen = 0;
        var hits = 0;
        foreach (var row in Recordings.Load("shapecast.txt"))
        {
            if (row.Tag != "shapecastpair")
            {
                continue;
            }

            var input = new ShapeCastPairInput
            {
                ProxyA = row.Proxy(),
                ProxyB = row.Proxy(),
                TransformA = row.X(),
                TransformB = row.X(),
                TranslationB = row.V(),
                MaxFraction = row.F(),
                CanEncroach = row.B(),
            };
            row.Marker(">");
            var expected = row.Cast();
            Cmp.Cast(row, "cast", expected, DistanceFunctions.ShapeCast(input), tol);
            seen++;
            if (expected.Hit)
            {
                hits++;
            }
        }

        Assert.True(seen >= 400, "expected pair shape cast records, found " + seen);
        Assert.True(hits > 100, "the corpus should contain many hits, found " + hits);
    }

    [Case(Name = "box2d-sweep-transform")]
    public static void Sweep_transforms_match_the_recorded_Box2D_outputs()
    {
        var tol = Recordings.Tolerance("box2d-exact");
        var seen = 0;
        foreach (var row in Recordings.Load("shapecast.txt"))
        {
            if (row.Tag != "sweepxf")
            {
                continue;
            }

            var sweep = ReadSweep(row);
            var t = row.F();
            row.Marker(">");
            Cmp.X(row, "xf", row.X(), DistanceFunctions.GetSweepTransform(sweep, t), tol);
            seen++;
        }

        Assert.True(seen >= 150, "expected sweep records, found " + seen);
    }

    [Case(Name = "box2d-time-of-impact")]
    public static void Time_of_impact_matches_the_recorded_Box2D_outputs()
    {
        var tol = Recordings.Tolerance("box2d-exact");
        var seen = 0;
        var states = new int[5];
        foreach (var row in Recordings.Load("toi.txt"))
        {
            var input = new ToiInput
            {
                ProxyA = row.Proxy(),
                ProxyB = row.Proxy(),
                SweepA = ReadSweep(row),
                SweepB = ReadSweep(row),
                MaxFraction = row.F(),
            };
            row.Marker(">");
            var expectedState = row.I();
            var expectedFraction = row.F();
            var actual = DistanceFunctions.TimeOfImpact(input);
            Cmp.I(row, "state", expectedState, (int)actual.State);
            Cmp.F(row, "fraction", expectedFraction, actual.Fraction, tol);
            states[expectedState]++;
            seen++;
        }

        Assert.True(seen >= 600, "expected time of impact records, found " + seen);
        Assert.True(states[3] > 100, "the corpus should contain many hits, found " + states[3]);
        Assert.True(states[4] > 50, "the corpus should contain separated results, found " + states[4]);
    }

    private static Sweep ReadSweep(Row row)
    {
        var localCenter = row.V();
        var c1 = row.V();
        var c2 = row.V();
        var q1 = row.R();
        var q2 = row.R();
        return new Sweep { LocalCenter = localCenter, C1 = c1, C2 = c2, Q1 = q1, Q2 = q2 };
    }
}
