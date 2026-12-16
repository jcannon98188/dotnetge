using System;
using System.Buffers;
using System.Numerics;
using DotNetGE.Ecs;
using DotNetGE.Physics;

namespace DotNetGE.Physics2D;

/// <summary>What a Physics Query found.</summary>
public readonly struct PhysicsHit2D
{
    /// <summary>Creates a hit.</summary>
    public PhysicsHit2D(Entity collider, Entity body, Vector2 point, Vector2 normal, float fraction)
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
    public Vector2 Point { get; }

    /// <summary>The world-space surface normal at the hit. For an overlap, the zero vector.</summary>
    public Vector2 Normal { get; }

    /// <summary>The fraction of the translation at which the hit happens, 0 to 1. For an overlap, 0.</summary>
    public float Fraction { get; }
}

/// <summary>
/// Physics Queries and the Contact Events of the 2D physics (ADR 0019). A query is synchronous and runs against the Physics Scene as the last Fixed Update left it:
/// Bodies and Colliders added or moved since then are seen after the next step. When the World has no Scene yet, the first query builds it from the Components.
/// A <see cref="CollisionFilter"/> argument selects what to hit: a Collider is accepted when its categories meet the filter's mask and its mask meets the filter's categories.
/// </summary>
public static class PhysicsQueries2D
{
    /// <summary>
    /// The Contact Events of the last live Fixed Update, in the order the engine produced them. A re-run of a Prediction Set does not publish Events, because the live
    /// step already did. The span is valid until the next step.
    /// </summary>
    public static ReadOnlySpan<ContactEvent> ContactEvents(World world) => PhysicsScene2D.For(world).Events;

    /// <summary>The nearest Collider hit by a ray from <paramref name="origin"/> along <paramref name="translation"/>; Sensors are ignored.</summary>
    public static bool RayCastClosest(World world, Vector2 origin, Vector2 translation, CollisionFilter filter, out PhysicsHit2D hit)
    {
        var scene = PhysicsScene2D.For(world);
        if (scene.Engine(world).RayCastClosest(origin, translation, filter, out var raw))
        {
            hit = scene.Convert(in raw);
            return true;
        }

        hit = default;
        return false;
    }

    /// <summary>Every Collider a ray hits, nearest first, up to <paramref name="hits"/>.Length; returns how many were written.</summary>
    public static int RayCastAll(World world, Vector2 origin, Vector2 translation, CollisionFilter filter, Span<PhysicsHit2D> hits)
    {
        var scene = PhysicsScene2D.For(world);
        var buffer = ArrayPool<QueryHit2D>.Shared.Rent(Math.Max(hits.Length, 1));
        try
        {
            var count = scene.Engine(world).RayCastAll(origin, translation, filter, buffer.AsSpan(0, hits.Length));
            return scene.Convert(buffer, count, hits);
        }
        finally
        {
            ArrayPool<QueryHit2D>.Shared.Return(buffer);
        }
    }

    /// <summary>The Colliders that overlap the axis-aligned box, up to <paramref name="hits"/>.Length; returns how many were written.</summary>
    public static int OverlapBox(World world, Vector2 lower, Vector2 upper, CollisionFilter filter, Span<PhysicsHit2D> hits)
    {
        var scene = PhysicsScene2D.For(world);
        var buffer = ArrayPool<QueryHit2D>.Shared.Rent(Math.Max(hits.Length, 1));
        try
        {
            var count = scene.Engine(world).OverlapBox(lower, upper, filter, buffer.AsSpan(0, hits.Length));
            return scene.Convert(buffer, count, hits);
        }
        finally
        {
            ArrayPool<QueryHit2D>.Shared.Return(buffer);
        }
    }

    /// <summary>The Colliders that overlap <paramref name="shape"/> placed at <paramref name="pose"/>; only its geometry counts. Returns how many were written.</summary>
    public static int OverlapShape(World world, in Collider2D shape, in Pose2D pose, CollisionFilter filter, Span<PhysicsHit2D> hits)
    {
        var scene = PhysicsScene2D.For(world);
        var buffer = ArrayPool<QueryHit2D>.Shared.Rent(Math.Max(hits.Length, 1));
        try
        {
            var count = scene.Engine(world).OverlapShape(shape, pose, filter, buffer.AsSpan(0, hits.Length));
            return scene.Convert(buffer, count, hits);
        }
        finally
        {
            ArrayPool<QueryHit2D>.Shared.Return(buffer);
        }
    }

    /// <summary>Sweeps <paramref name="shape"/> from <paramref name="pose"/> along <paramref name="translation"/> and reports the first Collider hit.</summary>
    public static bool CastShape(World world, in Collider2D shape, in Pose2D pose, Vector2 translation, CollisionFilter filter, out PhysicsHit2D hit)
    {
        var scene = PhysicsScene2D.For(world);
        if (scene.Engine(world).CastShape(shape, pose, translation, filter, out var raw))
        {
            hit = scene.Convert(in raw);
            return true;
        }

        hit = default;
        return false;
    }
}
