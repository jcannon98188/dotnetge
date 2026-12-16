using System;
using System.Collections.Generic;
using System.Globalization;
using System.Numerics;
using DotNetGE.Physics;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Physics2D.Cases;

/// <summary>Invariants of the world that hold for any scene: sleeping, destruction, frozen and disabled bodies, and the allocation behaviour of the step.</summary>
public static class InvariantCases
{
    private const float Dt = 1f / 60f;

    /// <summary>A body that is asleep in two consecutive steps keeps exactly the pose and velocity bits it had.</summary>
    [Case(Name = "invariant-sleeping-bodies-keep-their-bits")]
    public static void SleepingBodiesKeepTheirBits()
    {
        var recording = StepRecording.Load("sleeping");
        var world = new RecordedWorld(recording, useSimd: true);
        var n = recording.Bodies.Count;
        var previous = StepScenes.Bits(world.World, n);
        var slept = false;
        var checkedPairs = 0;
        for (var step = 1; step <= recording.Steps; step++)
        {
            world.Step();
            var bits = StepScenes.Bits(world.World, n);
            for (var i = 0; i < n; i++)
            {
                if (recording.Bodies[i].Body.Type == BodyType.Static)
                {
                    continue;
                }

                var asleep = bits[(i * 8) + 7] == 0;
                var wasAsleep = previous[(i * 8) + 7] == 0;
                slept |= asleep;
                if (asleep && wasAsleep)
                {
                    checkedPairs++;
                    for (var f = 0; f < 7; f++)
                    {
                        if (bits[(i * 8) + f] != previous[(i * 8) + f])
                        {
                            Assert.Fail("Body " + i + " was asleep at steps " + (step - 1) + " and " + step + " but its field " + f + " changed from bits " + previous[(i * 8) + f] + " to " + bits[(i * 8) + f] + ".");
                        }
                    }
                }
            }

            previous = bits;
        }

        Assert.True(slept, "The sleeping scene put at least one body to sleep.");
        Assert.True(checkedPairs > 0, "At least one body stayed asleep for two consecutive steps.");
    }

    /// <summary>
    /// Destroying bodies in the middle of a running pyramid and creating new ones leaves the world consistent: no exceptions, no contact between shapes that no longer exist,
    /// no begin event for one, and end events for destroyed shapes only in the step right after the destruction. Ids are reused.
    /// </summary>
    [Case(Name = "invariant-destroy-and-recreate-leaves-the-world-consistent")]
    public static void DestroyAndRecreate()
    {
        var recording = StepRecording.Load("pyramid");
        var rw = new RecordedWorld(recording, useSimd: true);
        var world = rw.World;
        var dynamic = new List<int>();
        for (var i = 0; i < recording.Bodies.Count; i++)
        {
            if (recording.Bodies[i].Body.Type == BodyType.Dynamic)
            {
                dynamic.Add(i);
            }
        }

        Assert.True(dynamic.Count >= 15, "The pyramid has enough dynamic bodies to pick victims from.");
        var alive = new bool[recording.Shapes.Count + 64];
        for (var i = 0; i < recording.Shapes.Count; i++)
        {
            alive[i] = true;
        }

        for (var step = 0; step < 60; step++)
        {
            rw.Step();
            CheckConsistent(world, alive, null, "before the destruction, step " + (step + 1));
        }

        // Destroy three bodies of the pyramid, remembering which shapes went with them.
        var victims = new[] { dynamic[4], dynamic[9], dynamic[14] };
        var destroyedShapes = new HashSet<int>();
        foreach (var victim in victims)
        {
            for (var s = 0; s < recording.Shapes.Count; s++)
            {
                if (recording.Shapes[s].Body == victim)
                {
                    destroyedShapes.Add(s);
                    alive[s] = false;
                }
            }

            world.DestroyBody(victim);
        }

        Assert.True(destroyedShapes.Count >= 3, "The destroyed bodies had shapes.");
        for (var step = 0; step < 30; step++)
        {
            world.Step(recording.Dt);
            CheckConsistent(world, alive, step == 0 ? destroyedShapes : null, "after the destruction, step " + (step + 1));
        }

        // Create three new bodies above the pyramid; their ids come from the destroyed ones.
        var created = new List<int>();
        for (var i = 0; i < 3; i++)
        {
            var body = Body2D.Dynamic();
            var id = world.CreateBody(in body, Pose2D.At(new Vector2(-1f + (i * 1.1f), 30f + (i * 2f))), 9000 + i, false);
            Assert.True(Array.IndexOf(victims, id) >= 0, "Body " + i + " reuses a destroyed id (got " + id + ").");
            created.Add(id);
            var shape = Collider2D.Box(0.5f, 0.5f);
            var shapeId = world.CreateShape(id, in shape, 9500 + i);
            Assert.True(destroyedShapes.Contains(shapeId), "Shape " + i + " reuses a destroyed id (got " + shapeId + ").");
            alive[shapeId] = true;
        }

        for (var step = 0; step < 240; step++)
        {
            world.Step(recording.Dt);
            CheckConsistent(world, alive, null, "after the re-creation, step " + (step + 1));
        }

        foreach (var id in created)
        {
            world.GetBodyState(id, out var pose, out _);
            Assert.True(float.IsFinite(pose.Position.X) && float.IsFinite(pose.Position.Y), "The re-created body " + id + " has a finite position.");
            Assert.True(pose.Position.Y < 29f, "The re-created body " + id + " fell (y " + pose.Position.Y.ToString("R", CultureInfo.InvariantCulture) + ").");
        }
    }

