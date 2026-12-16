// Derived from Box2D v3.1.1 (https://github.com/erincatto/box2d), Copyright (c) 2023 Erin Catto, MIT licence (see Box2D-LICENSE.txt).
// Port of src/geometry.c (polygon construction, mass data, bounding boxes, point tests, ray casts, shape casts, mover collision) and src/aabb.c.

using System;
using static DotNetGE.Physics2D.MathFunctions;

namespace DotNetGE.Physics2D;

/// <summary>Shape geometry: polygon constructors, mass, bounds, point tests, ray casts, shape casts and character-mover collision.</summary>
internal static class GeometryFunctions
{
    public static bool IsValidRay(in RayCastInput input)
    {
        bool isValid = IsValidVec2(input.Origin) && IsValidVec2(input.Translation) && IsValidFloat(input.MaxFraction) &&
                       0.0f <= input.MaxFraction && input.MaxFraction < Constants.Huge;
        return isValid;
    }

    private static Vec2 ComputePolygonCentroid(in Vec2Array8 vertices, int count)
    {
        Vec2 center = new(0.0f, 0.0f);
        float area = 0.0f;

        // Get a reference point for forming triangles.
        // Use the first vertex to reduce round-off errors.
        Vec2 origin = vertices[0];

        float inv3 = 1.0f / 3.0f;

        for (int i = 1; i < count - 1; ++i)
        {
            // Triangle edges
            Vec2 e1 = Sub(vertices[i], origin);
            Vec2 e2 = Sub(vertices[i + 1], origin);
            float a = 0.5f * Cross(e1, e2);

            // Area weighted centroid
            center = MulAdd(center, a * inv3, Add(e1, e2));
            area += a;
        }

        float invArea = 1.0f / area;
        center.X *= invArea;
        center.Y *= invArea;

        // Restore offset
        center = Add(origin, center);

        return center;
    }

    /// <summary>Make a convex polygon from a convex hull (b2MakePolygon). The hull must come from ComputeHull.</summary>
    public static Polygon MakePolygon(in Hull hull, float radius)
    {
        if (hull.Count < 3)
        {
            // Handle a bad hull
            return MakeSquare(0.5f);
        }

        Polygon shape = default;
        shape.Count = hull.Count;
        shape.Radius = radius;

        // Copy vertices
        for (int i = 0; i < shape.Count; ++i)
        {
            shape.Vertices[i] = hull.Points[i];
        }

        // Compute normals. Ensure the edges have non-zero length.
        for (int i = 0; i < shape.Count; ++i)
        {
            int i1 = i;
            int i2 = i + 1 < shape.Count ? i + 1 : 0;
            Vec2 edge = Sub(shape.Vertices[i2], shape.Vertices[i1]);
            shape.Normals[i] = Normalize(CrossVS(edge, 1.0f));
        }

        shape.Centroid = ComputePolygonCentroid(shape.Vertices, shape.Count);

        return shape;
    }

    public static Polygon MakeOffsetPolygon(in Hull hull, Vec2 position, Rot rotation)
    {
        return MakeOffsetRoundedPolygon(hull, position, rotation, 0.0f);
    }

    public static Polygon MakeOffsetRoundedPolygon(in Hull hull, Vec2 position, Rot rotation, float radius)
    {
        if (hull.Count < 3)
        {
            // Handle a bad hull
            return MakeSquare(0.5f);
        }

        Xform transform = new(position, rotation);

        Polygon shape = default;
        shape.Count = hull.Count;
        shape.Radius = radius;

        // Copy vertices
        for (int i = 0; i < shape.Count; ++i)
        {
            shape.Vertices[i] = TransformPoint(transform, hull.Points[i]);
        }

        // Compute normals. Ensure the edges have non-zero length.
        for (int i = 0; i < shape.Count; ++i)
        {
            int i1 = i;
            int i2 = i + 1 < shape.Count ? i + 1 : 0;
            Vec2 edge = Sub(shape.Vertices[i2], shape.Vertices[i1]);
            shape.Normals[i] = Normalize(CrossVS(edge, 1.0f));
        }

        shape.Centroid = ComputePolygonCentroid(shape.Vertices, shape.Count);

        return shape;
    }

