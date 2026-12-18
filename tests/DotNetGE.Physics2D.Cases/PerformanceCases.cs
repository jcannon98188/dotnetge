using System;
using System.Numerics;
using DotNetGE.Ecs;
using DotNetGE.Physics;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Physics2D.Cases;

/// <summary>
/// The performance pass over the 2D physics (showcase-demos ticket 12): every optimisation is bit-exact, so these Cases pin the properties it relies on. Stepping the engine
/// without collecting contacts is the same simulation; the Physics Scene asks for no contact list, since nothing in the ECS layer reads it; the Scene's per-step lists come out
/// in Entity order whatever the order the chunks hold them in; and a steady-state step allocates nothing, in the engine and in the Scene.
/// </summary>
public static class PerformanceCases
{
    [Case]
    public static void Stepping_without_collecting_contacts_is_the_same_simulation_bit_for_bit()
    {
        var recording = StepRecording.Load("pile");
        var collecting = new RecordedWorld(recording, useSimd: true);
        var skipping = new RecordedWorld(recording, useSimd: true);
        var anyContacts = false;

        for (var step = 1; step <= 150; step++)
        {
            collecting.World.Step(recording.Dt);
            skipping.World.Step(recording.Dt, collectContacts: false);
            anyContacts |= collecting.World.Contacts.Length > 0;

            Assert.Equal(0, skipping.World.Contacts.Length, $"step {step}: a step that collects no contacts leaves the contact list empty.");
            Assert.Equal(collecting.World.Events.Length, skipping.World.Events.Length, $"step {step}: the events do not depend on the contact list.");
            for (var i = 0; i < collecting.World.Events.Length; i++)
            {
                var a = collecting.World.Events[i];
                var b = skipping.World.Events[i];
                Assert.True(a.Kind == b.Kind && a.ShapeA == b.ShapeA && a.ShapeB == b.ShapeB && a.UserDataA == b.UserDataA && a.UserDataB == b.UserDataB, $"step {step}: event {i} is the same.");
            }

            for (var body = 0; body < collecting.BodyCount; body++)
            {
                collecting.World.GetBodyState(body, out var poseA, out var stateA);
                skipping.World.GetBodyState(body, out var poseB, out var stateB);
                var same = Bits(poseA.Position.X) == Bits(poseB.Position.X)
                    && Bits(poseA.Position.Y) == Bits(poseB.Position.Y)
                    && Bits(poseA.Cos) == Bits(poseB.Cos)
                    && Bits(poseA.Sin) == Bits(poseB.Sin)
                    && Bits(stateA.LinearVelocity.X) == Bits(stateB.LinearVelocity.X)
                    && Bits(stateA.LinearVelocity.Y) == Bits(stateB.LinearVelocity.Y)
                    && Bits(stateA.AngularVelocity) == Bits(stateB.AngularVelocity)
                    && stateA.IsAwake == stateB.IsAwake;
                Assert.True(same, $"step {step} body {body}: pose and velocity are the same bit for bit.");
            }
        }

        Assert.True(anyContacts, "the pile touches, so the collecting world did build a contact list.");
    }

    [Case]
    public static void The_Physics_Scene_asks_the_engine_for_no_contact_list()
    {
        using var world = BuildPile(boxes: 40);
        for (var i = 0; i < 90; i++)
        {
            PhysicsScene2D.Step(world);
        }

        var engine = PhysicsScene2D.For(world).Engine(world);
        Assert.Equal(0, engine.Contacts.Length, "nothing in the ECS layer reads the engine's contact list, so the Scene does not pay for building it every step.");
    }

