using System;
using System.Collections.Generic;
using System.Globalization;
using System.Numerics;
using DotNetGE.Physics;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Physics3D.Cases;

/// <summary>
/// Behaviour of the engine that has no Jolt recording to compare with, checked against what the physics says: the expected values are analytic or follow from the scene's own
/// geometry. The scalar and the SIMD paths are compared bit for bit (ADR 0019, ADR 0020): there is no tolerance and no skip, on arm64 as anywhere else.
/// </summary>
public static class EngineCases
{
    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

    // --- scalar against SIMD and repeatability ----------------------------------------------------------------------------------------------------------------------

    [Case(Name = "engine-scalar-simd-pile")]
    public static void ScalarSimdPile()
    {
        var scalar = Pile(simd: false);
        var vector = Pile(simd: true);
        for (var step = 1; step <= 240; step++)
        {
            scalar.Step(SceneRun.Dt);
            vector.Step(SceneRun.Dt);
            CompareBits("scalar vs SIMD step " + step.ToString(Invariant), scalar, vector);
        }
    }

    [Case(Name = "engine-repeatable")]
    public static void Repeatable()
    {
        var first = Pile(simd: false);
        var second = Pile(simd: false);
        for (var step = 1; step <= 240; step++)
        {
            first.Step(SceneRun.Dt);
            second.Step(SceneRun.Dt);
            CompareBits("two runs, step " + step.ToString(Invariant), first, second);
        }
    }

    /// <summary>Every shape kind, a pile, a mesh and three kinds of joint: enough surface that a path that differs between scalar and SIMD shows.</summary>
    private static PhysicsWorld3D Pile(bool simd)
    {
        var world = new PhysicsWorld3D(new Vector3(0f, -9.81f, 0f), simd);
        var material = new PhysicsMaterial(0.5f, 0.1f);
        var floor = new RigidBody(BodyType.Static, new Vector3(0f, -0.5f, 0f), Quaternion.Identity);
        floor.AddShape(new BoxShape3D(new Vector3(20f, 0.5f, 20f)), Vector3.Zero, Quaternion.Identity, 1000f, material, CollisionFilter.Default);
        floor.UpdateMass();
        world.Add(floor);

        var slope = new RigidBody(BodyType.Static, new Vector3(6f, 0f, 0f), Quaternion.Identity);
        slope.AddShape(new MeshShape3D([new Vector3(0, 0, -3), new Vector3(0, 0, 3), new Vector3(4, 2, -3), new Vector3(4, 2, 3)], [0, 1, 2, 2, 1, 3]), Vector3.Zero, Quaternion.Identity, 1000f, material, CollisionFilter.Default);
        slope.UpdateMass();
        world.Add(slope);

        for (var i = 0; i < 3; i++)
        {
            var q = Quaternion.CreateFromAxisAngle(Vector3.UnitY, 0.3f * i);
            Dynamic(world, new BoxShape3D(new Vector3(0.5f)), new Vector3(0.1f * i, 0.5f + (1.05f * i), 0f), q, material);
        }

        Dynamic(world, new SphereShape3D(0.4f), new Vector3(3f, 1f, 0.2f), Quaternion.Identity, material).LinearVelocity = new Vector3(-1f, 0f, 0f);
        Dynamic(world, new CapsuleShape3D(0.5f, 0.25f), new Vector3(-3f, 1.5f, 0f), Quaternion.CreateFromAxisAngle(Vector3.UnitZ, 1.2f), material);
        var hull = new HullShape3D(HullData.Build([
            new Vector3(-0.5f, -0.5f, -0.5f), new Vector3(0.5f, -0.5f, -0.5f), new Vector3(-0.5f, 0.5f, -0.5f), new Vector3(0.5f, 0.5f, -0.5f),
            new Vector3(-0.5f, -0.5f, 0.5f), new Vector3(0.5f, -0.5f, 0.5f), new Vector3(-0.2f, 0.5f, 0.5f), new Vector3(0.2f, 0.5f, 0.5f)]));
        Dynamic(world, hull, new Vector3(0f, 3f, 2f), Quaternion.CreateFromAxisAngle(Vector3.UnitX, 0.7f), material);
        Dynamic(world, new SphereShape3D(0.3f), new Vector3(7f, 3.5f, 0f), Quaternion.Identity, material);

        var pendulum = Dynamic(world, new BoxShape3D(new Vector3(0.5f, 0.1f, 0.1f)), new Vector3(-6f, 5f, 0f), Quaternion.Identity, material);
        var hinge = JointDefinition.New(JointKind.Hinge);
        hinge.Anchor = new Vector3(-6.5f, 5f, 0f);
        world.Add(new Joint(world.Ground, pendulum, hinge));
        var tail = Dynamic(world, new BoxShape3D(new Vector3(0.5f, 0.1f, 0.1f)), new Vector3(-5f, 5f, 0f), Quaternion.Identity, material);
        var weld = JointDefinition.New(JointKind.Fixed);
        weld.Anchor = new Vector3(-5.5f, 5f, 0f);
        world.Add(new Joint(pendulum, tail, weld));
        var bob = Dynamic(world, new SphereShape3D(0.25f), new Vector3(-8f, 3f, 0f), Quaternion.Identity, material);
        var rope = JointDefinition.New(JointKind.Distance);
        rope.Anchor = new Vector3(-8f, 5f, 0f);
        rope.Anchor2 = bob.Position;
        world.Add(new Joint(world.Ground, bob, rope));
        bob.LinearVelocity = new Vector3(2f, 0f, 1f);
        return world;
    }