    public static Polygon MakeSquare(float halfWidth)
    {
        return MakeBox(halfWidth, halfWidth);
    }

    public static Polygon MakeBox(float halfWidth, float halfHeight)
    {
        Polygon shape = default;
        shape.Count = 4;
        shape.Vertices[0] = new Vec2(-halfWidth, -halfHeight);
        shape.Vertices[1] = new Vec2(halfWidth, -halfHeight);
        shape.Vertices[2] = new Vec2(halfWidth, halfHeight);
        shape.Vertices[3] = new Vec2(-halfWidth, halfHeight);
        shape.Normals[0] = new Vec2(0.0f, -1.0f);
        shape.Normals[1] = new Vec2(1.0f, 0.0f);
        shape.Normals[2] = new Vec2(0.0f, 1.0f);
        shape.Normals[3] = new Vec2(-1.0f, 0.0f);
        shape.Radius = 0.0f;
        shape.Centroid = Vec2.Zero;
        return shape;
    }

    public static Polygon MakeRoundedBox(float halfWidth, float halfHeight, float radius)
    {
        Polygon shape = MakeBox(halfWidth, halfHeight);
        shape.Radius = radius;
        return shape;
    }

    public static Polygon MakeOffsetBox(float halfWidth, float halfHeight, Vec2 center, Rot rotation)
    {
        return MakeOffsetRoundedBox(halfWidth, halfHeight, center, rotation, 0.0f);
    }

    public static Polygon MakeOffsetRoundedBox(float halfWidth, float halfHeight, Vec2 center, Rot rotation, float radius)
    {
        Xform xf = new(center, rotation);

        Polygon shape = default;
        shape.Count = 4;
        shape.Vertices[0] = TransformPoint(xf, new Vec2(-halfWidth, -halfHeight));
        shape.Vertices[1] = TransformPoint(xf, new Vec2(halfWidth, -halfHeight));
        shape.Vertices[2] = TransformPoint(xf, new Vec2(halfWidth, halfHeight));
        shape.Vertices[3] = TransformPoint(xf, new Vec2(-halfWidth, halfHeight));
        shape.Normals[0] = RotateVector(xf.Q, new Vec2(0.0f, -1.0f));
        shape.Normals[1] = RotateVector(xf.Q, new Vec2(1.0f, 0.0f));
        shape.Normals[2] = RotateVector(xf.Q, new Vec2(0.0f, 1.0f));
        shape.Normals[3] = RotateVector(xf.Q, new Vec2(-1.0f, 0.0f));
        shape.Radius = radius;
        shape.Centroid = xf.P;
        return shape;
    }

    /// <summary>Transform a polygon, for transferring a shape from one body to another.</summary>
    public static Polygon TransformPolygon(Xform transform, in Polygon polygon)
    {
        Polygon p = polygon;

        for (int i = 0; i < p.Count; ++i)
        {
            p.Vertices[i] = TransformPoint(transform, p.Vertices[i]);
            p.Normals[i] = RotateVector(transform.Q, p.Normals[i]);
        }

        p.Centroid = TransformPoint(transform, p.Centroid);

        return p;
    }

    public static MassData ComputeCircleMass(in Circle shape, float density)
    {
        float rr = shape.Radius * shape.Radius;

        MassData massData;
        massData.Mass = density * Constants.Pi * rr;
        massData.Center = shape.Center;

        // inertia about the local origin
        massData.RotationalInertia = massData.Mass * (0.5f * rr + Dot(shape.Center, shape.Center));

        return massData;
    }

    public static MassData ComputeCapsuleMass(in Capsule shape, float density)
    {
        float radius = shape.Radius;
        float rr = radius * radius;
        Vec2 p1 = shape.Center1;
        Vec2 p2 = shape.Center2;
        float length = Length(Sub(p2, p1));
        float ll = length * length;

        float circleMass = density * (Constants.Pi * radius * radius);
        float boxMass = density * (2.0f * radius * length);

        MassData massData;
        massData.Mass = circleMass + boxMass;
        massData.Center.X = 0.5f * (p1.X + p2.X);
        massData.Center.Y = 0.5f * (p1.Y + p2.Y);

        // two offset half circles, both halves add up to full circle and each half is offset by half length
        // semi-circle centroid = 4 r / 3 pi
        // Need to apply parallel-axis theorem twice:
        // 1. shift semi-circle centroid to origin
        // 2. shift semi-circle to box end
        // m * ((h + lc)^2 - lc^2) = m * (h^2 + 2 * h * lc)

        // half circle centroid
        float lc = 4.0f * radius / (3.0f * Constants.Pi);

        // half length of rectangular portion of capsule
        float h = 0.5f * length;

        float circleInertia = circleMass * (0.5f * rr + h * h + 2.0f * h * lc);
        float boxInertia = boxMass * (4.0f * rr + ll) / 12.0f;
        massData.RotationalInertia = circleInertia + boxInertia;

        // inertia about the local origin
        massData.RotationalInertia += massData.Mass * Dot(massData.Center, massData.Center);

        return massData;
    }

