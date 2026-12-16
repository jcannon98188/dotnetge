using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Numerics;
using DotNetGE.Physics;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Physics3D.Cases;

/// <summary>One sampled body of a recorded Jolt scene: pose of the body origin, velocities, and whether the body was awake.</summary>
internal sealed class StepRow
{
    public int Step;
    public string Name = "";
    public Vector3 Position;
    public Quaternion Rotation;
    public Vector3 Linear;
    public Vector3 Angular;
    public bool Active;
}

/// <summary>A scene as <c>dump_jolt.cpp</c> builds it: the world, the bodies by the names the recording uses, and what is done to the scene before each step.</summary>
internal sealed class SceneRun
{
    public readonly PhysicsWorld3D World = new(new Vector3(0f, -9.81f, 0f), simd: false);
    public readonly Dictionary<string, RigidBody> Bodies = [];
    public Action<int>? BeforeStep;
    public int Steps;

    public const float Dt = 1f / 60f;

    /// <summary>Jolt's default friction and restitution of a body that does not say.</summary>
    public const float DefaultFriction = 0.2f;

    public void Floor(float friction)
    {
        var floor = new RigidBody(BodyType.Static, new Vector3(0f, -0.5f, 0f), Quaternion.Identity);
        floor.AddShape(new BoxShape3D(new Vector3(50f, 0.5f, 50f)), Vector3.Zero, Quaternion.Identity, 1000f, new PhysicsMaterial(friction, 0f), CollisionFilter.Default);
        floor.UpdateMass();
        World.Add(floor);
    }

    public RigidBody Add(string name, BodyType type, Shape3D shape, Vector3 position, Quaternion rotation, float friction = DefaultFriction, float restitution = 0f)
    {
        var body = new RigidBody(type, position, rotation);
        body.AddShape(shape, Vector3.Zero, Quaternion.Identity, 1000f, new PhysicsMaterial(friction, restitution), CollisionFilter.Default);
        body.UpdateMass();
        World.Add(body);
        Bodies[name] = body;
        return body;
    }

    public RigidBody Box(string name, Vector3 half, Vector3 position, float friction, float restitution = 0f, Quaternion? rotation = null) =>
        Add(name, BodyType.Dynamic, new BoxShape3D(half), position, rotation ?? Quaternion.Identity, friction, restitution);
}

/// <summary>
/// The stepped scenes against the Recorded Oracle Outputs of Jolt (ADR 0020, <c>eng/oracles/jolt/dump_jolt.cpp</c> <c>DumpSteps</c>). Every Case builds the scene the
/// recording names, steps it at 1/60 s and compares the bodies at each recorded step: origin, rotation, velocities and whether the body is awake. Tolerances are named in
/// <c>tolerances.json</c> with the reason for each.
/// </summary>
public static class JoltSceneCases
{
    private static Quaternion Rot(Vector3 axis, float radians) => Quaternion.CreateFromAxisAngle(axis, radians);

    [Case(Name = "jolt-scene-free-fall")]
    public static void FreeFall()
    {
        var s = new SceneRun { Steps = 60 };
        s.Add("ball", BodyType.Dynamic, new SphereShape3D(0.5f), new Vector3(0f, 10f, 0f), Quaternion.Identity).LinearVelocity = new Vector3(1f, 0f, 2f);
        Run("free-fall", s, "step");
    }

    [Case(Name = "jolt-scene-bounce")]
    public static void Bounce()
    {
        var s = new SceneRun { Steps = 150 };
        s.Floor(0.5f);
        s.Add("ball", BodyType.Dynamic, new SphereShape3D(0.5f), new Vector3(0f, 2f, 0f), Quaternion.Identity, 0.5f, 0.8f);
        Run("bounce", s, "step");
    }

    [Case(Name = "jolt-scene-rest-box")]
    public static void RestBox()
    {
        var s = new SceneRun { Steps = 150 };
        s.Floor(0.5f);
        s.Box("box", new Vector3(0.5f), new Vector3(0f, 0.6f, 0f), 0.5f);
        Run("rest-box", s, "step-rest");
    }