    /// <summary>A frozen body never moves, whatever hits it, and a dynamic body comes to rest on it.</summary>
    [Case(Name = "invariant-frozen-bodies-never-move")]
    public static void FrozenBodiesNeverMove()
    {
        var settings = PhysicsSettings2D.Default();
        var world = new PhysicsWorld2D(in settings, useSimd: true);
        var frozen = Body2D.Dynamic();
        var frozenPose = Pose2D.At(new Vector2(0f, 3f));
        var frozenId = world.CreateBody(in frozen, in frozenPose, 1, frozen: true);
        var slab = Collider2D.Box(3f, 0.5f);
        world.CreateShape(frozenId, in slab, 1);

        var faller = Body2D.Dynamic();
        var fallerId = world.CreateBody(in faller, Pose2D.At(new Vector2(0.2f, 4.5f)), 2, frozen: false);
        var box = Collider2D.Box(0.5f, 0.5f);
        world.CreateShape(fallerId, in box, 2);

        var ball = Body2D.Dynamic();
        ball.LinearVelocity = new Vector2(0f, -20f);
        var ballId = world.CreateBody(in ball, Pose2D.At(new Vector2(-2f, 8f)), 3, frozen: false);
        var round = Collider2D.Circle(Vector2.Zero, 0.4f, density: 5f);
        world.CreateShape(ballId, in round, 3);

        world.GetBodyState(frozenId, out var before, out _);
        var expected = new[] { Bits(before.Position.X), Bits(before.Position.Y), Bits(before.Cos), Bits(before.Sin) };
        for (var step = 1; step <= 240; step++)
        {
            world.Step(Dt);
            world.GetBodyState(frozenId, out var pose, out var body);
            var actual = new[] { Bits(pose.Position.X), Bits(pose.Position.Y), Bits(pose.Cos), Bits(pose.Sin) };
            Assert.SequenceEqual(expected, actual, "The frozen body's pose bits at step " + step + ".");
            Assert.Equal(0f, body.LinearVelocity.Length(), "The frozen body's velocity at step " + step + ".");
        }

        world.GetBodyState(fallerId, out var resting, out _);
        Assert.Near(4f, resting.Position.Y, 0.05f, "The dynamic box rests on top of the frozen slab (frozen top at 3.5, half height 0.5).");
    }