    public static MassData ComputePolygonMass(in Polygon shape, float density)
    {
        // Polygon mass, centroid, and inertia, summed over the triangle fan from the first vertex (see geometry.c for the derivation).
        if (shape.Count == 1)
        {
            Circle circle;
            circle.Center = shape.Vertices[0];
            circle.Radius = shape.Radius;
            return ComputeCircleMass(circle, density);
        }

        if (shape.Count == 2)
        {
            Capsule capsule;
            capsule.Center1 = shape.Vertices[0];
            capsule.Center2 = shape.Vertices[1];
            capsule.Radius = shape.Radius;
            return ComputeCapsuleMass(capsule, density);
        }

        Vec2Array8 vertices = default;
        int count = shape.Count;
        float radius = shape.Radius;

        if (radius > 0.0f)
        {
            // Approximate mass of rounded polygons by pushing out the vertices.
            float sqrt2 = 1.412f;
            for (int i = 0; i < count; ++i)
            {
                int j = i == 0 ? count - 1 : i - 1;
                Vec2 n1 = shape.Normals[j];
                Vec2 n2 = shape.Normals[i];

                Vec2 mid = Normalize(Add(n1, n2));
                vertices[i] = MulAdd(shape.Vertices[i], sqrt2 * radius, mid);
            }
        }
        else
        {
            for (int i = 0; i < count; ++i)
            {
                vertices[i] = shape.Vertices[i];
            }
        }

        Vec2 center = new(0.0f, 0.0f);
        float area = 0.0f;
        float rotationalInertia = 0.0f;

        // Get a reference point for forming triangles.
        // Use the first vertex to reduce round-off errors.
        Vec2 r = vertices[0];

        float inv3 = 1.0f / 3.0f;

        for (int i = 1; i < count - 1; ++i)
        {
            // Triangle edges
            Vec2 e1 = Sub(vertices[i], r);
            Vec2 e2 = Sub(vertices[i + 1], r);

            float d = Cross(e1, e2);

            float triangleArea = 0.5f * d;
            area += triangleArea;

            // Area weighted centroid, r at origin
            center = MulAdd(center, triangleArea * inv3, Add(e1, e2));

            float ex1 = e1.X, ey1 = e1.Y;
            float ex2 = e2.X, ey2 = e2.Y;

            float intx2 = ex1 * ex1 + ex2 * ex1 + ex2 * ex2;
            float inty2 = ey1 * ey1 + ey2 * ey1 + ey2 * ey2;

            rotationalInertia += (0.25f * inv3 * d) * (intx2 + inty2);
        }

        MassData massData;

        // Total mass
        massData.Mass = density * area;

        // Center of mass, shift back from origin at r
        float invArea = 1.0f / area;
        center.X *= invArea;
        center.Y *= invArea;
        massData.Center = Add(r, center);

        // Inertia tensor relative to the local origin (point s).
        massData.RotationalInertia = density * rotationalInertia;

        // Shift to center of mass then to original body origin.
        massData.RotationalInertia += massData.Mass * (Dot(massData.Center, massData.Center) - Dot(center, center));

        return massData;
    }

    public static Aabb ComputeCircleAabb(in Circle shape, Xform xf)
    {
        Vec2 p = TransformPoint(xf, shape.Center);
        float r = shape.Radius;

        Aabb aabb = new(new Vec2(p.X - r, p.Y - r), new Vec2(p.X + r, p.Y + r));
        return aabb;
    }

