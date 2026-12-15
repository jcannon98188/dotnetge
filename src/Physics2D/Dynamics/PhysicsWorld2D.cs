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
/// <remarks>This file is the contract. The members below are what the ECS layer is written against; implement them (add partial files, move the bodies where you like) and keep the signatures.</remarks>
internal sealed partial class PhysicsWorld2D
{
    /// <summary>Creates an empty world. <paramref name="useSimd"/> selects the wide (SIMD) contact solver; false selects the scalar one.</summary>
    public PhysicsWorld2D(in PhysicsSettings2D settings, bool useSimd) => throw new NotImplementedException();

    /// <summary>Applies new settings (gravity, substeps, thresholds) from the next step on.</summary>
    public void SetSettings(in PhysicsSettings2D settings) => throw new NotImplementedException();

    /// <summary>
    /// Creates a body. <paramref name="frozen"/> makes a dynamic or kinematic body behave as a static one (it neither moves nor is moved), which the Prediction re-run uses
    /// for Entities that are not Predicted. <paramref name="userData"/> is handed back in events and query hits.
    /// </summary>
    public int CreateBody(in Body2D body, in Pose2D pose, long userData, bool frozen) => throw new NotImplementedException();

    /// <summary>Destroys a body with its shapes and joints.</summary>
    public void DestroyBody(int bodyId) => throw new NotImplementedException();

    /// <summary>Attaches a shape (Collider geometry, material, filter, flags) to a body and updates its mass.</summary>
    public int CreateShape(int bodyId, in Collider2D collider, long userData) => throw new NotImplementedException();

    /// <summary>Destroys a shape and updates the body's mass.</summary>
    public void DestroyShape(int shapeId) => throw new NotImplementedException();

    /// <summary>Creates a joint between two bodies; <see cref="Joint2D.BodyA"/> and <see cref="Joint2D.BodyB"/> of <paramref name="joint"/> are ignored in favour of the ids.</summary>
    public int CreateJoint(in Joint2D joint, int bodyA, int bodyB, long userData) => throw new NotImplementedException();

    /// <summary>Destroys a joint.</summary>
    public void DestroyJoint(int jointId) => throw new NotImplementedException();

    /// <summary>
    /// Overwrites the pose, velocities, damping, gravity scale, sleep threshold, sleep time and awake state of a body from the Components (a teleport: contacts of the body are re-evaluated,
    /// accumulated impulses are kept). Static and frozen bodies only take the pose.
    /// </summary>
    public void SetBodyState(int bodyId, in Pose2D pose, in Body2D body) => throw new NotImplementedException();

    /// <summary>Reads the simulated pose and the dynamic state (velocity, sleep time, awake flag) of a body; the other <see cref="Body2D"/> fields are returned as given at creation.</summary>
    public void GetBodyState(int bodyId, out Pose2D pose, out Body2D body) => throw new NotImplementedException();

    /// <summary>Advances the world by <paramref name="deltaSeconds"/> using the substep count of the settings, and rebuilds <see cref="Events"/> and <see cref="Contacts"/>.</summary>
    public void Step(float deltaSeconds) => throw new NotImplementedException();

    /// <summary>The events of the last step in a deterministic order: begin and end contacts, sensor enter and exit. Valid until the next step.</summary>
    public ReadOnlySpan<ShapeEvent2D> Events => throw new NotImplementedException();

    /// <summary>The touching contacts (at least one manifold point) after the last step, ordered by contact creation. Valid until the next step.</summary>
    public ReadOnlySpan<ContactInfo2D> Contacts => throw new NotImplementedException();

    /// <summary>The closest hit of a ray from <paramref name="origin"/> along <paramref name="translation"/>, among shapes the <paramref name="query"/> filter accepts (a shape is accepted when <c>(shape.Categories &amp; query.Mask) != 0 &amp;&amp; (shape.Mask &amp; query.Categories) != 0</c>). Sensors are skipped.</summary>
    public bool RayCastClosest(Vector2 origin, Vector2 translation, CollisionFilter query, out QueryHit2D hit) => throw new NotImplementedException();

    /// <summary>Every hit of a ray, nearest first, up to the length of <paramref name="hits"/>; returns how many were written.</summary>
    public int RayCastAll(Vector2 origin, Vector2 translation, CollisionFilter query, Span<QueryHit2D> hits) => throw new NotImplementedException();

    /// <summary>The shapes whose fat bounding box overlaps the box and whose geometry overlaps it, in shape id order; returns how many were written (the rest are dropped).</summary>
    public int OverlapBox(Vector2 lower, Vector2 upper, CollisionFilter query, Span<QueryHit2D> hits) => throw new NotImplementedException();

    /// <summary>The shapes that overlap <paramref name="shape"/> placed at <paramref name="pose"/> (geometry as in <see cref="CreateShape"/>; material, filter and flags of <paramref name="shape"/> are ignored), in shape id order.</summary>
    public int OverlapShape(in Collider2D shape, in Pose2D pose, CollisionFilter query, Span<QueryHit2D> hits) => throw new NotImplementedException();

    /// <summary>Sweeps <paramref name="shape"/> from <paramref name="pose"/> along <paramref name="translation"/> and reports the first shape hit.</summary>
    public bool CastShape(in Collider2D shape, in Pose2D pose, Vector2 translation, CollisionFilter query, out QueryHit2D hit) => throw new NotImplementedException();

    /// <summary>
    /// The character mover: Box2D's <c>b2World_CastMover</c>. Returns the fraction of <paramref name="translation"/> a capsule (segment <paramref name="p1"/> to <paramref name="p2"/>, radius) can travel before it hits a solid shape.
    /// </summary>
    public float CastMover(Vector2 p1, Vector2 p2, float radius, Vector2 translation, CollisionFilter query) => throw new NotImplementedException();

    /// <summary>
    /// Box2D's <c>b2World_CollideMover</c> plus <c>b2SolvePlanes</c>/<c>b2ClipVector</c> support: writes the collision planes (normal, offset along the normal, push limit, push is rigid flag) of the shapes the capsule overlaps, returns the count.
    /// </summary>
    public int CollideMover(Vector2 p1, Vector2 p2, float radius, CollisionFilter query, Span<MoverPlane2D> planes) => throw new NotImplementedException();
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
