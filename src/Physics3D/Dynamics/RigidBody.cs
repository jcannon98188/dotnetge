using System;
using System.Collections.Generic;
using System.Numerics;
using DotNetGE.Physics;

namespace DotNetGE.Physics3D;

/// <summary>A shape attached to a body: its placement in the body's frame, its material and filter.</summary>
internal sealed class ShapeInstance
{
    public ShapeInstance(RigidBody body, Shape3D shape, Vector3 localPosition, Quaternion localRotation, float density, PhysicsMaterial material, CollisionFilter filter, bool sensor, long userData)
    {
        Body = body;
        Shape = shape;
        LocalPosition = localPosition;
        LocalRotation = localRotation;
        Density = density;
        Friction = material.Friction;
        Restitution = material.Restitution;
        Filter = filter;
        Sensor = sensor;
        UserData = userData;
    }

    public RigidBody Body { get; }

    public Shape3D Shape { get; }

    /// <summary>The shape's frame in the body's frame (the body origin, not its centre of mass).</summary>
    public Vector3 LocalPosition { get; }

    public Quaternion LocalRotation { get; }

    public float Density { get; }

    public float Friction { get; }

    public float Restitution { get; }

    public CollisionFilter Filter { get; }

    public bool Sensor { get; }

    public long UserData { get; }

    /// <summary>A stable ordinal: contact pairs are ordered and cached by it.</summary>
    public int Id { get; internal set; }

    /// <summary>The bounds in world space, after the last <see cref="RigidBody.UpdateBounds"/>.</summary>
    public Aabb Bounds;

    public Xf WorldTransform()
    {
        var q = Jm.Mul(Body.Rotation, LocalRotation);
        return new Xf(Body.Origin + Jm.Rotate(Body.Rotation, LocalPosition), q);
    }
}

/// <summary>
/// The engine's rigid body. Like Jolt it integrates the centre of mass, whose offset from the body origin follows from its shapes; the origin is what the ECS Pose names.
/// </summary>
internal sealed class RigidBody
{
    /// <summary>The Jolt default: Body::mLinearDamping and mAngularDamping.</summary>
    public const float DefaultDamping = 0.05f;

    public const float MaxLinearSpeed = 500f;

    public static readonly float MaxAngularSpeed = 0.25f * MathF.PI * 60f;

    private readonly List<ShapeInstance> _shapes = [];

    public RigidBody(BodyType type, Vector3 origin, Quaternion rotation)
    {
        Type = type;
        Rotation = Jm.Normalize(rotation);
        Position = origin;
        InertiaRotation = M3.Identity;
        UpdateWorldInertia();
    }

    public BodyType Type { get; set; }

    /// <summary>The ordinal the world gave the body: the order of everything that has to be deterministic.</summary>
    public int Id { get; internal set; } = -1;

    public long UserData { get; set; }

    /// <summary>The centre of mass in world space.</summary>
    public Vector3 Position;

    public Quaternion Rotation;

    /// <summary>The centre of mass and rotation at the start of the step, kept for continuous collision.</summary>
    public Vector3 StartPosition;

    public Quaternion StartRotation;

    public Vector3 LinearVelocity;

    public Vector3 AngularVelocity;

    /// <summary>The centre of mass in the body's frame.</summary>
    public Vector3 LocalCom { get; private set; }

    public float Mass { get; private set; }

    public float InverseMass;

    /// <summary>The inverse inertia about the principal axes of the body.</summary>
    public Vector3 InverseInertiaDiagonal;

    /// <summary>The principal axes of the body, as columns, in the body's frame.</summary>
    public M3 InertiaRotation;

    /// <summary>The inverse inertia tensor in world space.</summary>
    public M3 InverseInertiaWorld;

    public float LinearDamping { get; set; } = DefaultDamping;

    public float AngularDamping { get; set; } = DefaultDamping;

    public float GravityScale { get; set; } = 1f;

    public bool FixedRotation { get; set; }

    public bool Bullet { get; set; }

    public bool AllowSleeping { get; set; } = true;

    public bool IsAwake { get; set; } = true;

    public float SleepTime;

    public IReadOnlyList<ShapeInstance> Shapes => _shapes;

    internal Sphere[] SleepSpheres = new Sphere[3];

    internal Vector3[] SleepOffsets = new Vector3[3];

    internal int Island;

    internal int Slot;

    /// <summary>The body origin: the centre of mass moved back by the offset.</summary>
    public Vector3 Origin => Position - Jm.Rotate(Rotation, LocalCom);

    public bool IsDynamic => Type == BodyType.Dynamic;

    public ShapeInstance AddShape(Shape3D shape, Vector3 localPosition, Quaternion localRotation, float density, PhysicsMaterial material, CollisionFilter filter, bool sensor = false, long userData = 0)
    {
        var instance = new ShapeInstance(this, shape, localPosition, Jm.Normalize(localRotation), density, material, filter, sensor, userData);
        _shapes.Add(instance);
        return instance;
    }

