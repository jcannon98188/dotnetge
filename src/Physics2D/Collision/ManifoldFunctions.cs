// Derived from Box2D v3.1.1 (https://github.com/erincatto/box2d), Copyright (c) 2023 Erin Catto, MIT licence (see Box2D-LICENSE.txt).
// Port of src/manifold.c: contact manifolds between every pair of shape types.

using System;
using System.Runtime.CompilerServices;

namespace DotNetGE.Physics2D;

/// <summary>
/// Contact manifold functions (b2Collide*). The shape of A is the reference; all manifolds are in world space, with anchors relative to the
/// shape origins and the normal pointing from A to B. Float expression order mirrors the C source exactly.
/// </summary>
internal static class ManifoldFunctions
{
    // B2_MAKE_ID( A, B ) = (uint8_t)( A ) << 8 | (uint8_t)( B ), stored in a uint16_t.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static ushort MakeId(int a, int b) => (ushort)((byte)a << 8 | (byte)b);

    private static Polygon MakeCapsule(Vec2 p1, Vec2 p2, float radius)
    {
        var shape = default(Polygon);
        shape.Vertices[0] = p1;
        shape.Vertices[1] = p2;
        shape.Centroid = MathFunctions.Lerp(p1, p2, 0.5f);

        Vec2 d = MathFunctions.Sub(p2, p1);
        Vec2 axis = MathFunctions.Normalize(d);
        Vec2 normal = MathFunctions.RightPerp(axis);

        shape.Normals[0] = normal;
        shape.Normals[1] = MathFunctions.Neg(normal);
        shape.Count = 2;
        shape.Radius = radius;

        return shape;
    }

    // point = qA * localAnchorA + pA
    // localAnchorB = qBc * (point - pB)
    // anchorB = point - pB = qA * localAnchorA + pA - pB
    //         = anchorA + (pA - pB)
    public static Manifold CollideCircles(in Circle circleA, Xform xfA, in Circle circleB, Xform xfB)
    {
        var manifold = default(Manifold);

        Xform xf = MathFunctions.InvMulTransforms(xfA, xfB);

        Vec2 pointA = circleA.Center;
        Vec2 pointB = MathFunctions.TransformPoint(xf, circleB.Center);

        Vec2 normal = MathFunctions.GetLengthAndNormalize(out float distance, MathFunctions.Sub(pointB, pointA));

        float radiusA = circleA.Radius;
        float radiusB = circleB.Radius;

        float separation = distance - radiusA - radiusB;
        if (separation > Constants.SpeculativeDistance)
        {
            return manifold;
        }

        Vec2 cA = MathFunctions.MulAdd(pointA, radiusA, normal);
        Vec2 cB = MathFunctions.MulAdd(pointB, -radiusB, normal);
        Vec2 contactPointA = MathFunctions.Lerp(cA, cB, 0.5f);

        manifold.Normal = MathFunctions.RotateVector(xfA.Q, normal);
        ref ManifoldPoint mp = ref manifold.Points[0];
        mp.AnchorA = MathFunctions.RotateVector(xfA.Q, contactPointA);
        mp.AnchorB = MathFunctions.Add(mp.AnchorA, MathFunctions.Sub(xfA.P, xfB.P));
        mp.Point = MathFunctions.Add(mp.AnchorA, xfA.P);
        mp.Separation = separation;
        mp.Id = 0;
        manifold.PointCount = 1;
        return manifold;
    }

    /// <summary>Compute the collision manifold between a capsule and circle.</summary>
    public static Manifold CollideCapsuleAndCircle(in Capsule capsuleA, Xform xfA, in Circle circleB, Xform xfB)
    {
        var manifold = default(Manifold);

        Xform xf = MathFunctions.InvMulTransforms(xfA, xfB);

        // Compute circle position in the frame of the capsule.
        Vec2 pB = MathFunctions.TransformPoint(xf, circleB.Center);

        // Compute closest point
        Vec2 p1 = capsuleA.Center1;
        Vec2 p2 = capsuleA.Center2;

        Vec2 e = MathFunctions.Sub(p2, p1);

        // dot(p - pA, e) = 0
        // dot(p - (p1 + s1 * e), e) = 0
        // s1 = dot(p - p1, e)
        Vec2 pA;
        float s1 = MathFunctions.Dot(MathFunctions.Sub(pB, p1), e);
        float s2 = MathFunctions.Dot(MathFunctions.Sub(p2, pB), e);
        if (s1 < 0.0f)
        {
            // p1 region
            pA = p1;
        }
        else if (s2 < 0.0f)
        {
            // p2 region
            pA = p2;
        }
        else
        {
            // circle colliding with segment interior
            float s = s1 / MathFunctions.Dot(e, e);
            pA = MathFunctions.MulAdd(p1, s, e);
        }

        Vec2 normal = MathFunctions.GetLengthAndNormalize(out float distance, MathFunctions.Sub(pB, pA));

        float radiusA = capsuleA.Radius;
        float radiusB = circleB.Radius;
        float separation = distance - radiusA - radiusB;
        if (separation > Constants.SpeculativeDistance)
        {
            return manifold;
        }

        Vec2 cA = MathFunctions.MulAdd(pA, radiusA, normal);
        Vec2 cB = MathFunctions.MulAdd(pB, -radiusB, normal);
        Vec2 contactPointA = MathFunctions.Lerp(cA, cB, 0.5f);

        manifold.Normal = MathFunctions.RotateVector(xfA.Q, normal);
        ref ManifoldPoint mp = ref manifold.Points[0];
        mp.AnchorA = MathFunctions.RotateVector(xfA.Q, contactPointA);
        mp.AnchorB = MathFunctions.Add(mp.AnchorA, MathFunctions.Sub(xfA.P, xfB.P));
        mp.Point = MathFunctions.Add(xfA.P, mp.AnchorA);
        mp.Separation = separation;
        mp.Id = 0;
        manifold.PointCount = 1;
        return manifold;
    }