    public static Aabb ComputeCapsuleAabb(in Capsule shape, Xform xf)
    {
        Vec2 v1 = TransformPoint(xf, shape.Center1);
        Vec2 v2 = TransformPoint(xf, shape.Center2);

        Vec2 r = new(shape.Radius, shape.Radius);
        Vec2 lower = Sub(Min(v1, v2), r);
        Vec2 upper = Add(Max(v1, v2), r);

        Aabb aabb = new(lower, upper);
        return aabb;
    }

    public static Aabb ComputePolygonAabb(in Polygon shape, Xform xf)
    {
        Vec2 lower = TransformPoint(xf, shape.Vertices[0]);
        Vec2 upper = lower;

        for (int i = 1; i < shape.Count; ++i)
        {
            Vec2 v = TransformPoint(xf, shape.Vertices[i]);
            lower = Min(lower, v);
            upper = Max(upper, v);
        }

        Vec2 r = new(shape.Radius, shape.Radius);
        lower = Sub(lower, r);
        upper = Add(upper, r);

        Aabb aabb = new(lower, upper);
        return aabb;
    }

    public static Aabb ComputeSegmentAabb(in Segment shape, Xform xf)
    {
        Vec2 v1 = TransformPoint(xf, shape.Point1);
        Vec2 v2 = TransformPoint(xf, shape.Point2);

        Vec2 lower = Min(v1, v2);
        Vec2 upper = Max(v1, v2);

        Aabb aabb = new(lower, upper);
        return aabb;
    }

    public static bool PointInCircle(Vec2 point, in Circle shape)
    {
        Vec2 center = shape.Center;
        return DistanceSquared(point, center) <= shape.Radius * shape.Radius;
    }

    public static bool PointInCapsule(Vec2 point, in Capsule shape)
    {
        float rr = shape.Radius * shape.Radius;
        Vec2 p1 = shape.Center1;
        Vec2 p2 = shape.Center2;

        Vec2 d = Sub(p2, p1);
        float dd = Dot(d, d);
        if (dd == 0.0f)
        {
            // Capsule is really a circle
            return DistanceSquared(point, p1) <= rr;
        }

        // Get closest point on capsule segment
        // c = p1 + t * d
        // dot(point - c, d) = 0
        // dot(point - p1 - t * d, d) = 0
        // t = dot(point - p1, d) / dot(d, d)
        float t = Dot(Sub(point, p1), d) / dd;
        t = ClampFloat(t, 0.0f, 1.0f);
        Vec2 c = MulAdd(p1, t, d);

        // Is query point within radius around closest point?
        return DistanceSquared(point, c) <= rr;
    }

    public static bool PointInPolygon(Vec2 point, in Polygon shape)
    {
        DistanceInput input = default;
        input.ProxyA = DistanceFunctions.MakeProxy(shape.Vertices, shape.Count, 0.0f);
        input.ProxyB = DistanceFunctions.MakeProxy1(point, 0.0f);
        input.TransformA = Xform.Identity;
        input.TransformB = Xform.Identity;
        input.UseRadii = false;

        SimplexCache cache = default;
        DistanceOutput output = DistanceFunctions.ShapeDistance(input, ref cache);

        return output.Distance <= shape.Radius;
    }

    // Precision Improvements for Ray / Sphere Intersection - Ray Tracing Gems 2019
    // http://www.codercorner.com/blog/?p=321
    public static CastOutput RayCastCircle(in RayCastInput input, in Circle shape)
    {
        Vec2 p = shape.Center;

        CastOutput output = default;

        // Shift ray so circle center is the origin
        Vec2 s = Sub(input.Origin, p);

        float r = shape.Radius;
        float rr = r * r;

        Vec2 d = GetLengthAndNormalize(out float length, input.Translation);
        if (length == 0.0f)
        {
            // zero length ray
            if (LengthSquared(s) < rr)
            {
                // initial overlap
                output.Point = input.Origin;
                output.Hit = true;
            }

            return output;
        }

        // Find closest point on ray to origin

        // solve: dot(s + t * d, d) = 0
        float t = -Dot(s, d);

        // c is the closest point on the line to the origin
        Vec2 c = MulAdd(s, t, d);

        float cc = Dot(c, c);

        if (cc > rr)
        {
            // closest point is outside the circle
            return output;
        }

        // Pythagoras
        float h = MathF.Sqrt(rr - cc);

        float fraction = t - h;

        if (fraction < 0.0f || input.MaxFraction * length < fraction)
        {
            // intersection is point outside the range of the ray segment
            if (LengthSquared(s) < rr)
            {
                // initial overlap
                output.Point = input.Origin;
                output.Hit = true;
            }

            return output;
        }

        // hit point relative to center
        Vec2 hitPoint = MulAdd(s, fraction, d);

        output.Fraction = fraction / length;
        output.Normal = Normalize(hitPoint);
        output.Point = MulAdd(p, shape.Radius, output.Normal);
        output.Hit = true;

        return output;
    }

