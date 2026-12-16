using System;
using System.Collections.Generic;
using System.Numerics;
using DotNetGE.Physics;

namespace DotNetGE.Physics3D;

/// <summary>A contact event the world recorded during a step.</summary>
internal readonly record struct WorldEvent(ContactEventKind Kind, ShapeInstance A, ShapeInstance B);

/// <summary>
/// The engine's world: bodies, shapes and joints, and the step that moves them (ADR 0019). The step follows Jolt Physics' order: gravity and damping, collision detection with
/// speculative contacts, warm starting, velocity iterations (joints, then contacts), integration, position iterations, sleep. Islands are stepped one after the other in the order
/// of their lowest body, so a step is a pure function of the world's state and is the same on every platform.
/// </summary>
internal sealed partial class PhysicsWorld3D
{
    private readonly List<RigidBody> _bodies = [];
    private readonly List<ShapeInstance> _shapes = [];
    private readonly List<JointConstraint> _joints = [];
    private int _nextShapeId;

    public PhysicsWorld3D(Vector3 gravity, bool simd)
    {
        Gravity = gravity;
        Simd = simd;
        Ground = new RigidBody(BodyType.Static, Vector3.Zero, Quaternion.Identity);
        Add(Ground);
    }

    /// <summary>A static body at the origin without shapes: what a joint to the world is attached to.</summary>
    public RigidBody Ground { get; }

    public Vector3 Gravity { get; set; }

    /// <summary>True to use the vector support functions; the results are bit identical to the scalar ones.</summary>
    public bool Simd { get; set; }

    public bool EnableSleep { get; set; } = true;

    public bool EnableContinuous { get; set; } = true;

    public SolverSettings Settings { get; } = new();

    public IReadOnlyList<RigidBody> Bodies => _bodies;

    public IReadOnlyList<ShapeInstance> Shapes => _shapes;

    public IReadOnlyList<JointConstraint> Joints => _joints;

    /// <summary>The events of the last step, in a fixed order.</summary>
    public List<WorldEvent> Events { get; } = [];

    public void Add(RigidBody body)
    {
        body.Id = _bodies.Count;
        _bodies.Add(body);
        foreach (var s in body.Shapes)
        {
            s.Id = _nextShapeId++;
            _shapes.Add(s);
        }

        body.UpdateBounds(Settings.SpeculativeContactDistance);
    }

    public void Add(JointConstraint joint)
    {
        _joints.Add(joint);
        _noCollideDirty = true;
    }

    public void Remove(JointConstraint joint)
    {
        _joints.Remove(joint);
        _noCollideDirty = true;
    }

    /// <summary>
    /// Takes a body, its shapes and the joints on it out of the world. The ordinals of the bodies and shapes behind it move down by one, in the same order; the contact cache and
    /// the touching sets are renumbered with them, so the pairs that go on touching keep their warm start and report no event.
    /// </summary>
    public void Remove(RigidBody body)
    {
        if (body.Id < 0 || body.Id >= _bodies.Count || _bodies[body.Id] != body)
        {
            return;
        }

        _joints.RemoveAll(j => j.BodyA == body || j.BodyB == body);
        var shapeMap = new int[_shapes.Count];
        var kept = 0;
        for (var i = 0; i < _shapes.Count; i++)
        {
            shapeMap[i] = _shapes[i].Body == body ? -1 : kept++;
        }

        _shapes.RemoveAll(s => s.Body == body);
        for (var i = 0; i < _shapes.Count; i++)
        {
            _shapes[i].Id = i;
        }

        _nextShapeId = _shapes.Count;
        _bodies.RemoveAt(body.Id);
        for (var i = 0; i < _bodies.Count; i++)
        {
            _bodies[i].Id = i;
        }

        body.Id = -1;
        _noCollideDirty = true;
        RenumberContacts(shapeMap);
    }