    public static Manifold CollidePolygonAndCircle(in Polygon polygonA, Xform xfA, in Circle circleB, Xform xfB)
    {
        var manifold = default(Manifold);
        float speculativeDistance = Constants.SpeculativeDistance;

        Xform xf = MathFunctions.InvMulTransforms(xfA, xfB);

        // Compute circle position in the frame of the polygon.
        Vec2 center = MathFunctions.TransformPoint(xf, circleB.Center);
        float radiusA = polygonA.Radius;
        float radiusB = circleB.Radius;
        float radius = radiusA + radiusB;

        // Find the min separating edge.
        int normalIndex = 0;
        float separation = -Constants.FltMax;
        int vertexCount = polygonA.Count;

        for (int i = 0; i < vertexCount; ++i)
        {
            float s = MathFunctions.Dot(polygonA.Normals[i], MathFunctions.Sub(center, polygonA.Vertices[i]));
            if (s > separation)
            {
                separation = s;
                normalIndex = i;
            }
        }

        if (separation > radius + speculativeDistance)
        {
            return manifold;
        }

        // Vertices of the reference edge.
        int vertIndex1 = normalIndex;
        int vertIndex2 = vertIndex1 + 1 < vertexCount ? vertIndex1 + 1 : 0;
        Vec2 v1 = polygonA.Vertices[vertIndex1];
        Vec2 v2 = polygonA.Vertices[vertIndex2];

        // Compute barycentric coordinates
        float u1 = MathFunctions.Dot(MathFunctions.Sub(center, v1), MathFunctions.Sub(v2, v1));
        float u2 = MathFunctions.Dot(MathFunctions.Sub(center, v2), MathFunctions.Sub(v1, v2));

        if (u1 < 0.0f && separation > Constants.FltEpsilon)
        {
            // Circle center is closest to v1 and safely outside the polygon
            Vec2 normal = MathFunctions.Normalize(MathFunctions.Sub(center, v1));
            separation = MathFunctions.Dot(MathFunctions.Sub(center, v1), normal);
            if (separation > radius + speculativeDistance)
            {
                return manifold;
            }

            Vec2 cA = MathFunctions.MulAdd(v1, radiusA, normal);
            Vec2 cB = MathFunctions.MulSub(center, radiusB, normal);
            Vec2 contactPointA = MathFunctions.Lerp(cA, cB, 0.5f);

            manifold.Normal = MathFunctions.RotateVector(xfA.Q, normal);
            ref ManifoldPoint mp = ref manifold.Points[0];
            mp.AnchorA = MathFunctions.RotateVector(xfA.Q, contactPointA);
            mp.AnchorB = MathFunctions.Add(mp.AnchorA, MathFunctions.Sub(xfA.P, xfB.P));
            mp.Point = MathFunctions.Add(xfA.P, mp.AnchorA);
            mp.Separation = MathFunctions.Dot(MathFunctions.Sub(cB, cA), normal);
            mp.Id = 0;
            manifold.PointCount = 1;
        }
        else if (u2 < 0.0f && separation > Constants.FltEpsilon)
        {
            // Circle center is closest to v2 and safely outside the polygon
            Vec2 normal = MathFunctions.Normalize(MathFunctions.Sub(center, v2));
            separation = MathFunctions.Dot(MathFunctions.Sub(center, v2), normal);
            if (separation > radius + speculativeDistance)
            {
                return manifold;
            }

            Vec2 cA = MathFunctions.MulAdd(v2, radiusA, normal);
            Vec2 cB = MathFunctions.MulSub(center, radiusB, normal);
            Vec2 contactPointA = MathFunctions.Lerp(cA, cB, 0.5f);

            manifold.Normal = MathFunctions.RotateVector(xfA.Q, normal);
            ref ManifoldPoint mp = ref manifold.Points[0];
            mp.AnchorA = MathFunctions.RotateVector(xfA.Q, contactPointA);
            mp.AnchorB = MathFunctions.Add(mp.AnchorA, MathFunctions.Sub(xfA.P, xfB.P));
            mp.Point = MathFunctions.Add(xfA.P, mp.AnchorA);
            mp.Separation = MathFunctions.Dot(MathFunctions.Sub(cB, cA), normal);
            mp.Id = 0;
            manifold.PointCount = 1;
        }
        else
        {
            // Circle center is between v1 and v2. Center may be inside polygon
            Vec2 normal = polygonA.Normals[normalIndex];
            manifold.Normal = MathFunctions.RotateVector(xfA.Q, normal);

            // cA is the projection of the circle center onto to the reference edge
            Vec2 cA = MathFunctions.MulAdd(center, radiusA - MathFunctions.Dot(MathFunctions.Sub(center, v1), normal), normal);

            // cB is the deepest point on the circle with respect to the reference edge
            Vec2 cB = MathFunctions.MulSub(center, radiusB, normal);

            Vec2 contactPointA = MathFunctions.Lerp(cA, cB, 0.5f);

            // The contact point is the midpoint in world space
            ref ManifoldPoint mp = ref manifold.Points[0];
            mp.AnchorA = MathFunctions.RotateVector(xfA.Q, contactPointA);
            mp.AnchorB = MathFunctions.Add(mp.AnchorA, MathFunctions.Sub(xfA.P, xfB.P));
            mp.Point = MathFunctions.Add(xfA.P, mp.AnchorA);
            mp.Separation = separation - radius;
            mp.Id = 0;
            manifold.PointCount = 1;
        }

        return manifold;
    }