    public static CastOutput RayCastCapsule(in RayCastInput input, in Capsule shape)
    {
        CastOutput output = default;

        Vec2 v1 = shape.Center1;
        Vec2 v2 = shape.Center2;

        Vec2 e = Sub(v2, v1);

        Vec2 a = GetLengthAndNormalize(out float capsuleLength, e);

        if (capsuleLength < Constants.FltEpsilon)
        {
            // Capsule is really a circle
            Circle circle = new() { Center = v1, Radius = shape.Radius };
            return RayCastCircle(input, circle);
        }

        Vec2 p1 = input.Origin;
        Vec2 d = input.Translation;

        // Ray from capsule start to ray start
        Vec2 q = Sub(p1, v1);
        float qa = Dot(q, a);

        // Vector to ray start that is perpendicular to capsule axis
        Vec2 qp = MulAdd(q, -qa, a);

        float radius = shape.Radius;

        // Does the ray start within the infinite length capsule?
        if (Dot(qp, qp) < radius * radius)
        {
            if (qa < 0.0f)
            {
                // start point behind capsule segment
                Circle circle = new() { Center = v1, Radius = shape.Radius };
                return RayCastCircle(input, circle);
            }

            if (qa > capsuleLength)
            {
                // start point ahead of capsule segment
                Circle circle = new() { Center = v2, Radius = shape.Radius };
                return RayCastCircle(input, circle);
            }

            // ray starts inside capsule -> no hit
            output.Point = input.Origin;
            output.Hit = true;
            return output;
        }

        // Perpendicular to capsule axis, pointing right
        Vec2 n = new(a.Y, -a.X);

        Vec2 u = GetLengthAndNormalize(out float rayLength, d);

        // Intersect ray with infinite length capsule
        // v1 + radius * n + s1 * a = p1 + s2 * u
        // v1 - radius * n + s1 * a = p1 + s2 * u

        // s1 * a - s2 * u = b
        // b = q - radius * ap
        // or
        // b = q + radius * ap

        // Cramer's rule [a -u]
        float den = -a.X * u.Y + u.X * a.Y;
        if (-Constants.FltEpsilon < den && den < Constants.FltEpsilon)
        {
            // Ray is parallel to capsule and outside infinite length capsule
            return output;
        }

        Vec2 b1 = MulSub(q, radius, n);
        Vec2 b2 = MulAdd(q, radius, n);

        float invDen = 1.0f / den;

        // Cramer's rule [a b1]
        float s21 = (a.X * b1.Y - b1.X * a.Y) * invDen;

        // Cramer's rule [a b2]
        float s22 = (a.X * b2.Y - b2.X * a.Y) * invDen;

        float s2;
        Vec2 b;
        if (s21 < s22)
        {
            s2 = s21;
            b = b1;
        }
        else
        {
            s2 = s22;
            b = b2;
            n = Neg(n);
        }

        if (s2 < 0.0f || input.MaxFraction * rayLength < s2)
        {
            return output;
        }

        // Cramer's rule [b -u]
        float s1 = (-b.X * u.Y + u.X * b.Y) * invDen;

        if (s1 < 0.0f)
        {
            // ray passes behind capsule segment
            Circle circle = new() { Center = v1, Radius = shape.Radius };
            return RayCastCircle(input, circle);
        }
        else if (capsuleLength < s1)
        {
            // ray passes ahead of capsule segment
            Circle circle = new() { Center = v2, Radius = shape.Radius };
            return RayCastCircle(input, circle);
        }
        else
        {
            // ray hits capsule side
            output.Fraction = s2 / rayLength;
            output.Point = Add(Lerp(v1, v2, s1 / capsuleLength), MulSV(shape.Radius, n));
            output.Normal = n;
            output.Hit = true;
            return output;
        }
    }

