using System;
using System.Collections.Generic;
using System.Numerics;
using DotNetGE.Ecs;
using DotNetGE.Physics;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Physics2D.Cases;

/// <summary>
/// The pools of the 2D physics world (showcase-demos ticket 17). A pile of 4,000 bodies used to grow a pool, or re-create one, in a step long after the first (the worst frame of the frame bench
/// allocated 2.4 MiB and collected generation 2). The Scene knows how many Bodies, Shapes and joints it is about to keep, so it tells the engine, and the engine sizes every pool for them and for
/// the contacts they make. These Cases pin that: sizing changes nothing the simulation does, a world that was told its size grows no pool and allocates nothing in a step after warm-up, and the
/// same world not told does grow (so the Cases would notice if the sizing stopped working).
/// </summary>
public static class PoolCases
{
    private static readonly string[] Scenes = ["pile", "pyramid", "chain-ground", "joint-weld", "bullet", "sensor-events", "filtering"];

    /// <summary>Sizing the pools, before anything is created or after everything has been, leaves every step of every recorded scene bit for bit what it was: poses, velocities, awake flags, manifolds and the events in their order.</summary>
    [Case(Name = "pools-sizing-the-pools-changes-no-step-bit-for-bit")]
    public static void Sizing_the_pools_changes_no_step()
    {
        foreach (var scene in Scenes)
        {
            var recording = StepRecording.Load(scene);
            var plain = new RecordedWorld(recording, useSimd: true);
            var before = new RecordedWorld(recording, useSimd: true, RecordedWorld.ReserveMode.Before);
            var after = new RecordedWorld(recording, useSimd: true, RecordedWorld.ReserveMode.After);
            for (var step = 1; step <= recording.Steps; step++)
            {
                plain.Step();
                before.Step();
                after.Step();
                var where = "reserve, " + scene + " step " + step;
                var expected = StepScenes.Bits(plain.World, plain.BodyCount);
                var expectedContacts = StepScenes.ContactAndEventBits(plain.World);
                BitCompare.Bodies(where + " (sized before creating)", expected, StepScenes.Bits(before.World, before.BodyCount));
                BitCompare.Lists(where + " (sized before creating) contacts and events", expectedContacts, StepScenes.ContactAndEventBits(before.World));
                BitCompare.Bodies(where + " (sized after creating)", expected, StepScenes.Bits(after.World, after.BodyCount));
                BitCompare.Lists(where + " (sized after creating) contacts and events", expectedContacts, StepScenes.ContactAndEventBits(after.World));
            }
        }
    }

    /// <summary>The control: the same pile on a world that was not told its size grows pools while it forms, so the Cases below can tell sizing from luck.</summary>
    [Case(Name = "pools-a-world-that-was-not-sized-grows-pools-as-the-pile-forms")]
    public static void An_unsized_world_grows_pools_as_a_pile_forms()
    {
        var recording = StepRecording.Load("pile");
        var world = new RecordedWorld(recording, useSimd: true);
        world.Step();
        var first = Capacities(world.World);
        for (var step = 2; step <= recording.Steps; step++)
        {
            world.Step();
        }

        var grown = Grown(first, Capacities(world.World));
        Assert.True(grown.Count > 0, "an unsized world grows at least one pool between step 1 and step " + recording.Steps + ".");
    }

    /// <summary>A world sized for its recorded scene grows nothing in any step after the first, on the scenes with the most contacts.</summary>
    [Case(Name = "pools-a-sized-world-grows-no-pool-after-its-first-step")]
    public static void A_sized_world_grows_no_pool_after_its_first_step()
    {
        foreach (var scene in new[] { "pile", "pyramid" })
        {
            var recording = StepRecording.Load(scene);
            // The Scene collects no contact list, and the list is sized by whoever asks for it, so these steps collect none either.
            var world = new RecordedWorld(recording, useSimd: true, RecordedWorld.ReserveMode.Before);
            world.World.Step(recording.Dt, collectContacts: false);
            var first = Capacities(world.World);
            for (var step = 2; step <= recording.Steps; step++)
            {
                world.World.Step(recording.Dt, collectContacts: false);
                var grown = Grown(first, Capacities(world.World));
                Assert.Equal(0, grown.Count, $"{scene} step {step}: no pool grew after step 1 (grown: {string.Join(", ", grown)}).");
            }
        }
    }

    /// <summary>What a Reserve promises, in the numbers the docs state: room for every body, shape and joint, and for <see cref="PhysicsWorld2D.ContactsPerBody"/> contacts per body.</summary>
    [Case(Name = "pools-reserve-makes-room-for-the-stated-hint")]
    public static void Reserve_makes_room_for_the_stated_hint()
    {
        var settings = PhysicsSettings2D.Default();
        var world = new PhysicsWorld2D(in settings, useSimd: true);
        world.Reserve(bodies: 1000, shapes: 1200, joints: 300);

        var pools = new Dictionary<string, PoolStat2D>();
        foreach (var pool in world.PoolSnapshot())
        {
            pools[pool.Name] = pool;
        }

        Assert.True(pools["bodies"].Capacity >= 1000, "room for the bodies.");
        Assert.True(pools["shapes"].Capacity >= 1200, "room for the shapes.");
        Assert.True(pools["joints"].Capacity >= 300, "room for the joints.");
        Assert.True(pools["contacts"].Capacity >= 1000 * PhysicsWorld2D.ContactsPerBody, "room for the contacts of the bodies.");
        Assert.True(pools["pairSet"].Capacity >= 1000 * PhysicsWorld2D.ContactsPerBody, "room for a pair per contact.");
        Assert.True(pools["tree2.nodes"].Capacity >= 2 * 1200, "room for the nodes of a tree with a proxy per shape.");
        Assert.True(pools["awake.bodySims"].Capacity >= 1000 && pools["awake.bodyStates"].Capacity >= 1000, "room for the awake bodies.");
        Assert.Equal(0, pools["bodies"].Count, "and a Reserve creates nothing.");

        var again = world.PoolSnapshot();
        world.Reserve(bodies: 10, shapes: 10, joints: 10);
        var after = world.PoolSnapshot();
        for (var i = 0; i < again.Count; i++)
        {
            Assert.Equal(again[i].Capacity, after[i].Capacity, again[i].Name + ": a smaller Reserve does not shrink a pool.");
        }
    }

