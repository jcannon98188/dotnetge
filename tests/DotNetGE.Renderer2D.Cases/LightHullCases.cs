using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Renderer2D.Cases;

/// <summary>
/// The light hull builder turns an author's outline into the clean counter-clockwise polygon the shadow test reads (ADR 0010). The oracle is a construction: the Cases make a simple polygon
/// first (a star-shaped one, which is simple by construction), then dirty it the ways an outline gets dirty, and the builder must give back the polygon the Cases started from.
/// </summary>
public static class LightHullCases
{
    [Case]
    public static void A_clockwise_square_with_a_repeat_and_a_collinear_point_builds_the_counter_clockwise_square()
    {
        // Clockwise from the top-left, with the first corner twice and a point in the middle of the right side.
        Vector2[] outline = [new(0, 4), new(0, 4), new(4, 4), new(4, 2), new(4, 0), new(0, 0)];

        var status = LightHullBuilder.Build(outline, out var hull);

        Assert.Equal(LightHullStatus.Built, status);
        Assert.NotNull(hull);
        Assert.SequenceEqual(new Vector2[] { new(0, 0), new(4, 0), new(4, 4), new(0, 4) }, Canonical(hull!.Points));
        Assert.Equal(16f, hull.Area);
        Assert.True(hull.IsConvex, "a square is convex");
        Assert.Equal(new Vector2(0, 0), hull.Min);
        Assert.Equal(new Vector2(4, 4), hull.Max);
    }

    [Case]
    public static void Edges_run_counter_clockwise_and_each_normal_points_out()
    {
        Vector2[] outline = [new(0, 0), new(4, 0), new(4, 4), new(0, 4)];

        LightHullBuilder.Build(outline, out var hull);

        Assert.Equal(4, hull!.Edges.Count);
        // The bottom edge faces down, the right edge faces right, the top faces up and the left faces left.
        Assert.SequenceEqual(
            new[] { new Vector2(0, -1), new Vector2(1, 0), new Vector2(0, 1), new Vector2(-1, 0) },
            hull.Edges.Select(e => e.Normal).ToArray());
        Assert.SequenceEqual(new[] { new Vector2(0, 0), new Vector2(4, 0), new Vector2(4, 4), new Vector2(0, 4) }, hull.Edges.Select(e => e.A).ToArray());
        Assert.SequenceEqual(new[] { new Vector2(4, 0), new Vector2(4, 4), new Vector2(0, 4), new Vector2(0, 0) }, hull.Edges.Select(e => e.B).ToArray());
    }

    [Case]
    public static void A_dent_makes_a_hull_that_is_not_convex()
    {
        // An arrowhead: the vertex at (2, 1) is a reflex corner.
        Vector2[] outline = [new(0, 0), new(2, 1), new(4, 0), new(2, 4)];

        LightHullBuilder.Build(outline, out var hull);

        Assert.False(hull!.IsConvex, "the arrowhead has a reflex corner");
        // The triangle (0,0) (4,0) (2,4) is 8 and the dent takes out the triangle (0,0) (4,0) (2,1), which is 2.
        Assert.Equal(6f, hull.Area);
    }

    [Case]
    public static void Points_that_are_not_finite_are_dropped_before_the_outline_is_judged()
    {
        Vector2[] outline = [new(0, 0), new(float.NaN, 1), new(4, 0), new(float.PositiveInfinity, 2), new(4, 4), new(0, 4)];

        var status = LightHullBuilder.Build(outline, out var hull);

        Assert.Equal(LightHullStatus.Built, status);
        Assert.SequenceEqual(new Vector2[] { new(0, 0), new(4, 0), new(4, 4), new(0, 4) }, Canonical(hull!.Points));
    }

