using System;
using System.Collections.Generic;
using System.Numerics;
using DotNetGE.Physics;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Physics2D.Cases;

/// <summary>A <see cref="PhysicsWorld2D"/> built from a recorded scene. Ids are creation indices in Box2D and in the engine, so the id of body, shape and joint <c>i</c> is <c>i</c>.</summary>
internal sealed class RecordedWorld
{
    /// <summary>When, if at all, the world's pools are sized with <see cref="PhysicsWorld2D.Reserve"/>: never, before anything is created (what the Scene does) or after everything has been.</summary>
    public enum ReserveMode
    {
        None,
        Before,
        After,
    }

    public RecordedWorld(StepRecording recording, bool useSimd, ReserveMode reserve = ReserveMode.None)
    {
        Recording = recording;
        var settings = recording.Settings;
        World = new PhysicsWorld2D(in settings, useSimd);
        if (reserve == ReserveMode.Before)
        {
            World.Reserve(recording.Bodies.Count, recording.Shapes.Count, recording.Joints.Count);
        }
        for (var i = 0; i < recording.Bodies.Count; i++)
        {
            var body = recording.Bodies[i];
            var id = World.CreateBody(in body.Body, in body.Pose, userData: 1000 + i, frozen: false);
            Assert.Equal(i, id, recording.Name + ": body ids are creation indices.");
        }

        for (var i = 0; i < recording.Shapes.Count; i++)
        {
            var shape = recording.Shapes[i];
            var id = World.CreateShape(shape.Body, in shape.Collider, userData: 2000 + i);
            Assert.Equal(i, id, recording.Name + ": shape ids are creation indices.");
        }

        for (var i = 0; i < recording.Joints.Count; i++)
        {
            var joint = recording.Joints[i];
            var id = World.CreateJoint(in joint.Joint, joint.BodyA, joint.BodyB, userData: 3000 + i);
            Assert.Equal(i, id, recording.Name + ": joint ids are creation indices.");
        }

        if (reserve == ReserveMode.After)
        {
            World.Reserve(recording.Bodies.Count, recording.Shapes.Count, recording.Joints.Count);
        }
    }

    public StepRecording Recording { get; }

    public PhysicsWorld2D World { get; }

    public int BodyCount => Recording.Bodies.Count;

    public void Step() => World.Step(Recording.Dt);
}

/// <summary>The named tolerances one comparison uses.</summary>
internal readonly struct StepTolerances
{
    public StepTolerances(string positionName, string velocityName)
    {
        Position = Tolerances.GetF(positionName);
        Velocity = Tolerances.GetF(velocityName);
        Rotation = Tolerances.GetF("step-rotation");
        AngularVelocity = Tolerances.GetF("step-angular-velocity-rads");
        ManifoldPosition = Tolerances.GetF("manifold-position-m");
        ManifoldNormal = Tolerances.GetF("manifold-normal");
        ManifoldImpulse = Tolerances.GetF("manifold-impulse");
    }

    public float Position { get; }

    public float Velocity { get; }

    public float Rotation { get; }

    public float AngularVelocity { get; }

    public float ManifoldPosition { get; }

    public float ManifoldNormal { get; }

    public float ManifoldImpulse { get; }

    public static StepTolerances Standard() => new("step-position-m", "step-velocity-ms");

    public static StepTolerances Chaotic() => new("step-chaotic-position-m", "step-chaotic-velocity-ms");
}

/// <summary>Compares a step of the engine's world with what Box2D reported (ADR 0020).</summary>
internal static class StepCompare
{
    public static void Near(string where, string what, float expected, float actual, float tolerance)
    {
        if (!(MathF.Abs(expected - actual) <= tolerance))
        {
            Assert.Near(expected, actual, tolerance, where + " " + what + ": delta " + (actual - expected).ToString("R", System.Globalization.CultureInfo.InvariantCulture) + ".");
        }
    }

    public static void Events(StepRecording r, PhysicsWorld2D world, int step)
    {
        var expected = r.Events[step - 1];
        var actual = world.Events;
        var where = r.Name + " step " + step;
        Assert.Equal(expected.Length, actual.Length, where + ": number of events (Box2D: " + Describe(expected) + "; engine: " + Describe(actual) + ").");
        for (var i = 0; i < expected.Length; i++)
        {
            var e = expected[i];
            var a = actual[i];
            if (e.Kind != a.Kind || e.ShapeA != a.ShapeA || e.ShapeB != a.ShapeB)
            {
                Assert.Fail(where + ": event " + i + " is " + Describe(a) + " but Box2D reported " + Describe(e) + " (all, Box2D: " + Describe(expected) + "; engine: " + Describe(actual) + ").");
            }
        }
    }