    // Follows Ericson 5.1.9 Closest Points of Two Line Segments
    // Adds some logic to support clipping to get two contact points
    public static Manifold CollideCapsules(in Capsule capsuleA, Xform xfA, in Capsule capsuleB, Xform xfB)
    {
        Vec2 origin = capsuleA.Center1;

        // Shift polyA to origin
        // pw = q * pb + p
        // pw = q * (pbs + origin) + p
        // pw = q * pbs + (p + q * origin)
        var sfA = new Xform { P = MathFunctions.Add(xfA.P, MathFunctions.RotateVector(xfA.Q, origin)), Q = xfA.Q };
        Xform xf = MathFunctions.InvMulTransforms(sfA, xfB);

        Vec2 p1 = default;
        Vec2 q1 = MathFunctions.Sub(capsuleA.Center2, origin);

        Vec2 p2 = MathFunctions.TransformPoint(xf, capsuleB.Center1);
        Vec2 q2 = MathFunctions.TransformPoint(xf, capsuleB.Center2);

        Vec2 d1 = MathFunctions.Sub(q1, p1);
        Vec2 d2 = MathFunctions.Sub(q2, p2);

        float dd1 = MathFunctions.Dot(d1, d1);
        float dd2 = MathFunctions.Dot(d2, d2);

        float epsSqr = Constants.FltEpsilon * Constants.FltEpsilon;

        Vec2 r = MathFunctions.Sub(p1, p2);
        float rd1 = MathFunctions.Dot(r, d1);
        float rd2 = MathFunctions.Dot(r, d2);

        float d12 = MathFunctions.Dot(d1, d2);

        float denom = dd1 * dd2 - d12 * d12;

        // Fraction on segment 1
        float f1 = 0.0f;
        if (denom != 0.0f)
        {
            // not parallel
            f1 = MathFunctions.ClampFloat((d12 * rd2 - rd1 * dd2) / denom, 0.0f, 1.0f);
        }

        // Compute point on segment 2 closest to p1 + f1 * d1
        float f2 = (d12 * f1 + rd2) / dd2;

        // Clamping of segment 2 requires a do over on segment 1
        if (f2 < 0.0f)
        {
            f2 = 0.0f;
            f1 = MathFunctions.ClampFloat(-rd1 / dd1, 0.0f, 1.0f);
        }
        else if (f2 > 1.0f)
        {
            f2 = 1.0f;
            f1 = MathFunctions.ClampFloat((d12 - rd1) / dd1, 0.0f, 1.0f);
        }

        Vec2 closest1 = MathFunctions.MulAdd(p1, f1, d1);
        Vec2 closest2 = MathFunctions.MulAdd(p2, f2, d2);
        float distanceSquared = MathFunctions.DistanceSquared(closest1, closest2);

        var manifold = default(Manifold);
        float radiusA = capsuleA.Radius;
        float radiusB = capsuleB.Radius;
        float radius = radiusA + radiusB;
        float maxDistance = radius + Constants.SpeculativeDistance;

        if (distanceSquared > maxDistance * maxDistance)
        {
            return manifold;
        }

        float distance = MathF.Sqrt(distanceSquared);

        Vec2 u1 = MathFunctions.GetLengthAndNormalize(out float length1, d1);
        Vec2 u2 = MathFunctions.GetLengthAndNormalize(out float length2, d2);

        // Does segment B project outside segment A?
        float fp2 = MathFunctions.Dot(MathFunctions.Sub(p2, p1), u1);
        float fq2 = MathFunctions.Dot(MathFunctions.Sub(q2, p1), u1);
        bool outsideA = (fp2 <= 0.0f && fq2 <= 0.0f) || (fp2 >= length1 && fq2 >= length1);

        // Does segment A project outside segment B?
        float fp1 = MathFunctions.Dot(MathFunctions.Sub(p1, p2), u2);
        float fq1 = MathFunctions.Dot(MathFunctions.Sub(q1, p2), u2);
        bool outsideB = (fp1 <= 0.0f && fq1 <= 0.0f) || (fp1 >= length2 && fq1 >= length2);

        if (outsideA == false && outsideB == false)
        {
            // attempt to clip
            // this may yield contact points with excessive separation
            // in that case the algorithm falls back to single point collision

            // find reference edge using SAT
            Vec2 normalA;
            float separationA;

            {
                normalA = MathFunctions.LeftPerp(u1);
                float ss1 = MathFunctions.Dot(MathFunctions.Sub(p2, p1), normalA);
                float ss2 = MathFunctions.Dot(MathFunctions.Sub(q2, p1), normalA);
                float s1p = ss1 < ss2 ? ss1 : ss2;
                float s1n = -ss1 < -ss2 ? -ss1 : -ss2;

                if (s1p > s1n)
                {
                    separationA = s1p;
                }
                else
                {
                    separationA = s1n;
                    normalA = MathFunctions.Neg(normalA);
                }
            }

            Vec2 normalB;
            float separationB;
            {
                normalB = MathFunctions.LeftPerp(u2);
                float ss1 = MathFunctions.Dot(MathFunctions.Sub(p1, p2), normalB);
                float ss2 = MathFunctions.Dot(MathFunctions.Sub(q1, p2), normalB);
                float s1p = ss1 < ss2 ? ss1 : ss2;
                float s1n = -ss1 < -ss2 ? -ss1 : -ss2;

                if (s1p > s1n)
                {
                    separationB = s1p;
                }
                else
                {
                    separationB = s1n;
                    normalB = MathFunctions.Neg(normalB);
                }
            }

            // biased to avoid feature flip-flop
            // todo more testing?
            if (separationA + 0.1f * Constants.LinearSlop >= separationB)
            {
                manifold.Normal = normalA;

                Vec2 cp = p2;
                Vec2 cq = q2;

                // clip to p1
                if (fp2 < 0.0f && fq2 > 0.0f)
                {
                    cp = MathFunctions.Lerp(p2, q2, (0.0f - fp2) / (fq2 - fp2));
                }
                else if (fq2 < 0.0f && fp2 > 0.0f)
                {
                    cq = MathFunctions.Lerp(q2, p2, (0.0f - fq2) / (fp2 - fq2));
                }

                // clip to q1
                if (fp2 > length1 && fq2 < length1)
                {
                    cp = MathFunctions.Lerp(p2, q2, (fp2 - length1) / (fp2 - fq2));
                }
                else if (fq2 > length1 && fp2 < length1)
                {
                    cq = MathFunctions.Lerp(q2, p2, (fq2 - length1) / (fq2 - fp2));
                }

                float sp = MathFunctions.Dot(MathFunctions.Sub(cp, p1), normalA);
                float sq = MathFunctions.Dot(MathFunctions.Sub(cq, p1), normalA);

                if (sp <= distance + Constants.LinearSlop || sq <= distance + Constants.LinearSlop)
                {
                    ref ManifoldPoint mp0 = ref manifold.Points[0];
                    mp0.AnchorA = MathFunctions.MulAdd(cp, 0.5f * (radiusA - radiusB - sp), normalA);
                    mp0.Separation = sp - radius;
                    mp0.Id = MakeId(0, 0);

                    ref ManifoldPoint mp1 = ref manifold.Points[1];
                    mp1.AnchorA = MathFunctions.MulAdd(cq, 0.5f * (radiusA - radiusB - sq), normalA);
                    mp1.Separation = sq - radius;
                    mp1.Id = MakeId(0, 1);
                    manifold.PointCount = 2;
                }
            }
            else
            {
                // normal always points from A to B
                manifold.Normal = MathFunctions.Neg(normalB);

                Vec2 cp = p1;
                Vec2 cq = q1;

                // clip to p2
                if (fp1 < 0.0f && fq1 > 0.0f)
                {
                    cp = MathFunctions.Lerp(p1, q1, (0.0f - fp1) / (fq1 - fp1));
                }
                else if (fq1 < 0.0f && fp1 > 0.0f)
                {
                    cq = MathFunctions.Lerp(q1, p1, (0.0f - fq1) / (fp1 - fq1));
                }

                // clip to q2
                if (fp1 > length2 && fq1 < length2)
                {
                    cp = MathFunctions.Lerp(p1, q1, (fp1 - length2) / (fp1 - fq1));
                }
                else if (fq1 > length2 && fp1 < length2)
                {
                    cq = MathFunctions.Lerp(q1, p1, (fq1 - length2) / (fq1 - fp1));
                }

                float sp = MathFunctions.Dot(MathFunctions.Sub(cp, p2), normalB);
                float sq = MathFunctions.Dot(MathFunctions.Sub(cq, p2), normalB);

                if (sp <= distance + Constants.LinearSlop || sq <= distance + Constants.LinearSlop)
                {
                    ref ManifoldPoint mp0 = ref manifold.Points[0];
                    mp0.AnchorA = MathFunctions.MulAdd(cp, 0.5f * (radiusB - radiusA - sp), normalB);
                    mp0.Separation = sp - radius;
                    mp0.Id = MakeId(0, 0);
                    ref ManifoldPoint mp1 = ref manifold.Points[1];
                    mp1.AnchorA = MathFunctions.MulAdd(cq, 0.5f * (radiusB - radiusA - sq), normalB);
                    mp1.Separation = sq - radius;
                    mp1.Id = MakeId(1, 0);
                    manifold.PointCount = 2;
                }
            }
        }

        if (manifold.PointCount == 0)
        {
            // single point collision
            Vec2 normal = MathFunctions.Sub(closest2, closest1);
            if (MathFunctions.Dot(normal, normal) > epsSqr)
            {
                normal = MathFunctions.Normalize(normal);
            }
            else
            {
                normal = MathFunctions.LeftPerp(u1);
            }

            Vec2 c1 = MathFunctions.MulAdd(closest1, radiusA, normal);
            Vec2 c2 = MathFunctions.MulAdd(closest2, -radiusB, normal);

            int i1 = f1 == 0.0f ? 0 : 1;
            int i2 = f2 == 0.0f ? 0 : 1;

            manifold.Normal = normal;
            manifold.Points[0].AnchorA = MathFunctions.Lerp(c1, c2, 0.5f);
            manifold.Points[0].Separation = MathF.Sqrt(distanceSquared) - radius;
            manifold.Points[0].Id = MakeId(i1, i2);
            manifold.PointCount = 1;
        }

        // Convert manifold to world space
        manifold.Normal = MathFunctions.RotateVector(xfA.Q, manifold.Normal);
        for (int i = 0; i < manifold.PointCount; ++i)
        {
            ref ManifoldPoint mp = ref manifold.Points[i];

            // anchor points relative to shape origin in world space
            mp.AnchorA = MathFunctions.RotateVector(xfA.Q, MathFunctions.Add(mp.AnchorA, origin));
            mp.AnchorB = MathFunctions.Add(mp.AnchorA, MathFunctions.Sub(xfA.P, xfB.P));
            mp.Point = MathFunctions.Add(xfA.P, mp.AnchorA);
        }

        return manifold;
    }

