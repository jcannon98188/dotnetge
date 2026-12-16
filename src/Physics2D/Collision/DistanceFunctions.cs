// Derived from Box2D v3.1.1 (https://github.com/erincatto/box2d), Copyright (c) 2023 Erin Catto, MIT licence (see Box2D-LICENSE.txt).
// Port of src/distance.c (segment distance, GJK shape distance, conservative advancement shape cast, time of impact).

using System;
using System.Runtime.CompilerServices;
using static DotNetGE.Physics2D.MathFunctions;

namespace DotNetGE.Physics2D;

/// <summary>GJK distance, shape cast, time of impact and segment distance.</summary>
internal static class DistanceFunctions
{
    /// <summary>Evaluate the transform sweep at a specific time (b2GetSweepTransform).</summary>
    public static Xform GetSweepTransform(in Sweep sweep, float time)
    {
        // https://fgiesen.wordpress.com/2012/08/15/linear-interpolation-past-present-and-future/
        Xform xf;
        xf.P = Add(MulSV(1.0f - time, sweep.C1), MulSV(time, sweep.C2));

        Rot q = new((1.0f - time) * sweep.Q1.C + time * sweep.Q2.C, (1.0f - time) * sweep.Q1.S + time * sweep.Q2.S);

        xf.Q = NormalizeRot(q);

        // Shift to origin
        xf.P = Sub(xf.P, RotateVector(xf.Q, sweep.LocalCenter));
        return xf;
    }

    /// <summary>Closest points of two line segments, clamping at the end points; follows Ericson 5.1.9 (b2SegmentDistance).</summary>
    public static SegmentDistanceResult SegmentDistance(Vec2 p1, Vec2 q1, Vec2 p2, Vec2 q2)
    {
        SegmentDistanceResult result = default;

        Vec2 d1 = Sub(q1, p1);
        Vec2 d2 = Sub(q2, p2);
        Vec2 r = Sub(p1, p2);
        float dd1 = Dot(d1, d1);
        float dd2 = Dot(d2, d2);
        float rd1 = Dot(r, d1);
        float rd2 = Dot(r, d2);

        float epsSqr = Constants.FltEpsilon * Constants.FltEpsilon;

        if (dd1 < epsSqr || dd2 < epsSqr)
        {
            // Handle all degeneracies
            if (dd1 >= epsSqr)
            {
                // Segment 2 is degenerate
                result.Fraction1 = ClampFloat(-rd1 / dd1, 0.0f, 1.0f);
                result.Fraction2 = 0.0f;
            }
            else if (dd2 >= epsSqr)
            {
                // Segment 1 is degenerate
                result.Fraction1 = 0.0f;
                result.Fraction2 = ClampFloat(rd2 / dd2, 0.0f, 1.0f);
            }
            else
            {
                result.Fraction1 = 0.0f;
                result.Fraction2 = 0.0f;
            }
        }
        else
        {
            // Non-degenerate segments
            float d12 = Dot(d1, d2);

            float denominator = dd1 * dd2 - d12 * d12;

            // Fraction on segment 1
            float f1 = 0.0f;
            if (denominator != 0.0f)
            {
                // not parallel
                f1 = ClampFloat((d12 * rd2 - rd1 * dd2) / denominator, 0.0f, 1.0f);
            }

            // Compute point on segment 2 closest to p1 + f1 * d1
            float f2 = (d12 * f1 + rd2) / dd2;

            // Clamping of segment 2 requires a do over on segment 1
            if (f2 < 0.0f)
            {
                f2 = 0.0f;
                f1 = ClampFloat(-rd1 / dd1, 0.0f, 1.0f);
            }
            else if (f2 > 1.0f)
            {
                f2 = 1.0f;
                f1 = ClampFloat((d12 - rd1) / dd1, 0.0f, 1.0f);
            }

            result.Fraction1 = f1;
            result.Fraction2 = f2;
        }

        result.Closest1 = MulAdd(p1, result.Fraction1, d1);
        result.Closest2 = MulAdd(p2, result.Fraction2, d2);
        result.DistanceSquared = DistanceSquared(result.Closest1, result.Closest2);
        return result;
    }

    /// <summary>Make a proxy for use in overlap, shape cast, and related functions. A deep copy of up to 8 points.</summary>
    public static ShapeProxy MakeProxy(ReadOnlySpan<Vec2> points, int count, float radius)
    {
        count = MinInt(count, Constants.MaxPolygonVertices);
        ShapeProxy proxy = default;
        for (int i = 0; i < count; ++i)
        {
            proxy.Points[i] = points[i];
        }

        proxy.Count = count;
        proxy.Radius = radius;
        return proxy;
    }

