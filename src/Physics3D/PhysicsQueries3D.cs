using System;
using System.Numerics;
using DotNetGE.Ecs;
using DotNetGE.Physics;

namespace DotNetGE.Physics3D;

/// <summary>What a Physics Query found.</summary>
public readonly struct PhysicsHit3D
{
    /// <summary>Creates a hit.</summary>
    public PhysicsHit3D(Entity collider, Entity body, Vector3 point, Vector3 normal, float fraction)
    {
        Collider = collider;
        Body = body;
        Point = point;
        Normal = normal;
        Fraction = fraction;
    }

    /// <summary>The Entity that carries the Collider that was hit.</summary>
    public Entity Collider { get; }

    /// <summary>The Entity of the Body the Collider is attached to.</summary>
    public Entity Body { get; }

    /// <summary>The world-space point of the hit. For an overlap, the zero vector.</summary>
    public Vector3 Point { get; }

    /// <summary>The world-space surface normal at the hit. For an overlap, the zero vector.</summary>
    public Vector3 Normal { get; }

    /// <summary>The fraction of the translation at which the hit happens, 0 to 1. For an overlap, 0.</summary>
    public float Fraction { get; }
}

/// <summary>
/// Physics Queries and the Contact Events of the 3D physics (ADR 0019). A query is synchronous and runs against the Physics Scene as the last Fixed Update left it:
/// Bodies and Colliders added or moved since then are seen after the next step. When the World has no Scene yet, the first query builds it from the Components.
/// A <see cref="CollisionFilter"/> argument selects what to hit: a Collider is accepted when its categories meet the filter's mask and its mask meets the filter's categories.
/// Queries use the Scene's scratch buffers and must not run on two threads at once for the same World.
/// </summary>
public static class PhysicsQueries3D
{
    /// <summary>
    /// The Contact Events of the last live Fixed Update, in the order the engine produced them. A re-run of a Prediction Set does not publish Events, because the live
    /// step already did. The span is valid until the next step.
    /// </summary>
    public static ReadOnlySpan<ContactEvent> ContactEvents(World world) => PhysicsScene3D.For(world).Events;

    /// <summary>The nearest Collider hit by a ray from <paramref name="origin"/> along <paramref name="translation"/>; Sensors are ignored.</summary>
    public static bool RayCastClosest(World world, Vector3 origin, Vector3 translation, CollisionFilter filter, out PhysicsHit3D hit) =>
        PhysicsScene3D.For(world).RayCastClosest(world, origin, translation, filter, out hit);

    /// <summary>Every Collider a ray hits, nearest first, up to <paramref name="hits"/>.Length; returns how many were written.</summary>
    public static int RayCastAll(World world, Vector3 origin, Vector3 translation, CollisionFilter filter, Span<PhysicsHit3D> hits) =>
        PhysicsScene3D.For(world).RayCastAll(world, origin, translation, filter, hits);

    /// <summary>The Colliders whose bounds overlap the axis-aligned box, up to <paramref name="hits"/>.Length; returns how many were written.</summary>
    public static int OverlapBox(World world, Vector3 lower, Vector3 upper, CollisionFilter filter, Span<PhysicsHit3D> hits) =>
        PhysicsScene3D.For(world).OverlapBox(world, lower, upper, filter, hits);

    /// <summary>The Colliders that overlap <paramref name="shape"/> placed at <paramref name="pose"/>; only its geometry counts. Returns how many were written.</summary>
    public static int OverlapShape(World world, in Collider3D shape, in Pose3D pose, CollisionFilter filter, Span<PhysicsHit3D> hits) =>
        PhysicsScene3D.For(world).OverlapShape(world, in shape, in pose, filter, hits);

    /// <summary>Sweeps <paramref name="shape"/> from <paramref name="pose"/> along <paramref name="translation"/> and reports the first Collider hit.</summary>
    public static bool CastShape(World world, in Collider3D shape, in Pose3D pose, Vector3 translation, CollisionFilter filter, out PhysicsHit3D hit) =>
        PhysicsScene3D.For(world).CastShape(world, in shape, in pose, translation, filter, out hit);
}