    private static RigidBody Dynamic(PhysicsWorld3D world, Shape3D shape, Vector3 position, Quaternion rotation, PhysicsMaterial material)
    {
        var body = new RigidBody(BodyType.Dynamic, position, rotation);
        body.AddShape(shape, Vector3.Zero, Quaternion.Identity, 1000f, material, CollisionFilter.Default);
        body.UpdateMass();
        world.Add(body);
        return body;
    }

    private static void CompareBits(string where, PhysicsWorld3D a, PhysicsWorld3D b)
    {
        Assert.Equal(a.Bodies.Count, b.Bodies.Count, where + ": body count");
        for (var i = 0; i < a.Bodies.Count; i++)
        {
            var x = a.Bodies[i];
            var y = b.Bodies[i];
            var name = where + ", body " + i.ToString(Invariant);
            Bits(name + " position", x.Position, y.Position);
            Bits(name + " rotation", x.Rotation, y.Rotation);
            Bits(name + " linear velocity", x.LinearVelocity, y.LinearVelocity);
            Bits(name + " angular velocity", x.AngularVelocity, y.AngularVelocity);
            Assert.Equal(x.IsAwake, y.IsAwake, name + ": awake");
        }

        Assert.Equal(a.Events.Count, b.Events.Count, where + ": event count");
        Assert.Equal(a.Contacts.Count, b.Contacts.Count, where + ": contact count");
    }

    private static void Bits(string what, Vector3 x, Vector3 y)
    {
        Assert.Equal(BitConverter.SingleToInt32Bits(x.X), BitConverter.SingleToInt32Bits(y.X), what + ".X");
        Assert.Equal(BitConverter.SingleToInt32Bits(x.Y), BitConverter.SingleToInt32Bits(y.Y), what + ".Y");
        Assert.Equal(BitConverter.SingleToInt32Bits(x.Z), BitConverter.SingleToInt32Bits(y.Z), what + ".Z");
    }

    private static void Bits(string what, Quaternion x, Quaternion y)
    {
        Bits(what, new Vector3(x.X, x.Y, x.Z), new Vector3(y.X, y.Y, y.Z));
        Assert.Equal(BitConverter.SingleToInt32Bits(x.W), BitConverter.SingleToInt32Bits(y.W), what + ".W");
    }

    // --- events, sensors, sleep ---------------------------------------------------------------------------------------------------------------------------------------

    [Case(Name = "engine-contact-events")]
    public static void ContactEvents()
    {
        var s = new SceneRun { Steps = 120 };
        s.Floor(0.5f);
        s.Add("ball", BodyType.Dynamic, new SphereShape3D(0.5f), new Vector3(0f, 1.5f, 0f), Quaternion.Identity, 0.5f, 0.8f);
        var kinds = new List<ContactEventKind>();
        for (var i = 0; i < s.Steps; i++)
        {
            s.World.Step(SceneRun.Dt);
            foreach (var e in s.World.Events)
            {
                kinds.Add(e.Kind);
                Assert.True(e.A.Id != e.B.Id, "an event names two different shapes");
            }
        }

        // The ball falls 0.5 m (about 0.32 s), bounces and leaves the floor, falls back: Begin, End, Begin, End ... and every Begin is followed by an End before the next Begin.
        Assert.True(kinds.Count >= 4, "at least two landings in 2 s, saw " + kinds.Count.ToString(Invariant));
        for (var i = 0; i < kinds.Count; i++)
        {
            Assert.Equal(i % 2 == 0 ? ContactEventKind.BeginContact : ContactEventKind.EndContact, kinds[i], "event " + i.ToString(Invariant));
        }
    }

