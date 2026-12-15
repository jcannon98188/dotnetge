// Derived from Box2D v3.1.1 (https://github.com/erincatto/box2d), Copyright (c) 2023 Erin Catto, MIT licence (see Box2D-LICENSE.txt).
// Port of include/box2d/math_functions.h, src/math_functions.c, src/aabb.h, src/aabb.c and the constants of src/constants.h / src/core.h.
// Float expression order is kept exactly as in C; nothing here may be fused (no FMA) and nothing is widened to double.

using System;
using System.Runtime.CompilerServices;

namespace DotNetGE.Physics2D;

/// <summary>The constants of Box2D's constants.h, core.h and types.h that the collision layer uses (length units per meter fixed at 1).</summary>
internal static class Constants
{
    public const float Pi = 3.14159265359f;
    public const float FltEpsilon = 1.1920928955078125e-07f;
    public const float FltMax = 3.40282347e+38f;
    public const int MaxPolygonVertices = 8;
    public const float Huge = 100000.0f;
    public const float LinearSlop = 0.005f;
    public const float MaxRotation = 0.25f * Pi;
    public const float SpeculativeDistance = 4.0f * LinearSlop;
    public const float AabbMargin = 0.05f;
    public const float TimeToSleep = 0.5f;
    public const ulong DefaultCategoryBits = 1;
    public const ulong DefaultMaskBits = ulong.MaxValue;
    public const int NullIndex = -1;
}

/// <summary>Box2D's inline math (b2Dot, b2Cross, b2Rot functions ...). Names drop the b2 prefix; the scalar helpers keep the Float/Int suffix.</summary>
internal static class MathFunctions
{
    // ---- validity ----

    public static bool IsValidFloat(float a)
    {
        if (float.IsNaN(a))
        {
            return false;
        }

        if (float.IsInfinity(a))
        {
            return false;
        }

        return true;
    }

    public static bool IsValidVec2(Vec2 v)
    {
        if (float.IsNaN(v.X) || float.IsNaN(v.Y))
        {
            return false;
        }

        if (float.IsInfinity(v.X) || float.IsInfinity(v.Y))
        {
            return false;
        }

        return true;
    }

    public static bool IsValidRotation(Rot q)
    {
        if (float.IsNaN(q.S) || float.IsNaN(q.C))
        {
            return false;
        }

        if (float.IsInfinity(q.S) || float.IsInfinity(q.C))
        {
            return false;
        }

        return IsNormalizedRot(q);
    }

    public static bool IsValidPlane(Plane a)
    {
        return IsValidVec2(a.Normal) && IsNormalized(a.Normal) && IsValidFloat(a.Offset);
    }

    public static bool IsValidAabb(Aabb a)
    {
        Vec2 d = Sub(a.UpperBound, a.LowerBound);
        bool valid = d.X >= 0.0f && d.Y >= 0.0f;
        valid = valid && IsValidVec2(a.LowerBound) && IsValidVec2(a.UpperBound);
        return valid;
    }

    // ---- scalar helpers ----

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int MinInt(int a, int b) => a < b ? a : b;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int MaxInt(int a, int b) => a > b ? a : b;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int AbsInt(int a) => a < 0 ? -a : a;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int ClampInt(int a, int lower, int upper) => a < lower ? lower : (a > upper ? upper : a);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float MinFloat(float a, float b) => a < b ? a : b;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float MaxFloat(float a, float b) => a > b ? a : b;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float AbsFloat(float a) => a < 0 ? -a : a;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float ClampFloat(float a, float lower, float upper) => a < lower ? lower : (a > upper ? upper : a);

    // ---- approximations (math_functions.c) ----