    [Case]
    public static void Outlines_with_no_area_or_too_few_points_are_refused_and_say_why()
    {
        Assert.Equal(LightHullStatus.TooFewPoints, LightHullBuilder.Build([], out var none));
        Assert.Null(none);
        Assert.Equal(LightHullStatus.TooFewPoints, LightHullBuilder.Build([new Vector2(0, 0), new Vector2(1, 1)], out _));
        Assert.Equal(LightHullStatus.TooFewPoints, LightHullBuilder.Build([new Vector2(0, 0), new Vector2(0, 0), new Vector2(1, 1), new Vector2(1, 1)], out _));
        Assert.Equal(LightHullStatus.TooFewPoints, LightHullBuilder.Build([new Vector2(float.NaN, 0), new Vector2(0, 1), new Vector2(1, 1)], out _));

        // Four points on one line have no area: every one is collinear with its neighbours and they are removed until nothing is left.
        Assert.Equal(LightHullStatus.ZeroArea, LightHullBuilder.Build([new Vector2(0, 0), new Vector2(1, 0), new Vector2(2, 0), new Vector2(3, 0)], out var flat));
        Assert.Null(flat);
    }

    [Case]
    public static void Outlines_that_cross_or_touch_themselves_are_refused()
    {
        // A bow tie crosses itself in the middle.
        Assert.Equal(LightHullStatus.SelfIntersecting, LightHullBuilder.Build([new Vector2(0, 0), new Vector2(2, 2), new Vector2(2, 0), new Vector2(0, 2)], out var bowTie));
        Assert.Null(bowTie);

        // A corner that lands on the middle of a far edge touches without crossing; the shadow test would see a doubled edge, so it is refused too.
        Assert.Equal(
            LightHullStatus.SelfIntersecting,
            LightHullBuilder.Build([new Vector2(0, 0), new Vector2(4, 0), new Vector2(4, 4), new Vector2(2, 0), new Vector2(0, 4)], out _));
    }

    [Case]
    public static void A_spike_out_and_back_along_one_line_is_cut_off()
    {
        // The outline goes out to (8, 0) and back along the same line before turning; the spike has no width.
        Vector2[] outline = [new(0, 0), new(8, 0), new(4, 0), new(4, 4), new(0, 4)];

        var status = LightHullBuilder.Build(outline, out var hull);

        Assert.Equal(LightHullStatus.Built, status);
        Assert.SequenceEqual(new Vector2[] { new(0, 0), new(4, 0), new(4, 4), new(0, 4) }, Canonical(hull!.Points));
    }

    [Case]
    public static void Dirtied_star_shaped_outlines_build_the_polygon_they_started_from()
    {
        var rng = new SeededRandom(CaseSeed.Use());
        var normalTolerance = Renderer2DTolerances.Get("hull-normal");

        for (var trial = 0; trial < 200; trial++)
        {
            var star = RandomStar(ref rng);
            var expected = star.Select(p => new Vector2(p.X * 2, p.Y * 2)).ToArray();
            var outline = Dirty(star, ref rng);

            var status = LightHullBuilder.Build(outline, out var hull);

            var context = $"trial {trial}, outline {string.Join(' ', outline.Select(p => $"({p.X},{p.Y})"))}";
            Assert.Equal(LightHullStatus.Built, status, context);
            Assert.SequenceEqual(Canonical(expected), Canonical(hull!.Points), context);

            // The area as the shoelace sum over the integer corners, in whole numbers.
            long twice = 0;
            for (var i = 0; i < star.Count; i++)
            {
                var a = star[i];
                var b = star[(i + 1) % star.Count];
                twice += (long)a.X * b.Y - (long)b.X * a.Y;
            }

            Assert.Equal(twice * 2f, hull.Area, context);
            Assert.Equal(AllCornersTurnLeft(expected), hull.IsConvex, context);

            // Each edge is a hull edge, in order, and its normal points out: a step from the edge's middle along the normal leaves the polygon and a step against it enters.
            Assert.Equal(expected.Length, hull.Edges.Count, context);
            for (var i = 0; i < hull.Edges.Count; i++)
            {
                var edge = hull.Edges[i];
                Assert.Equal(hull.Points[i], edge.A, context);
                Assert.Equal(hull.Points[(i + 1) % hull.Points.Count], edge.B, context);
                Assert.Near(1f, edge.Normal.Length(), normalTolerance, context);
                var direction = edge.B - edge.A;
                Assert.Near(0f, Vector2.Dot(direction, edge.Normal), normalTolerance * direction.Length(), context);
                var middle = (edge.A + edge.B) / 2;
                Assert.False(Contains(expected, middle + (edge.Normal * 0.01f)), "outside: " + context);
                Assert.True(Contains(expected, middle - (edge.Normal * 0.01f)), "inside: " + context);
            }

            Assert.Equal(expected.Min(p => p.X), hull.Min.X, context);
            Assert.Equal(expected.Min(p => p.Y), hull.Min.Y, context);
            Assert.Equal(expected.Max(p => p.X), hull.Max.X, context);
            Assert.Equal(expected.Max(p => p.Y), hull.Max.Y, context);
        }
    }

