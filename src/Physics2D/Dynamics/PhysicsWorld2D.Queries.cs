// Derived from Box2D v3.1.1 (https://github.com/erincatto/box2d), Copyright (c) 2023 Erin Catto, MIT licence (see Box2D-LICENSE.txt).
// Port of the world queries of world.c: b2World_OverlapAABB / OverlapShape / CastRay / CastRayClosest / CastShape / CastMover / CollideMover.

using System;
using System.Numerics;
using DotNetGE.Physics;
using static DotNetGE.Physics2D.MathFunctions;

namespace DotNetGE.Physics2D;

internal sealed partial class PhysicsWorld2D
{
    private static readonly Comparison<QueryHit2D> s_compareHitsByShapeId = static (a, b) => a.ShapeId.CompareTo(b.ShapeId);

    private static readonly Comparison<QueryHit2D> s_compareHitsByFraction = static (a, b) =>
    {
        int c = a.Fraction.CompareTo(b.Fraction);
        return c != 0 ? c : a.ShapeId.CompareTo(b.ShapeId);
    };

    /// <summary>Hits collected by the running query before they are ordered and copied out; reused so queries do not allocate in steady state.</summary>
    private readonly StructList<QueryHit2D> _queryHits = new(16);

    private readonly StructList<MoverPlane2D> _queryPlanes = new(8);

    /// <summary>The closest hit of a ray (b2World_CastRayClosest), among the shapes the query filter accepts.</summary>
    /// <remarks>
    /// Sensor shapes are skipped (Box2D 3.1.1 itself would hit them; the contract of this engine says they are invisible to casts). A hit at fraction 0 (the origin
    /// inside a shape) is ignored as in b2RayCastClosestFcn. The Point and Normal are in world space.
    /// </remarks>
    public bool RayCastClosest(Vector2 origin, Vector2 translation, CollisionFilter query, out QueryHit2D hit)
    {
        RayCallback callback = default;
        callback.World = this;
        callback.Query = query;
        callback.Closest = true;
        callback.Fraction = 1.0f;
        RunRayCast(ref callback, origin, translation, query);
        hit = callback.Best;
        return callback.Hit;
    }

    /// <summary>Every hit of a ray (b2World_CastRay with a callback that keeps going), nearest first, as many as fit in <paramref name="hits"/>. Sensors are skipped.</summary>
    public int RayCastAll(Vector2 origin, Vector2 translation, CollisionFilter query, Span<QueryHit2D> hits)
    {
        _queryHits.Clear();
        RayCallback callback = default;
        callback.World = this;
        callback.Query = query;
        callback.Closest = false;
        callback.Fraction = 1.0f;
        RunRayCast(ref callback, origin, translation, query);

        Span<QueryHit2D> found = _queryHits.Data.AsSpan(0, _queryHits.Count);
        found.Sort(s_compareHitsByFraction);
        return CopyHits(found, hits);
    }

    /// <summary>
    /// The shapes overlapping an axis aligned box. Unlike b2World_OverlapAABB (which reports every fat bounding box the box touches) this tests the geometry as
    /// b2World_OverlapShape does, with the box as a four point proxy; sensors are reported like any other shape. Hits are in shape id order.
    /// </summary>
    public int OverlapBox(Vector2 lower, Vector2 upper, CollisionFilter query, Span<QueryHit2D> hits)
    {
        ShapeProxy proxy = default;
        proxy.Points[0] = new Vec2(lower.X, lower.Y);
        proxy.Points[1] = new Vec2(upper.X, lower.Y);
        proxy.Points[2] = new Vec2(upper.X, upper.Y);
        proxy.Points[3] = new Vec2(lower.X, upper.Y);
        proxy.Count = 4;
        proxy.Radius = 0.0f;
        return RunOverlap(in proxy, query, hits);
    }

    /// <summary>The shapes overlapping a shape placed at a pose (b2World_OverlapShape: GJK distance within 0.1 linear slop), sensors included, in shape id order.</summary>
    public int OverlapShape(in Collider2D shape, in Pose2D pose, CollisionFilter query, Span<QueryHit2D> hits)
    {
        ShapeProxy proxy = MakeColliderProxy(in shape, in pose);
        return RunOverlap(in proxy, query, hits);
    }

