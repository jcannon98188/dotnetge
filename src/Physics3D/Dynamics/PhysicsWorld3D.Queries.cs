using System;
using System.Collections.Generic;
using System.Numerics;
using DotNetGE.Physics;

namespace DotNetGE.Physics3D;

/// <summary>A ray, overlap or cast hit of the engine: the shape that was hit and where.</summary>
internal readonly record struct QueryHit3D(ShapeInstance Shape, Vector3 Point, Vector3 Normal, float Fraction);

/// <summary>A surface the character touches: the unit normal pointing from the surface to the character, the signed separation (negative when penetrating), and the shape.</summary>
internal readonly record struct ContactPlane3D(Vector3 Normal, float Separation, ShapeInstance Shape);

internal sealed partial class PhysicsWorld3D
{
    /// <summary>Every shape a ray hits, nearest first. Sensors are ignored.</summary>
    public void RayCast(Vector3 origin, Vector3 translation, CollisionFilter filter, List<QueryHit3D> hits)
    {
        hits.Clear();
        var end = origin + translation;
        var box = new Aabb(Jm.Min(origin, end), Jm.Max(origin, end));
        foreach (var shape in _shapes)
        {
            if (shape.Sensor || !filter.ShouldCollide(shape.Filter) || !shape.Bounds.Overlaps(box))
            {
                continue;
            }

            if (Narrowphase.RayCast(shape.Shape, shape.WorldTransform(), origin, translation, out var fraction, out var normal))
            {
                hits.Add(new QueryHit3D(shape, origin + (translation * fraction), normal, fraction));
            }
        }

        hits.Sort(static (a, b) =>
        {
            var c = a.Fraction.CompareTo(b.Fraction);
            return c != 0 ? c : a.Shape.Id.CompareTo(b.Shape.Id);
        });
    }

    /// <summary>The shapes whose bounds overlap the box. Sensors are included.</summary>
    public void OverlapBox(in Aabb box, CollisionFilter filter, List<ShapeInstance> result)
    {
        result.Clear();
        foreach (var shape in _shapes)
        {
            if (filter.ShouldCollide(shape.Filter) && shape.Bounds.Expanded(-Settings.SpeculativeContactDistance).Overlaps(box))
            {
                result.Add(shape);
            }
        }
    }

    /// <summary>The shapes that a convex shape placed at <paramref name="xf"/> overlaps (touching counts). Sensors are included.</summary>
    public void OverlapShape(ConvexShape3D query, in Xf xf, CollisionFilter filter, List<ShapeInstance> result)
    {
        result.Clear();
        var bounds = query.LocalBounds.Transformed(xf.P, xf.Q);
        foreach (var shape in _shapes)
        {
            if (!filter.ShouldCollide(shape.Filter) || !shape.Bounds.Overlaps(bounds))
            {
                continue;
            }

            if (OverlapsShape(query, xf, bounds, shape, 0f, out _))
            {
                result.Add(shape);
            }
        }
    }

    /// <summary>
    /// The surfaces within <paramref name="maxSeparation"/> of a convex shape placed at <paramref name="xf"/>, as planes the shape can be pushed out of. Sensors are ignored.
    /// </summary>
    public void CollidePlanes(ConvexShape3D query, in Xf xf, float maxSeparation, CollisionFilter filter, List<ContactPlane3D> planes)
    {
        planes.Clear();
        var bounds = query.LocalBounds.Transformed(xf.P, xf.Q).Expanded(maxSeparation);
        foreach (var shape in _shapes)
        {
            if (shape.Sensor || !filter.ShouldCollide(shape.Filter) || !shape.Bounds.Overlaps(bounds))
            {
                continue;
            }

            var xs = shape.WorldTransform();
            if (shape.Shape is ConvexShape3D convex)
            {
                if (Narrowphase.Collide(query, xf, convex, xs, maxSeparation, false, _manifold, Simd))
                {
                    planes.Add(new ContactPlane3D(-_manifold.Normal, -_manifold.Depth, shape));
                }
            }
            else if (shape.Shape is MeshShape3D mesh)
            {
                QueryMesh(mesh, xs, bounds);
                foreach (var t in _triangles)
                {
                    LoadTriangle(mesh, t);
                    if (Narrowphase.Collide(query, xf, _triangle, xs, maxSeparation, true, _manifold, Simd) && FixInternalEdge(mesh, t, xs, xf, query))
                    {
                        planes.Add(new ContactPlane3D(-_manifold.Normal, -_manifold.Depth, shape));
                    }
                }
            }
        }

        planes.Sort(static (a, b) =>
        {
            var c = a.Separation.CompareTo(b.Separation);
            return c != 0 ? c : a.Shape.Id.CompareTo(b.Shape.Id);
        });
    }