    [Case(Name = "engine-sensor-events")]
    public static void SensorEvents()
    {
        var s = new SceneRun { Steps = 120 };
        var zone = new RigidBody(BodyType.Static, new Vector3(0f, 3f, 0f), Quaternion.Identity);
        var zoneShape = zone.AddShape(new BoxShape3D(new Vector3(2f, 1f, 2f)), Vector3.Zero, Quaternion.Identity, 1000f, new PhysicsMaterial(0.5f, 0f), CollisionFilter.Default, sensor: true);
        zone.UpdateMass();
        s.World.Add(zone);
        var ball = s.Add("ball", BodyType.Dynamic, new SphereShape3D(0.25f), new Vector3(0f, 6f, 0f), Quaternion.Identity);
        var kinds = new List<ContactEventKind>();
        var firstEnter = -1;
        var firstExit = -1;
        for (var step = 1; step <= s.Steps; step++)
        {
            s.World.Step(SceneRun.Dt);
            foreach (var e in s.World.Events)
            {
                Assert.True(e.A == zoneShape || e.B == zoneShape, "the event names the sensor");
                kinds.Add(e.Kind);
                if (e.Kind == ContactEventKind.SensorEnter)
                {
                    firstEnter = firstEnter < 0 ? step : firstEnter;
                }

                if (e.Kind == ContactEventKind.SensorExit)
                {
                    firstExit = firstExit < 0 ? step : firstExit;
                }
            }
        }

        Assert.Equal(2, kinds.Count, "one enter and one exit");
        Assert.Equal(ContactEventKind.SensorEnter, kinds[0], "enter first");
        Assert.Equal(ContactEventKind.SensorExit, kinds[1], "then exit");

        // The ball falls through at about 3.5 to 8.5 m/s: its centre reaches the top face (y = 4, 2 m down, less its radius) after about 0.6 s and leaves by the bottom after 0.9 s.
        Assert.True(firstEnter is >= 30 and <= 45, "enter at step " + firstEnter.ToString(Invariant));
        Assert.True(firstExit > firstEnter + 5, "exit at step " + firstExit.ToString(Invariant));
        // A sensor does not push: the ball keeps falling and has passed through.
        Assert.True(ball.Position.Y < 2.5f, "the ball passed through the sensor, y = " + ball.Position.Y.ToString(Invariant));
    }

    [Case(Name = "engine-sleep-and-wake")]
    public static void SleepAndWake()
    {
        var s = new SceneRun();
        s.Floor(0.5f);
        var box = s.Box("box", new Vector3(0.5f), new Vector3(0f, 0.5f, 0f), 0.5f);
        var step = 0;
        while (step < 29)
        {
            s.World.Step(SceneRun.Dt);
            step++;
        }

        Assert.True(box.IsAwake, "awake before the 0.5 s sleep time has passed");
        while (step < 40)
        {
            s.World.Step(SceneRun.Dt);
            step++;
        }

        Assert.False(box.IsAwake, "asleep after 0.5 s at rest");
        Assert.Equal(Vector3.Zero, box.LinearVelocity, "a sleeping body has no velocity");

        var ball = s.Add("ball", BodyType.Dynamic, new SphereShape3D(0.25f), new Vector3(0f, 2.5f, 0f), Quaternion.Identity);
        var woke = false;
        for (var i = 0; i < 60 && !woke; i++)
        {
            s.World.Step(SceneRun.Dt);
            woke = box.IsAwake;
        }

        Assert.True(woke, "the falling ball wakes the box it lands on");
        Assert.True(ball.Position.Y > 1f, "the ball rests on the box instead of falling through, y = " + ball.Position.Y.ToString(Invariant));
    }

