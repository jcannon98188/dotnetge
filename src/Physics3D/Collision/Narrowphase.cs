using System;
using System.Numerics;

namespace DotNetGE.Physics3D;

/// <summary>
/// The narrow phase between two convex shapes, in Jolt's structure (ADR 0019): the cores (shapes without their rounding radius) are tested with GJK; cores that are apart give the
/// penetration axis from the closest points, cores that overlap give it from a separating axis test over the face normals and edge pairs of the cores, which is exact for the
/// polytopes, segments and points the engine's shapes reduce to. A contact manifold of up to four points is then built from the supporting faces of both shapes.
/// </summary>
internal static class Narrowphase
{
    private const float TieMargin = 1e-6f;
    private const int FeatureCapacity = 64;

    [ThreadStatic]
    private static Scratch? s_scratch;

    private static Scratch Get() => s_scratch ??= new Scratch();

    /// <summary>
    /// Tests two convex shapes. Returns false when they are further apart than <paramref name="maxSeparation"/>. Otherwise the manifold holds the normal from A to B, the
    /// depth (negative while the surfaces are apart) and the deepest point pair; with <paramref name="fullManifold"/> the supporting faces are clipped into up to four points.
    /// </summary>
    public static bool Collide(ConvexShape3D a, in Xf xa, ConvexShape3D b, in Xf xb, float maxSeparation, bool fullManifold, Manifold3D manifold, bool simd)
    {
        manifold.Clear();
        var sum = a.Radius + b.Radius;
        var dist = Gjk.Distance(a, xa, b, xb, simd, out var pa, out var pb, out var overlapping);
        Vector3 n;
        float depth;
        Vector3 pointA;
        Vector3 pointB;
        if (!overlapping)
        {
            var separation = dist - sum;
            if (separation > maxSeparation)
            {
                return false;
            }

            n = (pb - pa) / dist;
            depth = -separation;
            pointA = pa + (n * a.Radius);
            pointB = pb - (n * b.Radius);
        }
        else
        {
            // The cores overlap: like Jolt, measure the whole shapes (a box is then sharp, not rounded) along the axis of least overlap.
            depth = Separate(a, xa, b, xb, simd, out n);
            if (depth < -maxSeparation)
            {
                return false;
            }

            pointA = SupportFullWorld(a, xa, n, simd);
            pointB = SupportFullWorld(b, xb, -n, simd);
        }

        manifold.Normal = n;
        manifold.Depth = depth;
        manifold.Count = 1;
        manifold.PointsA[0] = pointA;
        manifold.PointsB[0] = pointB;
        if (fullManifold)
        {
            BuildManifold(a, xa, b, xb, maxSeparation, manifold);
        }

        return true;
    }

    /// <summary>Casts the segment <c>origin + t * translation</c>, t in 0..1, at <paramref name="shape"/> placed at <paramref name="xf"/>.</summary>
    public static bool RayCast(Shape3D shape, in Xf xf, Vector3 origin, Vector3 translation, out float fraction, out Vector3 normal)
    {
        if (!shape.RayCast(xf.ApplyInverse(origin), xf.RotateInverse(translation), out fraction, out var local))
        {
            normal = default;
            return false;
        }

        normal = xf.Rotate(local);
        return true;
    }

    // ---------------------------------------------------------------------------------------------------------------------------------------------------------------
    // Separating axis test for cores that overlap

