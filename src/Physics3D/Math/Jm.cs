using System;
using System.Numerics;
using System.Runtime.CompilerServices;

namespace DotNetGE.Physics3D;

/// <summary>
/// The scalar math of the 3D engine (ADR 0019). Every reduction is written out with a fixed operation order and no fused multiply-add, so the same inputs give the same
/// bits on every CPU the engine runs on: <c>Vector3.Dot</c> and friends are not used because their summation order is up to the platform. Sine and cosine are evaluated in
/// double precision from a fixed series, never through the C runtime, whose results differ between platforms.
/// </summary>
internal static class Jm
{
    public const float Pi = 3.14159265358979323846f;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float Dot(Vector3 a, Vector3 b) => (a.X * b.X) + (a.Y * b.Y) + (a.Z * b.Z);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Vector3 Cross(Vector3 a, Vector3 b) => new((a.Y * b.Z) - (a.Z * b.Y), (a.Z * b.X) - (a.X * b.Z), (a.X * b.Y) - (a.Y * b.X));

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float LengthSq(Vector3 a) => Dot(a, a);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float Length(Vector3 a) => MathF.Sqrt(Dot(a, a));

    /// <summary>The unit vector of <paramref name="a"/>; the zero vector stays zero.</summary>
    public static Vector3 Normalize(Vector3 a)
    {
        var l = Length(a);
        return l > 0f ? a / l : Vector3.Zero;
    }

    /// <summary>A unit vector perpendicular to the unit vector <paramref name="v"/>, chosen deterministically.</summary>
    public static Vector3 Perpendicular(Vector3 v)
    {
        var p = MathF.Abs(v.X) > MathF.Abs(v.Y)
            ? new Vector3(v.Z, 0f, -v.X) / MathF.Sqrt((v.X * v.X) + (v.Z * v.Z))
            : new Vector3(0f, v.Z, -v.Y) / MathF.Sqrt((v.Y * v.Y) + (v.Z * v.Z));
        return p;
    }

    public static Vector3 Min(Vector3 a, Vector3 b) => new(a.X < b.X ? a.X : b.X, a.Y < b.Y ? a.Y : b.Y, a.Z < b.Z ? a.Z : b.Z);

    public static Vector3 Max(Vector3 a, Vector3 b) => new(a.X > b.X ? a.X : b.X, a.Y > b.Y ? a.Y : b.Y, a.Z > b.Z ? a.Z : b.Z);

    public static Vector3 Abs(Vector3 a) => new(MathF.Abs(a.X), MathF.Abs(a.Y), MathF.Abs(a.Z));

    public static Vector3 Mul(Vector3 a, Vector3 b) => new(a.X * b.X, a.Y * b.Y, a.Z * b.Z);

    public static float Square(float x) => x * x;

    public static float Clamp(float x, float lo, float hi) => x < lo ? lo : (x > hi ? hi : x);

    /// <summary>Sine and cosine of <paramref name="angle"/> from a double precision series with a fixed number of terms.</summary>
    public static void SinCos(float angle, out float sin, out float cos)
    {
        const double HalfPi = 1.5707963267948966;
        double x = angle;
        var n = Math.Round(x / HalfPi);
        x -= n * HalfPi;
        var x2 = x * x;
        var s = x;
        var c = 1.0;
        var ts = x;
        var tc = 1.0;
        for (var k = 1; k <= 9; k++)
        {
            tc *= -x2 / ((2 * k - 1) * (2 * k));
            ts *= -x2 / ((2 * k) * (2 * k + 1));
            c += tc;
            s += ts;
        }

        double rs;
        double rc;
        switch (((long)n % 4 + 4) % 4)
        {
            case 0: rs = s; rc = c; break;
            case 1: rs = c; rc = -s; break;
            case 2: rs = -s; rc = -c; break;
            default: rs = -c; rc = s; break;
        }

        sin = (float)rs;
        cos = (float)rc;
    }

