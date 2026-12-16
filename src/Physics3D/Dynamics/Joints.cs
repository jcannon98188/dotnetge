using System;
using System.Numerics;

namespace DotNetGE.Physics3D;

/// <summary>A row of a constraint's Jacobian: <c>Cdot = V1 . v1 + W1 . w1 + V2 . v2 + W2 . w2</c>.</summary>
internal struct JacobianRow
{
    public Vector3 V1;
    public Vector3 W1;
    public Vector3 V2;
    public Vector3 W2;

    public readonly float Velocity(RigidBody a, RigidBody b) =>
        Jm.Dot(V1, a.LinearVelocity) + Jm.Dot(W1, a.AngularVelocity) + Jm.Dot(V2, b.LinearVelocity) + Jm.Dot(W2, b.AngularVelocity);

    public readonly float InverseMass(RigidBody a, RigidBody b) =>
        (a.InverseMass * Jm.LengthSq(V1)) + Jm.Dot(W1, a.InverseInertiaWorld.Mul(W1)) + (b.InverseMass * Jm.LengthSq(V2)) + Jm.Dot(W2, b.InverseInertiaWorld.Mul(W2));

    public readonly void ApplyVelocity(RigidBody a, RigidBody b, float lambda)
    {
        a.LinearVelocity += V1 * (a.InverseMass * lambda);
        a.AngularVelocity += a.InverseInertiaWorld.Mul(W1) * lambda;
        b.LinearVelocity += V2 * (b.InverseMass * lambda);
        b.AngularVelocity += b.InverseInertiaWorld.Mul(W2) * lambda;
    }

    public readonly void ApplyPosition(RigidBody a, RigidBody b, float lambda)
    {
        a.Position += V1 * (a.InverseMass * lambda);
        a.Rotation = Jm.AddRotation(a.Rotation, a.InverseInertiaWorld.Mul(W1) * lambda);
        b.Position += V2 * (b.InverseMass * lambda);
        b.Rotation = Jm.AddRotation(b.Rotation, b.InverseInertiaWorld.Mul(W2) * lambda);
        a.UpdateWorldInertia();
        b.UpdateWorldInertia();
    }
}

/// <summary>Up to three equality rows solved together: the 3x3 block is inverted, so a point constraint converges in one iteration instead of three.</summary>
internal sealed class RowBlock
{
    public int N;
    public readonly JacobianRow[] Rows = new JacobianRow[3];
    public readonly float[] Total = new float[3];
    private readonly float[] _inverse = new float[9];

    public void Prepare(RigidBody a, RigidBody b)
    {
        Span<float> k = stackalloc float[9];
        for (var i = 0; i < N; i++)
        {
            for (var j = 0; j < N; j++)
            {
                var ri = Rows[i];
                var rj = Rows[j];
                k[(3 * i) + j] = (a.InverseMass * Jm.Dot(ri.V1, rj.V1)) + Jm.Dot(ri.W1, a.InverseInertiaWorld.Mul(rj.W1))
                    + (b.InverseMass * Jm.Dot(ri.V2, rj.V2)) + Jm.Dot(ri.W2, b.InverseInertiaWorld.Mul(rj.W2));
            }
        }

        Invert(k, _inverse, N);
    }

    public void Warm(RigidBody a, RigidBody b, float ratio)
    {
        for (var i = 0; i < N; i++)
        {
            Total[i] *= ratio;
            Rows[i].ApplyVelocity(a, b, Total[i]);
        }
    }

    public void SolveVelocity(RigidBody a, RigidBody b, ReadOnlySpan<float> bias)
    {
        Span<float> cdot = stackalloc float[3];
        for (var i = 0; i < N; i++)
        {
            cdot[i] = Rows[i].Velocity(a, b) + (bias.Length > i ? bias[i] : 0f);
        }

        for (var i = 0; i < N; i++)
        {
            var lambda = 0f;
            for (var j = 0; j < N; j++)
            {
                lambda -= _inverse[(3 * i) + j] * cdot[j];
            }

            Total[i] += lambda;
            Rows[i].ApplyVelocity(a, b, lambda);
        }
    }