    /// <summary>The least overlap of the whole shapes over the candidate axes, with the axis (pointing from A to B) it was found on.</summary>
    private static float Separate(ConvexShape3D a, in Xf xa, ConvexShape3D b, in Xf xb, bool simd, out Vector3 axis)
    {
        var s = Get();
        var best = float.MaxValue;
        axis = Vector3.UnitY;

        var fa = a.FaceAxisCount;
        var fb = b.FaceAxisCount;
        var ea = a.EdgeAxisCount;
        var eb = b.EdgeAxisCount;
        s.Reserve(fa, fb, ea, eb);
        a.FaceAxes(s.FaceA.AsSpan(0, fa));
        b.FaceAxes(s.FaceB.AsSpan(0, fb));
        a.EdgeAxes(s.EdgeA.AsSpan(0, ea));
        b.EdgeAxes(s.EdgeB.AsSpan(0, eb));
        for (var i = 0; i < fa; i++)
        {
            s.FaceA[i] = xa.Rotate(s.FaceA[i]);
            Test(a, xa, b, xb, simd, s.FaceA[i], ref best, ref axis);
        }

        for (var i = 0; i < fb; i++)
        {
            s.FaceB[i] = xb.Rotate(s.FaceB[i]);
            Test(a, xa, b, xb, simd, s.FaceB[i], ref best, ref axis);
        }

        for (var i = 0; i < ea; i++)
        {
            s.EdgeA[i] = xa.Rotate(s.EdgeA[i]);
        }

        for (var i = 0; i < eb; i++)
        {
            s.EdgeB[i] = xb.Rotate(s.EdgeB[i]);
        }

        for (var i = 0; i < ea; i++)
        {
            for (var j = 0; j < eb; j++)
            {
                var c = Jm.Cross(s.EdgeA[i], s.EdgeB[j]);
                var l2 = Jm.LengthSq(c);
                if (l2 > 1e-6f)
                {
                    Test(a, xa, b, xb, simd, c / MathF.Sqrt(l2), ref best, ref axis);
                }
            }
        }

        // The direction between the shapes, and for a segment core the direction between the shapes perpendicular to the segment: these matter where the Minkowski
        // difference of the cores is flat (segment against segment or point) and no face or edge pair describes it.
        var d = xb.Apply(b.LocalBounds.Center) - xa.Apply(a.LocalBounds.Center);
        if (a.IsSegmentCore)
        {
            TestPerpendicular(a, xa, b, xb, simd, xa.Rotate(Vector3.UnitY), d, ref best, ref axis);
        }

        if (b.IsSegmentCore)
        {
            TestPerpendicular(a, xa, b, xb, simd, xb.Rotate(Vector3.UnitY), d, ref best, ref axis);
        }

        var dl = Jm.LengthSq(d);
        Test(a, xa, b, xb, simd, dl > 1e-12f ? d / MathF.Sqrt(dl) : Vector3.UnitY, ref best, ref axis);
        return best;
    }

    private static void TestPerpendicular(ConvexShape3D a, in Xf xa, ConvexShape3D b, in Xf xb, bool simd, Vector3 segment, Vector3 d, ref float best, ref Vector3 axis)
    {
        var perp = d - (segment * Jm.Dot(d, segment));
        var l2 = Jm.LengthSq(perp);
        var n = l2 > 1e-10f ? perp / MathF.Sqrt(l2) : Jm.Normalize(Jm.Perpendicular(segment));
        Test(a, xa, b, xb, simd, n, ref best, ref axis);
    }

    private static Vector3 SupportFullWorld(ConvexShape3D shape, in Xf xf, Vector3 worldDir, bool simd) => xf.Apply(shape.SupportFull(xf.RotateInverse(worldDir), simd));

    private static void Test(ConvexShape3D a, in Xf xa, ConvexShape3D b, in Xf xb, bool simd, Vector3 n, ref float best, ref Vector3 axis)
    {
        var maxA = Jm.Dot(n, SupportFullWorld(a, xa, n, simd));
        var minA = Jm.Dot(n, SupportFullWorld(a, xa, -n, simd));
        var maxB = Jm.Dot(n, SupportFullWorld(b, xb, n, simd));
        var minB = Jm.Dot(n, SupportFullWorld(b, xb, -n, simd));
        var o1 = maxA - minB;
        if (o1 < best - TieMargin)
        {
            best = o1;
            axis = n;
        }

        var o2 = maxB - minA;
        if (o2 < best - TieMargin)
        {
            best = o2;
            axis = -n;
        }
    }

    // ---------------------------------------------------------------------------------------------------------------------------------------------------------------
    // Contact manifold from the supporting faces