    [Case]
    public static void Outlines_that_are_not_simple_are_never_built_into_a_hull()
    {
        var rng = new SeededRandom(CaseSeed.Use());
        var built = 0;
        var refused = 0;

        for (var trial = 0; trial < 300; trial++)
        {
            var count = 3 + rng.NextInt(6);
            var outline = new Vector2[count];
            for (var i = 0; i < count; i++)
            {
                outline[i] = new Vector2(rng.NextInt(9), rng.NextInt(9));
            }

            var status = LightHullBuilder.Build(outline, out var hull);

            // The oracle is every pair of edges of the outline as given, tested for a shared point by exact integer arithmetic. An outline whose cleaned form is simple builds; one that is not does not.
            if (status == LightHullStatus.Built)
            {
                built++;
                Assert.True(IsSimple(hull!.Points), "a built hull is a simple polygon: " + string.Join(' ', outline));
            }
            else
            {
                refused++;

                // And the other way: an outline that is already clean (no repeat, no corner on a line, no crossing) has nothing to refuse it for.
                Assert.False(IsSimple(outline), "a simple outline is built: " + string.Join(' ', outline));
            }
        }

        // The generator must exercise both outcomes or the Case proves nothing.
        Assert.True(built > 10 && refused > 10, $"built {built}, refused {refused}");
    }

    private static List<(int X, int Y)> RandomStar(ref SeededRandom rng)
    {
        // Points around the origin sorted by angle make a polygon that is simple. A set is kept only when every corner turns and no three neighbours are collinear.
        while (true)
        {
            var count = 3 + rng.NextInt(9);
            var points = new List<(int X, int Y)>();
            while (points.Count < count)
            {
                var p = (X: rng.NextInt(41) - 20, Y: rng.NextInt(41) - 20);
                if (p != (0, 0))
                {
                    points.Add(p);
                }
            }

            points.Sort((a, b) => Math.Atan2(a.Y, a.X).CompareTo(Math.Atan2(b.Y, b.X)));
            var ok = true;
            for (var i = 0; i < count && ok; i++)
            {
                var a = points[i];
                var b = points[(i + 1) % count];
                var c = points[(i + 2) % count];
                ok = ((long)a.X * b.Y) - ((long)b.X * a.Y) > 0 && Cross(b.X - a.X, b.Y - a.Y, c.X - b.X, c.Y - b.Y) != 0;
            }

            if (ok)
            {
                return points;
            }
        }
    }

    private static Vector2[] Dirty(List<(int X, int Y)> star, ref SeededRandom rng)
    {
        // Doubled, so the middle of an edge is a whole number; then middles and repeats are added, the start moves and the winding may flip.
        var dirty = new List<Vector2>();
        for (var i = 0; i < star.Count; i++)
        {
            var a = star[i];
            var b = star[(i + 1) % star.Count];
            dirty.Add(new Vector2(a.X * 2, a.Y * 2));
            while (rng.NextInt(4) == 0)
            {
                dirty.Add(new Vector2(a.X * 2, a.Y * 2));
            }

            if (rng.NextInt(2) == 0)
            {
                dirty.Add(new Vector2(a.X + b.X, a.Y + b.Y));
            }
        }

        var shift = rng.NextInt(dirty.Count);
        var rotated = dirty.Skip(shift).Concat(dirty.Take(shift)).ToList();
        if (rng.NextInt(2) == 0)
        {
            rotated.Reverse();
        }

        return rotated.ToArray();
    }

