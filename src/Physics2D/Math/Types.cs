// Derived from Box2D v3.1.1 (https://github.com/erincatto/box2d), Copyright (c) 2023 Erin Catto, MIT licence (see Box2D-LICENSE.txt).
// Port of the types of include/box2d/math_functions.h.

using System.Runtime.CompilerServices;

namespace DotNetGE.Physics2D;

/// <summary>2D vector (b2Vec2). Point or free vector.</summary>
internal struct Vec2
{
    public float X;
    public float Y;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Vec2(float x, float y)
    {
        X = x;
        Y = y;
    }

    public static Vec2 Zero => default;
}

/// <summary>Cosine and sine pair (b2CosSin).</summary>
internal struct CosSin
{
    public float Cosine;
    public float Sine;
}

/// <summary>2D rotation (b2Rot), a unit complex number.</summary>
internal struct Rot
{
    public float C;
    public float S;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Rot(float c, float s)
    {
        C = c;
        S = s;
    }

    public static Rot Identity => new(1.0f, 0.0f);
}

/// <summary>A 2D rigid transform (b2Transform).</summary>
internal struct Xform
{
    public Vec2 P;
    public Rot Q;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Xform(Vec2 p, Rot q)
    {
        P = p;
        Q = q;
    }

    public static Xform Identity => new(default, Rot.Identity);
}

/// <summary>A 2-by-2 matrix (b2Mat22), stored as columns.</summary>
internal struct Mat22
{
    public Vec2 Cx;
    public Vec2 Cy;
}

/// <summary>Axis-aligned bounding box (b2AABB).</summary>
internal struct Aabb
{
    public Vec2 LowerBound;
    public Vec2 UpperBound;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Aabb(Vec2 lower, Vec2 upper)
    {
        LowerBound = lower;
        UpperBound = upper;
    }
}

/// <summary>separation = dot(normal, point) - offset (b2Plane).</summary>
internal struct Plane
{
    public Vec2 Normal;
    public float Offset;
}