    [Case(Name = "engine-remove-body-keeps-the-others-in-contact")]
    public static void RemoveBody()
    {
        var s = new SceneRun();
        s.Floor(0.5f);
        var left = s.Box("left", new Vector3(0.5f), new Vector3(-2f, 0.5f, 0f), 0.5f);
        var right = s.Box("right", new Vector3(0.5f), new Vector3(2f, 0.5f, 0f), 0.5f);
        var events = new List<ContactEventKind>();
        for (var i = 0; i < 10; i++)
        {
            s.World.Step(SceneRun.Dt);
            foreach (var e in s.World.Events)
            {
                events.Add(e.Kind);
            }
        }

        Assert.Equal(2, events.Count, "each box began touching the floor once");
        var before = right.Position;
        s.World.Remove(left);
        Assert.Equal(3, s.World.Bodies.Count, "the ground anchor, the floor and the right box are left");
        events.Clear();
        for (var i = 0; i < 90; i++)
        {
            s.World.Step(SceneRun.Dt);
            foreach (var e in s.World.Events)
            {
                events.Add(e.Kind);
            }
        }

        Assert.Equal(0, events.Count, "the remaining pair keeps touching: no end and no new begin");
        Near.Vec("right box", "position", before, right.Position, 0.002f);
        Assert.False(right.IsAwake, "and the right box fell asleep as it would have anyway");

        // Contacts, bodies and shape ordinals stay consistent after the removal: a ball dropped on the right box is held by it.
        var ball = s.Add("ball", BodyType.Dynamic, new SphereShape3D(0.25f), new Vector3(2f, 3f, 0f), Quaternion.Identity);
        for (var i = 0; i < 120; i++)
        {
            s.World.Step(SceneRun.Dt);
        }

        Near.Value("ball", "height", 1.25f, ball.Position.Y, 0.03f);
    }

    // --- shapes -------------------------------------------------------------------------------------------------------------------------------------------------------------

    [Case(Name = "engine-compound-mass")]
    public static void CompoundMass()
    {
        // Two spheres of one density, radius 0.5 and 0.25, one metre either side of the body origin: the mass is the sum and the centre of mass the mass weighted mean.
        var body = new RigidBody(BodyType.Dynamic, Vector3.Zero, Quaternion.Identity);
        body.AddShape(new SphereShape3D(0.5f), new Vector3(-1f, 0f, 0f), Quaternion.Identity, 1000f, new PhysicsMaterial(0.5f, 0f), CollisionFilter.Default);
        body.AddShape(new SphereShape3D(0.25f), new Vector3(1f, 0f, 0f), Quaternion.Identity, 1000f, new PhysicsMaterial(0.5f, 0f), CollisionFilter.Default);
        body.UpdateMass();
        var big = 1000f * 4f / 3f * MathF.PI * 0.125f;
        var small = 1000f * 4f / 3f * MathF.PI * 0.015625f;
        Near.Value("compound", "mass", big + small, body.Mass, (big + small) * 1e-5f);
        Near.Value("compound", "centre of mass x", ((-big) + small) / (big + small), body.LocalCom.X, 1e-5f);
        Near.Value("compound", "centre of mass y", 0f, body.LocalCom.Y, 1e-6f);

        // Inertia about the y axis: each sphere's own 2/5 m r^2 plus the parallel axis term m d^2 for its distance d from the centre of mass.
        var com = body.LocalCom.X;
        var expected = (0.4f * big * 0.25f) + (big * ((-1f - com) * (-1f - com))) + (0.4f * small * 0.0625f) + (small * ((1f - com) * (1f - com)));
        var inertiaY = 1f / body.InverseInertiaDiagonal.Y;
        Near.Value("compound", "inertia about y", expected, inertiaY, expected * 1e-4f);
    }

    [Case(Name = "engine-dumbbell-rests-level")]
    public static void DumbbellRestsLevel()
    {
        var s = new SceneRun { Steps = 120 };
        s.Floor(0.5f);
        var body = new RigidBody(BodyType.Dynamic, new Vector3(0f, 0.6f, 0f), Quaternion.Identity);
        body.AddShape(new SphereShape3D(0.25f), new Vector3(-1f, 0f, 0f), Quaternion.Identity, 1000f, new PhysicsMaterial(0.5f, 0f), CollisionFilter.Default);
        body.AddShape(new SphereShape3D(0.25f), new Vector3(1f, 0f, 0f), Quaternion.Identity, 1000f, new PhysicsMaterial(0.5f, 0f), CollisionFilter.Default);
        body.UpdateMass();
        s.World.Add(body);
        for (var i = 0; i < s.Steps; i++)
        {
            s.World.Step(SceneRun.Dt);
        }

        // Both spheres touch the floor, so the bar rests level with its centre one radius up (less the penetration slop of 0.02).
        Near.Value("dumbbell", "height", 0.25f, body.Position.Y, 0.025f);
        Near.Value("dumbbell", "tilt", 0f, MathF.Abs(body.Rotation.Z), 1e-3f);
        Assert.False(body.IsAwake, "asleep at rest");
    }