    /// <summary>A body with the Disabled flag takes no part in the simulation: nothing collides with it, no contact or event names its shapes, and it does not move.</summary>
    [Case(Name = "invariant-disabled-bodies-never-collide")]
    public static void DisabledBodiesNeverCollide()
    {
        var settings = PhysicsSettings2D.Default();
        var world = new PhysicsWorld2D(in settings, useSimd: true);
        var floor = Body2D.Static();
        var floorId = world.CreateBody(in floor, Pose2D.At(new Vector2(0f, -0.5f)), 0, false);
        var floorShape = Collider2D.Box(10f, 0.5f);
        var floorShapeId = world.CreateShape(floorId, in floorShape, 0);

        var disabled = Body2D.Dynamic();
        disabled.Flags |= BodyFlags.Disabled;
        var disabledPose = Pose2D.At(new Vector2(0f, 2f));
        var disabledId = world.CreateBody(in disabled, in disabledPose, 1, false);
        var slab = Collider2D.Box(1f, 0.25f);
        slab.Flags = ColliderFlags.ContactEvents;
        var disabledShapeId = world.CreateShape(disabledId, in slab, 1);

        var ball = Body2D.Dynamic();
        ball.Flags |= BodyFlags.ContactEvents;
        var ballId = world.CreateBody(in ball, Pose2D.At(new Vector2(0f, 5f)), 2, false);
        var round = Collider2D.Circle(Vector2.Zero, 0.25f);
        round.Flags = ColliderFlags.ContactEvents;
        var ballShapeId = world.CreateShape(ballId, in round, 2);

        var sawFloorContact = false;
        for (var step = 1; step <= 180; step++)
        {
            world.Step(Dt);
            foreach (var c in world.Contacts)
            {
                Assert.True(c.ShapeA != disabledShapeId && c.ShapeB != disabledShapeId, "Step " + step + ": a contact names the disabled body's shape.");
                sawFloorContact |= (c.ShapeA == floorShapeId && c.ShapeB == ballShapeId) || (c.ShapeA == ballShapeId && c.ShapeB == floorShapeId);
            }

            foreach (var e in world.Events)
            {
                Assert.True(e.ShapeA != disabledShapeId && e.ShapeB != disabledShapeId, "Step " + step + ": an event names the disabled body's shape.");
            }
        }

        Assert.True(sawFloorContact, "The ball landed on the floor, so contacts were being reported.");
        world.GetBodyState(ballId, out var landed, out _);
        Assert.Near(0.25f, landed.Position.Y, 0.05f, "The ball fell through the disabled slab and rests on the floor.");
        world.GetBodyState(disabledId, out var after, out _);
        Assert.Equal(Bits(disabledPose.Position.Y), Bits(after.Position.Y), "The disabled body did not move.");
        Assert.Equal(Bits(disabledPose.Position.X), Bits(after.Position.X), "The disabled body did not move sideways.");
    }

    /// <summary>After warm-up, stepping the 200-body pile allocates nothing on the managed heap (the step is the hot path of every frame).</summary>
    [Case(Name = "allocation-stepping-the-pile-allocates-nothing")]
    public static void SteppingAllocatesNothing()
    {
        var recording = StepRecording.Load("pile");
        var world = new RecordedWorld(recording, useSimd: true);

        // The warm-up covers the JIT, the first sizing of every pool and the settling pile still adding contacts (per-colour contact arrays keep growing until it has
        // settled); 400 steps are about seven seconds of simulated time.
        for (var step = 0; step < 400; step++)
        {
            world.Step();
        }

        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var step = 0; step < 100; step++)
        {
            world.Step();
        }

        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(0L, allocated, "Bytes allocated by 100 steps of the 200-body pile after warm-up.");
    }

    private static int Bits(float value) => BitConverter.SingleToInt32Bits(value);

    /// <summary>
    /// Every contact and every begin event names only shapes that exist; an end event may name a destroyed shape only when <paramref name="justDestroyed"/> lists it
    /// (the first step after a destruction).
    /// </summary>
    private static void CheckConsistent(PhysicsWorld2D world, bool[] alive, HashSet<int>? justDestroyed, string where)
    {
        foreach (var c in world.Contacts)
        {
            Assert.True(IsAlive(alive, c.ShapeA) && IsAlive(alive, c.ShapeB), where + ": contact (" + c.ShapeA + ", " + c.ShapeB + ") names a destroyed or unknown shape.");
        }

        foreach (var e in world.Events)
        {
            var ends = e.Kind is ContactEventKind.EndContact or ContactEventKind.SensorExit;
            foreach (var shape in new[] { e.ShapeA, e.ShapeB })
            {
                if (IsAlive(alive, shape))
                {
                    continue;
                }

                Assert.True(ends && justDestroyed is not null && justDestroyed.Contains(shape), where + ": event " + e.Kind + " (" + e.ShapeA + ", " + e.ShapeB + ") names the destroyed shape " + shape + ".");
            }
        }
    }

    private static bool IsAlive(bool[] alive, int shape) => shape >= 0 && shape < alive.Length && alive[shape];
}