    public static void Awake(StepRecording r, PhysicsWorld2D world, int step)
    {
        var expected = r.Awake[step - 1];
        for (var i = 0; i < r.Bodies.Count; i++)
        {
            if (r.Bodies[i].Body.Type == BodyType.Static)
            {
                continue;
            }

            world.GetBodyState(i, out _, out var body);
            var actual = body.IsAwake;
            if (actual != (expected[i] == '1'))
            {
                Assert.Fail(r.Name + " step " + step + " body " + i + ": awake is " + actual + " but Box2D reported " + (expected[i] == '1') + ".");
            }
        }
    }

    public static void States(StepRecording r, PhysicsWorld2D world, int step, in StepTolerances tol)
    {
        var states = r.States[step];
        for (var i = 0; i < states.Length; i++)
        {
            var e = states[i];
            world.GetBodyState(i, out var pose, out var body);
            var where = r.Name + " step " + step + " body " + i;
            Near(where, "position.X", e.Position.X, pose.Position.X, tol.Position);
            Near(where, "position.Y", e.Position.Y, pose.Position.Y, tol.Position);
            Near(where, "cos", e.Cos, pose.Cos, tol.Rotation);
            Near(where, "sin", e.Sin, pose.Sin, tol.Rotation);
            Near(where, "velocity.X", e.Velocity.X, body.LinearVelocity.X, tol.Velocity);
            Near(where, "velocity.Y", e.Velocity.Y, body.LinearVelocity.Y, tol.Velocity);
            Near(where, "angular velocity", e.AngularVelocity, body.AngularVelocity, tol.AngularVelocity);
        }
    }

    public static void Contacts(StepRecording r, PhysicsWorld2D world, int step, in StepTolerances tol)
    {
        var expected = r.Contacts[step];
        var actual = Sorted(world.Contacts);
        var where = r.Name + " step " + step;
        if (expected.Length != actual.Length)
        {
            Assert.Fail(where + ": " + actual.Length + " touching contacts but Box2D reported " + expected.Length + " (Box2D: " + Describe(expected) + "; engine: " + Describe(actual) + ").");
        }

        for (var i = 0; i < expected.Length; i++)
        {
            var e = expected[i];
            var a = actual[i];
            var pair = where + " contact (" + e.ShapeA + ", " + e.ShapeB + ")";
            if (e.ShapeA != a.ShapeA || e.ShapeB != a.ShapeB)
            {
                Assert.Fail(where + ": contact " + i + " is (" + a.ShapeA + ", " + a.ShapeB + ") but Box2D reported (" + e.ShapeA + ", " + e.ShapeB + ") (Box2D: " + Describe(expected) + "; engine: " + Describe(actual) + ").");
            }

            Assert.Equal(e.PointCount, a.PointCount, pair + ": manifold point count.");
            Near(pair, "normal.X", e.Normal.X, a.Normal.X, tol.ManifoldNormal);
            Near(pair, "normal.Y", e.Normal.Y, a.Normal.Y, tol.ManifoldNormal);
            if (e.PointCount > 0)
            {
                Near(pair, "point0.X", e.Point0.X, a.Point0.X, tol.ManifoldPosition);
                Near(pair, "point0.Y", e.Point0.Y, a.Point0.Y, tol.ManifoldPosition);
                Near(pair, "separation0", e.Separation0, a.Separation0, tol.ManifoldPosition);
                Near(pair, "normalImpulse0", e.NormalImpulse0, a.NormalImpulse0, tol.ManifoldImpulse);
            }

            if (e.PointCount > 1)
            {
                Near(pair, "point1.X", e.Point1.X, a.Point1.X, tol.ManifoldPosition);
                Near(pair, "point1.Y", e.Point1.Y, a.Point1.Y, tol.ManifoldPosition);
                Near(pair, "separation1", e.Separation1, a.Separation1, tol.ManifoldPosition);
                Near(pair, "normalImpulse1", e.NormalImpulse1, a.NormalImpulse1, tol.ManifoldImpulse);
            }
        }
    }

    /// <summary>The contacts of a world sorted by (ShapeA, ShapeB), the order the recordings use.</summary>
    public static ContactInfo2D[] Sorted(ReadOnlySpan<ContactInfo2D> contacts)
    {
        var array = contacts.ToArray();
        Array.Sort(array, static (x, y) => x.ShapeA != y.ShapeA ? x.ShapeA.CompareTo(y.ShapeA) : x.ShapeB.CompareTo(y.ShapeB));
        return array;
    }

    private static string Describe(RecordedEvent e) => Kind(e.Kind) + " " + e.ShapeA + " " + e.ShapeB;

    private static string Describe(ShapeEvent2D e) => Kind(e.Kind) + " " + e.ShapeA + " " + e.ShapeB;