    public static Manifold CollideSegmentAndCapsule(in Segment segmentA, Xform xfA, in Capsule capsuleB, Xform xfB)
    {
        var capsuleA = new Capsule { Center1 = segmentA.Point1, Center2 = segmentA.Point2, Radius = 0.0f };
        return CollideCapsules(in capsuleA, xfA, in capsuleB, xfB);
    }

    public static Manifold CollidePolygonAndCapsule(in Polygon polygonA, Xform xfA, in Capsule capsuleB, Xform xfB)
    {
        Polygon polyB = MakeCapsule(capsuleB.Center1, capsuleB.Center2, capsuleB.Radius);
        return CollidePolygons(in polygonA, xfA, in polyB, xfB);
    }

    // Polygon clipper used to compute contact points when there are potentially two contact points.
    private static Manifold ClipPolygons(in Polygon polyA, in Polygon polyB, int edgeA, int edgeB, bool flip)
    {
        var manifold = default(Manifold);

        // reference polygon
        ref readonly Polygon poly1 = ref (flip ? ref polyB : ref polyA);
        int i11, i12;

        // incident polygon
        ref readonly Polygon poly2 = ref (flip ? ref polyA : ref polyB);
        int i21, i22;

        if (flip)
        {
            i11 = edgeB;
            i12 = edgeB + 1 < polyB.Count ? edgeB + 1 : 0;
            i21 = edgeA;
            i22 = edgeA + 1 < polyA.Count ? edgeA + 1 : 0;
        }
        else
        {
            i11 = edgeA;
            i12 = edgeA + 1 < polyA.Count ? edgeA + 1 : 0;
            i21 = edgeB;
            i22 = edgeB + 1 < polyB.Count ? edgeB + 1 : 0;
        }

        Vec2 normal = poly1.Normals[i11];

        // Reference edge vertices
        Vec2 v11 = poly1.Vertices[i11];
        Vec2 v12 = poly1.Vertices[i12];

        // Incident edge vertices
        Vec2 v21 = poly2.Vertices[i21];
        Vec2 v22 = poly2.Vertices[i22];

        Vec2 tangent = MathFunctions.CrossSV(1.0f, normal);

        float lower1 = 0.0f;
        float upper1 = MathFunctions.Dot(MathFunctions.Sub(v12, v11), tangent);

        // Incident edge points opposite of tangent due to CCW winding
        float upper2 = MathFunctions.Dot(MathFunctions.Sub(v21, v11), tangent);
        float lower2 = MathFunctions.Dot(MathFunctions.Sub(v22, v11), tangent);

        // Are the segments disjoint?
        if (upper2 < lower1 || upper1 < lower2)
        {
            return manifold;
        }

        Vec2 vLower;
        if (lower2 < lower1 && upper2 - lower2 > Constants.FltEpsilon)
        {
            vLower = MathFunctions.Lerp(v22, v21, (lower1 - lower2) / (upper2 - lower2));
        }
        else
        {
            vLower = v22;
        }

        Vec2 vUpper;
        if (upper2 > upper1 && upper2 - lower2 > Constants.FltEpsilon)
        {
            vUpper = MathFunctions.Lerp(v22, v21, (upper1 - lower2) / (upper2 - lower2));
        }
        else
        {
            vUpper = v21;
        }

        // todo vLower can be very close to vUpper, reduce to one point?

        float separationLower = MathFunctions.Dot(MathFunctions.Sub(vLower, v11), normal);
        float separationUpper = MathFunctions.Dot(MathFunctions.Sub(vUpper, v11), normal);

        float r1 = poly1.Radius;
        float r2 = poly2.Radius;

        // Put contact points at midpoint, accounting for radii
        vLower = MathFunctions.MulAdd(vLower, 0.5f * (r1 - r2 - separationLower), normal);
        vUpper = MathFunctions.MulAdd(vUpper, 0.5f * (r1 - r2 - separationUpper), normal);

        float radius = r1 + r2;

        if (flip == false)
        {
            manifold.Normal = normal;

            ref ManifoldPoint cp0 = ref manifold.Points[0];
            cp0.AnchorA = vLower;
            cp0.Separation = separationLower - radius;
            cp0.Id = MakeId(i11, i22);
            manifold.PointCount += 1;

            ref ManifoldPoint cp1 = ref manifold.Points[1];
            cp1.AnchorA = vUpper;
            cp1.Separation = separationUpper - radius;
            cp1.Id = MakeId(i12, i21);
            manifold.PointCount += 1;
        }
        else
        {
            manifold.Normal = MathFunctions.Neg(normal);

            ref ManifoldPoint cp0 = ref manifold.Points[0];
            cp0.AnchorA = vUpper;
            cp0.Separation = separationUpper - radius;
            cp0.Id = MakeId(i21, i12);
            manifold.PointCount += 1;

            ref ManifoldPoint cp1 = ref manifold.Points[1];
            cp1.AnchorA = vLower;
            cp1.Separation = separationLower - radius;
            cp1.Id = MakeId(i22, i11);
            manifold.PointCount += 1;
        }

        return manifold;
    }

    // Find the max separation between poly1 and poly2 using edge normals from poly1.
    private static float FindMaxSeparation(out int edgeIndex, in Polygon poly1, in Polygon poly2)
    {
        int count1 = poly1.Count;
        int count2 = poly2.Count;

        int bestIndex = 0;
        float maxSeparation = -Constants.FltMax;
        for (int i = 0; i < count1; ++i)
        {
            // Get poly1 normal in frame2.
            Vec2 n = poly1.Normals[i];
            Vec2 v1 = poly1.Vertices[i];

            // Find the deepest point for normal i.
            float si = Constants.FltMax;
            for (int j = 0; j < count2; ++j)
            {
                float sij = MathFunctions.Dot(n, MathFunctions.Sub(poly2.Vertices[j], v1));
                if (sij < si)
                {
                    si = sij;
                }
            }

            if (si > maxSeparation)
            {
                maxSeparation = si;
                bestIndex = i;
            }
        }

        edgeIndex = bestIndex;
        return maxSeparation;
    }

    // Writes the vertex-vertex single contact of CollidePolygons into the manifold.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void SetVertexVertex(ref Manifold manifold, Vec2 va, Vec2 vb, float distance, float radius, float radiusA, float radiusB, int ia, int ib)
    {
        Vec2 normal = MathFunctions.Sub(vb, va);
        float invDistance = 1.0f / distance;
        normal.X *= invDistance;
        normal.Y *= invDistance;

        Vec2 c1 = MathFunctions.MulAdd(va, radiusA, normal);
        Vec2 c2 = MathFunctions.MulAdd(vb, -radiusB, normal);

        manifold.Normal = normal;
        manifold.Points[0].AnchorA = MathFunctions.Lerp(c1, c2, 0.5f);
        manifold.Points[0].Separation = distance - radius;
        manifold.Points[0].Id = MakeId(ia, ib);
        manifold.PointCount = 1;
    }