    /// <summary>Approximate arctangent in [-pi, pi] (b2Atan2); hand coded for cross-platform determinism.</summary>
    public static float Atan2(float y, float x)
    {
        // Added check for (0,0) to match atan2f and avoid NaN
        if (x == 0.0f && y == 0.0f)
        {
            return 0.0f;
        }

        float ax = AbsFloat(x);
        float ay = AbsFloat(y);
        float mx = MaxFloat(ay, ax);
        float mn = MinFloat(ay, ax);
        float a = mn / mx;

        // Minimax polynomial approximation to atan(a) on [0,1]
        float s = a * a;
        float c = s * a;
        float q = s * s;
        float r = 0.024840285f * q + 0.18681418f;
        float t = -0.094097948f * q - 0.33213072f;
        r = r * s + t;
        r = r * c + a;

        // Map to full circle
        if (ay > ax)
        {
            r = 1.57079637f - r;
        }

        if (x < 0)
        {
            r = 3.14159274f - r;
        }

        if (y < 0)
        {
            r = -r;
        }

        return r;
    }

    /// <summary>Approximate cosine and sine (b2ComputeCosSin), Bhaskara I's formula, for determinism.</summary>
    public static CosSin ComputeCosSin(float radians)
    {
        float x = UnwindAngle(radians);
        float pi2 = Constants.Pi * Constants.Pi;

        // cosine needs angle in [-pi/2, pi/2]
        float c;
        if (x < -0.5f * Constants.Pi)
        {
            float y = x + Constants.Pi;
            float y2 = y * y;
            c = -(pi2 - 4.0f * y2) / (pi2 + y2);
        }
        else if (x > 0.5f * Constants.Pi)
        {
            float y = x - Constants.Pi;
            float y2 = y * y;
            c = -(pi2 - 4.0f * y2) / (pi2 + y2);
        }
        else
        {
            float y2 = x * x;
            c = (pi2 - 4.0f * y2) / (pi2 + y2);
        }

        // sine needs angle in [0, pi]
        float s;
        if (x < 0.0f)
        {
            float y = x + Constants.Pi;
            s = -16.0f * y * (Constants.Pi - y) / (5.0f * pi2 - 4.0f * y * (Constants.Pi - y));
        }
        else
        {
            s = 16.0f * x * (Constants.Pi - x) / (5.0f * pi2 - 4.0f * x * (Constants.Pi - x));
        }

        float mag = MathF.Sqrt(s * s + c * c);
        float invMag = mag > 0.0 ? 1.0f / mag : 0.0f;
        CosSin cs = new() { Cosine = c * invMag, Sine = s * invMag };
        return cs;
    }

    public static Rot ComputeRotationBetweenUnitVectors(Vec2 v1, Vec2 v2)
    {
        Rot rot;
        rot.C = Dot(v1, v2);
        rot.S = Cross(v1, v2);
        return NormalizeRot(rot);
    }

    // ---- vectors ----

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float Dot(Vec2 a, Vec2 b) => a.X * b.X + a.Y * b.Y;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float Cross(Vec2 a, Vec2 b) => a.X * b.Y - a.Y * b.X;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Vec2 CrossVS(Vec2 v, float s) => new(s * v.Y, -s * v.X);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Vec2 CrossSV(float s, Vec2 v) => new(-s * v.Y, s * v.X);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Vec2 LeftPerp(Vec2 v) => new(-v.Y, v.X);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Vec2 RightPerp(Vec2 v) => new(v.Y, -v.X);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Vec2 Add(Vec2 a, Vec2 b) => new(a.X + b.X, a.Y + b.Y);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Vec2 Sub(Vec2 a, Vec2 b) => new(a.X - b.X, a.Y - b.Y);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Vec2 Neg(Vec2 a) => new(-a.X, -a.Y);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Vec2 Lerp(Vec2 a, Vec2 b, float t) => new((1.0f - t) * a.X + t * b.X, (1.0f - t) * a.Y + t * b.Y);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Vec2 Mul(Vec2 a, Vec2 b) => new(a.X * b.X, a.Y * b.Y);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Vec2 MulSV(float s, Vec2 v) => new(s * v.X, s * v.Y);

    /// <summary>a + s * b</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Vec2 MulAdd(Vec2 a, float s, Vec2 b) => new(a.X + s * b.X, a.Y + s * b.Y);