    /// <summary>Sweeps a shape (b2World_CastShape with the closest-hit callback). Sensors are skipped; a hit at fraction 0 (initial overlap) is ignored.</summary>
    public bool CastShape(in Collider2D shape, in Pose2D pose, Vector2 translation, CollisionFilter query, out QueryHit2D hit)
    {
        ShapeCastInput input = default;
        input.Proxy = MakeColliderProxy(in shape, in pose);
        input.Translation = ToVec(translation);
        input.MaxFraction = 1.0f;

        ShapeCastCallback callback = default;
        callback.World = this;
        callback.Query = query;
        callback.Fraction = 1.0f;

        DynamicTree[] trees = _broadPhase.Trees;
        for (int i = 0; i < trees.Length; ++i)
        {
            trees[i].ShapeCast(in input, query.Mask, ref callback);
            if (callback.Fraction == 0.0f)
            {
                break;
            }

            input.MaxFraction = callback.Fraction;
        }

        hit = callback.Best;
        return callback.Hit;
    }

    /// <summary>b2World_CastMover: the fraction of the translation a capsule can move before it hits a solid (non sensor) shape.</summary>
    public float CastMover(Vector2 p1, Vector2 p2, float radius, Vector2 translation, CollisionFilter query)
    {
        ShapeCastInput input = default;
        input.Proxy.Points[0] = ToVec(p1);
        input.Proxy.Points[1] = ToVec(p2);
        input.Proxy.Count = 2;
        input.Proxy.Radius = radius;
        input.Translation = ToVec(translation);
        input.MaxFraction = 1.0f;
        input.CanEncroach = true;

        MoverCastCallback callback = default;
        callback.World = this;
        callback.Query = query;
        callback.Fraction = 1.0f;

        DynamicTree[] trees = _broadPhase.Trees;
        for (int i = 0; i < trees.Length; ++i)
        {
            trees[i].ShapeCast(in input, query.Mask, ref callback);
            if (callback.Fraction == 0.0f)
            {
                return 0.0f;
            }

            input.MaxFraction = callback.Fraction;
        }

        return callback.Fraction;
    }

    /// <summary>
    /// b2World_CollideMover: one plane per solid (non sensor) shape the capsule touches, in broad phase order. Plane.Offset is reported as Separation; PushLimit is
    /// <see cref="Constants.Huge"/> and ClipVelocity true for every plane (the values of Box2D's character sample for static geometry).
    /// </summary>
    public int CollideMover(Vector2 p1, Vector2 p2, float radius, CollisionFilter query, Span<MoverPlane2D> planes)
    {
        Capsule mover;
        mover.Center1 = ToVec(p1);
        mover.Center2 = ToVec(p2);
        mover.Radius = radius;

        Vec2 r = new(radius, radius);
        Aabb aabb;
        aabb.LowerBound = Sub(Min(mover.Center1, mover.Center2), r);
        aabb.UpperBound = Add(Max(mover.Center1, mover.Center2), r);

        _queryPlanes.Clear();
        MoverCollideCallback callback = default;
        callback.World = this;
        callback.Query = query;
        callback.Mover = mover;

        DynamicTree[] trees = _broadPhase.Trees;
        for (int i = 0; i < trees.Length; ++i)
        {
            trees[i].Query(aabb, query.Mask, ref callback);
        }

        int count = _queryPlanes.Count < planes.Length ? _queryPlanes.Count : planes.Length;
        for (int i = 0; i < count; ++i)
        {
            planes[i] = _queryPlanes.Data[i];
        }

        return count;
    }

    private void RunRayCast(ref RayCallback callback, Vector2 origin, Vector2 translation, CollisionFilter query)
    {
        RayCastInput input;
        input.Origin = ToVec(origin);
        input.Translation = ToVec(translation);
        input.MaxFraction = 1.0f;

        DynamicTree[] trees = _broadPhase.Trees;
        for (int i = 0; i < trees.Length; ++i)
        {
            trees[i].RayCast(in input, query.Mask, ref callback);
            if (callback.Fraction == 0.0f)
            {
                return;
            }

            input.MaxFraction = callback.Fraction;
        }
    }