    /// <summary>Recomputes mass, centre of mass and inertia from the shapes. The origin stays where it is.</summary>
    public void UpdateMass()
    {
        var origin = Origin;
        var total = 0f;
        var com = Vector3.Zero;
        Span<MassProps> props = _shapes.Count <= 16 ? stackalloc MassProps[_shapes.Count] : new MassProps[_shapes.Count];
        for (var i = 0; i < _shapes.Count; i++)
        {
            var s = _shapes[i];
            if (s.Sensor)
            {
                continue;
            }

            var p = s.Shape.ComputeMass(s.Density);
            props[i] = p;
            total += p.Mass;
            com += (s.LocalPosition + Jm.Rotate(s.LocalRotation, p.Com)) * p.Mass;
        }

        if (total > 0f)
        {
            com /= total;
        }
        else
        {
            // Shapes without volume (meshes): the centre of the bounds stands in as the point to integrate.
            com = Vector3.Zero;
        }

        var inertia = M3.Zero;
        for (var i = 0; i < _shapes.Count; i++)
        {
            var s = _shapes[i];
            if (s.Sensor || props[i].Mass <= 0f)
            {
                continue;
            }

            var r = M3.FromQuaternion(s.LocalRotation);
            var rotated = r.Mul(props[i].Inertia).Mul(r.Transposed());
            var d = s.LocalPosition + Jm.Rotate(s.LocalRotation, props[i].Com) - com;
            var shift = (M3.Identity.Scaled(Jm.Dot(d, d)) - Outer(d, d)).Scaled(props[i].Mass);
            inertia += rotated + shift;
        }

        LocalCom = com;
        Position = origin + Jm.Rotate(Rotation, com);
        Mass = total;
        if (Type != BodyType.Dynamic || total <= 0f)
        {
            InverseMass = 0f;
            InverseInertiaDiagonal = Vector3.Zero;
            InertiaRotation = M3.Identity;
        }
        else
        {
            InverseMass = 1f / total;
            Diagonalize(inertia, out var axes, out var diag);
            InertiaRotation = axes;
            InverseInertiaDiagonal = FixedRotation
                ? Vector3.Zero
                : new Vector3(diag.X > 1e-12f ? 1f / diag.X : 0f, diag.Y > 1e-12f ? 1f / diag.Y : 0f, diag.Z > 1e-12f ? 1f / diag.Z : 0f);
        }

        UpdateWorldInertia();
        ResetSleepTest();
    }

    /// <summary>Moves the body so its origin is at <paramref name="origin"/> with <paramref name="rotation"/>.</summary>
    public void SetOrigin(Vector3 origin, Quaternion rotation)
    {
        Rotation = Jm.Normalize(rotation);
        Position = origin + Jm.Rotate(Rotation, LocalCom);
        UpdateWorldInertia();
    }

    public void UpdateWorldInertia()
    {
        if (InverseMass == 0f && InverseInertiaDiagonal == Vector3.Zero)
        {
            InverseInertiaWorld = M3.Zero;
            return;
        }

        var r = M3.FromQuaternion(Rotation).Mul(InertiaRotation);
        InverseInertiaWorld = Outer(r.C0, r.C0).Scaled(InverseInertiaDiagonal.X) + Outer(r.C1, r.C1).Scaled(InverseInertiaDiagonal.Y) + Outer(r.C2, r.C2).Scaled(InverseInertiaDiagonal.Z);
    }

    /// <summary>The world bounds of every shape, grown by <paramref name="margin"/>.</summary>
    public void UpdateBounds(float margin)
    {
        foreach (var s in _shapes)
        {
            var q = Jm.Mul(Rotation, s.LocalRotation);
            var p = Origin + Jm.Rotate(Rotation, s.LocalPosition);
            s.Bounds = s.Shape.LocalBounds.Transformed(p, q).Expanded(margin);
        }
    }

    public void ResetSleepTest()
    {
        SleepTime = 0f;
        // Jolt's test points: the centre of mass and the tips of the two longest principal extents.
        var e = LocalExtent();
        var order = e.X >= e.Y ? (e.Y >= e.Z ? (0, 1) : (e.X >= e.Z ? (0, 2) : (2, 0))) : (e.X >= e.Z ? (1, 0) : (e.Y >= e.Z ? (1, 2) : (2, 1)));
        SleepOffsets[0] = Vector3.Zero;
        SleepOffsets[1] = Axis(order.Item1) * Component(e, order.Item1);
        SleepOffsets[2] = Axis(order.Item2) * Component(e, order.Item2);
        for (var i = 0; i < 3; i++)
        {
            SleepSpheres[i] = new Sphere(SleepPoint(i), 0f);
        }
    }

    public Vector3 SleepPoint(int i) => Position + Jm.Rotate(Rotation, SleepOffsets[i]);

    /// <summary>Called once per step: returns true when the body has moved less than Jolt's sleep movement for long enough.</summary>
    public bool UpdateSleep(float dt, float maxMovement, float timeBeforeSleep)
    {
        var moved = false;
        for (var i = 0; i < 3; i++)
        {
            SleepSpheres[i].Encapsulate(SleepPoint(i));
            if (SleepSpheres[i].Radius > maxMovement)
            {
                moved = true;
            }
        }

        if (moved)
        {
            for (var i = 0; i < 3; i++)
            {
                SleepSpheres[i] = new Sphere(SleepPoint(i), 0f);
            }

            SleepTime = 0f;
            return false;
        }

        SleepTime += dt;
        return SleepTime >= timeBeforeSleep;
    }