    // Due to speculation, every polygon is rounded
    // Algorithm:
    //
    // compute edge separation using the separating axis test (SAT)
    // if (separation > speculation_distance)
    //   return
    // find reference and incident edge
    // if separation >= 0.1f * B2_LINEAR_SLOP
    //   compute closest points between reference and incident edge
    //   if vertices are closest
    //      single vertex-vertex contact
    //   else
    //      clip edges
    //   end
    // else
    //   clip edges
    // end
    public static Manifold CollidePolygons(in Polygon polygonA, Xform xfA, in Polygon polygonB, Xform xfB)
    {
        Vec2 origin = polygonA.Vertices[0];
        float linearSlop = Constants.LinearSlop;
        float speculativeDistance = Constants.SpeculativeDistance;

        // Shift polyA to origin
        // pw = q * pb + p
        // pw = q * (pbs + origin) + p
        // pw = q * pbs + (p + q * origin)
        var sfA = new Xform { P = MathFunctions.Add(xfA.P, MathFunctions.RotateVector(xfA.Q, origin)), Q = xfA.Q };
        Xform xf = MathFunctions.InvMulTransforms(sfA, xfB);

        var localPolyA = default(Polygon);
        localPolyA.Count = polygonA.Count;
        localPolyA.Radius = polygonA.Radius;
        localPolyA.Vertices[0] = default;
        localPolyA.Normals[0] = polygonA.Normals[0];
        for (int i = 1; i < localPolyA.Count; ++i)
        {
            localPolyA.Vertices[i] = MathFunctions.Sub(polygonA.Vertices[i], origin);
            localPolyA.Normals[i] = polygonA.Normals[i];
        }

        // Put polyB in polyA's frame to reduce round-off error
        var localPolyB = default(Polygon);
        localPolyB.Count = polygonB.Count;
        localPolyB.Radius = polygonB.Radius;
        for (int i = 0; i < localPolyB.Count; ++i)
        {
            localPolyB.Vertices[i] = MathFunctions.TransformPoint(xf, polygonB.Vertices[i]);
            localPolyB.Normals[i] = MathFunctions.RotateVector(xf.Q, polygonB.Normals[i]);
        }

        float separationA = FindMaxSeparation(out int edgeA, in localPolyA, in localPolyB);
        float separationB = FindMaxSeparation(out int edgeB, in localPolyB, in localPolyA);

        float radius = localPolyA.Radius + localPolyB.Radius;

        if (separationA > speculativeDistance + radius || separationB > speculativeDistance + radius)
        {
            return default;
        }

        // Find incident edge
        bool flip;
        if (separationA >= separationB)
        {
            flip = false;

            Vec2 searchDirection = localPolyA.Normals[edgeA];

            // Find the incident edge on polyB
            int count = localPolyB.Count;
            edgeB = 0;
            float minDot = Constants.FltMax;
            for (int i = 0; i < count; ++i)
            {
                float dot = MathFunctions.Dot(searchDirection, localPolyB.Normals[i]);
                if (dot < minDot)
                {
                    minDot = dot;
                    edgeB = i;
                }
            }
        }
        else
        {
            flip = true;

            Vec2 searchDirection = localPolyB.Normals[edgeB];

            // Find the incident edge on polyA
            int count = localPolyA.Count;
            edgeA = 0;
            float minDot = Constants.FltMax;
            for (int i = 0; i < count; ++i)
            {
                float dot = MathFunctions.Dot(searchDirection, localPolyA.Normals[i]);
                if (dot < minDot)
                {
                    minDot = dot;
                    edgeA = i;
                }
            }
        }

        var manifold = default(Manifold);

        // Using slop here to ensure vertex-vertex normal vectors can be safely normalized
        // todo this means edge clipping needs to handle slightly non-overlapping edges.
        if (separationA > 0.1f * linearSlop || separationB > 0.1f * linearSlop)
        {
            // Edges are disjoint. Find closest points between reference edge and incident edge
            // Reference edge on polygon A
            int i11 = edgeA;
            int i12 = edgeA + 1 < localPolyA.Count ? edgeA + 1 : 0;
            int i21 = edgeB;
            int i22 = edgeB + 1 < localPolyB.Count ? edgeB + 1 : 0;

            Vec2 v11 = localPolyA.Vertices[i11];
            Vec2 v12 = localPolyA.Vertices[i12];
            Vec2 v21 = localPolyB.Vertices[i21];
            Vec2 v22 = localPolyB.Vertices[i22];

            SegmentDistanceResult result = DistanceFunctions.SegmentDistance(v11, v12, v21, v22);
            float distance = MathF.Sqrt(result.DistanceSquared);
            float separation = distance - radius;

            if (distance - radius > speculativeDistance)
            {
                // This can happen in the vertex-vertex case
                return manifold;
            }

            // Attempt to clip edges
            manifold = ClipPolygons(in localPolyA, in localPolyB, edgeA, edgeB, flip);

            float minSeparation = Constants.FltMax;
            for (int i = 0; i < manifold.PointCount; ++i)
            {
                minSeparation = MathFunctions.MinFloat(minSeparation, manifold.Points[i].Separation);
            }

            // Does vertex-vertex have substantially larger separation?
            if (separation + 0.1f * linearSlop < minSeparation)
            {
                if (result.Fraction1 == 0.0f && result.Fraction2 == 0.0f)
                {
                    // v11 - v21
                    SetVertexVertex(ref manifold, v11, v21, distance, radius, localPolyA.Radius, localPolyB.Radius, i11, i21);
                }
                else if (result.Fraction1 == 0.0f && result.Fraction2 == 1.0f)
                {
                    // v11 - v22
                    SetVertexVertex(ref manifold, v11, v22, distance, radius, localPolyA.Radius, localPolyB.Radius, i11, i22);
                }
                else if (result.Fraction1 == 1.0f && result.Fraction2 == 0.0f)
                {
                    // v12 - v21
                    SetVertexVertex(ref manifold, v12, v21, distance, radius, localPolyA.Radius, localPolyB.Radius, i12, i21);
                }
                else if (result.Fraction1 == 1.0f && result.Fraction2 == 1.0f)
                {
                    // v12 - v22
                    SetVertexVertex(ref manifold, v12, v22, distance, radius, localPolyA.Radius, localPolyB.Radius, i12, i22);
                }
            }
        }
        else
        {
            // Polygons overlap
            manifold = ClipPolygons(in localPolyA, in localPolyB, edgeA, edgeB, flip);
        }

        // Convert manifold to world space
        if (manifold.PointCount > 0)
        {
            manifold.Normal = MathFunctions.RotateVector(xfA.Q, manifold.Normal);
            for (int i = 0; i < manifold.PointCount; ++i)
            {
                ref ManifoldPoint mp = ref manifold.Points[i];

                // anchor points relative to shape origin in world space
                mp.AnchorA = MathFunctions.RotateVector(xfA.Q, MathFunctions.Add(mp.AnchorA, origin));
                mp.AnchorB = MathFunctions.Add(mp.AnchorA, MathFunctions.Sub(xfA.P, xfB.P));
                mp.Point = MathFunctions.Add(xfA.P, mp.AnchorA);
            }
        }

        return manifold;
    }