    private int RunOverlap(in ShapeProxy proxy, CollisionFilter query, Span<QueryHit2D> hits)
    {
        _queryHits.Clear();

        ReadOnlySpan<Vec2> points = proxy.Points;
        Aabb aabb = MakeAabb(points, proxy.Count, proxy.Radius);

        OverlapCallback callback = default;
        callback.World = this;
        callback.Query = query;
        callback.Proxy = proxy;

        DynamicTree[] trees = _broadPhase.Trees;
        for (int i = 0; i < trees.Length; ++i)
        {
            trees[i].Query(aabb, query.Mask, ref callback);
        }

        Span<QueryHit2D> found = _queryHits.Data.AsSpan(0, _queryHits.Count);
        found.Sort(s_compareHitsByShapeId);
        return CopyHits(found, hits);
    }

    private static int CopyHits(Span<QueryHit2D> found, Span<QueryHit2D> hits)
    {
        int count = found.Length < hits.Length ? found.Length : hits.Length;
        for (int i = 0; i < count; ++i)
        {
            hits[i] = found[i];
        }

        return count;
    }

    /// <summary>The world space distance proxy of a Collider2D at a pose: the geometry as CreateShape reads it, without the hull step for polygons.</summary>
    private static ShapeProxy MakeColliderProxy(in Collider2D collider, in Pose2D pose)
    {
        Vec2Array8 points = default;
        int count;
        float radius;
        switch (collider.Shape)
        {
            case ColliderShape2D.Circle:
                points[0] = ToVec(collider.Points[0]);
                count = 1;
                radius = collider.Radius;
                break;
            case ColliderShape2D.Capsule:
                points[0] = ToVec(collider.Points[0]);
                points[1] = ToVec(collider.Points[1]);
                count = 2;
                radius = collider.Radius;
                break;
            case ColliderShape2D.Segment:
                points[0] = ToVec(collider.Points[0]);
                points[1] = ToVec(collider.Points[1]);
                count = 2;
                radius = 0.0f;
                break;
            case ColliderShape2D.ChainSegment:
                points[0] = ToVec(collider.Points[1]);
                points[1] = ToVec(collider.Points[2]);
                count = 2;
                radius = 0.0f;
                break;
            default:
                count = collider.Count < 1 ? 1 : (collider.Count > Constants.MaxPolygonVertices ? Constants.MaxPolygonVertices : collider.Count);
                for (int i = 0; i < count; ++i)
                {
                    points[i] = ToVec(collider.Points[i]);
                }

                radius = collider.Radius;
                break;
        }

        ReadOnlySpan<Vec2> span = points;
        return DistanceFunctions.MakeOffsetProxy(span, count, radius, ToVec(pose.Position), new Rot(pose.Cos, pose.Sin));
    }

    private struct OverlapCallback : ITreeQueryCallback
    {
        public PhysicsWorld2D World;
        public CollisionFilter Query;
        public ShapeProxy Proxy;

        public bool Callback(int proxyId, ulong userData)
        {
            int shapeId = (int)userData;
            ref Shape shape = ref World._shapes.Data[shapeId];
            if (ShouldQueryCollide(in shape.Filter, Query) == false)
            {
                return true;
            }

            Xform transform = World.GetBodyTransform(shape.BodyId);

            DistanceInput input = default;
            input.ProxyA = Proxy;
            input.ProxyB = MakeShapeDistanceProxy(in shape);
            input.TransformA = Xform.Identity;
            input.TransformB = transform;
            input.UseRadii = true;
            SimplexCache cache = default;
            DistanceOutput output = DistanceFunctions.ShapeDistance(in input, ref cache);

            float tolerance = 0.1f * Constants.LinearSlop;
            if (output.Distance > tolerance)
            {
                return true;
            }

            QueryHit2D hit = default;
            hit.ShapeId = shapeId;
            hit.UserData = shape.UserData;
            World._queryHits.Push(hit);
            return true;
        }
    }

    private struct RayCallback : ITreeRayCastCallback
    {
        public PhysicsWorld2D World;
        public CollisionFilter Query;
        public bool Closest;
        public bool Hit;
        public QueryHit2D Best;
        public float Fraction;

