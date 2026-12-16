using System;
using System.Numerics;
using DotNetGE.Physics;

namespace DotNetGE.Physics2D;

/// <summary>One thing a query reports about a Collider.</summary>
internal struct QueryHit2D
{
    /// <summary>The shape id (as returned by <see cref="PhysicsWorld2D.CreateShape"/>).</summary>
    public int ShapeId;

    /// <summary>The user data given when the shape was created.</summary>
    public long UserData;

    /// <summary>The world-space point of the hit.</summary>
    public Vector2 Point;

    /// <summary>The world-space surface normal at the hit.</summary>
    public Vector2 Normal;

    /// <summary>The fraction of the cast translation at which the hit happens, 0 to 1.</summary>
    public float Fraction;
}

/// <summary>An event reported by the last <see cref="PhysicsWorld2D.Step"/>.</summary>
internal struct ShapeEvent2D
{
    /// <summary>Begin or end of a solid contact, or a Sensor event.</summary>
    public ContactEventKind Kind;

    /// <summary>The first shape id. For a Sensor event, the Sensor.</summary>
    public int ShapeA;

    /// <summary>The second shape id. For a Sensor event, the visitor.</summary>
    public int ShapeB;

    /// <summary>The user data of <see cref="ShapeA"/>.</summary>
    public long UserDataA;

    /// <summary>The user data of <see cref="ShapeB"/>.</summary>
    public long UserDataB;
}

/// <summary>One touching pair of shapes after the last step: the data Cases compare with Box2D's manifolds.</summary>
internal struct ContactInfo2D
{
    /// <summary>The first shape id.</summary>
    public int ShapeA;

    /// <summary>The second shape id.</summary>
    public int ShapeB;

    /// <summary>The number of manifold points, 0 to 2.</summary>
    public int PointCount;

    /// <summary>The manifold normal, from A to B, in world space.</summary>
    public Vector2 Normal;

    /// <summary>World-space point of manifold point 0.</summary>
    public Vector2 Point0;

    /// <summary>Separation of manifold point 0.</summary>
    public float Separation0;

    /// <summary>Normal impulse of manifold point 0.</summary>
    public float NormalImpulse0;

    /// <summary>World-space point of manifold point 1.</summary>
    public Vector2 Point1;

    /// <summary>Separation of manifold point 1.</summary>
    public float Separation1;

    /// <summary>Normal impulse of manifold point 1.</summary>
    public float NormalImpulse1;
}

/// <summary>
/// The dynamics core of the 2D physics package: a managed port of the Box2D v3 world (bodies, shapes, broad phase, contacts, constraint graph, soft-step
/// solver, joints, islands and sleeping, continuous collision, sensors, queries). This is the seam the ECS layer talks to: it knows nothing of Entities.
/// All ids are small integers that stay valid until the thing is destroyed and are reused afterwards in a deterministic order. Everything here is deterministic
/// for a given sequence of calls, and the scalar and SIMD solver paths give bit-identical results.
/// </summary>
/// <remarks>This file holds the result structs of the contract. The members the ECS layer is written against are in the partial files PhysicsWorld2D.Api.cs, .Queries.cs and .Joint.cs.</remarks>
internal sealed partial class PhysicsWorld2D
{
    // The members of the contract are implemented in the other partial files of this class (Api, Queries, Joint, World, ...).
}

/// <summary>One plane the character mover collides with (Box2D's <c>b2CollisionPlane</c> together with the shape that produced it).</summary>
internal struct MoverPlane2D
{
    /// <summary>The shape id.</summary>
    public int ShapeId;

    /// <summary>The user data of the shape.</summary>
    public long UserData;

    /// <summary>The plane's unit normal, pointing out of the shape.</summary>
    public Vector2 Normal;

    /// <summary>The plane offset along <see cref="Normal"/>: the signed distance from the capsule to the plane.</summary>
    public float Separation;

    /// <summary>How far the plane may push the mover in one solve.</summary>
    public float PushLimit;

    /// <summary>True when the push may not be clamped by other planes.</summary>
    public bool ClipVelocity;
}