    /// <summary>The corners rotated to start at the smallest, so two outlines of the same polygon compare equal whichever corner they begin at.</summary>
    private static Vector2[] Canonical(IReadOnlyList<Vector2> points)
    {
        var start = 0;
        for (var i = 1; i < points.Count; i++)
        {
            if (points[i].X < points[start].X || (points[i].X == points[start].X && points[i].Y < points[start].Y))
            {
                start = i;
            }
        }

        return Enumerable.Range(0, points.Count).Select(i => points[(start + i) % points.Count]).ToArray();
    }

    private static long Cross(long ax, long ay, long bx, long by) => (ax * by) - (ay * bx);

    /// <summary>A polygon is convex when every corner is on the left of every edge: checked all pairs, not corner by corner.</summary>
    private static bool AllCornersTurnLeft(Vector2[] polygon)
    {
        for (var i = 0; i < polygon.Length; i++)
        {
            var a = polygon[i];
            var b = polygon[(i + 1) % polygon.Length];
            foreach (var p in polygon)
            {
                if (((b.X - a.X) * (p.Y - a.Y)) - ((b.Y - a.Y) * (p.X - a.X)) < 0)
                {
                    return false;
                }
            }
        }

        return true;
    }

    /// <summary>The even-odd rule by a ray to +X.</summary>
    private static bool Contains(Vector2[] polygon, Vector2 p)
    {
        var inside = false;
        for (var i = 0; i < polygon.Length; i++)
        {
            var a = polygon[i];
            var b = polygon[(i + 1) % polygon.Length];
            if ((a.Y > p.Y) != (b.Y > p.Y) && p.X < a.X + ((p.Y - a.Y) / (b.Y - a.Y) * (b.X - a.X)))
            {
                inside = !inside;
            }
        }

        return inside;
    }

    /// <summary>No two edges that are not neighbours share a point, and neighbours share only their end.</summary>
    private static bool IsSimple(IReadOnlyList<Vector2> points)
    {
        var n = points.Count;
        for (var i = 0; i < n; i++)
        {
            for (var j = i + 1; j < n; j++)
            {
                var neighbours = j == i + 1 || (i == 0 && j == n - 1);
                var a = points[i];
                var b = points[(i + 1) % n];
                var c = points[j];
                var d = points[(j + 1) % n];
                if (neighbours)
                {
                    // Neighbours turn at the shared corner: they are not on one line.
                    var shared = j == i + 1 ? b : a;
                    var other1 = j == i + 1 ? a : b;
                    var other2 = j == i + 1 ? d : c;
                    if (((shared.X - other1.X) * (other2.Y - shared.Y)) - ((shared.Y - other1.Y) * (other2.X - shared.X)) == 0)
                    {
                        return false;
                    }
                }
                else if (SegmentsShareAPoint(a, b, c, d))
                {
                    return false;
                }
            }
        }

        return true;
    }

    private static bool SegmentsShareAPoint(Vector2 a, Vector2 b, Vector2 c, Vector2 d)
    {
        static double Side(Vector2 p, Vector2 q, Vector2 r) => ((double)(q.X - p.X) * (r.Y - p.Y)) - ((double)(q.Y - p.Y) * (r.X - p.X));
        static bool OnSegment(Vector2 p, Vector2 q, Vector2 r) =>
            Math.Min(p.X, q.X) <= r.X && r.X <= Math.Max(p.X, q.X) && Math.Min(p.Y, q.Y) <= r.Y && r.Y <= Math.Max(p.Y, q.Y);

        var d1 = Side(a, b, c);
        var d2 = Side(a, b, d);
        var d3 = Side(c, d, a);
        var d4 = Side(c, d, b);
        if (((d1 > 0 && d2 < 0) || (d1 < 0 && d2 > 0)) && ((d3 > 0 && d4 < 0) || (d3 < 0 && d4 > 0)))
        {
            return true;
        }

        return (d1 == 0 && OnSegment(a, b, c)) || (d2 == 0 && OnSegment(a, b, d)) || (d3 == 0 && OnSegment(c, d, a)) || (d4 == 0 && OnSegment(c, d, b));
    }
}