    private static void BuildManifold(ConvexShape3D a, in Xf xa, ConvexShape3D b, in Xf xb, float maxSeparation, Manifold3D manifold)
    {
        var s = Get();
        var n = manifold.Normal;
        var fa = s.FeatureA;
        var fb = s.FeatureB;
        fa.Count = a.SupportingFace(xa.RotateInverse(n), fa.World);
        fb.Count = b.SupportingFace(xb.RotateInverse(-n), fb.World);
        if (fa.Count < 2 || fb.Count < 2)
        {
            return;
        }

        for (var i = 0; i < fa.Count; i++)
        {
            fa.World[i] = xa.Apply(fa.World[i]);
        }

        for (var i = 0; i < fb.Count; i++)
        {
            fb.World[i] = xb.Apply(fb.World[i]);
        }

        var u = Jm.Normalize(Jm.Perpendicular(n));
        var v = Jm.Cross(n, u);
        var origin = fa.World[0];
        if (!fa.Prepare(origin, u, v, n) || !fb.Prepare(origin, u, v, n))
        {
            return;
        }

        var count = Intersect(s, fa, fb);
        var kept = 0;
        for (var i = 0; i < count; i++)
        {
            var q = s.Result[i];
            var pa = fa.Lift(q, origin, u, v, n);
            var pb = fb.Lift(q, origin, u, v, n);
            var sep = Jm.Dot(pa - pb, n);
            if (sep >= -maxSeparation)
            {
                s.CandA[kept] = pa;
                s.CandB[kept] = pb;
                s.CandSep[kept] = sep;
                kept++;
            }
        }

        if (kept == 0)
        {
            return;
        }

        Select(s, kept, n, manifold);
    }

    private static int Intersect(Scratch s, Feature fa, Feature fb)
    {
        if (fa.Count >= 3 && fb.Count >= 3)
        {
            return ClipPolygon(s, fb.Plane2D, fb.Count, fa.Plane2D, fa.Count, fa.Orientation);
        }

        if (fa.Count >= 3)
        {
            return ClipSegment(s, fb.Plane2D[0], fb.Plane2D[1], fa.Plane2D, fa.Count, fa.Orientation);
        }

        if (fb.Count >= 3)
        {
            return ClipSegment(s, fa.Plane2D[0], fa.Plane2D[1], fb.Plane2D, fb.Count, fb.Orientation);
        }

        return SegmentSegment(s, fa.Plane2D[0], fa.Plane2D[1], fb.Plane2D[0], fb.Plane2D[1]);
    }

    private static float Cross2(Vector2 a, Vector2 b) => (a.X * b.Y) - (a.Y * b.X);

    private static float Dot2(Vector2 a, Vector2 b) => (a.X * b.X) + (a.Y * b.Y);

    /// <summary>Sutherland-Hodgman: the part of the polygon <paramref name="subject"/> inside the convex polygon <paramref name="clip"/>.</summary>
    private static int ClipPolygon(Scratch s, Vector2[] subject, int subjectCount, Vector2[] clip, int clipCount, float orientation)
    {
        var src = s.PolyA;
        var dst = s.PolyB;
        Array.Copy(subject, src, subjectCount);
        var count = subjectCount;
        for (var e = 0; e < clipCount && count > 0; e++)
        {
            var p0 = clip[e];
            var edge = clip[(e + 1) % clipCount] - p0;
            var outCount = 0;
            for (var i = 0; i < count; i++)
            {
                var cur = src[i];
                var nxt = src[(i + 1) % count];
                var dc = Cross2(edge, cur - p0) * orientation;
                var dn = Cross2(edge, nxt - p0) * orientation;
                if (dc >= 0f)
                {
                    dst[outCount++] = cur;
                    if (dn < 0f)
                    {
                        dst[outCount++] = cur + ((nxt - cur) * (dc / (dc - dn)));
                    }
                }
                else if (dn >= 0f)
                {
                    dst[outCount++] = cur + ((nxt - cur) * (dc / (dc - dn)));
                }
            }

            (src, dst) = (dst, src);
            count = outCount;
        }

        Array.Copy(src, s.Result, count);
        return count;
    }

    /// <summary>The part of the segment p to q inside the convex polygon.</summary>
    private static int ClipSegment(Scratch s, Vector2 p, Vector2 q, Vector2[] clip, int clipCount, float orientation)
    {
        var t0 = 0f;
        var t1 = 1f;
        for (var e = 0; e < clipCount; e++)
        {
            var p0 = clip[e];
            var edge = clip[(e + 1) % clipCount] - p0;
            var d0 = Cross2(edge, p - p0) * orientation;
            var d1 = Cross2(edge, q - p0) * orientation;
            if (d0 < 0f && d1 < 0f)
            {
                return 0;
            }

            if (d0 < 0f)
            {
                t0 = MathF.Max(t0, d0 / (d0 - d1));
            }
            else if (d1 < 0f)
            {
                t1 = MathF.Min(t1, d0 / (d0 - d1));
            }
        }

        if (t0 > t1)
        {
            return 0;
        }

        s.Result[0] = p + ((q - p) * t0);
        s.Result[1] = p + ((q - p) * t1);
        return 2;
    }