    [Case(Name = "engine-mesh-ground-is-smooth")]
    public static void MeshGroundIsSmooth()
    {
        // Once across the middle of a triangle and its seams, once straight through the vertices of the grid.
        RollOverMesh(new Vector3(-3.37f, 0.48f, 0.31f));
        RollOverMesh(new Vector3(-3f, 0.48f, 0f));
    }

    private static void RollOverMesh(Vector3 start)
    {
        // A flat floor made of triangles: the ball rolls across the seams between them. A contact at a seam that used the seam's own normal would kick it upwards or sideways.
        var vertices = new List<Vector3>();
        var indices = new List<int>();
        for (var z = 0; z <= 4; z++)
        {
            for (var x = 0; x <= 8; x++)
            {
                vertices.Add(new Vector3(x - 4f, 0f, z - 2f));
            }
        }

        for (var z = 0; z < 4; z++)
        {
            for (var x = 0; x < 8; x++)
            {
                var a = (z * 9) + x;
                indices.AddRange([a, a + 1, a + 9, a + 1, a + 10, a + 9]);
            }
        }

        var s = new SceneRun { Steps = 100 };
        var ground = new RigidBody(BodyType.Static, Vector3.Zero, Quaternion.Identity);
        ground.AddShape(new MeshShape3D(vertices.ToArray(), indices.ToArray()), Vector3.Zero, Quaternion.Identity, 1000f, new PhysicsMaterial(0.2f, 0f), CollisionFilter.Default);
        ground.UpdateMass();
        s.World.Add(ground);
        var ball = s.Add("ball", BodyType.Dynamic, new SphereShape3D(0.5f), start, Quaternion.Identity, 0.2f);
        ball.LinearVelocity = new Vector3(3f, 0f, 0f);
        var vy = 0f;
        var vz = 0f;
        for (var i = 0; i < s.Steps; i++)
        {
            s.World.Step(SceneRun.Dt);
            vy = MathF.Max(vy, MathF.Abs(ball.LinearVelocity.Y));
            vz = MathF.Max(vz, MathF.Abs(ball.LinearVelocity.Z));
        }

        Assert.True(ball.Position.X > 0f, "the ball rolled across several seams, x = " + ball.Position.X.ToString(Invariant));
        Near.Value("mesh floor", "height", 0.48f, ball.Position.Y, 0.01f);
        Assert.True(vy < 0.05f, "no vertical kick at a seam, largest |vy| = " + vy.ToString(Invariant));
        Assert.True(vz < 0.01f, "no sideways kick at a seam, largest |vz| = " + vz.ToString(Invariant));
    }

    // --- joints -------------------------------------------------------------------------------------------------------------------------------------------------------------

    [Case(Name = "engine-hinge-motor")]
    public static void HingeMotor()
    {
        var s = new SceneRun { Steps = 90 };
        var arm = s.Box("arm", new Vector3(0.5f, 0.1f, 0.1f), new Vector3(0.5f, 5f, 0f), 0.5f);
        arm.GravityScale = 0f;
        var d = JointDefinition.New(JointKind.Hinge);
        d.Anchor = new Vector3(0f, 5f, 0f);
        d.HasMotor = true;
        d.MotorSpeed = 2f;
        d.MotorMaxForce = 1000f;
        s.World.Add(new Joint(s.World.Ground, arm, d));
        for (var i = 0; i < s.Steps; i++)
        {
            s.World.Step(SceneRun.Dt);
        }

        // The motor drives the hinge to 2 rad/s about its axis (z) and the anchored end stays put.
        Near.Value("hinge motor", "angular velocity z", 2f, arm.AngularVelocity.Z, 0.01f);
        Near.Value("hinge motor", "angular velocity x", 0f, arm.AngularVelocity.X, 1e-3f);
        var anchorEnd = arm.Position - Vector3.Transform(new Vector3(0.5f, 0f, 0f), arm.Rotation);
        Near.Vec("hinge motor", "anchor", new Vector3(0f, 5f, 0f), anchorEnd, 1e-3f);
    }