    /// <summary>a - s * b</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Vec2 MulSub(Vec2 a, float s, Vec2 b) => new(a.X - s * b.X, a.Y - s * b.Y);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Vec2 Abs(Vec2 a) => new(AbsFloat(a.X), AbsFloat(a.Y));

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Vec2 Min(Vec2 a, Vec2 b) => new(MinFloat(a.X, b.X), MinFloat(a.Y, b.Y));

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Vec2 Max(Vec2 a, Vec2 b) => new(MaxFloat(a.X, b.X), MaxFloat(a.Y, b.Y));

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Vec2 Clamp(Vec2 v, Vec2 a, Vec2 b) => new(ClampFloat(v.X, a.X, b.X), ClampFloat(v.Y, a.Y, b.Y));

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float Length(Vec2 v) => MathF.Sqrt(v.X * v.X + v.Y * v.Y);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float Distance(Vec2 a, Vec2 b)
    {
        float dx = b.X - a.X;
        float dy = b.Y - a.Y;
        return MathF.Sqrt(dx * dx + dy * dy);
    }

    /// <summary>Unit vector, or the zero vector when the length is below FLT_EPSILON.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Vec2 Normalize(Vec2 v)
    {
        float length = MathF.Sqrt(v.X * v.X + v.Y * v.Y);
        if (length < Constants.FltEpsilon)
        {
            return new Vec2(0.0f, 0.0f);
        }

        float invLength = 1.0f / length;
        Vec2 n = new(invLength * v.X, invLength * v.Y);
        return n;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool IsNormalized(Vec2 a)
    {
        float aa = Dot(a, a);
        return AbsFloat(1.0f - aa) < 100.0f * Constants.FltEpsilon;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Vec2 GetLengthAndNormalize(out float length, Vec2 v)
    {
        length = MathF.Sqrt(v.X * v.X + v.Y * v.Y);
        if (length < Constants.FltEpsilon)
        {
            return new Vec2(0.0f, 0.0f);
        }

        float invLength = 1.0f / length;
        Vec2 n = new(invLength * v.X, invLength * v.Y);
        return n;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float LengthSquared(Vec2 v) => v.X * v.X + v.Y * v.Y;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float DistanceSquared(Vec2 a, Vec2 b)
    {
        Vec2 c = new(b.X - a.X, b.Y - a.Y);
        return c.X * c.X + c.Y * c.Y;
    }

    // ---- rotations ----

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Rot NormalizeRot(Rot q)
    {
        float mag = MathF.Sqrt(q.S * q.S + q.C * q.C);
        float invMag = mag > 0.0 ? 1.0f / mag : 0.0f;
        Rot qn = new(q.C * invMag, q.S * invMag);
        return qn;
    }

    /// <summary>Integrate rotation from an angular displacement in radians.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Rot IntegrateRotation(Rot q1, float deltaAngle)
    {
        Rot q2 = new(q1.C - deltaAngle * q1.S, q1.S + deltaAngle * q1.C);
        float mag = MathF.Sqrt(q2.S * q2.S + q2.C * q2.C);
        float invMag = mag > 0.0 ? 1.0f / mag : 0.0f;
        Rot qn = new(q2.C * invMag, q2.S * invMag);
        return qn;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Rot MakeRot(float radians)
    {
        CosSin cs = ComputeCosSin(radians);
        return new Rot(cs.Cosine, cs.Sine);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool IsNormalizedRot(Rot q)
    {
        float qq = q.S * q.S + q.C * q.C;
        return 1.0f - 0.0006f < qq && qq < 1.0f + 0.0006f;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Rot NLerp(Rot q1, Rot q2, float t)
    {
        float omt = 1.0f - t;
        Rot q = new(omt * q1.C + t * q2.C, omt * q1.S + t * q2.S);

        float mag = MathF.Sqrt(q.S * q.S + q.C * q.C);
        float invMag = mag > 0.0 ? 1.0f / mag : 0.0f;
        Rot qn = new(q.C * invMag, q.S * invMag);
        return qn;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float ComputeAngularVelocity(Rot q1, Rot q2, float invH)
    {
        float omega = invH * (q2.S * q1.C - q2.C * q1.S);
        return omega;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float RotGetAngle(Rot q) => Atan2(q.S, q.C);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Vec2 RotGetXAxis(Rot q) => new(q.C, q.S);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Vec2 RotGetYAxis(Rot q) => new(-q.S, q.C);

    /// <summary>q * r</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Rot MulRot(Rot q, Rot r)
    {
        Rot qr;
        qr.S = q.S * r.C + q.C * r.S;
        qr.C = q.C * r.C - q.S * r.S;
        return qr;
    }

    /// <summary>qT * r</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Rot InvMulRot(Rot q, Rot r)
    {
        Rot qr;
        qr.S = q.C * r.S - q.S * r.C;
        qr.C = q.C * r.C + q.S * r.S;
        return qr;
    }

    /// <summary>Relative angle between b and a (rot_b * inv(rot_a)).</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float RelativeAngle(Rot b, Rot a)
    {
        float s = b.S * a.C - b.C * a.S;
        float c = b.C * a.C + b.S * a.S;
        return Atan2(s, c);
    }

    /// <summary>Convert any angle into the range [-pi, pi] (remainderf).</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float UnwindAngle(float radians)
    {
        return float.Ieee754Remainder(radians, 2.0f * Constants.Pi);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Vec2 RotateVector(Rot q, Vec2 v) => new(q.C * v.X - q.S * v.Y, q.S * v.X + q.C * v.Y);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Vec2 InvRotateVector(Rot q, Vec2 v) => new(q.C * v.X + q.S * v.Y, -q.S * v.X + q.C * v.Y);

    // ---- transforms ----

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Vec2 TransformPoint(Xform t, Vec2 p)
    {
        float x = (t.Q.C * p.X - t.Q.S * p.Y) + t.P.X;
        float y = (t.Q.S * p.X + t.Q.C * p.Y) + t.P.Y;
        return new Vec2(x, y);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Vec2 InvTransformPoint(Xform t, Vec2 p)
    {
        float vx = p.X - t.P.X;
        float vy = p.Y - t.P.Y;
        return new Vec2(t.Q.C * vx + t.Q.S * vy, -t.Q.S * vx + t.Q.C * vy);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Xform MulTransforms(Xform a, Xform b)
    {
        Xform c;
        c.Q = MulRot(a.Q, b.Q);
        c.P = Add(RotateVector(a.Q, b.P), a.P);
        return c;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Xform InvMulTransforms(Xform a, Xform b)
    {
        Xform c;
        c.Q = InvMulRot(a.Q, b.Q);
        c.P = InvRotateVector(a.Q, Sub(b.P, a.P));
        return c;
    }

    // ---- matrices ----

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Vec2 MulMV(Mat22 a, Vec2 v)
    {
        Vec2 u = new(a.Cx.X * v.X + a.Cy.X * v.Y, a.Cx.Y * v.X + a.Cy.Y * v.Y);
        return u;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Mat22 GetInverse22(Mat22 m)
    {
        float a = m.Cx.X, b = m.Cy.X, c = m.Cx.Y, d = m.Cy.Y;
        float det = a * d - b * c;
        if (det != 0.0f)
        {
            det = 1.0f / det;
        }

        Mat22 r;
        r.Cx = new Vec2(det * d, -det * c);
        r.Cy = new Vec2(-det * b, det * a);
        return r;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Vec2 Solve22(Mat22 m, Vec2 b)
    {
        float a11 = m.Cx.X, a12 = m.Cy.X, a21 = m.Cx.Y, a22 = m.Cy.Y;
        float det = a11 * a22 - a12 * a21;
        if (det != 0.0f)
        {
            det = 1.0f / det;
        }

        Vec2 x = new(det * (a22 * b.X - a12 * b.Y), det * (a11 * b.Y - a21 * b.X));
        return x;
    }

    // ---- bounding boxes ----

    /// <summary>Does a fully contain b.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool AabbContains(Aabb a, Aabb b)
    {
        bool s = true;
        s = s && a.LowerBound.X <= b.LowerBound.X;
        s = s && a.LowerBound.Y <= b.LowerBound.Y;
        s = s && b.UpperBound.X <= a.UpperBound.X;
        s = s && b.UpperBound.Y <= a.UpperBound.Y;
        return s;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Vec2 AabbCenter(Aabb a) => new(0.5f * (a.LowerBound.X + a.UpperBound.X), 0.5f * (a.LowerBound.Y + a.UpperBound.Y));

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Vec2 AabbExtents(Aabb a) => new(0.5f * (a.UpperBound.X - a.LowerBound.X), 0.5f * (a.UpperBound.Y - a.LowerBound.Y));

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Aabb AabbUnion(Aabb a, Aabb b)
    {
        Aabb c;
        c.LowerBound.X = MinFloat(a.LowerBound.X, b.LowerBound.X);
        c.LowerBound.Y = MinFloat(a.LowerBound.Y, b.LowerBound.Y);
        c.UpperBound.X = MaxFloat(a.UpperBound.X, b.UpperBound.X);
        c.UpperBound.Y = MaxFloat(a.UpperBound.Y, b.UpperBound.Y);
        return c;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool AabbOverlaps(Aabb a, Aabb b)
    {
        return !(b.LowerBound.X > a.UpperBound.X || b.LowerBound.Y > a.UpperBound.Y || a.LowerBound.X > b.UpperBound.X ||
                 a.LowerBound.Y > b.UpperBound.Y);
    }

    /// <summary>Bounding box of a set of circles (b2MakeAABB).</summary>
    public static Aabb MakeAabb(ReadOnlySpan<Vec2> points, int count, float radius)
    {
        Aabb a = new(points[0], points[0]);
        for (int i = 1; i < count; ++i)
        {
            a.LowerBound = Min(a.LowerBound, points[i]);
            a.UpperBound = Max(a.UpperBound, points[i]);
        }

        Vec2 r = new(radius, radius);
        a.LowerBound = Sub(a.LowerBound, r);
        a.UpperBound = Add(a.UpperBound, r);

        return a;
    }

    /// <summary>The perimeter of an AABB (b2Perimeter).</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float Perimeter(Aabb a)
    {
        float wx = a.UpperBound.X - a.LowerBound.X;
        float wy = a.UpperBound.Y - a.LowerBound.Y;
        return 2.0f * (wx + wy);
    }

    /// <summary>Enlarge a to contain b; true if the AABB grew (b2EnlargeAABB).</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool EnlargeAabb(ref Aabb a, Aabb b)
    {
        bool changed = false;
        if (b.LowerBound.X < a.LowerBound.X)
        {
            a.LowerBound.X = b.LowerBound.X;
            changed = true;
        }

        if (b.LowerBound.Y < a.LowerBound.Y)
        {
            a.LowerBound.Y = b.LowerBound.Y;
            changed = true;
        }

        if (a.UpperBound.X < b.UpperBound.X)
        {
            a.UpperBound.X = b.UpperBound.X;
            changed = true;
        }

        if (a.UpperBound.Y < b.UpperBound.Y)
        {
            a.UpperBound.Y = b.UpperBound.Y;
            changed = true;
        }

        return changed;
    }

    /// <summary>Signed separation of a point from a plane.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float PlaneSeparation(Plane plane, Vec2 point) => Dot(plane.Normal, point) - plane.Offset;

    /// <summary>One-dimensional mass-spring-damper simulation (b2SpringDamper).</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float SpringDamper(float hertz, float dampingRatio, float position, float velocity, float timeStep)
    {
        float omega = 2.0f * Constants.Pi * hertz;
        float omegaH = omega * timeStep;
        return (velocity - omega * omegaH * position) / (1.0f + 2.0f * dampingRatio * omegaH + omegaH * omegaH);
    }
}