        public float Callback(in RayCastInput input, int proxyId, ulong userData)
        {
            int shapeId = (int)userData;
            ref Shape shape = ref World._shapes.Data[shapeId];
            if (shape.SensorIndex != Constants.NullIndex || ShouldQueryCollide(in shape.Filter, Query) == false)
            {
                return input.MaxFraction;
            }

            Xform transform = World.GetBodyTransform(shape.BodyId);
            CastOutput output = RayCastShape(in input, in shape, transform);
            if (output.Hit == false)
            {
                return input.MaxFraction;
            }

            QueryHit2D hit;
            hit.ShapeId = shapeId;
            hit.UserData = shape.UserData;
            hit.Point = ToVector2(output.Point);
            hit.Normal = ToVector2(output.Normal);
            hit.Fraction = output.Fraction;

            float fraction;
            if (Closest)
            {
                if (output.Fraction == 0.0f)
                {
                    // ignore initial overlap (b2RayCastClosestFcn)
                    fraction = -1.0f;
                }
                else
                {
                    Best = hit;
                    Hit = true;
                    fraction = output.Fraction;
                }
            }
            else
            {
                World._queryHits.Push(hit);
                fraction = 1.0f;
            }

            if (0.0f <= fraction && fraction <= 1.0f)
            {
                Fraction = fraction;
            }

            return fraction;
        }
    }

    private struct ShapeCastCallback : ITreeShapeCastCallback
    {
        public PhysicsWorld2D World;
        public CollisionFilter Query;
        public bool Hit;
        public QueryHit2D Best;
        public float Fraction;

        public float Callback(in ShapeCastInput input, int proxyId, ulong userData)
        {
            int shapeId = (int)userData;
            ref Shape shape = ref World._shapes.Data[shapeId];
            if (shape.SensorIndex != Constants.NullIndex || ShouldQueryCollide(in shape.Filter, Query) == false)
            {
                return input.MaxFraction;
            }

            Xform transform = World.GetBodyTransform(shape.BodyId);
            CastOutput output = ShapeCastShape(in input, in shape, transform);
            if (output.Hit == false)
            {
                return input.MaxFraction;
            }

            float fraction;
            if (output.Fraction == 0.0f)
            {
                fraction = -1.0f;
            }
            else
            {
                Best.ShapeId = shapeId;
                Best.UserData = shape.UserData;
                Best.Point = ToVector2(output.Point);
                Best.Normal = ToVector2(output.Normal);
                Best.Fraction = output.Fraction;
                Hit = true;
                fraction = output.Fraction;
            }

            if (0.0f <= fraction && fraction <= 1.0f)
            {
                Fraction = fraction;
            }

            return fraction;
        }
    }

    private struct MoverCastCallback : ITreeShapeCastCallback
    {
        public PhysicsWorld2D World;
        public CollisionFilter Query;
        public float Fraction;

        public float Callback(in ShapeCastInput input, int proxyId, ulong userData)
        {
            int shapeId = (int)userData;
            ref Shape shape = ref World._shapes.Data[shapeId];
            if (shape.SensorIndex != Constants.NullIndex || ShouldQueryCollide(in shape.Filter, Query) == false)
            {
                return Fraction;
            }

            Xform transform = World.GetBodyTransform(shape.BodyId);
            CastOutput output = ShapeCastShape(in input, in shape, transform);
            if (output.Fraction == 0.0f)
            {
                return Fraction;
            }

            Fraction = output.Fraction;
            return output.Fraction;
        }
    }

    private struct MoverCollideCallback : ITreeQueryCallback
    {
        public PhysicsWorld2D World;
        public CollisionFilter Query;
        public Capsule Mover;

        public bool Callback(int proxyId, ulong userData)
        {
            int shapeId = (int)userData;
            ref Shape shape = ref World._shapes.Data[shapeId];
            if (shape.SensorIndex != Constants.NullIndex || ShouldQueryCollide(in shape.Filter, Query) == false)
            {
                return true;
            }

            Xform transform = World.GetBodyTransform(shape.BodyId);
            PlaneResult result = CollideMoverShape(in shape, transform, in Mover);
            if (result.Hit && IsNormalized(result.Plane.Normal))
            {
                MoverPlane2D plane;
                plane.ShapeId = shapeId;
                plane.UserData = shape.UserData;
                plane.Normal = ToVector2(result.Plane.Normal);
                plane.Separation = result.Plane.Offset;
                plane.PushLimit = Constants.Huge;
                plane.ClipVelocity = true;
                World._queryPlanes.Push(plane);
            }

            return true;
        }
    }
}