    public static Quaternion Mul(Quaternion a, Quaternion b) => new(
        (a.W * b.X) + (a.X * b.W) + (a.Y * b.Z) - (a.Z * b.Y),
        (a.W * b.Y) - (a.X * b.Z) + (a.Y * b.W) + (a.Z * b.X),
        (a.W * b.Z) + (a.X * b.Y) - (a.Y * b.X) + (a.Z * b.W),
        (a.W * b.W) - (a.X * b.X) - (a.Y * b.Y) - (a.Z * b.Z));

    public static Quaternion Conjugate(Quaternion q) => new(-q.X, -q.Y, -q.Z, q.W);

    public static Quaternion Normalize(Quaternion q)
    {
        var l = MathF.Sqrt((q.X * q.X) + (q.Y * q.Y) + (q.Z * q.Z) + (q.W * q.W));
        return l > 0f ? new Quaternion(q.X / l, q.Y / l, q.Z / l, q.W / l) : Quaternion.Identity;
    }

    /// <summary>Rotates <paramref name="v"/> by the unit quaternion <paramref name="q"/>.</summary>
    public static Vector3 Rotate(Quaternion q, Vector3 v)
    {
        var u = new Vector3(q.X, q.Y, q.Z);
        var t = Cross(u, v) * 2f;
        return v + (t * q.W) + Cross(u, t);
    }

    public static Vector3 RotateInverse(Quaternion q, Vector3 v) => Rotate(Conjugate(q), v);

    /// <summary>The rotation by <paramref name="angle"/> radians about the unit <paramref name="axis"/>.</summary>
    public static Quaternion FromAxisAngle(Vector3 axis, float angle)
    {
        SinCos(0.5f * angle, out var s, out var c);
        return new Quaternion(axis.X * s, axis.Y * s, axis.Z * s, c);
    }

    /// <summary>The exact rotation by the rotation vector <paramref name="rotationVector"/> (axis times angle), followed by the rotation <paramref name="q"/>.</summary>
    public static Quaternion AddRotation(Quaternion q, Vector3 rotationVector)
    {
        var len = Length(rotationVector);
        if (len <= 1e-6f)
        {
            return q;
        }

        return Normalize(Mul(FromAxisAngle(rotationVector / len, len), q));
    }

    /// <summary>The rotation that undoes the rotation vector <paramref name="rotationVector"/> on <paramref name="q"/>.</summary>
    public static Quaternion SubRotation(Quaternion q, Vector3 rotationVector) => AddRotation(q, -rotationVector);

    /// <summary>Axis times angle of the unit quaternion <paramref name="q"/>, with the angle in (-pi, pi].</summary>
    public static Vector3 ToRotationVector(Quaternion q)
    {
        if (q.W < 0f)
        {
            q = new Quaternion(-q.X, -q.Y, -q.Z, -q.W);
        }

        var v = new Vector3(q.X, q.Y, q.Z);
        var s = Length(v);
        if (s < 1e-9f)
        {
            return v * 2f;
        }

        var angle = 2f * MathF.Atan2(s, q.W);
        return v * (angle / s);
    }
}

/// <summary>A 3x3 matrix stored as columns.</summary>
internal struct M3
{
    public Vector3 C0;
    public Vector3 C1;
    public Vector3 C2;

    public M3(Vector3 c0, Vector3 c1, Vector3 c2)
    {
        C0 = c0;
        C1 = c1;
        C2 = c2;
    }

    public static M3 Identity => new(Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ);

    public static M3 Zero => default;

    public static M3 FromQuaternion(Quaternion q)
    {
        return new M3(Jm.Rotate(q, Vector3.UnitX), Jm.Rotate(q, Vector3.UnitY), Jm.Rotate(q, Vector3.UnitZ));
    }

    public readonly Vector3 Row0 => new(C0.X, C1.X, C2.X);

    public readonly Vector3 Row1 => new(C0.Y, C1.Y, C2.Y);

