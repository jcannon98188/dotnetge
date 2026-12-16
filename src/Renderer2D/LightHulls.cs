using System;
using System.Collections.Generic;
using System.Numerics;

namespace DotNetGE.Renderer2D;

/// <summary>Why an outline did or did not become a <see cref="LightHull"/>.</summary>
[UnstableApi]
public enum LightHullStatus
{
    /// <summary>The outline became a hull.</summary>
    Built = 0,

    /// <summary>Fewer than three distinct finite points were given.</summary>
    TooFewPoints = 1,

    /// <summary>The outline is a line or a point once repeated points and points on a straight run are taken out.</summary>
    ZeroArea = 2,

    /// <summary>Two edges of the outline cross or touch each other away from their shared corner.</summary>
    SelfIntersecting = 3,
}

/// <summary>One edge of a <see cref="LightHull"/>: the corner it starts at, the corner it ends at and the unit vector pointing out of the polygon.</summary>
/// <param name="A">The start corner.</param>
/// <param name="B">The end corner; the polygon runs counter-clockwise, so its inside is on the left of A to B.</param>
/// <param name="Normal">The unit normal, pointing away from the inside.</param>
[UnstableApi]
public readonly record struct LightEdge(Vector2 A, Vector2 B, Vector2 Normal);

/// <summary>A closed polygon that blocks light (ADR 0010): clean, simple, counter-clockwise, with its edges and normals worked out once.</summary>
[UnstableApi]
public sealed class LightHull
{
    internal LightHull(Vector2[] points, LightEdge[] edges, float area, Vector2 min, Vector2 max, bool isConvex)
    {
        Points = points;
        Edges = edges;
        Area = area;
        Min = min;
        Max = max;
        IsConvex = isConvex;
    }

    /// <summary>The corners, counter-clockwise (Y up), none repeated and none on a straight run.</summary>
    public IReadOnlyList<Vector2> Points { get; }

    /// <summary>One edge per corner: edge i runs from corner i to the next.</summary>
    public IReadOnlyList<LightEdge> Edges { get; }

    /// <summary>The area, always positive.</summary>
    public float Area { get; }

    /// <summary>The smallest x and y of the corners.</summary>
    public Vector2 Min { get; }

    /// <summary>The largest x and y of the corners.</summary>
    public Vector2 Max { get; }

    /// <summary>Whether every corner turns left, so the hull has no dent.</summary>
    public bool IsConvex { get; }
}

/// <summary>
/// Makes a <see cref="LightHull"/> from an author's outline. Points that are not finite and points repeated one after another (or the last repeating the first) are dropped; so is any corner that
/// lies exactly on the line through its neighbours, which also cuts off a spike that goes out and comes straight back, until none is left. An outline that is then a line or a point is refused, and so is one
/// whose edges cross or touch. A clockwise outline is turned around. Collinear means exactly collinear in double arithmetic: an outline with noise should be simplified by whoever made it.
/// </summary>
[UnstableApi]
public static class LightHullBuilder
{
    /// <summary>Builds the hull of <paramref name="outline"/>; <paramref name="hull"/> is null unless the result is <see cref="LightHullStatus.Built"/>.</summary>
    public static LightHullStatus Build(ReadOnlySpan<Vector2> outline, out LightHull? hull)
    {
        hull = null;
        var points = new List<Vector2>(outline.Length);
        foreach (var point in outline)
        {
            if (float.IsFinite(point.X) && float.IsFinite(point.Y))
            {
                points.Add(point);
            }
        }

        RemoveRepeats(points);
        if (points.Count < 3)
        {
            return LightHullStatus.TooFewPoints;
        }

        while (points.Count >= 3)
        {
            var straight = FindStraightCorner(points);
            if (straight < 0)
            {
                break;
            }

            points.RemoveAt(straight);
            RemoveRepeats(points);
        }

        if (points.Count < 3)
        {
            return LightHullStatus.ZeroArea;
        }

        if (HasCrossingEdges(points))
        {
            return LightHullStatus.SelfIntersecting;
        }

        double twiceArea = 0;
        for (var i = 0; i < points.Count; i++)
        {
            var a = points[i];
            var b = points[(i + 1) % points.Count];
            twiceArea += ((double)a.X * b.Y) - ((double)b.X * a.Y);
        }

        if (twiceArea == 0)
        {
            return LightHullStatus.ZeroArea;
        }

        if (twiceArea < 0)
        {
            points.Reverse();
            twiceArea = -twiceArea;
        }

        var corners = points.ToArray();
        var edges = new LightEdge[corners.Length];
        var min = corners[0];
        var max = corners[0];
        var convex = true;
        for (var i = 0; i < corners.Length; i++)
        {
            var a = corners[i];
            var b = corners[(i + 1) % corners.Length];
            var c = corners[(i + 2) % corners.Length];
            var direction = b - a;
            edges[i] = new LightEdge(a, b, Vector2.Normalize(new Vector2(direction.Y, -direction.X)));
            min = Vector2.Min(min, a);
            max = Vector2.Max(max, a);
            if (Cross(a, b, c) < 0)
            {
                convex = false;
            }
        }

        hull = new LightHull(corners, edges, (float)(twiceArea / 2), min, max, convex);
        return LightHullStatus.Built;
    }

