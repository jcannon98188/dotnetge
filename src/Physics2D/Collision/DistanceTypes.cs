// Derived from Box2D v3.1.1 (https://github.com/erincatto/box2d), Copyright (c) 2023 Erin Catto, MIT licence (see Box2D-LICENSE.txt).
// Port of the distance, shape cast, time of impact and manifold types of include/box2d/collision.h.

using System.Runtime.CompilerServices;

namespace DotNetGE.Physics2D;

/// <summary>Result of computing the distance between two line segments (b2SegmentDistanceResult).</summary>
internal struct SegmentDistanceResult
{
    public Vec2 Closest1;
    public Vec2 Closest2;
    public float Fraction1;
    public float Fraction2;
    public float DistanceSquared;
}

/// <summary>Three bytes stored inline.</summary>
[InlineArray(3)]
internal struct ByteArray3
{
    private byte _element0;
}

/// <summary>
/// Used to warm start the GJK simplex (b2SimplexCache). Zero initialize it (default) on the first call; the default value is the empty cache.
/// </summary>
internal struct SimplexCache
{
    public ushort Count;
    public ByteArray3 IndexA;
    public ByteArray3 IndexB;
}

/// <summary>Input for ShapeDistance (b2DistanceInput).</summary>
internal struct DistanceInput
{
    public ShapeProxy ProxyA;
    public ShapeProxy ProxyB;
    public Xform TransformA;
    public Xform TransformB;
    public bool UseRadii;
}

/// <summary>Output for ShapeDistance (b2DistanceOutput).</summary>
internal struct DistanceOutput
{
    public Vec2 PointA;
    public Vec2 PointB;
    public Vec2 Normal;
    public float Distance;
    public int Iterations;
    public int SimplexCount;
}

/// <summary>Simplex vertex of the GJK algorithm (b2SimplexVertex).</summary>
internal struct SimplexVertex
{
    /// <summary>Support point in proxyA.</summary>
    public Vec2 WA;

    /// <summary>Support point in proxyB.</summary>
    public Vec2 WB;

    /// <summary>wA - wB.</summary>
    public Vec2 W;

    /// <summary>Barycentric coordinate for the closest point.</summary>
    public float A;

    public int IndexA;
    public int IndexB;
}

/// <summary>Three simplex vertices stored inline (v1, v2, v3).</summary>
[InlineArray(3)]
internal struct SimplexVertexArray3
{
    private SimplexVertex _element0;
}

/// <summary>Simplex from the GJK algorithm (b2Simplex): V[0], V[1], V[2] are Box2D's v1, v2, v3.</summary>
internal struct Simplex
{
    public SimplexVertexArray3 V;
    public int Count;
}

/// <summary>Input parameters for ShapeCast (b2ShapeCastPairInput).</summary>
internal struct ShapeCastPairInput
{
    public ShapeProxy ProxyA;
    public ShapeProxy ProxyB;
    public Xform TransformA;
    public Xform TransformB;
    public Vec2 TranslationB;
    public float MaxFraction;
    public bool CanEncroach;
}

/// <summary>Describes the motion of a body/shape for TOI computation (b2Sweep).</summary>
internal struct Sweep
{
    public Vec2 LocalCenter;
    public Vec2 C1;
    public Vec2 C2;
    public Rot Q1;
    public Rot Q2;
}

/// <summary>Input parameters for TimeOfImpact (b2TOIInput).</summary>
internal struct ToiInput
{
    public ShapeProxy ProxyA;
    public ShapeProxy ProxyB;
    public Sweep SweepA;
    public Sweep SweepB;
    public float MaxFraction;
}

/// <summary>Describes the TOI output (b2TOIState).</summary>
internal enum ToiState
{
    Unknown,
    Failed,
    Overlapped,
    Hit,
    Separated,
}

/// <summary>Output parameters for TimeOfImpact (b2TOIOutput).</summary>
internal struct ToiOutput
{
    public ToiState State;
    public float Fraction;
}

/// <summary>A contact point of a manifold (b2ManifoldPoint).</summary>
internal struct ManifoldPoint
{
    /// <summary>Location of the contact point in world space. Debugging only.</summary>
    public Vec2 Point;

    /// <summary>Location of the contact point relative to shapeA's origin in world space.</summary>
    public Vec2 AnchorA;

    /// <summary>Location of the contact point relative to shapeB's origin in world space.</summary>
    public Vec2 AnchorB;

    /// <summary>The separation of the contact point, negative if penetrating.</summary>
    public float Separation;

    public float NormalImpulse;
    public float TangentImpulse;
    public float TotalNormalImpulse;
    public float NormalVelocity;

    /// <summary>Uniquely identifies a contact point between two shapes (feature ids).</summary>
    public ushort Id;

    public bool Persisted;
}

/// <summary>A contact manifold between colliding shapes (b2Manifold). Up to two points; Box2D uses speculative collision.</summary>
internal struct Manifold
{
    /// <summary>The unit normal in world space, points from shape A to shape B.</summary>
    public Vec2 Normal;

    public float RollingImpulse;
    public ManifoldPointArray2 Points;
    public int PointCount;
}