    public readonly Vector3 Row2 => new(C0.Z, C1.Z, C2.Z);

    public readonly Vector3 Mul(Vector3 v) => (C0 * v.X) + (C1 * v.Y) + (C2 * v.Z);

    public readonly Vector3 MulTransposed(Vector3 v) => new(Jm.Dot(C0, v), Jm.Dot(C1, v), Jm.Dot(C2, v));

    public readonly M3 Mul(M3 b) => new(Mul(b.C0), Mul(b.C1), Mul(b.C2));

    public readonly M3 Transposed() => new(Row0, Row1, Row2);

    public readonly M3 Scaled(float s) => new(C0 * s, C1 * s, C2 * s);

    public static M3 operator +(M3 a, M3 b) => new(a.C0 + b.C0, a.C1 + b.C1, a.C2 + b.C2);

    public static M3 operator -(M3 a, M3 b) => new(a.C0 - b.C0, a.C1 - b.C1, a.C2 - b.C2);

    /// <summary>The matrix of <c>v -> a x v</c>.</summary>
    public static M3 CrossMatrix(Vector3 a) => new(new Vector3(0f, a.Z, -a.Y), new Vector3(-a.Z, 0f, a.X), new Vector3(a.Y, -a.X, 0f));

    public readonly float Determinant() => Jm.Dot(C0, Jm.Cross(C1, C2));

    /// <summary>The inverse; the zero matrix when singular.</summary>
    public readonly M3 Inverse()
    {
        var r0 = Jm.Cross(C1, C2);
        var r1 = Jm.Cross(C2, C0);
        var r2 = Jm.Cross(C0, C1);
        var det = Jm.Dot(C0, r0);
        if (det == 0f)
        {
            return Zero;
        }

        var inv = 1f / det;
        return new M3(new Vector3(r0.X, r1.X, r2.X) * inv, new Vector3(r0.Y, r1.Y, r2.Y) * inv, new Vector3(r0.Z, r1.Z, r2.Z) * inv);
    }
}

/// <summary>An axis aligned box.</summary>
internal struct Aabb
{
    public Vector3 Min;
    public Vector3 Max;

    public Aabb(Vector3 min, Vector3 max)
    {
        Min = min;
        Max = max;
    }

    public static Aabb Empty => new(new Vector3(float.MaxValue), new Vector3(-float.MaxValue));

    public readonly Vector3 Center => (Min + Max) * 0.5f;

    public readonly Vector3 Extent => (Max - Min) * 0.5f;

    public void Encapsulate(Vector3 p)
    {
        Min = Jm.Min(Min, p);
        Max = Jm.Max(Max, p);
    }

    public readonly Aabb Expanded(float m) => new(Min - new Vector3(m), Max + new Vector3(m));

    public readonly bool Overlaps(in Aabb o) => Min.X <= o.Max.X && Max.X >= o.Min.X && Min.Y <= o.Max.Y && Max.Y >= o.Min.Y && Min.Z <= o.Max.Z && Max.Z >= o.Min.Z;

    /// <summary>The bounds of this box after the rotation <paramref name="q"/> and translation <paramref name="p"/>.</summary>
    public readonly Aabb Transformed(Vector3 p, Quaternion q)
    {
        var m = M3.FromQuaternion(q);
        var c = Center;
        var e = Extent;
        var wc = m.Mul(c) + p;
        var we = new Vector3(
            (MathF.Abs(m.C0.X) * e.X) + (MathF.Abs(m.C1.X) * e.Y) + (MathF.Abs(m.C2.X) * e.Z),
            (MathF.Abs(m.C0.Y) * e.X) + (MathF.Abs(m.C1.Y) * e.Y) + (MathF.Abs(m.C2.Y) * e.Z),
            (MathF.Abs(m.C0.Z) * e.X) + (MathF.Abs(m.C1.Z) * e.Y) + (MathF.Abs(m.C2.Z) * e.Z));
        return new Aabb(wc - we, wc + we);
    }
}