    /// <summary>A one point proxy (a circle when the radius is not zero).</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static ShapeProxy MakeProxy1(Vec2 p, float radius)
    {
        ShapeProxy proxy = default;
        proxy.Points[0] = p;
        proxy.Count = 1;
        proxy.Radius = radius;
        return proxy;
    }

    /// <summary>A two point proxy (a capsule when the radius is not zero, a segment otherwise).</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static ShapeProxy MakeProxy2(Vec2 p1, Vec2 p2, float radius)
    {
        ShapeProxy proxy = default;
        proxy.Points[0] = p1;
        proxy.Points[1] = p2;
        proxy.Count = 2;
        proxy.Radius = radius;
        return proxy;
    }

    /// <summary>Make a proxy with a transform (b2MakeOffsetProxy).</summary>
    public static ShapeProxy MakeOffsetProxy(ReadOnlySpan<Vec2> points, int count, float radius, Vec2 position, Rot rotation)
    {
        count = MinInt(count, Constants.MaxPolygonVertices);
        Xform transform = new(position, rotation);
        ShapeProxy proxy = default;
        for (int i = 0; i < count; ++i)
        {
            proxy.Points[i] = TransformPoint(transform, points[i]);
        }

        proxy.Count = count;
        proxy.Radius = radius;
        return proxy;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vec2 Weight2(float a1, Vec2 w1, float a2, Vec2 w2)
    {
        return new Vec2(a1 * w1.X + a2 * w2.X, a1 * w1.Y + a2 * w2.Y);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vec2 Weight3(float a1, Vec2 w1, float a2, Vec2 w2, float a3, Vec2 w3)
    {
        return new Vec2(a1 * w1.X + a2 * w2.X + a3 * w3.X, a1 * w1.Y + a2 * w2.Y + a3 * w3.Y);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int FindSupport(in ShapeProxy proxy, Vec2 direction)
    {
        int count = proxy.Count;

        int bestIndex = 0;
        float bestValue = Dot(proxy.Points[0], direction);
        for (int i = 1; i < count; ++i)
        {
            float value = Dot(proxy.Points[i], direction);
            if (value > bestValue)
            {
                bestIndex = i;
                bestValue = value;
            }
        }

        return bestIndex;
    }

    private static Simplex MakeSimplexFromCache(in SimplexCache cache, in ShapeProxy proxyA, in ShapeProxy proxyB)
    {
        Simplex s = default;

        // Copy data from cache.
        s.Count = cache.Count;

        for (int i = 0; i < s.Count; ++i)
        {
            ref SimplexVertex v = ref s.V[i];
            v.IndexA = cache.IndexA[i];
            v.IndexB = cache.IndexB[i];
            v.WA = proxyA.Points[v.IndexA];
            v.WB = proxyB.Points[v.IndexB];
            v.W = Sub(v.WA, v.WB);

            // invalid
            v.A = -1.0f;
        }

        // If the cache is empty or invalid ...
        if (s.Count == 0)
        {
            ref SimplexVertex v = ref s.V[0];
            v.IndexA = 0;
            v.IndexB = 0;
            v.WA = proxyA.Points[0];
            v.WB = proxyB.Points[0];
            v.W = Sub(v.WA, v.WB);
            v.A = 1.0f;
            s.Count = 1;
        }

        return s;
    }

    private static void MakeSimplexCache(ref SimplexCache cache, in Simplex simplex)
    {
        cache.Count = (ushort)simplex.Count;
        for (int i = 0; i < simplex.Count; ++i)
        {
            cache.IndexA[i] = (byte)simplex.V[i].IndexA;
            cache.IndexB[i] = (byte)simplex.V[i].IndexB;
        }
    }

    private static void ComputeSimplexWitnessPoints(out Vec2 a, out Vec2 b, in Simplex s)
    {
        switch (s.Count)
        {
            case 1:
                a = s.V[0].WA;
                b = s.V[0].WB;
                break;

            case 2:
                a = Weight2(s.V[0].A, s.V[0].WA, s.V[1].A, s.V[1].WA);
                b = Weight2(s.V[0].A, s.V[0].WB, s.V[1].A, s.V[1].WB);
                break;

            case 3:
                a = Weight3(s.V[0].A, s.V[0].WA, s.V[1].A, s.V[1].WA, s.V[2].A, s.V[2].WA);

                // Box2D leaves the second weighting disabled
                b = a;
                break;

            default:
                a = Vec2.Zero;
                b = Vec2.Zero;
                break;
        }
    }

    // Solve a line segment using barycentric coordinates (see distance.c). Returns a vector that points towards the origin.
    private static Vec2 SolveSimplex2(ref Simplex s)
    {
        Vec2 w1 = s.V[0].W;
        Vec2 w2 = s.V[1].W;
        Vec2 e12 = Sub(w2, w1);

        // w1 region
        float d12_2 = -Dot(w1, e12);
        if (d12_2 <= 0.0f)
        {
            // a2 <= 0, so we clamp it to 0
            s.V[0].A = 1.0f;
            s.Count = 1;
            return Neg(w1);
        }

        // w2 region
        float d12_1 = Dot(w2, e12);
        if (d12_1 <= 0.0f)
        {
            // a1 <= 0, so we clamp it to 0
            s.V[1].A = 1.0f;
            s.Count = 1;
            s.V[0] = s.V[1];
            return Neg(w2);
        }

        // Must be in e12 region.
        float inv_d12 = 1.0f / (d12_1 + d12_2);
        s.V[0].A = d12_1 * inv_d12;
        s.V[1].A = d12_2 * inv_d12;
        s.Count = 2;
        return CrossSV(Cross(Add(w1, w2), e12), e12);
    }

    private static Vec2 SolveSimplex3(ref Simplex s)
    {
        Vec2 w1 = s.V[0].W;
        Vec2 w2 = s.V[1].W;
        Vec2 w3 = s.V[2].W;

        // Edge12
        // [1      1     ][a1] = [1]
        // [w1.e12 w2.e12][a2] = [0]
        // a3 = 0
        Vec2 e12 = Sub(w2, w1);
        float w1e12 = Dot(w1, e12);
        float w2e12 = Dot(w2, e12);
        float d12_1 = w2e12;
        float d12_2 = -w1e12;

        // Edge13
        // [1      1     ][a1] = [1]
        // [w1.e13 w3.e13][a3] = [0]
        // a2 = 0
        Vec2 e13 = Sub(w3, w1);
        float w1e13 = Dot(w1, e13);
        float w3e13 = Dot(w3, e13);
        float d13_1 = w3e13;
        float d13_2 = -w1e13;

        // Edge23
        // [1      1     ][a2] = [1]
        // [w2.e23 w3.e23][a3] = [0]
        // a1 = 0
        Vec2 e23 = Sub(w3, w2);
        float w2e23 = Dot(w2, e23);
        float w3e23 = Dot(w3, e23);
        float d23_1 = w3e23;
        float d23_2 = -w2e23;

        // Triangle123
        float n123 = Cross(e12, e13);

        float d123_1 = n123 * Cross(w2, w3);
        float d123_2 = n123 * Cross(w3, w1);
        float d123_3 = n123 * Cross(w1, w2);

        // w1 region
        if (d12_2 <= 0.0f && d13_2 <= 0.0f)
        {
            s.V[0].A = 1.0f;
            s.Count = 1;
            return Neg(w1);
        }

        // e12
        if (d12_1 > 0.0f && d12_2 > 0.0f && d123_3 <= 0.0f)
        {
            float inv_d12 = 1.0f / (d12_1 + d12_2);
            s.V[0].A = d12_1 * inv_d12;
            s.V[1].A = d12_2 * inv_d12;
            s.Count = 2;
            return CrossSV(Cross(Add(w1, w2), e12), e12);
        }

        // e13
        if (d13_1 > 0.0f && d13_2 > 0.0f && d123_2 <= 0.0f)
        {
            float inv_d13 = 1.0f / (d13_1 + d13_2);
            s.V[0].A = d13_1 * inv_d13;
            s.V[2].A = d13_2 * inv_d13;
            s.Count = 2;
            s.V[1] = s.V[2];
            return CrossSV(Cross(Add(w1, w3), e13), e13);
        }

        // w2 region
        if (d12_1 <= 0.0f && d23_2 <= 0.0f)
        {
            s.V[1].A = 1.0f;
            s.Count = 1;
            s.V[0] = s.V[1];
            return Neg(w2);
        }

        // w3 region
        if (d13_1 <= 0.0f && d23_1 <= 0.0f)
        {
            s.V[2].A = 1.0f;
            s.Count = 1;
            s.V[0] = s.V[2];
            return Neg(w3);
        }

        // e23
        if (d23_1 > 0.0f && d23_2 > 0.0f && d123_1 <= 0.0f)
        {
            float inv_d23 = 1.0f / (d23_1 + d23_2);
            s.V[1].A = d23_1 * inv_d23;
            s.V[2].A = d23_2 * inv_d23;
            s.Count = 2;
            s.V[0] = s.V[2];
            return CrossSV(Cross(Add(w2, w3), e23), e23);
        }

        // Must be in triangle123
        float inv_d123 = 1.0f / (d123_1 + d123_2 + d123_3);
        s.V[0].A = d123_1 * inv_d123;
        s.V[1].A = d123_2 * inv_d123;
        s.V[2].A = d123_3 * inv_d123;
        s.Count = 3;

        // No search direction
        return Vec2.Zero;
    }

    /// <summary>
    /// GJK closest points between two shapes represented as point clouds (b2ShapeDistance). The cache is input and output;
    /// default (zero) it on the first call. Box2D's optional debug simplex array is not supported, so SimplexCount is 0.
    /// </summary>
    public static DistanceOutput ShapeDistance(in DistanceInput input, ref SimplexCache cache)
    {
        DistanceOutput output = default;

        ref readonly ShapeProxy proxyA = ref input.ProxyA;

        // Get proxyB in frame A to avoid further transforms in the main loop.
        // This is still a performance gain at 8 points.
        ShapeProxy localProxyB = default;
        {
            Xform transform = InvMulTransforms(input.TransformA, input.TransformB);
            localProxyB.Count = input.ProxyB.Count;
            localProxyB.Radius = input.ProxyB.Radius;
            for (int i = 0; i < localProxyB.Count; ++i)
            {
                localProxyB.Points[i] = TransformPoint(transform, input.ProxyB.Points[i]);
            }
        }

        // Initialize the simplex.
        Simplex simplex = MakeSimplexFromCache(cache, proxyA, localProxyB);

        Vec2 nonUnitNormal = Vec2.Zero;

        // These store the vertices of the last simplex so that we can check for duplicates and prevent cycling.
        int saveA0 = 0, saveA1 = 0, saveA2 = 0;
        int saveB0 = 0, saveB1 = 0, saveB2 = 0;

        // Main iteration loop. All computations are done in frame A.
        const int maxIterations = 20;
        int iteration = 0;
        while (iteration < maxIterations)
        {
            // Copy simplex so we can identify duplicates.
            int saveCount = simplex.Count;
            if (saveCount > 0)
            {
                saveA0 = simplex.V[0].IndexA;
                saveB0 = simplex.V[0].IndexB;
            }

            if (saveCount > 1)
            {
                saveA1 = simplex.V[1].IndexA;
                saveB1 = simplex.V[1].IndexB;
            }

            if (saveCount > 2)
            {
                saveA2 = simplex.V[2].IndexA;
                saveB2 = simplex.V[2].IndexB;
            }

            Vec2 d = default;
            switch (simplex.Count)
            {
                case 1:
                    d = Neg(simplex.V[0].W);
                    break;

                case 2:
                    d = SolveSimplex2(ref simplex);
                    break;

                case 3:
                    d = SolveSimplex3(ref simplex);
                    break;
            }

            // If we have 3 points, then the origin is in the corresponding triangle.
            if (simplex.Count == 3)
            {
                // Overlap
                ComputeSimplexWitnessPoints(out Vec2 localPointA, out Vec2 localPointB, simplex);
                output.PointA = TransformPoint(input.TransformA, localPointA);
                output.PointB = TransformPoint(input.TransformA, localPointB);
                return output;
            }

            // Ensure the search direction is numerically fit.
            if (Dot(d, d) < Constants.FltEpsilon * Constants.FltEpsilon)
            {
                // This is unlikely but could lead to bad cycling.
                // The origin is probably contained by a line segment
                // or triangle. Thus the shapes are overlapped.

                // Must return overlap due to invalid normal.
                ComputeSimplexWitnessPoints(out Vec2 localPointA, out Vec2 localPointB, simplex);
                output.PointA = TransformPoint(input.TransformA, localPointA);
                output.PointB = TransformPoint(input.TransformA, localPointB);
                return output;
            }

            // Save the normal
            nonUnitNormal = d;

            // Compute a tentative new simplex vertex using support points.
            // support = support(a, d) - support(b, -d)
            ref SimplexVertex vertex = ref simplex.V[simplex.Count];
            vertex.IndexA = FindSupport(proxyA, d);
            vertex.WA = proxyA.Points[vertex.IndexA];
            vertex.IndexB = FindSupport(localProxyB, Neg(d));
            vertex.WB = localProxyB.Points[vertex.IndexB];
            vertex.W = Sub(vertex.WA, vertex.WB);

            // Iteration count is equated to the number of support point calls.
            ++iteration;

            // Check for duplicate support points. This is the main termination criteria.
            bool duplicate = false;
            if (saveCount > 0 && vertex.IndexA == saveA0 && vertex.IndexB == saveB0)
            {
                duplicate = true;
            }
            else if (saveCount > 1 && vertex.IndexA == saveA1 && vertex.IndexB == saveB1)
            {
                duplicate = true;
            }
            else if (saveCount > 2 && vertex.IndexA == saveA2 && vertex.IndexB == saveB2)
            {
                duplicate = true;
            }

            // If we found a duplicate support point we must exit to avoid cycling.
            if (duplicate)
            {
                break;
            }

            // New vertex is valid and needed.
            simplex.Count += 1;
        }

        // Prepare output
        Vec2 normal = Normalize(nonUnitNormal);
        normal = RotateVector(input.TransformA.Q, normal);

        ComputeSimplexWitnessPoints(out Vec2 finalPointA, out Vec2 finalPointB, simplex);
        output.Normal = normal;
        output.Distance = Distance(finalPointA, finalPointB);
        output.PointA = TransformPoint(input.TransformA, finalPointA);
        output.PointB = TransformPoint(input.TransformA, finalPointB);
        output.Iterations = iteration;
        output.SimplexCount = 0;

        // Cache the simplex
        MakeSimplexCache(ref cache, simplex);

        // Apply radii if requested
        if (input.UseRadii && output.Distance > 0.1f * Constants.LinearSlop)
        {
            float radiusA = input.ProxyA.Radius;
            float radiusB = input.ProxyB.Radius;
            output.Distance = MaxFloat(0.0f, output.Distance - radiusA - radiusB);

            // Keep closest points on perimeter even if overlapped, this way the points move smoothly.
            output.PointA = MulAdd(output.PointA, radiusA, normal);
            output.PointB = MulSub(output.PointB, radiusB, normal);
        }

        return output;
    }

    /// <summary>Shape cast using conservative advancement (b2ShapeCast). Initially overlapping shapes hit with a zero fraction and normal.</summary>
    public static CastOutput ShapeCast(in ShapeCastPairInput input)
    {
        // Compute tolerance
        float linearSlop = Constants.LinearSlop;
        float totalRadius = input.ProxyA.Radius + input.ProxyB.Radius;
        float target = MaxFloat(linearSlop, totalRadius - linearSlop);
        float tolerance = 0.25f * linearSlop;

        // Prepare input for distance query
        SimplexCache cache = default;

        float fraction = 0.0f;

        DistanceInput distanceInput = default;
        distanceInput.ProxyA = input.ProxyA;
        distanceInput.ProxyB = input.ProxyB;
        distanceInput.TransformA = input.TransformA;
        distanceInput.TransformB = input.TransformB;
        distanceInput.UseRadii = false;

        Vec2 delta2 = input.TranslationB;
        CastOutput output = default;

        int iteration = 0;
        int maxIterations = 20;
        for (; iteration < maxIterations; ++iteration)
        {
            output.Iterations += 1;

            DistanceOutput distanceOutput = ShapeDistance(distanceInput, ref cache);

            if (distanceOutput.Distance < target + tolerance)
            {
                if (iteration == 0)
                {
                    if (input.CanEncroach && distanceOutput.Distance > 2.0f * linearSlop)
                    {
                        target = distanceOutput.Distance - linearSlop;
                    }
                    else
                    {
                        // Initial overlap
                        output.Hit = true;

                        // Compute a common point
                        Vec2 c1 = MulAdd(distanceOutput.PointA, input.ProxyA.Radius, distanceOutput.Normal);
                        Vec2 c2 = MulAdd(distanceOutput.PointB, -input.ProxyB.Radius, distanceOutput.Normal);
                        output.Point = Lerp(c1, c2, 0.5f);
                        return output;
                    }
                }
                else
                {
                    // Regular hit
                    output.Fraction = fraction;
                    output.Point = MulAdd(distanceOutput.PointA, input.ProxyA.Radius, distanceOutput.Normal);
                    output.Normal = distanceOutput.Normal;
                    output.Hit = true;
                    return output;
                }
            }

            // Check if shapes are approaching each other
            float denominator = Dot(delta2, distanceOutput.Normal);
            if (denominator >= 0.0f)
            {
                // Miss
                return output;
            }

            // Advance sweep
            fraction += (target - distanceOutput.Distance) / denominator;
            if (fraction >= input.MaxFraction)
            {
                // Miss
                return output;
            }

            distanceInput.TransformB.P = MulAdd(input.TransformB.P, fraction, delta2);
        }

        // Failure!
        return output;
    }

    private enum SeparationType
    {
        Points,
        FaceA,
        FaceB,
    }

    // Time of impact separation function. Holds read-only references to the proxies.
    private readonly ref struct SeparationFunction
    {
        public readonly ref readonly ShapeProxy ProxyA;
        public readonly ref readonly ShapeProxy ProxyB;
        public readonly Sweep SweepA;
        public readonly Sweep SweepB;
        public readonly Vec2 LocalPoint;
        public readonly Vec2 Axis;
        public readonly SeparationType Type;

        public SeparationFunction(
            ref readonly ShapeProxy proxyA, ref readonly ShapeProxy proxyB, in Sweep sweepA, in Sweep sweepB, Vec2 localPoint, Vec2 axis,
            SeparationType type)
        {
            ProxyA = ref proxyA;
            ProxyB = ref proxyB;
            SweepA = sweepA;
            SweepB = sweepB;
            LocalPoint = localPoint;
            Axis = axis;
            Type = type;
        }
    }

    private static SeparationFunction MakeSeparationFunction(
        in SimplexCache cache, in ShapeProxy proxyA, in Sweep sweepA, in ShapeProxy proxyB, in Sweep sweepB, float t1)
    {
        int count = cache.Count;

        Xform xfA = GetSweepTransform(sweepA, t1);
        Xform xfB = GetSweepTransform(sweepB, t1);

        if (count == 1)
        {
            Vec2 localPointA = proxyA.Points[cache.IndexA[0]];
            Vec2 localPointB = proxyB.Points[cache.IndexB[0]];
            Vec2 pointA = TransformPoint(xfA, localPointA);
            Vec2 pointB = TransformPoint(xfB, localPointB);
            Vec2 axis = Normalize(Sub(pointB, pointA));
            return new SeparationFunction(in proxyA, in proxyB, sweepA, sweepB, Vec2.Zero, axis, SeparationType.Points);
        }

        if (cache.IndexA[0] == cache.IndexA[1])
        {
            // Two points on B and one on A.
            Vec2 localPointB1 = proxyB.Points[cache.IndexB[0]];
            Vec2 localPointB2 = proxyB.Points[cache.IndexB[1]];

            Vec2 axis = CrossVS(Sub(localPointB2, localPointB1), 1.0f);
            axis = Normalize(axis);
            Vec2 normal = RotateVector(xfB.Q, axis);

            Vec2 localPoint = new(0.5f * (localPointB1.X + localPointB2.X), 0.5f * (localPointB1.Y + localPointB2.Y));
            Vec2 pointB = TransformPoint(xfB, localPoint);

            Vec2 localPointA = proxyA.Points[cache.IndexA[0]];
            Vec2 pointA = TransformPoint(xfA, localPointA);

            float s = Dot(Sub(pointA, pointB), normal);
            if (s < 0.0f)
            {
                axis = Neg(axis);
            }

            return new SeparationFunction(in proxyA, in proxyB, sweepA, sweepB, localPoint, axis, SeparationType.FaceB);
        }

        {
            // Two points on A and one or two points on B.
            Vec2 localPointA1 = proxyA.Points[cache.IndexA[0]];
            Vec2 localPointA2 = proxyA.Points[cache.IndexA[1]];

            Vec2 axis = CrossVS(Sub(localPointA2, localPointA1), 1.0f);
            axis = Normalize(axis);
            Vec2 normal = RotateVector(xfA.Q, axis);

            Vec2 localPoint = new(0.5f * (localPointA1.X + localPointA2.X), 0.5f * (localPointA1.Y + localPointA2.Y));
            Vec2 pointA = TransformPoint(xfA, localPoint);

            Vec2 localPointB = proxyB.Points[cache.IndexB[0]];
            Vec2 pointB = TransformPoint(xfB, localPointB);

            float s = Dot(Sub(pointB, pointA), normal);
            if (s < 0.0f)
            {
                axis = Neg(axis);
            }

            return new SeparationFunction(in proxyA, in proxyB, sweepA, sweepB, localPoint, axis, SeparationType.FaceA);
        }
    }

    private static float FindMinSeparation(in SeparationFunction f, out int indexA, out int indexB, float t)
    {
        Xform xfA = GetSweepTransform(f.SweepA, t);
        Xform xfB = GetSweepTransform(f.SweepB, t);

        switch (f.Type)
        {
            case SeparationType.Points:
            {
                Vec2 axisA = InvRotateVector(xfA.Q, f.Axis);
                Vec2 axisB = InvRotateVector(xfB.Q, Neg(f.Axis));

                indexA = FindSupport(f.ProxyA, axisA);
                indexB = FindSupport(f.ProxyB, axisB);

                Vec2 localPointA = f.ProxyA.Points[indexA];
                Vec2 localPointB = f.ProxyB.Points[indexB];

                Vec2 pointA = TransformPoint(xfA, localPointA);
                Vec2 pointB = TransformPoint(xfB, localPointB);

                float separation = Dot(Sub(pointB, pointA), f.Axis);
                return separation;
            }

            case SeparationType.FaceA:
            {
                Vec2 normal = RotateVector(xfA.Q, f.Axis);
                Vec2 pointA = TransformPoint(xfA, f.LocalPoint);

                Vec2 axisB = InvRotateVector(xfB.Q, Neg(normal));

                indexA = -1;
                indexB = FindSupport(f.ProxyB, axisB);

                Vec2 localPointB = f.ProxyB.Points[indexB];
                Vec2 pointB = TransformPoint(xfB, localPointB);

                float separation = Dot(Sub(pointB, pointA), normal);
                return separation;
            }

            case SeparationType.FaceB:
            {
                Vec2 normal = RotateVector(xfB.Q, f.Axis);
                Vec2 pointB = TransformPoint(xfB, f.LocalPoint);

                Vec2 axisA = InvRotateVector(xfA.Q, Neg(normal));

                indexB = -1;
                indexA = FindSupport(f.ProxyA, axisA);

                Vec2 localPointA = f.ProxyA.Points[indexA];
                Vec2 pointA = TransformPoint(xfA, localPointA);

                float separation = Dot(Sub(pointA, pointB), normal);
                return separation;
            }

            default:
                indexA = -1;
                indexB = -1;
                return 0.0f;
        }
    }

    private static float EvaluateSeparation(in SeparationFunction f, int indexA, int indexB, float t)
    {
        Xform xfA = GetSweepTransform(f.SweepA, t);
        Xform xfB = GetSweepTransform(f.SweepB, t);

        switch (f.Type)
        {
            case SeparationType.Points:
            {
                Vec2 localPointA = f.ProxyA.Points[indexA];
                Vec2 localPointB = f.ProxyB.Points[indexB];

                Vec2 pointA = TransformPoint(xfA, localPointA);
                Vec2 pointB = TransformPoint(xfB, localPointB);

                float separation = Dot(Sub(pointB, pointA), f.Axis);
                return separation;
            }

            case SeparationType.FaceA:
            {
                Vec2 normal = RotateVector(xfA.Q, f.Axis);
                Vec2 pointA = TransformPoint(xfA, f.LocalPoint);

                Vec2 localPointB = f.ProxyB.Points[indexB];
                Vec2 pointB = TransformPoint(xfB, localPointB);

                float separation = Dot(Sub(pointB, pointA), normal);
                return separation;
            }

            case SeparationType.FaceB:
            {
                Vec2 normal = RotateVector(xfB.Q, f.Axis);
                Vec2 pointB = TransformPoint(xfB, f.LocalPoint);

                Vec2 localPointA = f.ProxyA.Points[indexA];
                Vec2 pointA = TransformPoint(xfA, localPointA);

                float separation = Dot(Sub(pointA, pointB), normal);
                return separation;
            }

            default:
                return 0.0f;
        }
    }

    /// <summary>CCD via the local separating axis method (b2TimeOfImpact): the largest time at which separation is maintained.</summary>
    public static ToiOutput TimeOfImpact(in ToiInput input)
    {
        ToiOutput output;
        output.State = ToiState.Unknown;
        output.Fraction = input.MaxFraction;

        Sweep sweepA = input.SweepA;
        Sweep sweepB = input.SweepB;

        ref readonly ShapeProxy proxyA = ref input.ProxyA;
        ref readonly ShapeProxy proxyB = ref input.ProxyB;

        float tMax = input.MaxFraction;

        float totalRadius = proxyA.Radius + proxyB.Radius;
        float target = MaxFloat(Constants.LinearSlop, totalRadius - Constants.LinearSlop);
        float tolerance = 0.25f * Constants.LinearSlop;

        float t1 = 0.0f;
        const int kMaxIterations = 20;
        int distanceIterations = 0;

        // Prepare input for distance query.
        SimplexCache cache = default;
        DistanceInput distanceInput = default;
        distanceInput.ProxyA = input.ProxyA;
        distanceInput.ProxyB = input.ProxyB;
        distanceInput.UseRadii = false;

        // The outer loop progressively attempts to compute new separating axes.
        // This loop terminates when an axis is repeated (no progress is made).
        for (;;)
        {
            Xform xfA = GetSweepTransform(sweepA, t1);
            Xform xfB = GetSweepTransform(sweepB, t1);

            // Get the distance between shapes. We can also use the results
            // to get a separating axis.
            distanceInput.TransformA = xfA;
            distanceInput.TransformB = xfB;
            DistanceOutput distanceOutput = ShapeDistance(distanceInput, ref cache);

            distanceIterations += 1;

            // If the shapes are overlapped, we give up on continuous collision.
            if (distanceOutput.Distance <= 0.0f)
            {
                // Failure!
                output.State = ToiState.Overlapped;
                output.Fraction = 0.0f;
                break;
            }

            if (distanceOutput.Distance <= target + tolerance)
            {
                // Victory!
                output.State = ToiState.Hit;
                output.Fraction = t1;
                break;
            }

            // Initialize the separating axis.
            SeparationFunction fcn = MakeSeparationFunction(cache, proxyA, sweepA, proxyB, sweepB, t1);

            // Compute the TOI on the separating axis. We do this by successively
            // resolving the deepest point. This loop is bounded by the number of vertices.
            bool done = false;
            float t2 = tMax;
            int pushBackIterations = 0;
            for (;;)
            {
                // Find the deepest point at t2. Store the witness point indices.
                float s2 = FindMinSeparation(fcn, out int indexA, out int indexB, t2);

                // Is the final configuration separated?
                if (s2 > target + tolerance)
                {
                    // Victory!
                    output.State = ToiState.Separated;
                    output.Fraction = tMax;
                    done = true;
                    break;
                }

                // Has the separation reached tolerance?
                if (s2 > target - tolerance)
                {
                    // Advance the sweeps
                    t1 = t2;
                    break;
                }

                // Compute the initial separation of the witness points.
                float s1 = EvaluateSeparation(fcn, indexA, indexB, t1);

                // Check for initial overlap. This might happen if the root finder
                // runs out of iterations.
                if (s1 < target - tolerance)
                {
                    output.State = ToiState.Failed;
                    output.Fraction = t1;
                    done = true;
                    break;
                }

                // Check for touching
                if (s1 <= target + tolerance)
                {
                    // Victory! t1 should hold the TOI (could be 0.0).
                    output.State = ToiState.Hit;
                    output.Fraction = t1;
                    done = true;
                    break;
                }

                // Compute 1D root of: f(x) - target = 0
                int rootIterationCount = 0;
                float a1 = t1, a2 = t2;
                for (;;)
                {
                    // Use a mix of the secant rule and bisection.
                    float t;
                    if ((rootIterationCount & 1) != 0)
                    {
                        // Secant rule to improve convergence.
                        t = a1 + (target - s1) * (a2 - a1) / (s2 - s1);
                    }
                    else
                    {
                        // Bisection to guarantee progress.
                        t = 0.5f * (a1 + a2);
                    }

                    rootIterationCount += 1;

                    float s = EvaluateSeparation(fcn, indexA, indexB, t);

                    if (AbsFloat(s - target) < tolerance)
                    {
                        // t2 holds a tentative value for t1
                        t2 = t;
                        break;
                    }

                    // Ensure we continue to bracket the root.
                    if (s > target)
                    {
                        a1 = t;
                        s1 = s;
                    }
                    else
                    {
                        a2 = t;
                        s2 = s;
                    }

                    if (rootIterationCount == 50)
                    {
                        break;
                    }
                }

                pushBackIterations += 1;

                if (pushBackIterations == Constants.MaxPolygonVertices)
                {
                    break;
                }
            }

            if (done)
            {
                break;
            }

            if (distanceIterations == kMaxIterations)
            {
                // Root finder got stuck. Semi-victory.
                output.State = ToiState.Failed;
                output.Fraction = t1;
                break;
            }
        }

        return output;
    }
}