    [Case(Name = "jolt-scene-slide")]
    public static void Slide()
    {
        var s = new SceneRun { Steps = 120 };
        s.Floor(0.5f);
        s.Box("box", new Vector3(0.5f), new Vector3(0f, 0.5f, 0f), 0.5f).LinearVelocity = new Vector3(5f, 0f, 0f);
        Run("slide", s, "step-rest");
    }

    [Case(Name = "jolt-scene-stack3")]
    public static void Stack3()
    {
        var s = new SceneRun { Steps = 180 };
        s.Floor(0.5f);
        for (var i = 0; i < 3; i++)
        {
            s.Box("box" + i.ToString(CultureInfo.InvariantCulture), new Vector3(0.5f), new Vector3(0f, 0.5f + i, 0f), 0.5f);
        }

        Run("stack3", s, "step-stack");
    }

    [Case(Name = "jolt-scene-tumble")]
    public static void Tumble()
    {
        var s = new SceneRun { Steps = 120 };
        var box = s.Box("box", new Vector3(0.2f, 0.5f, 0.9f), Vector3.Zero, 0.5f);
        box.GravityScale = 0f;
        box.AngularVelocity = new Vector3(1.5f, 8f, 0.5f);
        Run("tumble", s, "step");
    }

    [Case(Name = "jolt-scene-kinematic")]
    public static void Kinematic()
    {
        var s = new SceneRun { Steps = 90 };
        s.Floor(0.5f);
        var kin = s.Add("kin", BodyType.Kinematic, new BoxShape3D(new Vector3(0.5f)), new Vector3(-3f, 0.5f, 0f), Quaternion.Identity, 0.5f);
        s.Box("dyn", new Vector3(0.5f), new Vector3(-1.5f, 0.5f, 0f), 0.5f);
        s.BeforeStep = step => PhysicsWorld3D.MoveKinematic(kin, new Vector3(-3f + (2f * SceneRun.Dt * step), 0.5f, 0f), Quaternion.Identity, SceneRun.Dt);
        Run("kinematic", s, "step-stack");
    }

    [Case(Name = "jolt-scene-capsule-lie")]
    public static void CapsuleLie()
    {
        var s = new SceneRun { Steps = 120 };
        s.Floor(0.5f);
        s.Add("capsule", BodyType.Dynamic, new CapsuleShape3D(0.5f, 0.25f), new Vector3(0f, 0.45f, 0f), Rot(Vector3.UnitZ, 0.5f * MathF.PI), 0.5f);
        Run("capsule-lie", s, "step");
    }

    [Case(Name = "jolt-scene-hull-rest")]
    public static void HullRest()
    {
        var s = new SceneRun { Steps = 120 };
        s.Floor(0.5f);
        s.Add("hull", BodyType.Dynamic, ShapeCases.CubeHull(), new Vector3(0f, 0.7f, 0f), Rot(Vector3.UnitY, 30f * MathF.PI / 180f), 0.5f);
        Run("hull-rest", s, "step");
    }

    [Case(Name = "jolt-scene-tilt-box")]
    public static void TiltBox()
    {
        var s = new SceneRun { Steps = 150 };
        s.Floor(0.5f);
        s.Box("box", new Vector3(0.5f), new Vector3(0f, 1.4f, 0f), 0.5f, 0f, Quaternion.Normalize(Quaternion.Multiply(Rot(Vector3.UnitZ, 0.25f * MathF.PI), Rot(Vector3.UnitX, 0.2f))));
        Run("tilt-box", s, "step-topple", settledFrom: 120);
    }

    [Case(Name = "jolt-scene-hinge")]
    public static void Hinge()
    {
        var s = new SceneRun { Steps = 120 };
        var arm = s.Box("arm", new Vector3(0.5f, 0.1f, 0.1f), new Vector3(1f, 5f, 0f), 0.5f);
        var d = JointDefinition.New(JointKind.Hinge);
        d.Anchor = new Vector3(0f, 5f, 0f);
        s.World.Add(new Joint(s.World.Ground, arm, d));
        Run("hinge", s, "step-joint");
    }