    private Vector3 LocalExtent()
    {
        var b = Aabb.Empty;
        foreach (var s in _shapes)
        {
            var q = s.LocalRotation;
            var lb = s.Shape.LocalBounds.Transformed(s.LocalPosition, q);
            b.Encapsulate(lb.Min);
            b.Encapsulate(lb.Max);
        }

        if (_shapes.Count == 0)
        {
            return Vector3.One;
        }

        var lo = b.Min - LocalCom;
        var hi = b.Max - LocalCom;
        return new Vector3(MathF.Max(MathF.Abs(lo.X), MathF.Abs(hi.X)), MathF.Max(MathF.Abs(lo.Y), MathF.Abs(hi.Y)), MathF.Max(MathF.Abs(lo.Z), MathF.Abs(hi.Z)));
    }

    private static Vector3 Axis(int i) => i == 0 ? Vector3.UnitX : (i == 1 ? Vector3.UnitY : Vector3.UnitZ);

    private static float Component(Vector3 v, int i) => i == 0 ? v.X : (i == 1 ? v.Y : v.Z);

    internal static M3 Outer(Vector3 a, Vector3 b) => new(a * b.X, a * b.Y, a * b.Z);

    /// <summary>The principal axes and moments of a symmetric matrix (cyclic Jacobi rotations; a diagonal matrix comes back unchanged).</summary>
    internal static void Diagonalize(M3 m, out M3 axes, out Vector3 diagonal)
    {
        Span<float> a = stackalloc float[9];
        Span<float> v = stackalloc float[9];
        a[0] = m.C0.X; a[1] = m.C1.X; a[2] = m.C2.X;
        a[3] = m.C0.Y; a[4] = m.C1.Y; a[5] = m.C2.Y;
        a[6] = m.C0.Z; a[7] = m.C1.Z; a[8] = m.C2.Z;
        v.Clear();
        v[0] = v[4] = v[8] = 1f;
        for (var sweep = 0; sweep < 24; sweep++)
        {
            var off = MathF.Abs(a[1]) + MathF.Abs(a[2]) + MathF.Abs(a[5]);
            var scale = MathF.Abs(a[0]) + MathF.Abs(a[4]) + MathF.Abs(a[8]);
            if (off <= 1e-9f * scale || off == 0f)
            {
                break;
            }

            for (var p = 0; p < 2; p++)
            {
                for (var q = p + 1; q < 3; q++)
                {
                    var apq = a[(3 * p) + q];
                    if (MathF.Abs(apq) < 1e-30f)
                    {
                        continue;
                    }

                    var theta = (a[(3 * q) + q] - a[(3 * p) + p]) / (2f * apq);
                    var t = (theta >= 0f ? 1f : -1f) / (MathF.Abs(theta) + MathF.Sqrt((theta * theta) + 1f));
                    var c = 1f / MathF.Sqrt((t * t) + 1f);
                    var s = t * c;
                    for (var k = 0; k < 3; k++)
                    {
                        var akp = a[(3 * k) + p];
                        var akq = a[(3 * k) + q];
                        a[(3 * k) + p] = (c * akp) - (s * akq);
                        a[(3 * k) + q] = (s * akp) + (c * akq);
                    }

                    for (var k = 0; k < 3; k++)
                    {
                        var apk = a[(3 * p) + k];
                        var aqk = a[(3 * q) + k];
                        a[(3 * p) + k] = (c * apk) - (s * aqk);
                        a[(3 * q) + k] = (s * apk) + (c * aqk);
                    }

                    for (var k = 0; k < 3; k++)
                    {
                        var vkp = v[(3 * k) + p];
                        var vkq = v[(3 * k) + q];
                        v[(3 * k) + p] = (c * vkp) - (s * vkq);
                        v[(3 * k) + q] = (s * vkp) + (c * vkq);
                    }
                }
            }
        }

        diagonal = new Vector3(a[0], a[4], a[8]);
        axes = new M3(new Vector3(v[0], v[3], v[6]), new Vector3(v[1], v[4], v[7]), new Vector3(v[2], v[5], v[8]));
    }
}

/// <summary>A bounding sphere that only grows, Jolt's way of asking whether a point moved: <see cref="Encapsulate"/> adds a point and moves the centre.</summary>
internal struct Sphere
{
    public Vector3 Center;
    public float Radius;

    public Sphere(Vector3 center, float radius)
    {
        Center = center;
        Radius = radius;
    }

    public void Encapsulate(Vector3 p)
    {
        var delta = p - Center;
        var d2 = Jm.Dot(delta, delta);
        if (Radius * Radius < d2)
        {
            var d = MathF.Sqrt(d2);
            var r = 0.5f * (Radius + d);
            Center += delta * ((r - Radius) / d);
            Radius = r;
        }
    }
}
