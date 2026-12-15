// Derived from Box2D v3.1.1 (https://github.com/erincatto/box2d), Copyright (c) 2023 Erin Catto, MIT licence (see Box2D-LICENSE.txt).
// Port of src/hull.c.

using System;
using static DotNetGE.Physics2D.MathFunctions;

namespace DotNetGE.Physics2D;

/// <summary>Quickhull (b2ComputeHull, b2ValidateHull).</summary>
internal static class HullFunctions
{
    // quickhull recursion
    private static Hull RecurseHull(Vec2 p1, Vec2 p2, ReadOnlySpan<Vec2> ps, int count)
    {
        Hull hull = default;
        hull.Count = 0;

        if (count == 0)
        {
            return hull;
        }

        // create an edge vector pointing from p1 to p2
        Vec2 e = Normalize(Sub(p2, p1));

        // discard points left of e and find point furthest to the right of e
        Vec2Array8 rightPoints = default;
        int rightCount = 0;

        int bestIndex = 0;
        float bestDistance = Cross(Sub(ps[bestIndex], p1), e);
        if (bestDistance > 0.0f)
        {
            rightPoints[rightCount++] = ps[bestIndex];
        }

        for (int i = 1; i < count; ++i)
        {
            float distance = Cross(Sub(ps[i], p1), e);
            if (distance > bestDistance)
            {
                bestIndex = i;
                bestDistance = distance;
            }

            if (distance > 0.0f)
            {
                rightPoints[rightCount++] = ps[i];
            }
        }

        if (bestDistance < 2.0f * Constants.LinearSlop)
        {
            return hull;
        }

        Vec2 bestPoint = ps[bestIndex];

        // compute hull to the right of p1-bestPoint
        Hull hull1 = RecurseHull(p1, bestPoint, rightPoints, rightCount);

        // compute hull to the right of bestPoint-p2
        Hull hull2 = RecurseHull(bestPoint, p2, rightPoints, rightCount);

        // stitch together hulls
        for (int i = 0; i < hull1.Count; ++i)
        {
            hull.Points[hull.Count++] = hull1.Points[i];
        }

        hull.Points[hull.Count++] = bestPoint;

        for (int i = 0; i < hull2.Count; ++i)
        {
            hull.Points[hull.Count++] = hull2.Points[i];
        }

        return hull;
    }