    /// <summary>Ray vs line segment; optionally one-sided with hits from the left side treated as a miss.</summary>
    public static CastOutput RayCastSegment(in RayCastInput input, in Segment shape, bool oneSided)
    {
        if (oneSided)
        {
            // Skip left-side collision
            float offset = Cross(Sub(input.Origin, shape.Point1), Sub(shape.Point2, shape.Point1));
            if (offset < 0.0f)
            {
                CastOutput miss = default;
                return miss;
            }
        }

        // Put the ray into the edge's frame of reference.
        Vec2 p1 = input.Origin;
        Vec2 d = input.Translation;

        Vec2 v1 = shape.Point1;
        Vec2 v2 = shape.Point2;
        Vec2 e = Sub(v2, v1);

        CastOutput output = default;

        Vec2 eUnit = GetLengthAndNormalize(out float length, e);
        if (length == 0.0f)
        {
            return output;
        }

        // Normal points to the right, looking from v1 towards v2
        Vec2 normal = RightPerp(eUnit);

        // Intersect ray with infinite segment using normal
        // Similar to intersecting a ray with an infinite plane
        // p = p1 + t * d
        // dot(normal, p - v1) = 0
        // dot(normal, p1 - v1) + t * dot(normal, d) = 0
        float numerator = Dot(normal, Sub(v1, p1));
        float denominator = Dot(normal, d);

        if (denominator == 0.0f)
        {
            // parallel
            return output;
        }

        float t = numerator / denominator;
        if (t < 0.0f || input.MaxFraction < t)
        {
            // out of ray range
            return output;
        }

        // Intersection point on infinite segment
        Vec2 p = MulAdd(p1, t, d);

        // Compute position of p along segment
        // p = v1 + s * e
        // s = dot(p - v1, e) / dot(e, e)

        float s = Dot(Sub(p, v1), eUnit);
        if (s < 0.0f || length < s)
        {
            // out of segment range
            return output;
        }

        if (numerator > 0.0f)
        {
            normal = Neg(normal);
        }

        output.Fraction = t;
        output.Point = p;
        output.Normal = normal;
        output.Hit = true;

        return output;
    }

    public static CastOutput RayCastPolygon(in RayCastInput input, in Polygon shape)
    {
        if (shape.Radius == 0.0f)
        {
            // Shift all math to first vertex since the polygon may be far
            // from the origin.
            Vec2 baseVertex = shape.Vertices[0];

            Vec2 p1 = Sub(input.Origin, baseVertex);
            Vec2 d = input.Translation;

            float lower = 0.0f, upper = input.MaxFraction;

            int index = -1;

            CastOutput output = default;

            for (int i = 0; i < shape.Count; ++i)
            {
                // p = p1 + a * d
                // dot(normal, p - v) = 0
                // dot(normal, p1 - v) + a * dot(normal, d) = 0
                Vec2 vertex = Sub(shape.Vertices[i], baseVertex);
                float numerator = Dot(shape.Normals[i], Sub(vertex, p1));
                float denominator = Dot(shape.Normals[i], d);

                if (denominator == 0.0f)
                {
                    if (numerator < 0.0f)
                    {
                        return output;
                    }
                }
                else
                {
                    // Note: we want this predicate without division:
                    // lower < numerator / denominator, where denominator < 0
                    // Since denominator < 0, we have to flip the inequality:
                    // lower < numerator / denominator <==> denominator * lower > numerator.
                    if (denominator < 0.0f && numerator < lower * denominator)
                    {
                        // Increase lower.
                        // The segment enters this half-space.
                        lower = numerator / denominator;
                        index = i;
                    }
                    else if (denominator > 0.0f && numerator < upper * denominator)
                    {
                        // Decrease upper.
                        // The segment exits this half-space.
                        upper = numerator / denominator;
                    }
                }

                if (upper < lower)
                {
                    // Ray misses
                    return output;
                }
            }

            if (index >= 0)
            {
                output.Fraction = lower;
                output.Normal = shape.Normals[index];
                output.Point = MulAdd(input.Origin, lower, d);
                output.Hit = true;
            }
            else
            {
                // initial overlap
                output.Point = input.Origin;
                output.Hit = true;
            }

            return output;
        }

        ShapeCastPairInput castInput = default;
        castInput.ProxyA = DistanceFunctions.MakeProxy(shape.Vertices, shape.Count, shape.Radius);
        castInput.ProxyB = DistanceFunctions.MakeProxy1(input.Origin, 0.0f);
        castInput.TransformA = Xform.Identity;
        castInput.TransformB = Xform.Identity;
        castInput.TranslationB = input.Translation;
        castInput.MaxFraction = input.MaxFraction;
        castInput.CanEncroach = false;
        return DistanceFunctions.ShapeCast(castInput);
    }

