using System;
using System.Numerics;
using DotNetGE.Physics;

namespace DotNetGE.Physics3D;

/// <summary>
/// Continuous collision (Jolt's LinearCast motion quality): a Bullet body that moves further in a step than a fraction of its smallest feature is cast along that move against
/// the static and kinematic bodies; when it would end up inside one it is stopped where it touches (allowed to sink in by the penetration slop, like Jolt) and its velocity
/// is solved once against that contact, so a thin wall is not tunnelled through.
/// </summary>
internal sealed partial class PhysicsWorld3D
{
    private const int CastIterations = 64;
    private const float CastTouch = 1e-4f;

    private void ContinuousCollision(float dt)
    {
        var s = Settings;
        foreach (var body in _bodies)
        {
            if (!body.IsAwake || body.Type != BodyType.Dynamic || !body.Bullet || body.Shapes.Count == 0)
            {
                continue;
            }

            var delta = body.Position - body.StartPosition;
            var length = Jm.Length(delta);
            var inner = float.MaxValue;
            foreach (var shape in body.Shapes)
            {
                inner = MathF.Min(inner, shape.Shape.InnerRadius);
            }

            if (length <= s.LinearCastThreshold * inner)
            {
                continue;
            }

            if (!FindFirstHit(body, delta, length, out var mine, out var other, out var fraction, out var cos))
            {
                continue;
            }

            // The part of the move that would be inside the other body decides whether the speculative contacts can cope without the cast.
            if ((1f - fraction) * length * cos < s.LinearCastMaxPenetration * inner)
            {
                continue;
            }

            var along = MathF.Min(1f, fraction + (s.PenetrationSlop / (length * cos)));
            body.Position = body.StartPosition + (delta * along);
            body.UpdateWorldInertia();
            body.UpdateBounds(s.SpeculativeContactDistance);
            ResolveCast(mine, other, dt);
        }
    }

    private bool FindFirstHit(RigidBody body, Vector3 delta, float length, out ShapeInstance mine, out ShapeInstance other, out float bestFraction, out float bestCos)
    {
        mine = null!;
        other = null!;
        bestFraction = float.MaxValue;
        bestCos = 0f;
        var direction = delta / length;
        var startOrigin = body.StartPosition - Jm.Rotate(body.StartRotation, body.LocalCom);
        foreach (var shape in body.Shapes)
        {
            if (shape.Sensor || shape.Shape is not ConvexShape3D convex)
            {
                continue;
            }

            var xa = new Xf(startOrigin + Jm.Rotate(body.StartRotation, shape.LocalPosition), Jm.Mul(body.StartRotation, shape.LocalRotation));
            var swept = convex.LocalBounds.Transformed(xa.P, xa.Q);
            var end = swept.Transformed(delta, Quaternion.Identity);
            var sweptBounds = swept;
            sweptBounds.Encapsulate(end.Min);
            sweptBounds.Encapsulate(end.Max);
            foreach (var target in _shapes)
            {
                if (target.Body == body || target.Sensor || target.Body.Type == BodyType.Dynamic || !shape.Filter.ShouldCollide(target.Filter))
                {
                    continue;
                }

                if (!target.Bounds.Overlaps(sweptBounds))
                {
                    continue;
                }

                var xb = target.WorldTransform();
                if (target.Shape is ConvexShape3D other3)
                {
                    TryCast(convex, xa, delta, direction, other3, xb, shape, target, ref mine, ref other, ref bestFraction, ref bestCos);
                }
                else if (target.Shape is MeshShape3D mesh)
                {
                    QueryMesh(mesh, xb, sweptBounds);
                    var triangles = _triangles.ToArray();
                    foreach (var t in triangles)
                    {
                        LoadTriangle(mesh, t);
                        TryCast(convex, xa, delta, direction, _triangle, xb, shape, target, ref mine, ref other, ref bestFraction, ref bestCos);
                    }
                }
            }
        }

        return other != null;
    }

    private void TryCast(ConvexShape3D a, in Xf xa, Vector3 delta, Vector3 direction, ConvexShape3D b, in Xf xb, ShapeInstance shapeA, ShapeInstance shapeB, ref ShapeInstance mine, ref ShapeInstance other, ref float bestFraction, ref float bestCos)
    {
        if (!CastConvex(a, xa, delta, b, xb, out var fraction, out var normal) || fraction >= bestFraction)
        {
            return;
        }

        // How head on the hit is: the normal points from the moving shape to the other one.
        var cos = Vector3.Dot(normal, direction);
        if (cos <= 1e-3f)
        {
            return;
        }

        bestFraction = fraction;
        bestCos = cos;
        mine = shapeA;
        other = shapeB;
    }

    /// <summary>
    /// Moves <paramref name="a"/> along <paramref name="delta"/> by conservative advancement (the core distance, less the rounding radii, is how far it can go without touching).
    /// Returns false when it does not touch within the move or already overlaps at the start.
    /// </summary>
    private bool CastConvex(ConvexShape3D a, in Xf xa, Vector3 delta, ConvexShape3D b, in Xf xb, out float fraction, out Vector3 normal)
    {
        fraction = 0f;
        normal = default;
        var sum = a.Radius + b.Radius;
        var t = 0f;
        for (var i = 0; i < CastIterations; i++)
        {
            var moved = new Xf(xa.P + (delta * t), xa.Q);
            var d = Gjk.Distance(a, moved, b, xb, Simd, out var pa, out var pb, out var overlapping);
            if (overlapping)
            {
                return false;
            }

            var gap = d - sum;
            var n = (pb - pa) / d;
            if (gap <= CastTouch)
            {
                if (i == 0 && gap < -CastTouch)
                {
                    return false;
                }

                fraction = t;
                normal = n;
                return true;
            }

            var closing = Vector3.Dot(delta, n);
            if (closing <= 1e-9f)
            {
                return false;
            }

            t += gap / closing;
            if (t >= 1f)
            {
                return false;
            }
        }

        return false;
    }

    /// <summary>Builds the contact of the stopped body with what it hit and solves its velocity against it once.</summary>
    private void ResolveCast(ShapeInstance mine, ShapeInstance other, float dt)
    {
        var before = _constraints.Count;
        Collide(mine, other);
        for (var i = before; i < _constraints.Count; i++)
        {
            var c = _constraints[i];
            c.Setup(dt, Gravity, Settings);
            c.SolveVelocity();
        }
    }
}