    private static void RemoveRepeats(List<Vector2> points)
    {
        for (var i = points.Count - 1; i > 0; i--)
        {
            if (points[i] == points[i - 1])
            {
                points.RemoveAt(i);
            }
        }

        while (points.Count > 1 && points[^1] == points[0])
        {
            points.RemoveAt(points.Count - 1);
        }
    }

    private static int FindStraightCorner(List<Vector2> points)
    {
        for (var i = 0; i < points.Count; i++)
        {
            var before = points[(i + points.Count - 1) % points.Count];
            var after = points[(i + 1) % points.Count];
            if (Cross(before, points[i], after) == 0)
            {
                return i;
            }
        }

        return -1;
    }

    private static bool HasCrossingEdges(List<Vector2> points)
    {
        var n = points.Count;
        for (var i = 0; i < n; i++)
        {
            for (var j = i + 1; j < n; j++)
            {
                // Edges that share a corner meet there and, with no corner on a straight run, nowhere else.
                if (j == i + 1 || (i == 0 && j == n - 1))
                {
                    continue;
                }

                if (SegmentsMeet(points[i], points[(i + 1) % n], points[j], points[(j + 1) % n]))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static bool SegmentsMeet(Vector2 a, Vector2 b, Vector2 c, Vector2 d)
    {
        var d1 = Cross(a, b, c);
        var d2 = Cross(a, b, d);
        var d3 = Cross(c, d, a);
        var d4 = Cross(c, d, b);
        if (((d1 > 0 && d2 < 0) || (d1 < 0 && d2 > 0)) && ((d3 > 0 && d4 < 0) || (d3 < 0 && d4 > 0)))
        {
            return true;
        }

        return (d1 == 0 && Within(a, b, c)) || (d2 == 0 && Within(a, b, d)) || (d3 == 0 && Within(c, d, a)) || (d4 == 0 && Within(c, d, b));
    }

    /// <summary>For a point already known to be on the line through p and q, whether it is between them.</summary>
    private static bool Within(Vector2 p, Vector2 q, Vector2 r) =>
        Math.Min(p.X, q.X) <= r.X && r.X <= Math.Max(p.X, q.X) && Math.Min(p.Y, q.Y) <= r.Y && r.Y <= Math.Max(p.Y, q.Y);

    /// <summary>The z of (b - a) x (c - a) in double arithmetic: positive when c is to the left of a to b.</summary>
    private static double Cross(Vector2 a, Vector2 b, Vector2 c) =>
        (((double)b.X - a.X) * ((double)c.Y - a.Y)) - (((double)b.Y - a.Y) * ((double)c.X - a.X));
}
