using System;
using System.Numerics;

namespace DotNetGE.Physics3D;

/// <summary>The solver constants, the defaults of Jolt Physics' PhysicsSettings (v5.3.0).</summary>
internal sealed class SolverSettings
{
    public int VelocitySteps = 10;
    public int PositionSteps = 2;
    public float Baumgarte = 0.2f;
    public float PenetrationSlop = 0.02f;
    public float SpeculativeContactDistance = 0.02f;
    public float MaxPenetrationDistance = 0.2f;
    public float MinVelocityForRestitution = 1.0f;
    public float TimeBeforeSleep = 0.5f;
    public float PointVelocitySleepThreshold = 0.03f;
    public float LinearCastThreshold = 0.75f;
    public float LinearCastMaxPenetration = 0.25f;
    public float WarmStartRatio = 1f;
}

/// <summary>
/// One scalar constraint along a direction between two bodies, solved the way Jolt's AxisConstraintPart does: the Jacobian row is <c>[n, r1 x n, -n, -(r2 x n)]</c> and the
/// accumulated impulse is clamped between limits.
/// </summary>
internal struct AxisPart
{
    public Vector3 R1xN;
    public Vector3 R2xN;
    public Vector3 InvI1R1xN;
    public Vector3 InvI2R2xN;
    public float EffectiveMass;
    public float TotalLambda;

    public void Calculate(RigidBody a, RigidBody b, Vector3 r1, Vector3 r2, Vector3 n)
    {
        R1xN = Jm.Cross(r1, n);
        R2xN = Jm.Cross(r2, n);
        InvI1R1xN = a.InverseInertiaWorld.Mul(R1xN);
        InvI2R2xN = b.InverseInertiaWorld.Mul(R2xN);
        var inv = a.InverseMass + Jm.Dot(R1xN, InvI1R1xN) + b.InverseMass + Jm.Dot(R2xN, InvI2R2xN);
        EffectiveMass = inv > 0f ? 1f / inv : 0f;
    }

    public void Warm(RigidBody a, RigidBody b, Vector3 n, float ratio)
    {
        TotalLambda *= ratio;
        Apply(a, b, n, TotalLambda);
    }

    /// <summary>Applies the impulse <paramref name="lambda"/> along the axis: the first body is pushed against it, the second along it.</summary>
    public readonly void Apply(RigidBody a, RigidBody b, Vector3 n, float lambda)
    {
        a.LinearVelocity -= n * (a.InverseMass * lambda);
        a.AngularVelocity -= InvI1R1xN * lambda;
        b.LinearVelocity += n * (b.InverseMass * lambda);
        b.AngularVelocity += InvI2R2xN * lambda;
    }

    public readonly float RelativeVelocity(RigidBody a, RigidBody b, Vector3 n) =>
        Jm.Dot(n, a.LinearVelocity - b.LinearVelocity) + Jm.Dot(R1xN, a.AngularVelocity) - Jm.Dot(R2xN, b.AngularVelocity);

    public bool Solve(RigidBody a, RigidBody b, Vector3 n, float min, float max, float bias = 0f)
    {
        var jv = RelativeVelocity(a, b, n);
        var lambda = EffectiveMass * (jv - bias);
        var total = Jm.Clamp(TotalLambda + lambda, min, max);
        lambda = total - TotalLambda;
        TotalLambda = total;
        if (lambda == 0f)
        {
            return false;
        }

        Apply(a, b, n, lambda);
        return true;
    }
}

/// <summary>One point of a contact: where it is in each body's centre-of-mass frame, and the three impulses that hold it.</summary>
internal struct ContactPoint3D
{
    public Vector3 LocalA;
    public Vector3 LocalB;
    public AxisPart Normal;
    public AxisPart Friction1;
    public AxisPart Friction2;
}

/// <summary>The identity of a contact between two shapes: the shapes' ordinals and, for a mesh, the triangle.</summary>
internal readonly record struct PairKey(int A, int B, int Sub);

/// <summary>The contact between two shapes: a normal from the first body to the second, friction and restitution, and up to four points.</summary>
internal sealed class ContactConstraint
{
    public ShapeInstance A = null!;
    public ShapeInstance B = null!;
    public RigidBody BodyA = null!;
    public RigidBody BodyB = null!;
    public PairKey Key;
    public Vector3 Normal;
    public Vector3 Tangent1;
    public Vector3 Tangent2;
    public float Friction;
    public float Restitution;
    public int Count;
    public readonly ContactPoint3D[] Points = new ContactPoint3D[Manifold3D.MaxPoints];