    /// <summary>Moves the bodies so the position error <paramref name="error"/> (one entry per row) shrinks by the Baumgarte factor.</summary>
    public void SolvePosition(RigidBody a, RigidBody b, ReadOnlySpan<float> error, float baumgarte)
    {
        Span<float> lambda = stackalloc float[3];
        for (var i = 0; i < N; i++)
        {
            var l = 0f;
            for (var j = 0; j < N; j++)
            {
                l -= _inverse[(3 * i) + j] * error[j];
            }

            lambda[i] = l * baumgarte;
        }

        for (var i = 0; i < N; i++)
        {
            Rows[i].ApplyPosition(a, b, lambda[i]);
        }
    }

    /// <summary>The inverse of the leading n x n block of the symmetric matrix <paramref name="k"/> (row stride 3); a singular block gives zeros.</summary>
    private static void Invert(ReadOnlySpan<float> k, Span<float> result, int n)
    {
        result.Clear();
        if (n == 0)
        {
            return;
        }

        if (n == 1)
        {
            result[0] = k[0] > 0f ? 1f / k[0] : 0f;
            return;
        }

        if (n == 2)
        {
            var det = (k[0] * k[4]) - (k[1] * k[3]);
            if (det == 0f)
            {
                return;
            }

            var d = 1f / det;
            result[0] = k[4] * d;
            result[1] = -k[1] * d;
            result[3] = -k[3] * d;
            result[4] = k[0] * d;
            return;
        }

        var m = new M3(new Vector3(k[0], k[3], k[6]), new Vector3(k[1], k[4], k[7]), new Vector3(k[2], k[5], k[8])).Inverse();
        result[0] = m.C0.X; result[3] = m.C0.Y; result[6] = m.C0.Z;
        result[1] = m.C1.X; result[4] = m.C1.Y; result[7] = m.C1.Z;
        result[2] = m.C2.X; result[5] = m.C2.Y; result[8] = m.C2.Z;
    }
}

/// <summary>One inequality or motor row with an accumulated impulse limited to a range.</summary>
internal struct LimitRow
{
    public JacobianRow Row;
    public float EffectiveMass;
    public float Total;
    public float Min;
    public float Max;

    public void Prepare(RigidBody a, RigidBody b, float min, float max)
    {
        var inv = Row.InverseMass(a, b);
        EffectiveMass = inv > 0f ? 1f / inv : 0f;
        Min = min;
        Max = max;
        Total = Jm.Clamp(Total, min, max);
    }

    public readonly void Warm(RigidBody a, RigidBody b, float ratio) => Row.ApplyVelocity(a, b, Total * ratio);

    public void SolveVelocity(RigidBody a, RigidBody b, float target)
    {
        var lambda = -EffectiveMass * (Row.Velocity(a, b) - target);
        var total = Jm.Clamp(Total + lambda, Min, Max);
        lambda = total - Total;
        Total = total;
        if (lambda != 0f)
        {
            Row.ApplyVelocity(a, b, lambda);
        }
    }

    /// <summary>Corrects <paramref name="error"/> (the violation, in the units of the row's constraint function) by moving the bodies.</summary>
    public readonly void SolvePosition(RigidBody a, RigidBody b, float error, float baumgarte)
    {
        var inv = Row.InverseMass(a, b);
        if (inv <= 0f)
        {
            return;
        }

        Row.ApplyPosition(a, b, -baumgarte * error / inv);
    }
}

/// <summary>What a joint is made of: the equality blocks and the limit and motor rows its kind adds.</summary>
internal enum JointKind
{
    Point,
    Hinge,
    Slider,
    Fixed,
    Distance,
    Cone,
}

/// <summary>The settings a joint is built from, everything in world space at the moment the joint is made (as Jolt's "world space" constraint settings are).</summary>
internal struct JointDefinition
{
    public JointKind Kind;
    public Vector3 Anchor;
    public Vector3 Anchor2;
    public Vector3 Axis;
    public Vector3 NormalAxis;
    public float MinLimit;
    public float MaxLimit;
    public bool HasLimits;
    public float MotorSpeed;
    public float MotorMaxForce;
    public bool HasMotor;
    public float MinDistance;
    public float MaxDistance;
    public float ConeHalfAngle;