    /// <summary>Moves a convex shape along <paramref name="translation"/> and reports the first shape it touches: the fraction of the move, and the surface normal facing the shape.</summary>
    public bool CastShape(ConvexShape3D query, in Xf xf, Vector3 translation, CollisionFilter filter, out QueryHit3D hit)
    {
        hit = default;
        var length = Jm.Length(translation);
        if (!(length > 0f))
        {
            return false;
        }

        var direction = translation / length;
        var bounds = query.LocalBounds.Transformed(xf.P, xf.Q);
        var end = bounds.Transformed(translation, Quaternion.Identity);
        bounds.Encapsulate(end.Min);
        bounds.Encapsulate(end.Max);
        var best = float.MaxValue;
        foreach (var shape in _shapes)
        {
            if (shape.Sensor || !filter.ShouldCollide(shape.Filter) || !shape.Bounds.Overlaps(bounds))
            {
                continue;
            }

            var xs = shape.WorldTransform();
            if (shape.Shape is ConvexShape3D convex)
            {
                Consider(query, xf, translation, direction, convex, xs, shape, ref best, ref hit);
            }
            else if (shape.Shape is MeshShape3D mesh)
            {
                QueryMesh(mesh, xs, bounds);
                foreach (var t in _triangles)
                {
                    LoadTriangle(mesh, t);
                    Consider(query, xf, translation, direction, _triangle, xs, shape, ref best, ref hit);
                }
            }
        }

        return best < float.MaxValue;
    }

    private void Consider(ConvexShape3D query, in Xf xf, Vector3 translation, Vector3 direction, ConvexShape3D target, in Xf xt, ShapeInstance shape, ref float best, ref QueryHit3D hit)
    {
        // A shape that is only touched while moving along its surface (or away from it) is not in the way.
        if (!CastConvex(query, xf, translation, target, xt, out var fraction, out var normal) || fraction >= best || Vector3.Dot(normal, direction) <= 1e-3f)
        {
            return;
        }

        var moved = new Xf(xf.P + (translation * fraction), xf.Q);
        var point = moved.P;
        if (Gjk.Distance(query, moved, target, xt, Simd, out _, out var onTarget, out var overlapping) > 0f && !overlapping)
        {
            point = onTarget - (normal * target.Radius);
        }

        best = fraction;
        hit = new QueryHit3D(shape, point, -normal, fraction);
    }

    private bool OverlapsShape(ConvexShape3D query, in Xf xq, in Aabb bounds, ShapeInstance shape, float maxSeparation, out float depth)
    {
        depth = 0f;
        var xs = shape.WorldTransform();
        if (shape.Shape is ConvexShape3D convex)
        {
            if (Narrowphase.Collide(query, xq, convex, xs, maxSeparation, false, _manifold, Simd) && _manifold.Depth >= -maxSeparation)
            {
                depth = _manifold.Depth;
                return true;
            }

            return false;
        }

        if (shape.Shape is MeshShape3D mesh)
        {
            QueryMesh(mesh, xs, bounds);
            foreach (var t in _triangles)
            {
                LoadTriangle(mesh, t);
                if (Narrowphase.Collide(query, xq, _triangle, xs, maxSeparation, false, _manifold, Simd) && _manifold.Depth >= -maxSeparation)
                {
                    depth = _manifold.Depth;
                    return true;
                }
            }
        }

        return false;
    }
}
