using System;
using System.Numerics;

namespace DotNetGE.Physics3D;

/// <summary>
/// The Gilbert-Johnson-Keerthi distance between the cores (the shapes without their rounding radius) of two convex shapes. It reports the closest pair of points when the cores are
/// apart and that they overlap when they touch, intersect or come closer than the touch tolerance; the penetration axis is then the narrow phase's business.
/// </summary>
internal static class Gjk
{
    /// <summary>Cores closer than this are treated as touching: the closest point direction is not reliable any more.</summary>
    public const float TouchDistance = 1e-4f;

    private const int MaxIterations = 48;
    private const float Converged = 1e-6f;

    public static Vector3 SupportWorld(ConvexShape3D shape, in Xf xf, Vector3 worldDir, bool simd) => xf.Apply(shape.SupportCore(xf.RotateInverse(worldDir), simd));

    /// <summary>The distance between the cores; when they overlap the distance is 0 and the points are meaningless.</summary>
    public static float Distance(ConvexShape3D a, in Xf xa, ConvexShape3D b, in Xf xb, bool simd, out Vector3 pointA, out Vector3 pointB, out bool overlapping)
    {
        Span<Vector3> w = stackalloc Vector3[4];
        Span<Vector3> sa = stackalloc Vector3[4];
        Span<Vector3> sb = stackalloc Vector3[4];
        Span<float> lam = stackalloc float[4];

        var dir = xb.P - xa.P;
        if (Jm.LengthSq(dir) < 1e-12f)
        {
            dir = Vector3.UnitX;
        }

        sa[0] = SupportWorld(a, xa, dir, simd);
        sb[0] = SupportWorld(b, xb, -dir, simd);
        w[0] = sa[0] - sb[0];
        lam[0] = 1f;
        var n = 1;
        var v = w[0];
        overlapping = false;
        for (var iter = 0; iter < MaxIterations; iter++)
        {
            var vv = Jm.Dot(v, v);
            if (vv <= TouchDistance * TouchDistance * 0.01f)
            {
                overlapping = true;
                break;
            }

            var d = -v;
            var na = SupportWorld(a, xa, d, simd);
            var nb = SupportWorld(b, xb, -d, simd);
            var nw = na - nb;
            if (vv - Jm.Dot(v, nw) <= Converged * vv)
            {
                break;
            }

            var duplicate = false;
            for (var i = 0; i < n; i++)
            {
                if (w[i] == nw)
                {
                    duplicate = true;
                    break;
                }
            }

            if (duplicate)
            {
                break;
            }

            w[n] = nw;
            sa[n] = na;
            sb[n] = nb;
            n++;
            var inside = Reduce(ref n, w, sa, sb, lam, out v);
            if (inside)
            {
                overlapping = true;
                break;
            }
        }

        pointA = default;
        pointB = default;
        for (var i = 0; i < n; i++)
        {
            pointA += sa[i] * lam[i];
            pointB += sb[i] * lam[i];
        }

        var dist = Jm.Length(pointA - pointB);
        if (dist <= TouchDistance)
        {
            overlapping = true;
        }

        if (overlapping)
        {
            return 0f;
        }

        return dist;
    }

    /// <summary>Finds the point of the simplex nearest the origin, drops the vertices it does not depend on and returns true when the origin is inside a full tetrahedron.</summary>
    private static bool Reduce(ref int n, Span<Vector3> w, Span<Vector3> sa, Span<Vector3> sb, Span<float> lam, out Vector3 v)
    {
        switch (n)
        {
            case 2:
                ReduceSegment(ref n, w, sa, sb, lam, 0, 1);
                break;
            case 3:
                ReduceTriangle(ref n, w, sa, sb, lam);
                break;
            case 4:
                if (ReduceTetra(ref n, w, sa, sb, lam))
                {
                    v = Vector3.Zero;
                    return true;
                }

                break;
        }

        v = default;
        for (var i = 0; i < n; i++)
        {
            v += w[i] * lam[i];
        }

        return false;
    }

    private static void Keep(ref int n, Span<Vector3> w, Span<Vector3> sa, Span<Vector3> sb, Span<float> lam, Span<float> weights)
    {
        var m = 0;
        for (var i = 0; i < n; i++)
        {
            if (weights[i] > 0f)
            {
                w[m] = w[i];
                sa[m] = sa[i];
                sb[m] = sb[i];
                lam[m] = weights[i];
                m++;
            }
        }

        if (m == 0)
        {
            // Numerically nothing survived: keep the first vertex.
            lam[0] = 1f;
            m = 1;
        }

        n = m;
    }

    private static void ReduceSegment(ref int n, Span<Vector3> w, Span<Vector3> sa, Span<Vector3> sb, Span<float> lam, int i, int j)
    {
        Span<float> weights = stackalloc float[4];
        SegmentWeights(w[i], w[j], out var wi, out var wj);
        weights[i] = wi;
        weights[j] = wj;
        Keep(ref n, w, sa, sb, lam, weights);
    }

    private static void SegmentWeights(Vector3 a, Vector3 b, out float wa, out float wb)
    {
        var ab = b - a;
        var denom = Jm.Dot(ab, ab);
        var t = denom > 0f ? -Jm.Dot(a, ab) / denom : 0f;
        if (t <= 0f)
        {
            wa = 1f;
            wb = 0f;
        }
        else if (t >= 1f)
        {
            wa = 0f;
            wb = 1f;
        }
        else
        {
            wa = 1f - t;
            wb = t;
        }
    }

    private static void ReduceTriangle(ref int n, Span<Vector3> w, Span<Vector3> sa, Span<Vector3> sb, Span<float> lam)
    {
        Span<float> weights = stackalloc float[4];
        TriangleWeights(w[0], w[1], w[2], out weights[0], out weights[1], out weights[2]);
        Keep(ref n, w, sa, sb, lam, weights);
    }