    [Case(Name = "jolt-scene-ball")]
    public static void Ball()
    {
        var s = new SceneRun { Steps = 120 };
        var ball = s.Add("ball", BodyType.Dynamic, new SphereShape3D(0.25f), new Vector3(2f, 5f, 0f), Quaternion.Identity);
        ball.LinearVelocity = new Vector3(0f, 0f, 3f);
        var d = JointDefinition.New(JointKind.Point);
        d.Anchor = new Vector3(0f, 5f, 0f);
        s.World.Add(new Joint(s.World.Ground, ball, d));
        Run("ball", s, "step-joint-sphere");
    }

    [Case(Name = "jolt-scene-distance")]
    public static void Distance()
    {
        var s = new SceneRun { Steps = 120 };
        var ball = s.Add("ball", BodyType.Dynamic, new SphereShape3D(0.25f), new Vector3(0f, 3f, 0f), Quaternion.Identity);
        ball.LinearVelocity = new Vector3(3f, 0f, 0f);
        var d = JointDefinition.New(JointKind.Distance);
        d.Anchor = new Vector3(0f, 5f, 0f);
        d.Anchor2 = new Vector3(0f, 3f, 0f);
        s.World.Add(new Joint(s.World.Ground, ball, d));
        Run("distance", s, "step-joint-sphere");
    }

    [Case(Name = "jolt-scene-slider")]
    public static void Slider()
    {
        var s = new SceneRun { Steps = 120 };
        var box = s.Box("box", new Vector3(0.5f), new Vector3(0f, 5f, 0f), SceneRun.DefaultFriction);
        var d = JointDefinition.New(JointKind.Slider);
        d.Anchor = box.Position;
        d.Axis = Vector3.Normalize(new Vector3(0.70710678f, -0.70710678f, 0f));
        d.HasLimits = true;
        d.MinLimit = -1f;
        d.MaxLimit = 2f;
        s.World.Add(new Joint(s.World.Ground, box, d));
        Run("slider", s, "step-joint");
    }

    [Case(Name = "jolt-scene-fixed")]
    public static void Fixed()
    {
        var s = new SceneRun { Steps = 120 };
        var a = s.Box("a", new Vector3(0.5f, 0.1f, 0.1f), new Vector3(1f, 5f, 0f), 0.5f);
        var b = s.Box("b", new Vector3(0.5f, 0.1f, 0.1f), new Vector3(2f, 5f, 0f), 0.5f);
        var hinge = JointDefinition.New(JointKind.Hinge);
        hinge.Anchor = new Vector3(0f, 5f, 0f);
        s.World.Add(new Joint(s.World.Ground, a, hinge));
        var weld = JointDefinition.New(JointKind.Fixed);
        weld.Anchor = (a.Position + b.Position) * 0.5f;
        s.World.Add(new Joint(a, b, weld));
        Run("fixed", s, "step-joint");
    }

    // ---------------------------------------------------------------------------------------------------------------------------------------------------------------

    private static void Run(string scene, SceneRun s, string tolerance, int settledFrom = int.MaxValue)
    {
        var rows = Load(scene);
        if (Environment.GetEnvironmentVariable("JOLT_REPORT") == "1") { Report(scene, s, rows); return; }
        var position = Jolt.Tolerance(tolerance + "-position-m");
        var rotation = Jolt.Tolerance(tolerance + "-rotation");
        var velocity = Jolt.Tolerance(tolerance + "-velocity");
        var restPosition = settledFrom == int.MaxValue ? position : Jolt.Tolerance(tolerance + "-rest-position-m");
        var restRotation = settledFrom == int.MaxValue ? rotation : Jolt.Tolerance(tolerance + "-rest-rotation");
        var restVelocity = settledFrom == int.MaxValue ? velocity : Jolt.Tolerance(tolerance + "-rest-velocity");
        for (var step = 1; step <= s.Steps; step++)
        {
            s.BeforeStep?.Invoke(step);
            s.World.Step(SceneRun.Dt);
            foreach (var row in rows)
            {
                if (row.Step != step)
                {
                    continue;
                }

                var settled = step >= settledFrom;
                var where = scene + " step " + step.ToString(CultureInfo.InvariantCulture) + " " + row.Name;
                var body = s.Bodies[row.Name];
                Near.Vec(where, "position", row.Position, body.Origin, settled ? restPosition : position);
                var q = body.Rotation;
                var sign = (q.X * row.Rotation.X) + (q.Y * row.Rotation.Y) + (q.Z * row.Rotation.Z) + (q.W * row.Rotation.W) < 0f ? -1f : 1f;
                Near.Value(where, "rotation.X", row.Rotation.X, sign * q.X, settled ? restRotation : rotation);
                Near.Value(where, "rotation.Y", row.Rotation.Y, sign * q.Y, settled ? restRotation : rotation);
                Near.Value(where, "rotation.Z", row.Rotation.Z, sign * q.Z, settled ? restRotation : rotation);
                Near.Value(where, "rotation.W", row.Rotation.W, sign * q.W, settled ? restRotation : rotation);
                Near.Vec(where, "linear velocity", row.Linear, body.LinearVelocity, settled ? restVelocity : velocity);
                Near.Vec(where, "angular velocity", row.Angular, body.AngularVelocity, settled ? restVelocity : velocity);
                Assert.Equal(row.Active, body.IsAwake, where + ": awake");
            }
        }
    }