    /// <summary>
    /// Quickhull. Merges vertices and removes collinear points using the linear slop; returns an empty hull (Count 0) if it fails.
    /// Fails for fewer than 3 or more than 8 points.
    /// </summary>
    public static Hull ComputeHull(ReadOnlySpan<Vec2> points, int count)
    {
        Hull hull = default;
        hull.Count = 0;

        if (count < 3 || count > Constants.MaxPolygonVertices)
        {
            // check your data
            return hull;
        }

        count = MinInt(count, Constants.MaxPolygonVertices);

        Aabb aabb = new(new Vec2(Constants.FltMax, Constants.FltMax), new Vec2(-Constants.FltMax, -Constants.FltMax));

        // Perform aggressive point welding. First point always remains.
        // Also compute the bounding box for later.
        Vec2Array8 ps = default;
        int n = 0;
        float linearSlop = Constants.LinearSlop;
        float tolSqr = 16.0f * linearSlop * linearSlop;
        for (int i = 0; i < count; ++i)
        {
            aabb.LowerBound = Min(aabb.LowerBound, points[i]);
            aabb.UpperBound = Max(aabb.UpperBound, points[i]);

            Vec2 vi = points[i];

            bool unique = true;
            for (int j = 0; j < i; ++j)
            {
                Vec2 vj = points[j];

                float distSqr = DistanceSquared(vi, vj);
                if (distSqr < tolSqr)
                {
                    unique = false;
                    break;
                }
            }

            if (unique)
            {
                ps[n++] = vi;
            }
        }

        if (n < 3)
        {
            // all points very close together, check your data and check your scale
            return hull;
        }

        // Find an extreme point as the first point on the hull
        Vec2 c = AabbCenter(aabb);
        int f1 = 0;
        float dsq1 = DistanceSquared(c, ps[f1]);
        for (int i = 1; i < n; ++i)
        {
            float dsq = DistanceSquared(c, ps[i]);
            if (dsq > dsq1)
            {
                f1 = i;
                dsq1 = dsq;
            }
        }

        // remove p1 from working set
        Vec2 p1 = ps[f1];
        ps[f1] = ps[n - 1];
        n = n - 1;

        int f2 = 0;
        float dsq2 = DistanceSquared(p1, ps[f2]);
        for (int i = 1; i < n; ++i)
        {
            float dsq = DistanceSquared(p1, ps[i]);
            if (dsq > dsq2)
            {
                f2 = i;
                dsq2 = dsq;
            }
        }

        // remove p2 from working set
        Vec2 p2 = ps[f2];
        ps[f2] = ps[n - 1];
        n = n - 1;

        // split the points into points that are left and right of the line p1-p2.
        Vec2Array8 rightPoints = default;
        int rightCount = 0;

        Vec2Array8 leftPoints = default;
        int leftCount = 0;

        Vec2 e = Normalize(Sub(p2, p1));

        for (int i = 0; i < n; ++i)
        {
            float d = Cross(Sub(ps[i], p1), e);

            // slop used here to skip points that are very close to the line p1-p2
            if (d >= 2.0f * linearSlop)
            {
                rightPoints[rightCount++] = ps[i];
            }
            else if (d <= -2.0f * linearSlop)
            {
                leftPoints[leftCount++] = ps[i];
            }
        }

        // compute hulls on right and left
        Hull hull1 = RecurseHull(p1, p2, rightPoints, rightCount);
        Hull hull2 = RecurseHull(p2, p1, leftPoints, leftCount);

        if (hull1.Count == 0 && hull2.Count == 0)
        {
            // all points collinear
            return hull;
        }

        // stitch hulls together, preserving CCW winding order
        hull.Points[hull.Count++] = p1;

        for (int i = 0; i < hull1.Count; ++i)
        {
            hull.Points[hull.Count++] = hull1.Points[i];
        }

        hull.Points[hull.Count++] = p2;

        for (int i = 0; i < hull2.Count; ++i)
        {
            hull.Points[hull.Count++] = hull2.Points[i];
        }

        // merge collinear
        bool searching = true;
        while (searching && hull.Count > 2)
        {
            searching = false;

            for (int i = 0; i < hull.Count; ++i)
            {
                int i1 = i;
                int i2 = (i + 1) % hull.Count;
                int i3 = (i + 2) % hull.Count;

                Vec2 s1 = hull.Points[i1];
                Vec2 s2 = hull.Points[i2];
                Vec2 s3 = hull.Points[i3];

                // unit edge vector for s1-s3
                Vec2 r = Normalize(Sub(s3, s1));

                float distance = Cross(Sub(s2, s1), r);
                if (distance <= 2.0f * linearSlop)
                {
                    // remove midpoint from hull
                    for (int j = i2; j < hull.Count - 1; ++j)
                    {
                        hull.Points[j] = hull.Points[j + 1];
                    }

                    hull.Count -= 1;

                    // continue searching for collinear points
                    searching = true;

                    break;
                }
            }
        }

        if (hull.Count < 3)
        {
            // all points collinear, shouldn't be reached since this was validated above
            hull.Count = 0;
        }

        return hull;
    }

    /// <summary>Is the hull convex with no collinear points? Expensive; for tests and tooling.</summary>
    public static bool ValidateHull(in Hull hull)
    {
        if (hull.Count < 3 || Constants.MaxPolygonVertices < hull.Count)
        {
            return false;
        }

        // test that every point is behind every edge
        for (int i = 0; i < hull.Count; ++i)
        {
            // create an edge vector
            int i1 = i;
            int i2 = i < hull.Count - 1 ? i1 + 1 : 0;
            Vec2 p = hull.Points[i1];
            Vec2 e = Normalize(Sub(hull.Points[i2], p));

            for (int j = 0; j < hull.Count; ++j)
            {
                // skip points that subtend the current edge
                if (j == i1 || j == i2)
                {
                    continue;
                }

                float distance = Cross(Sub(hull.Points[j], p), e);
                if (distance >= 0.0f)
                {
                    return false;
                }
            }
        }

        // test for collinear points
        float linearSlop = Constants.LinearSlop;
        for (int i = 0; i < hull.Count; ++i)
        {
            int i1 = i;
            int i2 = (i + 1) % hull.Count;
            int i3 = (i + 2) % hull.Count;

            Vec2 p1 = hull.Points[i1];
            Vec2 p2 = hull.Points[i2];
            Vec2 p3 = hull.Points[i3];

            Vec2 e = Normalize(Sub(p3, p1));

            float distance = Cross(Sub(p2, p1), e);
            if (distance <= linearSlop)
            {
                // p1-p2-p3 are collinear
                return false;
            }
        }

        return true;
    }
}