    /// <summary>Moves a kinematic body to a target by giving it the velocity that gets it there in <paramref name="dt"/> (Jolt's MoveKinematic).</summary>
    public static void MoveKinematic(RigidBody body, Vector3 targetOrigin, Quaternion targetRotation, float dt)
    {
        var targetCom = targetOrigin + Jm.Rotate(Jm.Normalize(targetRotation), body.LocalCom);
        body.LinearVelocity = (targetCom - body.Position) / dt;
        var delta = Jm.Mul(Jm.Normalize(targetRotation), Jm.Conjugate(body.Rotation));
        body.AngularVelocity = Jm.ToRotationVector(delta) / dt;
        Wake(body);
    }

    public static void Wake(RigidBody body)
    {
        if (!body.IsAwake)
        {
            body.IsAwake = true;
            body.ResetSleepTest();
        }
        else
        {
            body.SleepTime = 0f;
        }
    }

    public void Step(float dt)
    {
        Events.Clear();
        var s = Settings;

        // 1. Gravity and damping on the velocities of the bodies that move.
        foreach (var b in _bodies)
        {
            if (b.IsAwake && b.IsDynamic)
            {
                ApplyGravityAndDamping(b, dt);
            }
        }

        // 2. Contacts, on the positions of the start of the step.
        foreach (var b in _bodies)
        {
            b.UpdateBounds(s.SpeculativeContactDistance);
        }

        FindContacts(dt);

        // 3. Islands and joints.
        BuildIslands();

        // 4. Solve.
        foreach (var island in _islands)
        {
            island.Setup(this, dt);
        }

        foreach (var island in _islands)
        {
            island.SolveVelocity(this);
        }

        // 5. Integrate positions (with continuous collision for the bodies that are fast enough to pass through a thin one).
        foreach (var b in _bodies)
        {
            if (b.IsAwake && b.Type != BodyType.Static)
            {
                b.StartPosition = b.Position;
                b.StartRotation = b.Rotation;
                Integrate(b, dt);
            }
        }

        if (EnableContinuous)
        {
            ContinuousCollision(dt);
        }

        foreach (var island in _islands)
        {
            island.SolvePosition(this);
        }

        // 6. Warm start cache, events, sleep.
        StoreContacts();
        UpdateSleep(dt);
    }

    private void ApplyGravityAndDamping(RigidBody b, float dt)
    {
        var v = b.LinearVelocity + (Gravity * (b.GravityScale * dt));
        v *= MathF.Max(0f, 1f - (b.LinearDamping * dt));
        var w = b.AngularVelocity * MathF.Max(0f, 1f - (b.AngularDamping * dt));
        var ls = Jm.Length(v);
        if (ls > RigidBody.MaxLinearSpeed)
        {
            v *= RigidBody.MaxLinearSpeed / ls;
        }

        var ws = Jm.Length(w);
        if (ws > RigidBody.MaxAngularSpeed)
        {
            w *= RigidBody.MaxAngularSpeed / ws;
        }

        b.LinearVelocity = v;
        b.AngularVelocity = w;
    }

    private static void Integrate(RigidBody b, float dt)
    {
        b.Position += b.LinearVelocity * dt;
        b.Rotation = Jm.AddRotation(b.Rotation, b.AngularVelocity * dt);
        b.UpdateWorldInertia();
    }

    private void UpdateSleep(float dt)
    {
        var s = Settings;
        if (!EnableSleep)
        {
            return;
        }

        foreach (var island in _islands)
        {
            island.CanSleep = true;
        }

        var maxMovement = s.PointVelocitySleepThreshold * s.TimeBeforeSleep;
        foreach (var b in _bodies)
        {
            if (!b.IsAwake || b.Type != BodyType.Dynamic)
            {
                continue;
            }

            // Every body has to be asked, every step, so its movement is accumulated.
            var ready = b.UpdateSleep(dt, maxMovement, s.TimeBeforeSleep) && b.AllowSleeping;
            if (!ready)
            {
                _islands[b.Island].CanSleep = false;
            }
        }

        foreach (var island in _islands)
        {
            if (!island.CanSleep)
            {
                continue;
            }

            foreach (var b in island.Bodies)
            {
                b.IsAwake = false;
                b.LinearVelocity = Vector3.Zero;
                b.AngularVelocity = Vector3.Zero;
            }
        }
    }
}