    private static int SegmentSegment(Scratch s, Vector2 p, Vector2 q, Vector2 p2, Vector2 q2)
    {
        var r = q - p;
        var t = q2 - p2;
        var rr = Dot2(r, r);
        var rt = Cross2(r, t);
        var len = MathF.Sqrt(rr) * MathF.Sqrt(Dot2(t, t));
        if (!(len > 0f))
        {
            return 0;
        }

        var w = p2 - p;
        if (MathF.Abs(rt) > 1e-4f * len)
        {
            var a = Cross2(w, t) / rt;
            var b = Cross2(w, r) / rt;
            const float slack = 1e-4f;
            if (a < -slack || a > 1f + slack || b < -slack || b > 1f + slack)
            {
                return 0;
            }

            s.Result[0] = p + (r * a);
            return 1;
        }

        // Parallel: they touch only if they lie on one line, over the common stretch.
        if (MathF.Abs(Cross2(w, r)) > 1e-3f * MathF.Sqrt(rr))
        {
            return 0;
        }

        var t0 = Dot2(w, r) / rr;
        var t1 = Dot2(q2 - p, r) / rr;
        var lo = MathF.Max(0f, MathF.Min(t0, t1));
        var hi = MathF.Min(1f, MathF.Max(t0, t1));
        if (lo > hi)
        {
            return 0;
        }

        s.Result[0] = p + (r * lo);
        s.Result[1] = p + (r * hi);
        return 2;
    }

    /// <summary>Keeps up to four of the candidate points: the deepest, the one farthest from it, then the two that span the largest area on either side.</summary>
    private static void Select(Scratch s, int count, Vector3 n, Manifold3D manifold)
    {
        Span<int> chosen = stackalloc int[Manifold3D.MaxPoints];
        var picked = 0;
        var deepest = 0;
        for (var i = 1; i < count; i++)
        {
            if (s.CandSep[i] > s.CandSep[deepest])
            {
                deepest = i;
            }
        }

        chosen[picked++] = deepest;
        if (count > 1)
        {
            var far = -1;
            var farD = -1f;
            for (var i = 0; i < count; i++)
            {
                if (i != deepest)
                {
                    var d = Jm.LengthSq(s.CandA[i] - s.CandA[deepest]);
                    if (d > farD)
                    {
                        farD = d;
                        far = i;
                    }
                }
            }

            chosen[picked++] = far;
        }

        if (count > 2)
        {
            var posIdx = -1;
            var negIdx = -1;
            var posArea = 0f;
            var negArea = 0f;
            var e = s.CandA[chosen[1]] - s.CandA[chosen[0]];
            for (var i = 0; i < count; i++)
            {
                if (i == chosen[0] || i == chosen[1])
                {
                    continue;
                }

                var area = Jm.Dot(Jm.Cross(e, s.CandA[i] - s.CandA[chosen[0]]), n);
                if (area > posArea)
                {
                    posArea = area;
                    posIdx = i;
                }
                else if (area < negArea)
                {
                    negArea = area;
                    negIdx = i;
                }
            }

            if (posIdx >= 0)
            {
                chosen[picked++] = posIdx;
            }

            if (negIdx >= 0)
            {
                chosen[picked++] = negIdx;
            }

            if (picked == 2)
            {
                // All remaining points are collinear with the first two: keep the farthest of them on the line.
                var extra = -1;
                var extraD = -1f;
                for (var i = 0; i < count; i++)
                {
                    if (i != chosen[0] && i != chosen[1])
                    {
                        var d = Jm.LengthSq(s.CandA[i] - s.CandA[chosen[0]]);
                        if (d > extraD)
                        {
                            extraD = d;
                            extra = i;
                        }
                    }
                }

                if (extra >= 0 && count > 2 && count <= Manifold3D.MaxPoints)
                {
                    chosen[picked++] = extra;
                }
            }
        }

        // With four candidates or fewer every point is kept; the selection above only prunes larger sets.
        if (count <= Manifold3D.MaxPoints)
        {
            manifold.Count = 0;
            manifold.PointsA[0] = s.CandA[deepest];
            manifold.PointsB[0] = s.CandB[deepest];
            var m = 1;
            for (var i = 0; i < count; i++)
            {
                if (i != deepest)
                {
                    manifold.PointsA[m] = s.CandA[i];
                    manifold.PointsB[m] = s.CandB[i];
                    m++;
                }
            }

            manifold.Count = m;
            return;
        }

        for (var i = 0; i < picked; i++)
        {
            manifold.PointsA[i] = s.CandA[chosen[i]];
            manifold.PointsB[i] = s.CandB[chosen[i]];
        }

        manifold.Count = picked;
    }

