using System.Numerics;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Physics2D.Cases;

/// <summary>Determinism of <see cref="PhysicsWorld2D"/>: the same calls give the same bytes, and ids are reused in a fixed (last-in, first-out) order.</summary>
public static class DeterminismCases
{
    [Case(Name = "determinism-pile-twice")]
    public static void PileTwice() => RunTwice("pile");

    /// <summary>Contacts and events are reported in a deterministic order, including through sensor events, filtering, bullets, joints and destruction-free churn.</summary>
    [Case(Name = "determinism-event-order")]
    public static void EventOrder()
    {
        RunTwice("sensor-events");
        RunTwice("filtering");
        RunTwice("pyramid");
        RunTwice("bullet");
        RunTwice("chain-ground");
        RunTwice("joint-weld");
    }

    [Case(Name = "determinism-body-ids-are-reused-last-in-first-out")]
    public static void BodyIds()
    {
        var world = NewWorld();
        var body = Body2D.Dynamic();
        var pose = Pose2D.At(Vector2.Zero);
        for (var i = 0; i < 5; i++)
        {
            Assert.Equal(i, world.CreateBody(in body, in pose, userData: i, frozen: false), "Fresh body ids count up from 0.");
        }

        world.DestroyBody(3);
        world.DestroyBody(1);
        Assert.Equal(1, world.CreateBody(in body, in pose, 10, false), "The body destroyed last is reused first.");
        Assert.Equal(3, world.CreateBody(in body, in pose, 11, false), "Then the one destroyed before it.");
        Assert.Equal(5, world.CreateBody(in body, in pose, 12, false), "With none left to reuse the next fresh id is used.");

        // The same through a step: destruction is not deferred in a way that changes the order.
        world.DestroyBody(0);
        world.DestroyBody(4);
        world.DestroyBody(2);
        world.Step(1f / 60f);
        Assert.Equal(2, world.CreateBody(in body, in pose, 13, false), "Reuse order survives a step (2).");
        Assert.Equal(4, world.CreateBody(in body, in pose, 14, false), "Reuse order survives a step (4).");
        Assert.Equal(0, world.CreateBody(in body, in pose, 15, false), "Reuse order survives a step (0).");
        Assert.Equal(6, world.CreateBody(in body, in pose, 16, false), "Then a fresh id.");
    }

    [Case(Name = "determinism-shape-ids-are-reused-last-in-first-out")]
    public static void ShapeIds()
    {
        var world = NewWorld();
        var body = Body2D.Static();
        var pose = Pose2D.At(Vector2.Zero);
        var shape = Collider2D.Circle(Vector2.Zero, 0.5f);
        for (var i = 0; i < 5; i++)
        {
            Assert.Equal(i, world.CreateBody(in body, in pose, i, false), "Fresh body ids count up from 0.");
        }

        for (var i = 0; i < 5; i++)
        {
            Assert.Equal(i, world.CreateShape(i, in shape, userData: i), "Fresh shape ids count up from 0.");
        }

        world.DestroyShape(3);
        world.DestroyShape(1);
        Assert.Equal(1, world.CreateShape(0, in shape, 10), "The shape destroyed last is reused first.");
        Assert.Equal(3, world.CreateShape(0, in shape, 11), "Then the one destroyed before it.");
        Assert.Equal(5, world.CreateShape(0, in shape, 12), "With none left to reuse the next fresh id is used.");

        world.DestroyShape(0);
        world.DestroyShape(4);
        world.Step(1f / 60f);
        Assert.Equal(4, world.CreateShape(2, in shape, 13), "Reuse order survives a step (4).");
        Assert.Equal(0, world.CreateShape(2, in shape, 14), "Reuse order survives a step (0).");
    }

    [Case(Name = "determinism-joint-ids-are-reused-last-in-first-out")]
    public static void JointIds()
    {
        var world = NewWorld();
        var body = Body2D.Dynamic();
        var pose = Pose2D.At(Vector2.Zero);
        for (var i = 0; i < 6; i++)
        {
            Assert.Equal(i, world.CreateBody(in body, in pose, i, false), "Fresh body ids count up from 0.");
        }

        for (var i = 0; i < 5; i++)
        {
            var joint = new Joint2D { Kind = JointKind2D.Revolute, LocalAnchorA = new Vector2(0.5f, 0f), LocalAnchorB = new Vector2(-0.5f, 0f) };
            Assert.Equal(i, world.CreateJoint(in joint, i, i + 1, userData: i), "Fresh joint ids count up from 0.");
        }

        world.DestroyJoint(3);
        world.DestroyJoint(1);
        var again = new Joint2D { Kind = JointKind2D.Revolute, LocalAnchorA = new Vector2(0.5f, 0f), LocalAnchorB = new Vector2(-0.5f, 0f) };
        Assert.Equal(1, world.CreateJoint(in again, 0, 1, 10), "The joint destroyed last is reused first.");
        Assert.Equal(3, world.CreateJoint(in again, 2, 3, 11), "Then the one destroyed before it.");
        Assert.Equal(5, world.CreateJoint(in again, 4, 5, 12), "With none left to reuse the next fresh id is used.");

        world.DestroyJoint(0);
        world.DestroyJoint(4);
        world.Step(1f / 60f);
        Assert.Equal(4, world.CreateJoint(in again, 4, 5, 13), "Reuse order survives a step (4).");
        Assert.Equal(0, world.CreateJoint(in again, 0, 1, 14), "Reuse order survives a step (0).");
    }

    private static PhysicsWorld2D NewWorld()
    {
        var settings = PhysicsSettings2D.Default();
        return new PhysicsWorld2D(in settings, useSimd: true);
    }

    /// <summary>The same scene on two worlds, stepped in lockstep: every step's bytes (poses, velocities, awake flags, manifolds, events in their order) must be the same.</summary>
    private static void RunTwice(string scene)
    {
        var recording = StepRecording.Load(scene);
        var first = new RecordedWorld(recording, useSimd: true);
        var second = new RecordedWorld(recording, useSimd: true);
        for (var step = 1; step <= recording.Steps; step++)
        {
            first.Step();
            second.Step();
            var where = "twice, " + scene + " step " + step;
            BitCompare.Bodies(where, StepScenes.Bits(first.World, first.BodyCount), StepScenes.Bits(second.World, second.BodyCount));
            BitCompare.Lists(where + " contacts and events", StepScenes.ContactAndEventBits(first.World), StepScenes.ContactAndEventBits(second.World));
        }
    }
}