    /// <summary>Barycentric weights of the point of the triangle nearest the origin (Ericson, Real-Time Collision Detection 5.1.5).</summary>
    private static void TriangleWeights(Vector3 a, Vector3 b, Vector3 c, out float wa, out float wb, out float wc)
    {
        var ab = b - a;
        var ac = c - a;
        var ap = -a;
        var d1 = Jm.Dot(ab, ap);
        var d2 = Jm.Dot(ac, ap);
        if (d1 <= 0f && d2 <= 0f)
        {
            wa = 1f;
            wb = 0f;
            wc = 0f;
            return;
        }

        var bp = -b;
        var d3 = Jm.Dot(ab, bp);
        var d4 = Jm.Dot(ac, bp);
        if (d3 >= 0f && d4 <= d3)
        {
            wa = 0f;
            wb = 1f;
            wc = 0f;
            return;
        }

        var vc = (d1 * d4) - (d3 * d2);
        if (vc <= 0f && d1 >= 0f && d3 <= 0f)
        {
            var t = d1 / (d1 - d3);
            wa = 1f - t;
            wb = t;
            wc = 0f;
            return;
        }

        var cp = -c;
        var d5 = Jm.Dot(ab, cp);
        var d6 = Jm.Dot(ac, cp);
        if (d6 >= 0f && d5 <= d6)
        {
            wa = 0f;
            wb = 0f;
            wc = 1f;
            return;
        }

        var vb = (d5 * d2) - (d1 * d6);
        if (vb <= 0f && d2 >= 0f && d6 <= 0f)
        {
            var t = d2 / (d2 - d6);
            wa = 1f - t;
            wb = 0f;
            wc = t;
            return;
        }

        var va = (d3 * d6) - (d5 * d4);
        if (va <= 0f && (d4 - d3) >= 0f && (d5 - d6) >= 0f)
        {
            var t = (d4 - d3) / ((d4 - d3) + (d5 - d6));
            wa = 0f;
            wb = 1f - t;
            wc = t;
            return;
        }

        var sum = va + vb + vc;
        if (!(MathF.Abs(sum) > 1e-30f))
        {
            // A degenerate (collinear) triangle: the nearest point is on one of its edges.
            SegmentWeights(a, b, out var a0, out var b0);
            SegmentWeights(b, c, out var b1, out var c1);
            SegmentWeights(a, c, out var a2, out var c2);
            var d0 = Jm.LengthSq((a * a0) + (b * b0));
            var dd1 = Jm.LengthSq((b * b1) + (c * c1));
            var dd2 = Jm.LengthSq((a * a2) + (c * c2));
            if (d0 <= dd1 && d0 <= dd2)
            {
                wa = a0;
                wb = b0;
                wc = 0f;
            }
            else if (dd1 <= dd2)
            {
                wa = 0f;
                wb = b1;
                wc = c1;
            }
            else
            {
                wa = a2;
                wb = 0f;
                wc = c2;
            }

            return;
        }

        var denom = 1f / sum;
        var v = vb * denom;
        var w2 = vc * denom;
        wa = 1f - v - w2;
        wb = v;
        wc = w2;
    }

    private static bool ReduceTetra(ref int n, Span<Vector3> w, Span<Vector3> sa, Span<Vector3> sb, Span<float> lam)
    {
        var volume = Jm.Dot(Jm.Cross(w[1] - w[0], w[2] - w[0]), w[3] - w[0]);
        var scale = MathF.Max(Jm.LengthSq(w[1] - w[0]), MathF.Max(Jm.LengthSq(w[2] - w[0]), Jm.LengthSq(w[3] - w[0])));
        if (MathF.Abs(volume) > 1e-9f * scale * MathF.Sqrt(scale))
        {
            var outside = false;
            for (var f = 0; f < 4; f++)
            {
                GetFace(f, out var i, out var j, out var k, out var m);
                var normal = Jm.Cross(w[j] - w[i], w[k] - w[i]);
                var so = Jm.Dot(normal, w[m] - w[i]);
                var sp = Jm.Dot(normal, -w[i]);
                if (so * sp < 0f)
                {
                    outside = true;
                    break;
                }
            }

            if (!outside)
            {
                return true;
            }
        }

        // The origin is outside (or the tetrahedron is flat): the nearest point lies on one of the four faces.
        var best = float.MaxValue;
        Span<float> bestW = stackalloc float[4];
        Span<float> cur = stackalloc float[4];
        for (var f = 0; f < 4; f++)
        {
            GetFace(f, out var i, out var j, out var k, out _);
            cur.Clear();
            TriangleWeights(w[i], w[j], w[k], out var wi, out var wj, out var wk);
            cur[i] = wi;
            cur[j] = wj;
            cur[k] = wk;
            var p = (w[i] * wi) + (w[j] * wj) + (w[k] * wk);
            var d = Jm.LengthSq(p);
            if (d < best)
            {
                best = d;
                cur.CopyTo(bestW);
            }
        }

        Keep(ref n, w, sa, sb, lam, bestW);
        return false;
    }

    private static void GetFace(int f, out int i, out int j, out int k, out int opposite)
    {
        switch (f)
        {
            case 0:
                i = 0;
                j = 1;
                k = 2;
                opposite = 3;
                break;
            case 1:
                i = 0;
                j = 1;
                k = 3;
                opposite = 2;
                break;
            case 2:
                i = 0;
                j = 2;
                k = 3;
                opposite = 1;
                break;
            default:
                i = 1;
                j = 2;
                k = 3;
                opposite = 0;
                break;
        }
    }
}