    /// <summary>A definition of <paramref name="kind"/> with no limits, no motor, and a distance joint that keeps the distance it is made with.</summary>
    public static JointDefinition New(JointKind kind) => new()
    {
        Kind = kind,
        Axis = Vector3.UnitZ,
        NormalAxis = Vector3.UnitX,
        MinLimit = float.MinValue,
        MaxLimit = float.MaxValue,
        MinDistance = -1f,
        MaxDistance = -1f,
        ConeHalfAngle = MathF.PI,
    };
}

/// <summary>Where a joint attaches to each of its two bodies, in the bodies' own frames: anchors, the hinge or slider axis, a perpendicular for the angle reference, the rest rotation, the rest distance.</summary>
internal struct JointFrames
{
    public Vector3 Anchor1;
    public Vector3 Anchor2;
    public Vector3 Axis1;
    public Vector3 Axis2;
    public Vector3 Normal1;
    public Vector3 Normal2;
    public Quaternion InitialRotation;
    public float RestDistance;
}

/// <summary>A joint between two bodies (the ground is a static body): point, hinge, slider, fixed, distance and cone, with limits and velocity motors where the kind has them.</summary>
internal sealed class Joint : JointConstraint
{
    private readonly JointKind _kind;
    private readonly Vector3 _localAnchor1;
    private readonly Vector3 _localAnchor2;
    private readonly Vector3 _localAxis1;
    private readonly Vector3 _localAxis2;
    private readonly Vector3 _localNormal1;
    private readonly Vector3 _localNormal2;
    private readonly Quaternion _initialRotation;
    private readonly float _min;
    private readonly float _max;
    private readonly bool _hasLimits;
    private readonly float _motorSpeed;
    private readonly float _motorMax;
    private readonly bool _hasMotor;
    private readonly float _minDistance;
    private readonly float _maxDistance;
    private readonly float _coneCos;
    private readonly RowBlock _position = new();
    private readonly RowBlock _rotation = new();
    private LimitRow _limit;
    private LimitRow _motor;
    private float _dt;

    public Joint(RigidBody a, RigidBody b, in JointDefinition d)
        : this(a, b, d, FramesFromWorld(a, b, d))
    {
    }

    /// <summary>A joint whose attachment frames are given in each body's own space (the centre of mass frame), not derived from the bodies' current poses.</summary>
    public Joint(RigidBody a, RigidBody b, in JointDefinition d, in JointFrames f)
        : base(a, b)
    {
        _kind = d.Kind;
        _localAnchor1 = f.Anchor1;
        _localAnchor2 = f.Anchor2;
        _localAxis1 = f.Axis1;
        _localAxis2 = f.Axis2;
        _localNormal1 = f.Normal1;
        _localNormal2 = f.Normal2;
        _initialRotation = f.InitialRotation;
        _min = d.MinLimit;
        _max = d.MaxLimit;
        _hasLimits = d.HasLimits;
        _motorSpeed = d.MotorSpeed;
        _motorMax = d.MotorMaxForce;
        _hasMotor = d.HasMotor;
        _minDistance = d.MinDistance < 0f ? f.RestDistance : d.MinDistance;
        _maxDistance = d.MaxDistance < 0f ? f.RestDistance : d.MaxDistance;
        _coneCos = MathF.Cos(d.ConeHalfAngle);
    }

    private static JointFrames FramesFromWorld(RigidBody a, RigidBody b, in JointDefinition d)
    {
        var axis = Jm.Normalize(d.Axis);
        var normal = d.NormalAxis;
        if (Jm.LengthSq(normal) < 1e-12f || MathF.Abs(Jm.Dot(Jm.Normalize(normal), axis)) > 0.999f)
        {
            normal = Jm.Perpendicular(axis);
        }

        normal = Jm.Normalize(normal - (axis * Jm.Dot(normal, axis)));
        var anchor2 = d.Kind == JointKind.Distance ? d.Anchor2 : d.Anchor;
        return new JointFrames
        {
            Anchor1 = Jm.RotateInverse(a.Rotation, d.Anchor - a.Position),
            Anchor2 = Jm.RotateInverse(b.Rotation, anchor2 - b.Position),
            Axis1 = Jm.RotateInverse(a.Rotation, axis),
            Axis2 = Jm.RotateInverse(b.Rotation, axis),
            Normal1 = Jm.RotateInverse(a.Rotation, normal),
            Normal2 = Jm.RotateInverse(b.Rotation, normal),
            InitialRotation = Jm.Mul(Jm.Conjugate(a.Rotation), b.Rotation),
            RestDistance = Jm.Length(anchor2 - d.Anchor),
        };
    }