    /// <summary>One face or edge of a shape in world space, with its projection into the plane perpendicular to the contact normal.</summary>
    private sealed class Feature
    {
        public readonly Vector3[] World = new Vector3[FeatureCapacity];
        public readonly Vector2[] Plane2D = new Vector2[FeatureCapacity];
        public int Count;
        public float Orientation;
        private Vector3 _normal;
        private float _offset;

        /// <summary>Projects the feature; false when it is edge-on to the normal or degenerate, so no manifold can be built from it.</summary>
        public bool Prepare(Vector3 origin, Vector3 u, Vector3 v, Vector3 n)
        {
            for (var i = 0; i < Count; i++)
            {
                var d = World[i] - origin;
                Plane2D[i] = new Vector2(Jm.Dot(d, u), Jm.Dot(d, v));
            }

            if (Count == 2)
            {
                return Dot2(Plane2D[1] - Plane2D[0], Plane2D[1] - Plane2D[0]) > 1e-10f;
            }

            var area = 0f;
            var normal = Vector3.Zero;
            for (var i = 0; i < Count; i++)
            {
                var j = (i + 1) % Count;
                area += Cross2(Plane2D[i], Plane2D[j]);
                normal += Jm.Cross(World[i], World[j]);
            }

            if (MathF.Abs(area) < 1e-8f)
            {
                return false;
            }

            Orientation = area > 0f ? 1f : -1f;
            _normal = Jm.Normalize(normal);
            _offset = Jm.Dot(_normal, World[0]);
            return MathF.Abs(Jm.Dot(_normal, n)) > 0.05f;
        }

        /// <summary>The point of the feature that projects onto <paramref name="q"/>.</summary>
        public Vector3 Lift(Vector2 q, Vector3 origin, Vector3 u, Vector3 v, Vector3 n)
        {
            if (Count >= 3)
            {
                var q3 = origin + (u * q.X) + (v * q.Y);
                var t = (_offset - Jm.Dot(_normal, q3)) / Jm.Dot(_normal, n);
                return q3 + (n * t);
            }

            var d = Plane2D[1] - Plane2D[0];
            var param = Dot2(q - Plane2D[0], d) / Dot2(d, d);
            return World[0] + ((World[1] - World[0]) * param);
        }
    }

    private sealed class Scratch
    {
        public Vector3[] FaceA = new Vector3[16];
        public Vector3[] FaceB = new Vector3[16];
        public Vector3[] EdgeA = new Vector3[16];
        public Vector3[] EdgeB = new Vector3[16];
        public readonly Feature FeatureA = new();
        public readonly Feature FeatureB = new();
        public readonly Vector2[] PolyA = new Vector2[4 * FeatureCapacity];
        public readonly Vector2[] PolyB = new Vector2[4 * FeatureCapacity];
        public readonly Vector2[] Result = new Vector2[4 * FeatureCapacity];
        public readonly Vector3[] CandA = new Vector3[4 * FeatureCapacity];
        public readonly Vector3[] CandB = new Vector3[4 * FeatureCapacity];
        public readonly float[] CandSep = new float[4 * FeatureCapacity];

        public void Reserve(int fa, int fb, int ea, int eb)
        {
            if (FaceA.Length < fa)
            {
                FaceA = new Vector3[fa];
            }

            if (FaceB.Length < fb)
            {
                FaceB = new Vector3[fb];
            }

            if (EdgeA.Length < ea)
            {
                EdgeA = new Vector3[ea];
            }

            if (EdgeB.Length < eb)
            {
                EdgeB = new Vector3[eb];
            }
        }
    }
}