    public static Manifold CollideSegmentAndCircle(in Segment segmentA, Xform xfA, in Circle circleB, Xform xfB)
    {
        var capsuleA = new Capsule { Center1 = segmentA.Point1, Center2 = segmentA.Point2, Radius = 0.0f };
        return CollideCapsuleAndCircle(in capsuleA, xfA, in circleB, xfB);
    }

    public static Manifold CollideSegmentAndPolygon(in Segment segmentA, Xform xfA, in Polygon polygonB, Xform xfB)
    {
        Polygon polygonA = MakeCapsule(segmentA.Point1, segmentA.Point2, 0.0f);
        return CollidePolygons(in polygonA, xfA, in polygonB, xfB);
    }

    public static Manifold CollideChainSegmentAndCircle(in ChainSegment segmentA, Xform xfA, in Circle circleB, Xform xfB)
    {
        var manifold = default(Manifold);

        Xform xf = MathFunctions.InvMulTransforms(xfA, xfB);

        // Compute circle in frame of segment
        Vec2 pB = MathFunctions.TransformPoint(xf, circleB.Center);

        Vec2 p1 = segmentA.Segment.Point1;
        Vec2 p2 = segmentA.Segment.Point2;
        Vec2 e = MathFunctions.Sub(p2, p1);

        // Normal points to the right
        float offset = MathFunctions.Dot(MathFunctions.RightPerp(e), MathFunctions.Sub(pB, p1));
        if (offset < 0.0f)
        {
            // collision is one-sided
            return manifold;
        }

        // Barycentric coordinates
        float u = MathFunctions.Dot(e, MathFunctions.Sub(p2, pB));
        float v = MathFunctions.Dot(e, MathFunctions.Sub(pB, p1));

        Vec2 pA;

        if (v <= 0.0f)
        {
            // Behind point1?
            // Is pB in the Voronoi region of the previous edge?
            Vec2 prevEdge = MathFunctions.Sub(p1, segmentA.Ghost1);
            float uPrev = MathFunctions.Dot(prevEdge, MathFunctions.Sub(pB, p1));
            if (uPrev <= 0.0f)
            {
                return manifold;
            }

            pA = p1;
        }
        else if (u <= 0.0f)
        {
            // Ahead of point2?
            Vec2 nextEdge = MathFunctions.Sub(segmentA.Ghost2, p2);
            float vNext = MathFunctions.Dot(nextEdge, MathFunctions.Sub(pB, p2));

            // Is pB in the Voronoi region of the next edge?
            if (vNext > 0.0f)
            {
                return manifold;
            }

            pA = p2;
        }
        else
        {
            float ee = MathFunctions.Dot(e, e);
            pA = new Vec2(u * p1.X + v * p2.X, u * p1.Y + v * p2.Y);
            pA = ee > 0.0f ? MathFunctions.MulSV(1.0f / ee, pA) : p1;
        }

        Vec2 normal = MathFunctions.GetLengthAndNormalize(out float distance, MathFunctions.Sub(pB, pA));

        float radius = circleB.Radius;
        float separation = distance - radius;
        if (separation > Constants.SpeculativeDistance)
        {
            return manifold;
        }

        Vec2 cA = pA;
        Vec2 cB = MathFunctions.MulAdd(pB, -radius, normal);
        Vec2 contactPointA = MathFunctions.Lerp(cA, cB, 0.5f);

        manifold.Normal = MathFunctions.RotateVector(xfA.Q, normal);

        ref ManifoldPoint mp = ref manifold.Points[0];
        mp.AnchorA = MathFunctions.RotateVector(xfA.Q, contactPointA);
        mp.AnchorB = MathFunctions.Add(mp.AnchorA, MathFunctions.Sub(xfA.P, xfB.P));
        mp.Point = MathFunctions.Add(xfA.P, mp.AnchorA);
        mp.Separation = separation;
        mp.Id = 0;
        manifold.PointCount = 1;
        return manifold;
    }

    public static Manifold CollideChainSegmentAndCapsule(in ChainSegment segmentA, Xform xfA, in Capsule capsuleB, Xform xfB, ref SimplexCache cache)
    {
        Polygon polyB = MakeCapsule(capsuleB.Center1, capsuleB.Center2, capsuleB.Radius);
        return CollideChainSegmentAndPolygon(in segmentA, xfA, in polyB, xfB, ref cache);
    }

    private static Manifold ClipSegments(Vec2 a1, Vec2 a2, Vec2 b1, Vec2 b2, Vec2 normal, float ra, float rb, ushort id1, ushort id2)
    {
        var manifold = default(Manifold);

        Vec2 tangent = MathFunctions.LeftPerp(normal);

        // Barycentric coordinates of each point relative to a1 along tangent
        float lower1 = 0.0f;
        float upper1 = MathFunctions.Dot(MathFunctions.Sub(a2, a1), tangent);

        // Incident edge points opposite of tangent due to CCW winding
        float upper2 = MathFunctions.Dot(MathFunctions.Sub(b1, a1), tangent);
        float lower2 = MathFunctions.Dot(MathFunctions.Sub(b2, a1), tangent);

        // Do segments overlap?
        if (upper2 < lower1 || upper1 < lower2)
        {
            return manifold;
        }

        Vec2 vLower;
        if (lower2 < lower1 && upper2 - lower2 > Constants.FltEpsilon)
        {
            vLower = MathFunctions.Lerp(b2, b1, (lower1 - lower2) / (upper2 - lower2));
        }
        else
        {
            vLower = b2;
        }

        Vec2 vUpper;
        if (upper2 > upper1 && upper2 - lower2 > Constants.FltEpsilon)
        {
            vUpper = MathFunctions.Lerp(b2, b1, (upper1 - lower2) / (upper2 - lower2));
        }
        else
        {
            vUpper = b1;
        }

        // todo vLower can be very close to vUpper, reduce to one point?

        float separationLower = MathFunctions.Dot(MathFunctions.Sub(vLower, a1), normal);
        float separationUpper = MathFunctions.Dot(MathFunctions.Sub(vUpper, a1), normal);

        // Put contact points at midpoint, accounting for radii
        vLower = MathFunctions.MulAdd(vLower, 0.5f * (ra - rb - separationLower), normal);
        vUpper = MathFunctions.MulAdd(vUpper, 0.5f * (ra - rb - separationUpper), normal);

        float radius = ra + rb;

        manifold.Normal = normal;
        {
            ref ManifoldPoint cp = ref manifold.Points[0];
            cp.AnchorA = vLower;
            cp.Separation = separationLower - radius;
            cp.Id = id1;
        }

        {
            ref ManifoldPoint cp = ref manifold.Points[1];
            cp.AnchorA = vUpper;
            cp.Separation = separationUpper - radius;
            cp.Id = id2;
        }

        manifold.PointCount = 2;

        return manifold;
    }

    private enum NormalType
    {
        // This means the normal points in a direction that is non-smooth relative to a convex vertex and should be skipped
        Skip,

        // This means the normal points in a direction that is smooth relative to a convex vertex and should be used for collision
        Admit,

        // This means the normal is in a region of a concave vertex and should be snapped to the segment normal
        Snap,
    }

    private struct ChainSegmentParams
    {
        public Vec2 Edge1;
        public Vec2 Normal0;
        public Vec2 Normal2;
        public bool Convex1;
        public bool Convex2;
    }