    private Vector3 R1 => Jm.Rotate(BodyA.Rotation, _localAnchor1);

    private Vector3 R2 => Jm.Rotate(BodyB.Rotation, _localAnchor2);

    public override void Setup(float dt, SolverSettings settings)
    {
        _dt = dt;
        BuildRows();
        _position.Prepare(BodyA, BodyB);
        _rotation.Prepare(BodyA, BodyB);
        PrepareLimits();
    }

    public override void WarmStart()
    {
        _position.Warm(BodyA, BodyB, 1f);
        _rotation.Warm(BodyA, BodyB, 1f);
        if (_kind is JointKind.Hinge or JointKind.Slider)
        {
            if (_hasMotor)
            {
                _motor.Warm(BodyA, BodyB, 1f);
            }

            if (_hasLimits)
            {
                _limit.Warm(BodyA, BodyB, 1f);
            }
        }
        else if (_kind is JointKind.Distance or JointKind.Cone)
        {
            _limit.Warm(BodyA, BodyB, 1f);
        }
    }

    public override void SolveVelocity(int iterations)
    {
        var axial = _kind is JointKind.Hinge or JointKind.Slider;
        if (axial && _hasMotor)
        {
            _motor.SolveVelocity(BodyA, BodyB, _motorSpeed);
        }

        _rotation.SolveVelocity(BodyA, BodyB, default);
        _position.SolveVelocity(BodyA, BodyB, default);
        if ((axial && _hasLimits) || _kind is JointKind.Distance or JointKind.Cone)
        {
            _limit.SolveVelocity(BodyA, BodyB, 0f);
        }
    }

    public override bool SolvePosition(SolverSettings settings)
    {
        var a = BodyA;
        var b = BodyB;
        BuildRows();
        Span<float> error = stackalloc float[3];
        var moved = false;
        if (_rotation.N > 0)
        {
            RotationError(error);
            _rotation.Prepare(a, b);
            _rotation.SolvePosition(a, b, error, settings.Baumgarte);
            moved = true;
        }

        BuildRows();
        if (_position.N > 0)
        {
            PositionError(error);
            _position.Prepare(a, b);
            _position.SolvePosition(a, b, error, settings.Baumgarte);
            moved = true;
        }

        BuildRows();
        switch (_kind)
        {
            case JointKind.Hinge when _hasLimits:
            {
                var theta = HingeAngle();
                if (theta < _min || theta > _max)
                {
                    PrepareLimits();
                    _limit.SolvePosition(a, b, theta < _min ? theta - _min : theta - _max, settings.Baumgarte);
                    moved = true;
                }

                break;
            }

            case JointKind.Slider when _hasLimits:
            {
                var x = SliderPosition();
                if (x < _min || x > _max)
                {
                    PrepareLimits();
                    _limit.SolvePosition(a, b, x < _min ? x - _min : x - _max, settings.Baumgarte);
                    moved = true;
                }

                break;
            }

            case JointKind.Distance:
            {
                var d = Jm.Length((b.Position + R2) - (a.Position + R1));
                var excess = d < _minDistance ? d - _minDistance : (d > _maxDistance ? d - _maxDistance : 0f);
                if (excess != 0f)
                {
                    PrepareLimits();
                    _limit.SolvePosition(a, b, excess, settings.Baumgarte);
                    moved = true;
                }

                break;
            }

            case JointKind.Cone:
            {
                var excess = ConeExcess();
                if (excess > 0f)
                {
                    PrepareLimits();
                    _limit.SolvePosition(a, b, excess, settings.Baumgarte);
                    moved = true;
                }

                break;
            }
        }

        return moved;
    }

    // ---------------------------------------------------------------------------------------------------------------------------------------------------------------