    private static void Report(string scene, SceneRun s, List<StepRow> rows)
    {
        float mp = 0, mr = 0, mv = 0; var awakeDiff = "";
        for (var step = 1; step <= s.Steps; step++)
        {
            s.BeforeStep?.Invoke(step);
            s.World.Step(SceneRun.Dt);
            foreach (var row in rows)
            {
                if (row.Step != step) continue;
                var b = s.Bodies[row.Name];
                var sign = Quaternion.Dot(b.Rotation, row.Rotation) < 0 ? -1f : 1f;
                var q = new Quaternion(sign * b.Rotation.X, sign * b.Rotation.Y, sign * b.Rotation.Z, sign * b.Rotation.W);
                mp = MathF.Max(mp, (b.Origin - row.Position).Length());
                mr = MathF.Max(mr, MathF.Max(MathF.Max(MathF.Abs(q.X - row.Rotation.X), MathF.Abs(q.Y - row.Rotation.Y)), MathF.Max(MathF.Abs(q.Z - row.Rotation.Z), MathF.Abs(q.W - row.Rotation.W))));
                mv = MathF.Max(mv, MathF.Max((b.LinearVelocity - row.Linear).Length(), (b.AngularVelocity - row.Angular).Length()));
                if (Environment.GetEnvironmentVariable("JOLT_VERBOSE") == "1") Console.Error.WriteLine("ROW " + scene + " " + step + " " + row.Name + " dpos " + (b.Origin - row.Position) + " jolt " + row.Position + " rot " + b.Rotation + " vs " + row.Rotation + " v " + b.LinearVelocity + " vs " + row.Linear);
                if (b.IsAwake != row.Active) awakeDiff += " " + step + row.Name;
            }
        }
        Console.Error.WriteLine("REPORT " + scene + " pos " + mp + " rot " + mr + " vel " + mv + " awake-diff" + awakeDiff);
    }

    private static List<StepRow> Load(string scene)
    {
        using var stream = typeof(Jolt).Assembly.GetManifestResourceStream("jolt/steps.txt")
            ?? throw new InvalidOperationException("Missing embedded resource jolt/steps.txt");
        using var reader = new StreamReader(stream);
        var rows = new List<StepRow>();
        string? line;
        while ((line = reader.ReadLine()) != null)
        {
            var t = line.Split(' ');
            if (t.Length != 17 || t[0] != scene)
            {
                continue;
            }

            float F(int i) => float.Parse(t[i], NumberStyles.Float, CultureInfo.InvariantCulture);
            rows.Add(new StepRow
            {
                Step = int.Parse(t[1], CultureInfo.InvariantCulture),
                Name = t[2],
                Position = new Vector3(F(3), F(4), F(5)),
                Rotation = new Quaternion(F(6), F(7), F(8), F(9)),
                Linear = new Vector3(F(10), F(11), F(12)),
                Angular = new Vector3(F(13), F(14), F(15)),
                Active = F(16) != 0f,
            });
        }

        if (rows.Count == 0)
        {
            throw new InvalidOperationException("The recording steps.txt has no rows for the scene '" + scene + "'.");
        }

        return rows;
    }
}