    [Case]
    public static void The_Scene_orders_its_Bodies_by_Entity_whatever_order_the_chunks_hold_them_in()
    {
        const int Count = 60;
        using var natural = new World();
        using var scrambled = new World();
        AddSettings(natural);
        AddSettings(scrambled);
        AddFloor(natural);
        AddFloor(scrambled);

        // In the first World each box gets its Components in one go; in the second the poses go in first and the Bodies and Colliders come later in reverse, so the chunk
        // that holds the boxes lists them back to front.
        var naturalBoxes = new Entity[Count];
        var scrambledBoxes = new Entity[Count];
        for (var i = 0; i < Count; i++)
        {
            var position = BoxPosition(i);
            naturalBoxes[i] = natural.Create();
            natural.Add(naturalBoxes[i], Pose2D.At(position));
            natural.Add(naturalBoxes[i], Body2D.Dynamic());
            natural.Add(naturalBoxes[i], Collider2D.Box(0.5f, 0.5f));
            scrambledBoxes[i] = scrambled.Create();
            scrambled.Add(scrambledBoxes[i], Pose2D.At(position));
        }

        for (var i = Count - 1; i >= 0; i--)
        {
            scrambled.Add(scrambledBoxes[i], Body2D.Dynamic());
            scrambled.Add(scrambledBoxes[i], Collider2D.Box(0.5f, 0.5f));
        }

        for (var step = 0; step < 120; step++)
        {
            PhysicsScene2D.Step(natural);
            PhysicsScene2D.Step(scrambled);
        }

        for (var i = 0; i < Count; i++)
        {
            Assert.Equal(naturalBoxes[i], scrambledBoxes[i], "both Worlds hand out the same Entities.");
            var a = natural.Get<Pose2D>(naturalBoxes[i]);
            var b = scrambled.Get<Pose2D>(scrambledBoxes[i]);
            var same = Bits(a.Position.X) == Bits(b.Position.X) && Bits(a.Position.Y) == Bits(b.Position.Y) && Bits(a.Cos) == Bits(b.Cos) && Bits(a.Sin) == Bits(b.Sin);
            Assert.True(same, $"box {i} ends in the same pose bit for bit, so the Scene created its Bodies in Entity order in both.");
        }
    }

    /// <summary>
    /// The hot-path allocation guarantee for the Scene: with the pile settled and every pool at its high-water mark, a step of the Physics Scene (Gather, Reconcile, push,
    /// engine step, pull, publish) allocates not one byte. Sleeping is off, so the whole pile is solved every step.
    /// </summary>
    [Case(Name = "allocation-a-steady-state-Scene-step-allocates-nothing")]
    public static void A_steady_state_Scene_step_allocates_nothing()
    {
        using var world = BuildPile(boxes: 120);
        for (var i = 0; i < 600; i++)
        {
            PhysicsScene2D.Step(world);
        }

        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < 120; i++)
        {
            PhysicsScene2D.Step(world);
        }

        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(0L, allocated, "Bytes allocated by 120 Scene steps of a 120-box pile after warm-up.");
    }

    /// <summary>The same guarantee for the engine on its own, on a pile larger than the recorded 200-body one, with the contact list and the events collected.</summary>
    [Case(Name = "allocation-a-steady-state-engine-step-allocates-nothing-with-sleep-off")]
    public static void A_steady_state_engine_step_allocates_nothing_with_sleep_off()
    {
        using var world = BuildPile(boxes: 120);
        for (var i = 0; i < 600; i++)
        {
            PhysicsScene2D.Step(world);
        }

        // The Scene never collects contacts, so the contact list and the event list have not been sized yet: a few collecting steps size them.
        var engine = PhysicsScene2D.For(world).Engine(world);
        for (var i = 0; i < 20; i++)
        {
            engine.Step(1f / 60f);
        }

        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < 120; i++)
        {
            engine.Step(1f / 60f);
        }

        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(0L, allocated, "Bytes allocated by 120 engine steps, contacts collected, of a 120-box pile after warm-up.");
    }

    private static int Bits(float value) => BitConverter.SingleToInt32Bits(value);

    private static void AddSettings(World world)
    {
        var settings = PhysicsSettings2D.Default();
        settings.EnableSleep = 0;
        world.Add(world.Create(), settings);
    }

    private static void AddFloor(World world)
    {
        var floor = world.Create();
        world.Add(floor, Pose2D.At(Vector2.Zero));
        world.Add(floor, Body2D.Static());
        world.Add(floor, Collider2D.Box(40f, 0.5f));
    }

    private static Vector2 BoxPosition(int i) => new(-6f + (1.1f * (i % 12)), 1.2f + (1.1f * (i / 12)));

    /// <summary>A floor and <paramref name="boxes"/> boxes in a grid, 12 to a row, that drop onto it. Sleeping is off.</summary>
    private static World BuildPile(int boxes)
    {
        var world = new World();
        AddSettings(world);
        AddFloor(world);
        for (var i = 0; i < boxes; i++)
        {
            var box = world.Create();
            world.Add(box, Pose2D.At(BoxPosition(i)));
            world.Add(box, Body2D.Dynamic());
            world.Add(box, Collider2D.Box(0.5f, 0.5f));
        }

        return world;
    }
}