    private void BuildRows()
    {
        var a = BodyA;
        var b = BodyB;
        var r1 = R1;
        var r2 = R2;
        _position.N = 0;
        _rotation.N = 0;
        switch (_kind)
        {
            case JointKind.Point:
            case JointKind.Cone:
                PointRows(r1, r2);
                break;
            case JointKind.Hinge:
            {
                PointRows(r1, r2);
                var a1 = Jm.Rotate(a.Rotation, _localAxis1);
                var a2 = Jm.Rotate(b.Rotation, _localAxis2);
                var b2 = Jm.Normalize(Jm.Perpendicular(a2));
                var c2 = Jm.Cross(a2, b2);
                _rotation.N = 2;
                SetAngular(0, Jm.Cross(b2, a1));
                SetAngular(1, Jm.Cross(c2, a1));
                break;
            }

            case JointKind.Fixed:
                PointRows(r1, r2);
                RotationRows();
                break;
            case JointKind.Slider:
            {
                var axis = Jm.Rotate(a.Rotation, _localAxis1);
                var n1 = Jm.Normalize(Jm.Perpendicular(axis));
                var n2 = Jm.Cross(axis, n1);
                var u = (b.Position + r2) - (a.Position + r1);
                _position.N = 2;
                SetLinear(_position, 0, n1, r1 + u, r2);
                SetLinear(_position, 1, n2, r1 + u, r2);
                RotationRows();
                break;
            }

            case JointKind.Distance:
                break;
        }

        // Distance has no block, only its limit row.
    }

    private void PointRows(Vector3 r1, Vector3 r2)
    {
        _position.N = 3;
        SetLinear(_position, 0, Vector3.UnitX, r1, r2);
        SetLinear(_position, 1, Vector3.UnitY, r1, r2);
        SetLinear(_position, 2, Vector3.UnitZ, r1, r2);
    }

    private static void SetLinear(RowBlock block, int i, Vector3 axis, Vector3 r1, Vector3 r2)
    {
        block.Rows[i] = new JacobianRow { V1 = -axis, W1 = -Jm.Cross(r1, axis), V2 = axis, W2 = Jm.Cross(r2, axis) };
    }

    private void SetAngular(int i, Vector3 axis)
    {
        _rotation.Rows[i] = new JacobianRow { W1 = -axis, W2 = axis };
    }

    private void RotationRows()
    {
        _rotation.N = 3;
        SetAngular(0, Vector3.UnitX);
        SetAngular(1, Vector3.UnitY);
        SetAngular(2, Vector3.UnitZ);
    }

    private void PositionError(Span<float> error)
    {
        var a = BodyA;
        var b = BodyB;
        var r1 = R1;
        var r2 = R2;
        var d = (b.Position + r2) - (a.Position + r1);
        if (_kind == JointKind.Slider)
        {
            var axis = Jm.Rotate(a.Rotation, _localAxis1);
            var n1 = Jm.Normalize(Jm.Perpendicular(axis));
            var n2 = Jm.Cross(axis, n1);
            error[0] = Jm.Dot(n1, d);
            error[1] = Jm.Dot(n2, d);
            return;
        }

        error[0] = d.X;
        error[1] = d.Y;
        error[2] = d.Z;
    }

    private void RotationError(Span<float> error)
    {
        var a = BodyA;
        var b = BodyB;
        if (_kind == JointKind.Hinge)
        {
            var a1 = Jm.Rotate(a.Rotation, _localAxis1);
            var a2 = Jm.Rotate(b.Rotation, _localAxis2);
            var b2 = Jm.Normalize(Jm.Perpendicular(a2));
            var c2 = Jm.Cross(a2, b2);
            error[0] = Jm.Dot(a1, b2);
            error[1] = Jm.Dot(a1, c2);
            return;
        }

        // Fixed rotation: the rotation that carries body 1 (turned by the initial relative rotation) to body 2.
        var target = Jm.Mul(a.Rotation, _initialRotation);
        var e = Jm.ToRotationVector(Jm.Mul(b.Rotation, Jm.Conjugate(target)));
        error[0] = e.X;
        error[1] = e.Y;
        error[2] = e.Z;
    }