    private static string Describe(RecordedEvent[] events)
    {
        var parts = new List<string>();
        foreach (var e in events)
        {
            parts.Add(Describe(e));
        }

        return "[" + string.Join("; ", parts) + "]";
    }

    private static string Describe(ReadOnlySpan<ShapeEvent2D> events)
    {
        var parts = new List<string>();
        foreach (var e in events)
        {
            parts.Add(Describe(e));
        }

        return "[" + string.Join("; ", parts) + "]";
    }

    private static string Describe(RecordedContact[] contacts)
    {
        var parts = new List<string>();
        foreach (var c in contacts)
        {
            parts.Add("(" + c.ShapeA + "," + c.ShapeB + ")x" + c.PointCount);
        }

        return "[" + string.Join(" ", parts) + "]";
    }

    private static string Describe(ContactInfo2D[] contacts)
    {
        var parts = new List<string>();
        foreach (var c in contacts)
        {
            parts.Add("(" + c.ShapeA + "," + c.ShapeB + ")x" + c.PointCount);
        }

        return "[" + string.Join(" ", parts) + "]";
    }

    private static string Kind(ContactEventKind kind) => kind switch
    {
        ContactEventKind.BeginContact => "contact-begin",
        ContactEventKind.EndContact => "contact-end",
        ContactEventKind.SensorEnter => "sensor-begin",
        _ => "sensor-end",
    };
}

/// <summary>Runs recorded scenes through the engine.</summary>
internal static class StepScenes
{
    /// <summary>
    /// Steps the scene and compares every recorded output: events and awake flags after every step, body states and touching manifolds at the recorded steps.
    /// Steps from <paramref name="chaoticFromStep"/> on use the looser chaotic tolerances.
    /// </summary>
    public static void Run(string scene, int chaoticFromStep = int.MaxValue)
    {
        var recording = StepRecording.Load(scene);
        var world = new RecordedWorld(recording, useSimd: true);
        var standard = StepTolerances.Standard();
        var chaotic = StepTolerances.Chaotic();
        for (var step = 1; step <= recording.Steps; step++)
        {
            world.Step();
            var tol = step >= chaoticFromStep ? chaotic : standard;
            StepCompare.Events(recording, world.World, step);
            StepCompare.Awake(recording, world.World, step);
            if (recording.States.ContainsKey(step))
            {
                StepCompare.States(recording, world.World, step, tol);
            }

            if (recording.Contacts.ContainsKey(step))
            {
                StepCompare.Contacts(recording, world.World, step, tol);
            }
        }
    }

    /// <summary>The bit patterns of every body's pose and velocity (and awake flag), for exact comparisons.</summary>
    public static int[] Bits(PhysicsWorld2D world, int bodyCount)
    {
        var bits = new int[bodyCount * 8];
        for (var i = 0; i < bodyCount; i++)
        {
            world.GetBodyState(i, out var pose, out var body);
            var o = i * 8;
            bits[o + 0] = BitConverter.SingleToInt32Bits(pose.Position.X);
            bits[o + 1] = BitConverter.SingleToInt32Bits(pose.Position.Y);
            bits[o + 2] = BitConverter.SingleToInt32Bits(pose.Cos);
            bits[o + 3] = BitConverter.SingleToInt32Bits(pose.Sin);
            bits[o + 4] = BitConverter.SingleToInt32Bits(body.LinearVelocity.X);
            bits[o + 5] = BitConverter.SingleToInt32Bits(body.LinearVelocity.Y);
            bits[o + 6] = BitConverter.SingleToInt32Bits(body.AngularVelocity);
            bits[o + 7] = body.IsAwake ? 1 : 0;
        }

        return bits;
    }

    /// <summary>The bit patterns of the contacts (in the engine's order), the events and the contact count, for exact comparisons.</summary>
    public static int[] ContactAndEventBits(PhysicsWorld2D world)
    {
        var bits = new List<int>();
        foreach (var c in world.Contacts)
        {
            bits.Add(c.ShapeA);
            bits.Add(c.ShapeB);
            bits.Add(c.PointCount);
            AddBits(bits, c.Normal.X, c.Normal.Y, c.Point0.X, c.Point0.Y, c.Separation0, c.NormalImpulse0, c.Point1.X, c.Point1.Y, c.Separation1, c.NormalImpulse1);
        }

        bits.Add(-1);
        foreach (var e in world.Events)
        {
            bits.Add((int)e.Kind);
            bits.Add(e.ShapeA);
            bits.Add(e.ShapeB);
        }

        return [.. bits];
    }

    private static void AddBits(List<int> bits, params float[] values)
    {
        foreach (var v in values)
        {
            bits.Add(BitConverter.SingleToInt32Bits(v));
        }
    }
}