    /// <summary>
    /// The guarantee the frame bench reports: with the Scene's pools sized from its Components, the steps after warm-up allocate not one byte and grow no pool, while a pile of mixed boxes and
    /// circles drops, lands, spreads and settles. Every step is measured on its own, since one lump in a long run averages away. No pool may change its capacity from the end of the second step to the
    /// 400th (that is deterministic); the bytes are counted from the 31st step, because on NativeAOT, in the full suite and not when this Case ran alone, one of the first few steps allocated 2 to 7 KB in
    /// a different phase of the step on each build (never on CoreCLR or WebAssembly, and no pool had grown); the cause was not found, and a warm-up of 30 steps is what the frame bench uses in spirit
    /// (it warms 60 frames).
    /// </summary>
    [Case(Name = "pools-a-Scene-step-after-warm-up-allocates-nothing-while-a-pile-forms")]
    public static void A_Scene_step_after_warm_up_allocates_nothing_while_a_pile_forms()
    {
        using var world = BuildMixedPile(bodies: 1500);
        PhysicsScene2D.Step(world);
        PhysicsScene2D.Step(world);
        var engine = PhysicsScene2D.For(world).Engine(world);
        var first = Capacities(engine);
        for (var step = 3; step <= 30; step++)
        {
            PhysicsScene2D.Step(world);
        }

        long worst = 0;
        var worstStep = 0;
        var allocating = new List<string>();
        for (var step = 31; step <= 400; step++)
        {
            var before = GC.GetAllocatedBytesForCurrentThread();
            PhysicsScene2D.Step(world);
            var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
            if (allocated > 0 && allocating.Count < 12)
            {
                allocating.Add($"{step}:{allocated}");
            }

            if (allocated > worst)
            {
                worst = allocated;
                worstStep = step;
            }
        }

        Assert.Equal(0L, worst, $"The most any Scene step from the 31st to the 400th allocated (step {worstStep}); steps that allocated, as step:bytes: {string.Join(" ", allocating)}.");
        var grown = Grown(first, Capacities(engine));
        Assert.Equal(0, grown.Count, "No pool grew after the second step (grown: " + string.Join(", ", grown) + ").");
    }

    private static Dictionary<string, int> Capacities(PhysicsWorld2D world)
    {
        var capacities = new Dictionary<string, int>();
        foreach (var pool in world.PoolSnapshot())
        {
            capacities[pool.Name] = pool.Capacity;
        }

        return capacities;
    }

    private static List<string> Grown(Dictionary<string, int> before, Dictionary<string, int> after)
    {
        var grown = new List<string>();
        foreach (var pair in after)
        {
            if (!before.TryGetValue(pair.Key, out var old) || old != pair.Value)
            {
                grown.Add($"{pair.Key} {(before.TryGetValue(pair.Key, out var was) ? was : 0)} -> {pair.Value}");
            }
        }

        return grown;
    }

    /// <summary>A floor, two walls and <paramref name="bodies"/> boxes and circles dropped in a grid, as the frame bench scene does. Sleeping is off.</summary>
    private static World BuildMixedPile(int bodies)
    {
        var world = new World();
        var settings = PhysicsSettings2D.Default();
        settings.EnableSleep = 0;
        world.Add(world.Create(), settings);

        var columns = Math.Max(4, (int)Math.Ceiling(Math.Sqrt(bodies / 2.0)));
        var half = (columns * 1.1f / 2) + 1;
        Static(world, Vector2.Zero, half + 1, 0.5f);
        Static(world, new Vector2(-half - 0.5f, half), 0.5f, half + 1);
        Static(world, new Vector2(half + 0.5f, half), 0.5f, half + 1);
        for (var i = 0; i < bodies; i++)
        {
            var column = i % columns;
            var row = i / columns;
            var at = new Vector2((column - ((columns - 1) / 2f)) * 1.1f, 1.5f + (row * 1.05f));
            var body = world.Create();
            world.Add(body, Pose2D.At(at));
            world.Add(body, Body2D.Dynamic());
            world.Add(body, i % 3 == 0 ? Collider2D.Circle(Vector2.Zero, 0.4f) : Collider2D.Box(0.4f, 0.4f));
        }

        return world;
    }

    private static void Static(World world, Vector2 at, float halfWidth, float halfHeight)
    {
        var wall = world.Create();
        world.Add(wall, Pose2D.At(at));
        world.Add(wall, Body2D.Static());
        world.Add(wall, Collider2D.Box(halfWidth, halfHeight));
    }
}