    private float HingeAngle()
    {
        var a1 = Jm.Rotate(BodyA.Rotation, _localAxis1);
        var n1 = Jm.Rotate(BodyA.Rotation, _localNormal1);
        var n2 = Jm.Rotate(BodyB.Rotation, _localNormal2);
        return MathF.Atan2(Jm.Dot(Jm.Cross(n1, n2), a1), Jm.Dot(n1, n2));
    }

    private float SliderPosition()
    {
        var axis = Jm.Rotate(BodyA.Rotation, _localAxis1);
        return Jm.Dot(axis, (BodyB.Position + R2) - (BodyA.Position + R1));
    }

    private float ConeExcess()
    {
        var a1 = Jm.Rotate(BodyA.Rotation, _localAxis1);
        var a2 = Jm.Rotate(BodyB.Rotation, _localAxis2);
        var cos = Jm.Clamp(Jm.Dot(a1, a2), -1f, 1f);
        return MathF.Acos(cos) - MathF.Acos(_coneCos);
    }

    /// <summary>A range limit pushes only when the value is outside the range, and only back towards it.</summary>
    private void PrepareRange(float value)
    {
        if (!_hasLimits || (value >= _min && value <= _max))
        {
            _limit.Prepare(BodyA, BodyB, 0f, 0f);
        }
        else if (value < _min)
        {
            _limit.Prepare(BodyA, BodyB, 0f, float.MaxValue);
        }
        else
        {
            _limit.Prepare(BodyA, BodyB, float.MinValue, 0f);
        }
    }

    private void PrepareLimits()
    {
        var a = BodyA;
        var b = BodyB;
        var r1 = R1;
        var r2 = R2;
        switch (_kind)
        {
            case JointKind.Hinge:
            {
                var axis = Jm.Rotate(a.Rotation, _localAxis1);
                var row = new JacobianRow { W1 = -axis, W2 = axis };
                _motor.Row = row;
                _motor.Prepare(a, b, -_motorMax * _dt, _motorMax * _dt);
                _limit.Row = row;
                var theta = HingeAngle();
                PrepareRange(theta);

                break;
            }

            case JointKind.Slider:
            {
                var axis = Jm.Rotate(a.Rotation, _localAxis1);
                var u = (b.Position + r2) - (a.Position + r1);
                var row = new JacobianRow { V1 = -axis, W1 = -Jm.Cross(r1 + u, axis), V2 = axis, W2 = Jm.Cross(r2, axis) };
                _motor.Row = row;
                _motor.Prepare(a, b, -_motorMax * _dt, _motorMax * _dt);
                _limit.Row = row;
                var x = SliderPosition();
                PrepareRange(x);

                break;
            }

            case JointKind.Distance:
            {
                var d = (b.Position + r2) - (a.Position + r1);
                var len = Jm.Length(d);
                var n = len > 1e-9f ? d / len : Vector3.UnitY;
                _limit.Row = new JacobianRow { V1 = -n, W1 = -Jm.Cross(r1, n), V2 = n, W2 = Jm.Cross(r2, n) };
                if (_minDistance == _maxDistance)
                {
                    _limit.Prepare(a, b, float.MinValue, float.MaxValue);
                }
                else if (len < _minDistance)
                {
                    _limit.Prepare(a, b, 0f, float.MaxValue);
                }
                else if (len > _maxDistance)
                {
                    _limit.Prepare(a, b, float.MinValue, 0f);
                }
                else
                {
                    _limit.Prepare(a, b, 0f, 0f);
                }

                break;
            }

            case JointKind.Cone:
            {
                var a1 = Jm.Rotate(a.Rotation, _localAxis1);
                var a2 = Jm.Rotate(b.Rotation, _localAxis2);
                var cross = Jm.Cross(a1, a2);
                var l = Jm.Length(cross);
                var k = l > 1e-9f ? cross / l : Vector3.UnitX;
                _limit.Row = new JacobianRow { W1 = -k, W2 = k };
                if (ConeExcess() > 0f)
                {
                    _limit.Prepare(a, b, float.MinValue, 0f);
                }
                else
                {
                    _limit.Prepare(a, b, 0f, 0f);
                }

                break;
            }
        }
    }
}