    // Evaluate Gauss map
    // See https://box2d.org/posts/2020/06/ghost-collisions/
    private static NormalType ClassifyNormal(in ChainSegmentParams parameters, Vec2 normal)
    {
        const float sinTol = 0.01f;

        if (MathFunctions.Dot(normal, parameters.Edge1) <= 0.0f)
        {
            // Normal points towards the segment tail
            if (parameters.Convex1)
            {
                if (MathFunctions.Cross(normal, parameters.Normal0) > sinTol)
                {
                    return NormalType.Skip;
                }

                return NormalType.Admit;
            }
            else
            {
                return NormalType.Snap;
            }
        }
        else
        {
            // Normal points towards segment head
            if (parameters.Convex2)
            {
                if (MathFunctions.Cross(parameters.Normal2, normal) > sinTol)
                {
                    return NormalType.Skip;
                }

                return NormalType.Admit;
            }
            else
            {
                return NormalType.Snap;
            }
        }
    }

    // Converts a two point manifold computed in the frame of the chain segment to world space.
    private static void ChainSegmentToWorld(ref Manifold manifold, Xform xfA, Xform xfB)
    {
        Vec2 pAB = MathFunctions.Sub(xfA.P, xfB.P);
        manifold.Points[0].AnchorA = MathFunctions.RotateVector(xfA.Q, manifold.Points[0].AnchorA);
        manifold.Points[1].AnchorA = MathFunctions.RotateVector(xfA.Q, manifold.Points[1].AnchorA);
        manifold.Points[0].AnchorB = MathFunctions.Add(manifold.Points[0].AnchorA, pAB);
        manifold.Points[1].AnchorB = MathFunctions.Add(manifold.Points[1].AnchorA, pAB);
        manifold.Points[0].Point = MathFunctions.Add(xfA.P, manifold.Points[0].AnchorA);
        manifold.Points[1].Point = MathFunctions.Add(xfA.P, manifold.Points[1].AnchorA);
    }