    private static ShapeCastPairInput MakePairInput(in ShapeProxy proxyA, in ShapeCastInput input)
    {
        ShapeCastPairInput pairInput = default;
        pairInput.ProxyA = proxyA;
        pairInput.ProxyB = input.Proxy;
        pairInput.TransformA = Xform.Identity;
        pairInput.TransformB = Xform.Identity;
        pairInput.TranslationB = input.Translation;
        pairInput.MaxFraction = input.MaxFraction;
        pairInput.CanEncroach = input.CanEncroach;
        return pairInput;
    }

    public static CastOutput ShapeCastCircle(in ShapeCastInput input, in Circle shape)
    {
        ShapeCastPairInput pairInput = MakePairInput(DistanceFunctions.MakeProxy1(shape.Center, shape.Radius), input);
        return DistanceFunctions.ShapeCast(pairInput);
    }

    public static CastOutput ShapeCastCapsule(in ShapeCastInput input, in Capsule shape)
    {
        ShapeCastPairInput pairInput = MakePairInput(DistanceFunctions.MakeProxy2(shape.Center1, shape.Center2, shape.Radius), input);
        return DistanceFunctions.ShapeCast(pairInput);
    }

    public static CastOutput ShapeCastSegment(in ShapeCastInput input, in Segment shape)
    {
        ShapeCastPairInput pairInput = MakePairInput(DistanceFunctions.MakeProxy2(shape.Point1, shape.Point2, 0.0f), input);
        return DistanceFunctions.ShapeCast(pairInput);
    }

    public static CastOutput ShapeCastPolygon(in ShapeCastInput input, in Polygon shape)
    {
        ShapeCastPairInput pairInput = MakePairInput(DistanceFunctions.MakeProxy(shape.Vertices, shape.Count, shape.Radius), input);
        return DistanceFunctions.ShapeCast(pairInput);
    }

    // ---- character mover ----

    private static PlaneResult MoverResult(in DistanceInput distanceInput, float totalRadius)
    {
        SimplexCache cache = default;
        DistanceOutput distanceOutput = DistanceFunctions.ShapeDistance(distanceInput, ref cache);

        if (distanceOutput.Distance <= totalRadius)
        {
            Plane plane = new() { Normal = distanceOutput.Normal, Offset = totalRadius - distanceOutput.Distance };
            return new PlaneResult { Plane = plane, Point = distanceOutput.PointA, Hit = true };
        }

        return default;
    }

    public static PlaneResult CollideMoverAndCircle(in Circle shape, in Capsule mover)
    {
        DistanceInput distanceInput = default;
        distanceInput.ProxyA = DistanceFunctions.MakeProxy1(shape.Center, 0.0f);
        distanceInput.ProxyB = DistanceFunctions.MakeProxy2(mover.Center1, mover.Center2, mover.Radius);
        distanceInput.TransformA = Xform.Identity;
        distanceInput.TransformB = Xform.Identity;
        distanceInput.UseRadii = false;

        float totalRadius = mover.Radius + shape.Radius;
        return MoverResult(distanceInput, totalRadius);
    }

    public static PlaneResult CollideMoverAndCapsule(in Capsule shape, in Capsule mover)
    {
        DistanceInput distanceInput = default;
        distanceInput.ProxyA = DistanceFunctions.MakeProxy2(shape.Center1, shape.Center2, 0.0f);
        distanceInput.ProxyB = DistanceFunctions.MakeProxy2(mover.Center1, mover.Center2, mover.Radius);
        distanceInput.TransformA = Xform.Identity;
        distanceInput.TransformB = Xform.Identity;
        distanceInput.UseRadii = false;

        float totalRadius = mover.Radius + shape.Radius;
        return MoverResult(distanceInput, totalRadius);
    }