    public void Setup(float dt, Vector3 gravity, SolverSettings s)
    {
        Tangent1 = Perpendicular(Normal);
        Tangent2 = Jm.Cross(Normal, Tangent1);
        // The velocity the bodies gained from gravity this step must not count as impact speed: restitution would turn a resting contact into a vibration.
        var gravityStep = gravity * dt;
        var relGravity = Jm.Dot(Normal, (gravityStep * (BodyB.IsDynamic ? BodyB.GravityScale : 0f)) - (gravityStep * (BodyA.IsDynamic ? BodyA.GravityScale : 0f)));
        for (var i = 0; i < Count; i++)
        {
            ref var p = ref Points[i];
            var r1 = Jm.Rotate(BodyA.Rotation, p.LocalA);
            var r2 = Jm.Rotate(BodyB.Rotation, p.LocalB);
            var penetration = Jm.Dot((BodyA.Position + r1) - (BodyB.Position + r2), Normal);
            var v1 = BodyA.LinearVelocity + Jm.Cross(BodyA.AngularVelocity, r1);
            var v2 = BodyB.LinearVelocity + Jm.Cross(BodyB.AngularVelocity, r2);
            var normalVelocity = Jm.Dot(Normal, v2 - v1);
            var bias = MathF.Max(0f, -penetration / dt);
            if (Restitution > 0f && normalVelocity < -s.MinVelocityForRestitution)
            {
                bias = Restitution * (normalVelocity - relGravity);
            }

            p.Normal.Calculate(BodyA, BodyB, r1, r2, Normal);
            p.Friction1.Calculate(BodyA, BodyB, r1, r2, Tangent1);
            p.Friction2.Calculate(BodyA, BodyB, r1, r2, Tangent2);
            _bias[i] = bias;
        }
    }

    private readonly float[] _bias = new float[Manifold3D.MaxPoints];

    public void WarmStart(float ratio)
    {
        for (var i = 0; i < Count; i++)
        {
            ref var p = ref Points[i];
            p.Friction1.Warm(BodyA, BodyB, Tangent1, ratio);
            p.Friction2.Warm(BodyA, BodyB, Tangent2, ratio);
            p.Normal.Warm(BodyA, BodyB, Normal, ratio);
        }
    }

    /// <summary>Friction first, with the cone from the normal impulse of the previous iteration, then the non-penetration rows.</summary>
    public void SolveVelocity()
    {
        if (Friction > 0f)
        {
            for (var i = 0; i < Count; i++)
            {
                ref var p = ref Points[i];
                var max = Friction * p.Normal.TotalLambda;
                p.Friction1.Solve(BodyA, BodyB, Tangent1, -max, max);
                p.Friction2.Solve(BodyA, BodyB, Tangent2, -max, max);
            }
        }

        for (var i = 0; i < Count; i++)
        {
            ref var p = ref Points[i];
            p.Normal.Solve(BodyA, BodyB, Normal, 0f, float.MaxValue, _bias[i]);
        }
    }

    public bool SolvePosition(SolverSettings s)
    {
        var any = false;
        for (var i = 0; i < Count; i++)
        {
            ref var p = ref Points[i];
            var r1 = Jm.Rotate(BodyA.Rotation, p.LocalA);
            var r2 = Jm.Rotate(BodyB.Rotation, p.LocalB);
            var separation = Jm.Dot((BodyB.Position + r2) - (BodyA.Position + r1), Normal) + s.PenetrationSlop;
            separation = MathF.Max(separation, -s.MaxPenetrationDistance);
            if (separation >= 0f)
            {
                continue;
            }

            p.Normal.Calculate(BodyA, BodyB, r1, r2, Normal);
            var lambda = -s.Baumgarte * p.Normal.EffectiveMass * separation;
            BodyA.Position -= Normal * (BodyA.InverseMass * lambda);
            BodyA.Rotation = Jm.SubRotation(BodyA.Rotation, p.Normal.InvI1R1xN * lambda);
            BodyB.Position += Normal * (BodyB.InverseMass * lambda);
            BodyB.Rotation = Jm.AddRotation(BodyB.Rotation, p.Normal.InvI2R2xN * lambda);
            BodyA.UpdateWorldInertia();
            BodyB.UpdateWorldInertia();
            any = true;
        }

        return any;
    }

    public static Vector3 Perpendicular(Vector3 n)
    {
        if (MathF.Abs(n.X) > MathF.Abs(n.Y))
        {
            var len = MathF.Sqrt((n.X * n.X) + (n.Z * n.Z));
            return new Vector3(n.Z, 0f, -n.X) / len;
        }

        var l = MathF.Sqrt((n.Y * n.Y) + (n.Z * n.Z));
        return new Vector3(0f, n.Z, -n.Y) / l;
    }
}