    public static Manifold CollideChainSegmentAndPolygon(in ChainSegment segmentA, Xform xfA, in Polygon polygonB, Xform xfB, ref SimplexCache cache)
    {
        var manifold = default(Manifold);

        Xform xf = MathFunctions.InvMulTransforms(xfA, xfB);

        Vec2 centroidB = MathFunctions.TransformPoint(xf, polygonB.Centroid);
        float radiusB = polygonB.Radius;

        Vec2 p1 = segmentA.Segment.Point1;
        Vec2 p2 = segmentA.Segment.Point2;

        Vec2 edge1 = MathFunctions.Normalize(MathFunctions.Sub(p2, p1));

        var smoothParams = default(ChainSegmentParams);
        smoothParams.Edge1 = edge1;

        const float convexTol = 0.01f;
        Vec2 edge0 = MathFunctions.Normalize(MathFunctions.Sub(p1, segmentA.Ghost1));
        smoothParams.Normal0 = MathFunctions.RightPerp(edge0);
        smoothParams.Convex1 = MathFunctions.Cross(edge0, edge1) >= convexTol;

        Vec2 edge2 = MathFunctions.Normalize(MathFunctions.Sub(segmentA.Ghost2, p2));
        smoothParams.Normal2 = MathFunctions.RightPerp(edge2);
        smoothParams.Convex2 = MathFunctions.Cross(edge1, edge2) >= convexTol;

        // Normal points to the right
        Vec2 normal1 = MathFunctions.RightPerp(edge1);
        bool behind1 = MathFunctions.Dot(normal1, MathFunctions.Sub(centroidB, p1)) < 0.0f;
        bool behind0 = true;
        bool behind2 = true;
        if (smoothParams.Convex1)
        {
            behind0 = MathFunctions.Dot(smoothParams.Normal0, MathFunctions.Sub(centroidB, p1)) < 0.0f;
        }

        if (smoothParams.Convex2)
        {
            behind2 = MathFunctions.Dot(smoothParams.Normal2, MathFunctions.Sub(centroidB, p2)) < 0.0f;
        }

        if (behind1 && behind0 && behind2)
        {
            // one-sided collision
            return manifold;
        }

        // Get polygonB in frameA
        int count = polygonB.Count;
        Vec2Array8 vertices = default;
        Vec2Array8 normals = default;
        for (int i = 0; i < count; ++i)
        {
            vertices[i] = MathFunctions.TransformPoint(xf, polygonB.Vertices[i]);
            normals[i] = MathFunctions.RotateVector(xf.Q, polygonB.Normals[i]);
        }

        // Distance doesn't work correctly with partial polygons
        var input = default(DistanceInput);
        input.ProxyA = DistanceFunctions.MakeProxy2(segmentA.Segment.Point1, segmentA.Segment.Point2, 0.0f);
        input.ProxyB = DistanceFunctions.MakeProxy(vertices, count, 0.0f);
        input.TransformA = Xform.Identity;
        input.TransformB = Xform.Identity;
        input.UseRadii = false;

        DistanceOutput output = DistanceFunctions.ShapeDistance(in input, ref cache);

        if (output.Distance > radiusB + Constants.SpeculativeDistance)
        {
            return manifold;
        }

        // Snap concave normals for partial polygon
        Vec2 n0 = smoothParams.Convex1 ? smoothParams.Normal0 : normal1;
        Vec2 n2 = smoothParams.Convex2 ? smoothParams.Normal2 : normal1;

        // Index of incident vertex on polygon
        int incidentIndex = -1;
        int incidentNormal = -1;

        if (behind1 == false && output.Distance > 0.1f * Constants.LinearSlop)
        {
            // The closest features may be two vertices or an edge and a vertex even when there should
            // be face contact

            if (cache.Count == 1)
            {
                // vertex-vertex collision
                Vec2 pA = output.PointA;
                Vec2 pB = output.PointB;

                Vec2 normal = MathFunctions.Normalize(MathFunctions.Sub(pB, pA));

                NormalType type = ClassifyNormal(in smoothParams, normal);
                if (type == NormalType.Skip)
                {
                    return manifold;
                }

                if (type == NormalType.Admit)
                {
                    manifold.Normal = MathFunctions.RotateVector(xfA.Q, normal);
                    ref ManifoldPoint cp = ref manifold.Points[0];
                    cp.AnchorA = MathFunctions.RotateVector(xfA.Q, pA);
                    cp.AnchorB = MathFunctions.Add(cp.AnchorA, MathFunctions.Sub(xfA.P, xfB.P));
                    cp.Point = MathFunctions.Add(xfA.P, cp.AnchorA);
                    cp.Separation = output.Distance - radiusB;
                    cp.Id = MakeId(cache.IndexA[0], cache.IndexB[0]);
                    manifold.PointCount = 1;
                    return manifold;
                }

                // fall through b2_normalSnap
                incidentIndex = cache.IndexB[0];
            }
            else
            {
                // vertex-edge collision
                int ia1 = cache.IndexA[0];
                int ia2 = cache.IndexA[1];
                int ib1 = cache.IndexB[0];
                int ib2 = cache.IndexB[1];

                if (ia1 == ia2)
                {
                    // 1 point on A, expect 2 points on B

                    // Find polygon normal most aligned with vector between closest points.
                    // This effectively sorts ib1 and ib2
                    Vec2 normalB = MathFunctions.Sub(output.PointA, output.PointB);
                    float dot1 = MathFunctions.Dot(normalB, normals[ib1]);
                    float dot2 = MathFunctions.Dot(normalB, normals[ib2]);
                    int ib = dot1 > dot2 ? ib1 : ib2;

                    // Use accurate normal
                    normalB = normals[ib];

                    NormalType type = ClassifyNormal(in smoothParams, MathFunctions.Neg(normalB));
                    if (type == NormalType.Skip)
                    {
                        return manifold;
                    }

                    if (type == NormalType.Admit)
                    {
                        // Get polygon edge associated with normal
                        ib1 = ib;
                        ib2 = ib < count - 1 ? ib + 1 : 0;

                        Vec2 vb1 = vertices[ib1];
                        Vec2 vb2 = vertices[ib2];

                        // Find incident segment vertex
                        dot1 = MathFunctions.Dot(normalB, MathFunctions.Sub(p1, vb1));
                        dot2 = MathFunctions.Dot(normalB, MathFunctions.Sub(p2, vb1));

                        if (dot1 < dot2)
                        {
                            if (MathFunctions.Dot(n0, normalB) < MathFunctions.Dot(normal1, normalB))
                            {
                                // Neighbor is incident
                                return manifold;
                            }
                        }
                        else
                        {
                            if (MathFunctions.Dot(n2, normalB) < MathFunctions.Dot(normal1, normalB))
                            {
                                // Neighbor is incident
                                return manifold;
                            }
                        }

                        manifold = ClipSegments(vb1, vb2, p1, p2, normalB, radiusB, 0.0f, MakeId(ib1, 1), MakeId(ib2, 0));

                        if (manifold.PointCount == 2)
                        {
                            manifold.Normal = MathFunctions.RotateVector(xfA.Q, MathFunctions.Neg(normalB));
                            ChainSegmentToWorld(ref manifold, xfA, xfB);
                        }

                        return manifold;
                    }

                    // fall through b2_normalSnap
                    incidentNormal = ib;
                }
                else
                {
                    // Get index of incident polygonB vertex
                    float dot1 = MathFunctions.Dot(normal1, MathFunctions.Sub(vertices[ib1], p1));
                    float dot2 = MathFunctions.Dot(normal1, MathFunctions.Sub(vertices[ib2], p2));
                    incidentIndex = dot1 < dot2 ? ib1 : ib2;
                }
            }
        }
        else
        {
            // SAT edge normal
            float edgeSeparation = Constants.FltMax;

            for (int i = 0; i < count; ++i)
            {
                float s = MathFunctions.Dot(normal1, MathFunctions.Sub(vertices[i], p1));
                if (s < edgeSeparation)
                {
                    edgeSeparation = s;
                    incidentIndex = i;
                }
            }

            // Check convex neighbor for edge separation
            if (smoothParams.Convex1)
            {
                float s0 = Constants.FltMax;

                for (int i = 0; i < count; ++i)
                {
                    float s = MathFunctions.Dot(smoothParams.Normal0, MathFunctions.Sub(vertices[i], p1));
                    if (s < s0)
                    {
                        s0 = s;
                    }
                }

                if (s0 > edgeSeparation)
                {
                    edgeSeparation = s0;

                    // Indicate neighbor owns edge separation
                    incidentIndex = -1;
                }
            }

            // Check convex neighbor for edge separation
            if (smoothParams.Convex2)
            {
                float s2 = Constants.FltMax;

                for (int i = 0; i < count; ++i)
                {
                    float s = MathFunctions.Dot(smoothParams.Normal2, MathFunctions.Sub(vertices[i], p2));
                    if (s < s2)
                    {
                        s2 = s;
                    }
                }

                if (s2 > edgeSeparation)
                {
                    edgeSeparation = s2;

                    // Indicate neighbor owns edge separation
                    incidentIndex = -1;
                }
            }

            // SAT polygon normals
            float polygonSeparation = -Constants.FltMax;
            int referenceIndex = -1;

            for (int i = 0; i < count; ++i)
            {
                Vec2 n = normals[i];

                NormalType type = ClassifyNormal(in smoothParams, MathFunctions.Neg(n));
                if (type != NormalType.Admit)
                {
                    continue;
                }

                Vec2 p = vertices[i];
                float s = MathFunctions.MinFloat(MathFunctions.Dot(n, MathFunctions.Sub(p2, p)), MathFunctions.Dot(n, MathFunctions.Sub(p1, p)));

                if (s > polygonSeparation)
                {
                    polygonSeparation = s;
                    referenceIndex = i;
                }
            }

            if (polygonSeparation > edgeSeparation)
            {
                int ia1 = referenceIndex;
                int ia2 = ia1 < count - 1 ? ia1 + 1 : 0;
                Vec2 a1 = vertices[ia1];
                Vec2 a2 = vertices[ia2];

                Vec2 n = normals[ia1];

                float dot1 = MathFunctions.Dot(n, MathFunctions.Sub(p1, a1));
                float dot2 = MathFunctions.Dot(n, MathFunctions.Sub(p2, a1));

                if (dot1 < dot2)
                {
                    if (MathFunctions.Dot(n0, n) < MathFunctions.Dot(normal1, n))
                    {
                        // Neighbor is incident
                        return manifold;
                    }
                }
                else
                {
                    if (MathFunctions.Dot(n2, n) < MathFunctions.Dot(normal1, n))
                    {
                        // Neighbor is incident
                        return manifold;
                    }
                }

                manifold = ClipSegments(a1, a2, p1, p2, normals[ia1], radiusB, 0.0f, MakeId(ia1, 1), MakeId(ia2, 0));

                if (manifold.PointCount == 2)
                {
                    manifold.Normal = MathFunctions.RotateVector(xfA.Q, MathFunctions.Neg(normals[ia1]));
                    ChainSegmentToWorld(ref manifold, xfA, xfB);
                }

                return manifold;
            }

            if (incidentIndex == -1)
            {
                // neighboring segment is the separating axis
                return manifold;
            }

            // fall through segment normal axis
        }

        // Segment normal

        // Find incident polygon normal: normal adjacent to deepest vertex that is most anti-parallel to segment normal
        Vec2 b1, b2;
        int ibb1, ibb2;

        if (incidentNormal != -1)
        {
            ibb1 = incidentNormal;
            ibb2 = ibb1 < count - 1 ? ibb1 + 1 : 0;
            b1 = vertices[ibb1];
            b2 = vertices[ibb2];
        }
        else
        {
            int i2 = incidentIndex;
            int i1 = i2 > 0 ? i2 - 1 : count - 1;
            float d1 = MathFunctions.Dot(normal1, normals[i1]);
            float d2 = MathFunctions.Dot(normal1, normals[i2]);
            if (d1 < d2)
            {
                ibb1 = i1;
                ibb2 = i2;
                b1 = vertices[ibb1];
                b2 = vertices[ibb2];
            }
            else
            {
                ibb1 = i2;
                ibb2 = i2 < count - 1 ? i2 + 1 : 0;
                b1 = vertices[ibb1];
                b2 = vertices[ibb2];
            }
        }

        manifold = ClipSegments(p1, p2, b1, b2, normal1, 0.0f, radiusB, MakeId(0, ibb2), MakeId(1, ibb1));

        if (manifold.PointCount == 2)
        {
            // There may be no points c
            manifold.Normal = MathFunctions.RotateVector(xfA.Q, manifold.Normal);
            ChainSegmentToWorld(ref manifold, xfA, xfB);
        }

        return manifold;
    }
}