    public static PlaneResult CollideMoverAndPolygon(in Polygon shape, in Capsule mover)
    {
        DistanceInput distanceInput = default;
        distanceInput.ProxyA = DistanceFunctions.MakeProxy(shape.Vertices, shape.Count, shape.Radius);
        distanceInput.ProxyB = DistanceFunctions.MakeProxy2(mover.Center1, mover.Center2, mover.Radius);
        distanceInput.TransformA = Xform.Identity;
        distanceInput.TransformB = Xform.Identity;
        distanceInput.UseRadii = false;

        float totalRadius = mover.Radius + shape.Radius;
        return MoverResult(distanceInput, totalRadius);
    }

    public static PlaneResult CollideMoverAndSegment(in Segment shape, in Capsule mover)
    {
        DistanceInput distanceInput = default;
        distanceInput.ProxyA = DistanceFunctions.MakeProxy2(shape.Point1, shape.Point2, 0.0f);
        distanceInput.ProxyB = DistanceFunctions.MakeProxy2(mover.Center1, mover.Center2, mover.Radius);
        distanceInput.TransformA = Xform.Identity;
        distanceInput.TransformB = Xform.Identity;
        distanceInput.UseRadii = false;

        float totalRadius = mover.Radius;
        return MoverResult(distanceInput, totalRadius);
    }

    // ---- aabb.c ----

    /// <summary>Ray cast an AABB, from Real-time Collision Detection p179 (b2AABB_RayCast). Radius is not handled.</summary>
    public static CastOutput AabbRayCast(Aabb a, Vec2 p1, Vec2 p2)
    {
        CastOutput output = default;

        float tmin = -Constants.FltMax;
        float tmax = Constants.FltMax;

        Vec2 p = p1;
        Vec2 d = Sub(p2, p1);
        Vec2 absD = Abs(d);

        Vec2 normal = Vec2.Zero;

        // x-coordinate
        if (absD.X < Constants.FltEpsilon)
        {
            // parallel
            if (p.X < a.LowerBound.X || a.UpperBound.X < p.X)
            {
                return output;
            }
        }
        else
        {
            float invD = 1.0f / d.X;
            float t1 = (a.LowerBound.X - p.X) * invD;
            float t2 = (a.UpperBound.X - p.X) * invD;

            // Sign of the normal vector.
            float s = -1.0f;

            if (t1 > t2)
            {
                float tmp = t1;
                t1 = t2;
                t2 = tmp;
                s = 1.0f;
            }

            // Push the min up
            if (t1 > tmin)
            {
                normal.Y = 0.0f;
                normal.X = s;
                tmin = t1;
            }

            // Pull the max down
            tmax = MinFloat(tmax, t2);

            if (tmin > tmax)
            {
                return output;
            }
        }

        // y-coordinate
        if (absD.Y < Constants.FltEpsilon)
        {
            // parallel
            if (p.Y < a.LowerBound.Y || a.UpperBound.Y < p.Y)
            {
                return output;
            }
        }
        else
        {
            float invD = 1.0f / d.Y;
            float t1 = (a.LowerBound.Y - p.Y) * invD;
            float t2 = (a.UpperBound.Y - p.Y) * invD;

            // Sign of the normal vector.
            float s = -1.0f;

            if (t1 > t2)
            {
                float tmp = t1;
                t1 = t2;
                t2 = tmp;
                s = 1.0f;
            }

            // Push the min up
            if (t1 > tmin)
            {
                normal.X = 0.0f;
                normal.Y = s;
                tmin = t1;
            }

            // Pull the max down
            tmax = MinFloat(tmax, t2);

            if (tmin > tmax)
            {
                return output;
            }
        }

        // Does the ray start inside the box?
        // Does the ray intersect beyond the max fraction?
        if (tmin < 0.0f || 1.0f < tmin)
        {
            return output;
        }

        // Intersection.
        output.Fraction = tmin;
        output.Normal = normal;
        output.Point = Lerp(p1, p2, tmin);
        output.Hit = true;
        return output;
    }
}