    [Case(Name = "engine-hinge-limits")]
    public static void HingeLimits()
    {
        var s = new SceneRun { Steps = 180 };
        var arm = s.Box("arm", new Vector3(0.5f, 0.1f, 0.1f), new Vector3(0.5f, 5f, 0f), 0.5f);
        var d = JointDefinition.New(JointKind.Hinge);
        d.Anchor = new Vector3(0f, 5f, 0f);
        d.HasLimits = true;
        d.MinLimit = -0.5f;
        d.MaxLimit = 0.5f;
        s.World.Add(new Joint(s.World.Ground, arm, d));
        var lowest = 0f;
        for (var i = 0; i < s.Steps; i++)
        {
            s.World.Step(SceneRun.Dt);
            lowest = MathF.Min(lowest, 2f * MathF.Atan2(arm.Rotation.Z, arm.Rotation.W));
        }

        // Gravity swings the arm down about z; the limit stops it near -0.5 rad and holds it there.
        var angle = 2f * MathF.Atan2(arm.Rotation.Z, arm.Rotation.W);
        Near.Value("hinge limit", "lowest angle", -0.5f, lowest, 0.06f);
        Near.Value("hinge limit", "resting angle", -0.5f, angle, 0.02f);
        Near.Value("hinge limit", "resting speed", 0f, arm.AngularVelocity.Length(), 0.05f);
    }

    [Case(Name = "engine-cone-limit")]
    public static void ConeLimit()
    {
        var s = new SceneRun { Steps = 180 };
        var bob = s.Box("bob", new Vector3(0.1f, 0.5f, 0.1f), new Vector3(0f, 4f, 0f), 0.5f);
        bob.LinearVelocity = new Vector3(3f, 0f, 0f);
        var d = JointDefinition.New(JointKind.Cone);
        d.Anchor = new Vector3(0f, 5f, 0f);
        d.Axis = new Vector3(0f, -1f, 0f);
        d.ConeHalfAngle = 0.4f;
        s.World.Add(new Joint(s.World.Ground, bob, d));
        var widest = 0f;
        for (var i = 0; i < s.Steps; i++)
        {
            s.World.Step(SceneRun.Dt);
            var axis = Vector3.Transform(new Vector3(0f, -1f, 0f), bob.Rotation);
            widest = MathF.Max(widest, MathF.Acos(Math.Clamp(-axis.Y, -1f, 1f)));
        }

        // Thrown sideways at 3 m/s a free pendulum of 1 m would swing out to about 1.0 rad; the cone holds the body's axis within 0.4 rad of straight down, and it does reach the limit.
        Assert.True(widest <= 0.4f + 0.05f, "the axis stays inside the cone, widest " + widest.ToString(Invariant));
        Assert.True(widest >= 0.4f - 0.05f, "the cone limit was reached, widest " + widest.ToString(Invariant));
    }

    // --- continuous collision -----------------------------------------------------------------------------------------------------------------------------------------

    [Case(Name = "engine-fast-body-tunnels-without-continuous")]
    public static void FastBodyTunnelsWithoutContinuous()
    {
        // Jolt's default motion quality is discrete: a ball that moves 6.7 m a step passes a 0.1 m wall. Bullet bodies are the ones that are cast (jolt-scene-ccd).
        Assert.True(Throw(bullet: false, continuous: true) > 5f, "a discrete body goes through the wall");
        Assert.True(Throw(bullet: true, continuous: false) > 5f, "continuous collision switched off lets a bullet through");
        Assert.True(Throw(bullet: true, continuous: true) < 0f, "a bullet is stopped by the wall");
    }

    private static float Throw(bool bullet, bool continuous)
    {
        var s = new SceneRun { Steps = 30 };
        s.World.EnableContinuous = continuous;
        s.Add("wall", BodyType.Static, new BoxShape3D(new Vector3(0.05f, 5f, 5f)), new Vector3(0f, 5f, 0f), Quaternion.Identity);
        var ball = s.Add("ball", BodyType.Dynamic, new SphereShape3D(0.1f), new Vector3(-10f, 5f, 0f), Quaternion.Identity);
        ball.LinearVelocity = new Vector3(400f, 0f, 0f);
        ball.GravityScale = 0f;
        ball.Bullet = bullet;
        for (var i = 0; i < s.Steps; i++)
        {
            s.World.Step(SceneRun.Dt);
        }

        return ball.Position.X;
    }
}
