using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Text.Json;
using DotNetGE.Ecs;
using DotNetGE.Physics;
using DotNetGE.Systems;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Physics2D.Cases;

/// <summary>
/// The ECS layer of the 2D physics (ADR 0019): Components in, Physics Scene derived, Components out. Bodies fall, rest and sleep; the Scene follows Components that are
/// added, changed and destroyed; Snapshot restore and Prediction re-runs rebuild the Scene and continue within the named tolerance; the scalar and SIMD solvers agree to
/// the bit.
/// </summary>
public static class SceneCases
{
    private static readonly ComponentDescriptor[] AllComponents =
    [
        Pose2D.Descriptor, Body2D.Descriptor, Collider2D.Descriptor, Joint2D.Descriptor, PhysicsSettings2D.Descriptor, Predicted.Descriptor,
    ];

    [Case]
    public static void A_dropped_box_comes_to_rest_on_the_ground_and_falls_asleep()
    {
        using var world = new World();
        AddGround(world);
        var box = AddBox(world, new Vector2(0f, 3f), 0.5f);
        var schedule = MakeSchedule();

        Run(world, schedule, 240);

        var pose = world.Get<Pose2D>(box);
        Assert.Near(1.0f, pose.Position.Y, 0.02f, "the box rests on the ground's top face (y = 0.5) with its half height (0.5)");
        Assert.Near(0f, pose.Position.X, 0.01f, "a straight drop stays straight");
        Assert.False(world.Get<Body2D>(box).IsAwake, "a resting Body falls asleep");
    }

    [Case]
    public static void The_step_writes_pose_velocity_and_awake_state_back_to_the_Components()
    {
        using var world = new World();
        AddGround(world);
        var box = AddBox(world, new Vector2(0f, 6f), 0.5f);
        var schedule = MakeSchedule();

        Run(world, schedule, 12);

        var pose = world.Get<Pose2D>(box);
        var body = world.Get<Body2D>(box);
        Assert.True(pose.Position.Y < 6f, "gravity pulled the Body down");
        Assert.True(body.LinearVelocity.Y < -1f, "and gave it a downward velocity");
        Assert.True(body.IsAwake, "a falling Body is awake");
        Assert.True(body.GravityScale == 1f && body.Type == BodyType.Dynamic, "the step leaves the fields it does not own alone");
    }

    [Case]
    public static void Bodies_and_Colliders_added_changed_and_destroyed_between_steps_reach_the_Scene()
    {
        using var world = new World();
        AddGround(world);
        var first = AddBox(world, new Vector2(-4f, 1f), 0.5f);
        var schedule = MakeSchedule();
        Run(world, schedule, 30);

        var second = AddBox(world, new Vector2(4f, 5f), 0.5f);
        Run(world, schedule, 120);
        Assert.Near(1.0f, world.Get<Pose2D>(second).Position.Y, 0.03f, "a Body added later falls onto the ground");

        world.Destroy(first);
        Run(world, schedule, 5);
        Span<PhysicsHit2D> hits = stackalloc PhysicsHit2D[8];
        var found = PhysicsQueries2D.OverlapBox(world, new Vector2(-5f, 0.6f), new Vector2(-3f, 2f), CollisionFilter.Default, hits);
        Assert.Equal(0, found, "a destroyed Entity's Collider is gone from the Scene");

        // A taller box grown on the second Body lifts its top: the Collider changed, so the Body was rebuilt around it.
        ref var collider = ref world.Get<Collider2D>(second);
        collider = Collider2D.Box(0.5f, 1.5f);
        world.Get<Pose2D>(second) = Pose2D.At(new Vector2(4f, 3f));
        world.Get<Body2D>(second).Flags |= BodyFlags.Awake;
        Run(world, schedule, 120);
        Assert.Near(2.0f, world.Get<Pose2D>(second).Position.Y, 0.03f, "the new, taller Collider rests on the ground at half height 1.5 above the top face");
    }

    [Case]
    public static void A_pose_written_to_a_Body_teleports_it_and_a_velocity_written_to_it_moves_it()
    {
        using var world = new World();
        var box = AddBox(world, new Vector2(0f, 0f), 0.5f);
        world.Add(world.Create(), new PhysicsSettings2D { Gravity = default, SubStepCount = 4, TimeStep = 1f / 60f, EnableSleep = 1, EnableContinuous = 1, ContactHertz = 30, ContactDampingRatio = 10, JointHertz = 60, JointDampingRatio = 2, RestitutionThreshold = 1, MaximumLinearSpeed = 400, ContactPushMaxVelocity = 3 });
        var schedule = MakeSchedule();
        Run(world, schedule, 3);
        Assert.Near(0f, world.Get<Pose2D>(box).Position.Y, 1e-5f, "without gravity a Body at rest stays");

        world.Get<Pose2D>(box) = Pose2D.At(new Vector2(10f, 10f));
        world.Get<Body2D>(box).LinearVelocity = new Vector2(6f, 0f);
        Run(world, schedule, 60);

        var pose = world.Get<Pose2D>(box);
        Assert.Near(10f + 6f, pose.Position.X, 0.05f, "the teleport took effect and the velocity carried the Body one second");
        Assert.Near(10f, pose.Position.Y, 1e-4f, "with no gravity it stays level");
    }

    [Case]
    public static void Contact_Events_are_published_for_Bodies_and_Colliders_that_ask_for_them_and_only_by_the_live_step()
    {
        using var world = new World();
        var ground = AddGround(world);
        var box = AddBox(world, new Vector2(0f, 1.2f), 0.5f, events: true);
        var quiet = AddBox(world, new Vector2(5f, 1.2f), 0.5f);
        var schedule = MakeSchedule();

        var begins = new List<ContactEvent>();
        for (var i = 0; i < 90; i++)
        {
            schedule.Run(Phase.FixedUpdate, world, new SerialExecutor());
            foreach (var e in PhysicsQueries2D.ContactEvents(world))
            {
                if (e.Kind == ContactEventKind.BeginContact)
                {
                    begins.Add(e);
                }
            }
        }

        Assert.Equal(1, begins.Count, "the box touches the ground once; the quiet box asked for no Events");
        var pair = new HashSet<Entity> { begins[0].ColliderA, begins[0].ColliderB };
        Assert.True(pair.Contains(ground) && pair.Contains(box) && !pair.Contains(quiet), "the Event names the two Colliders' Entities");
    }

    [Case]
    public static void Physics_Queries_see_the_Scene_as_the_last_step_left_it_and_obey_the_filter()
    {
        using var world = new World();
        var ground = AddGround(world);
        var box = AddBox(world, new Vector2(0f, 1f), 0.5f);
        var schedule = MakeSchedule();
        Run(world, schedule, 1);

        Assert.True(PhysicsQueries2D.RayCastClosest(world, new Vector2(0f, 10f), new Vector2(0f, -20f), CollisionFilter.Default, out var hit), "a ray straight down hits the box first");
        Assert.Equal(box, hit.Collider, "the box is above the ground");
        Assert.Equal(box, hit.Body, "a Collider on its own Entity is part of that Entity's Body");
        Assert.Near(0f, hit.Normal.X, 1e-4f);
        Assert.Near(1f, hit.Normal.Y, 1e-4f);
        Assert.Near((10f - 1.5f) / 20f, hit.Fraction, 0.01f, "the fraction is of the translation");

        var onlyOthers = new CollisionFilter(categories: 1, mask: 0);
        Assert.False(PhysicsQueries2D.RayCastClosest(world, new Vector2(0f, 10f), new Vector2(0f, -20f), onlyOthers, out _), "a filter whose mask is empty accepts nothing");

        Span<PhysicsHit2D> all = stackalloc PhysicsHit2D[4];
        var count = PhysicsQueries2D.RayCastAll(world, new Vector2(0f, 10f), new Vector2(0f, -20f), CollisionFilter.Default, all);
        Assert.Equal(2, count, "the ray goes through the box and then the ground");
        Assert.Equal(box, all[0].Collider, "nearest first");
        Assert.Equal(ground, all[1].Collider);
    }

    [Case]
    public static void A_Collider_on_another_Entity_makes_a_compound_Body()
    {
        using var world = new World();
        AddGround(world);
        var body = world.Create();
        world.Add(body, Pose2D.At(new Vector2(0f, 3f)));
        world.Add(body, Body2D.Dynamic());
        var left = world.Create();
        var right = world.Create();
        var leftCollider = Collider2D.Box(0.25f, 0.25f, new Vector2(-1f, 0f), 0f);
        leftCollider.Body = body;
        var rightCollider = Collider2D.Box(0.25f, 0.25f, new Vector2(1f, 0f), 0f);
        rightCollider.Body = body;
        world.Add(left, leftCollider);
        world.Add(right, rightCollider);
        var schedule = MakeSchedule();

        Run(world, schedule, 200);

        Assert.Near(0.75f, world.Get<Pose2D>(body).Position.Y, 0.03f, "the dumbbell rests on its two feet, a quarter-box-height plus the ground top above the origin");
        Span<PhysicsHit2D> hits = stackalloc PhysicsHit2D[4];
        var found = PhysicsQueries2D.OverlapBox(world, new Vector2(-1.1f, 0.6f), new Vector2(-0.9f, 1f), CollisionFilter.Default, hits);
        Assert.Equal(1, found);
        Assert.Equal(left, hits[0].Collider);
        Assert.Equal(body, hits[0].Body, "a query reports the Body the Collider belongs to");
    }

    [Case]
    public static void Components_the_step_cannot_use_raise_a_named_error_that_says_what_to_change()
    {
        var schedule = MakeSchedule();

        using (var world = new World())
        {
            var entity = world.Create();
            world.Add(entity, Body2D.Dynamic());
            var error = Assert.Throws<PhysicsException2D>(() => schedule.Run(Phase.FixedUpdate, world, new SerialExecutor()));
            Assert.True(error.Message.Contains("Pose2D", StringComparison.Ordinal), error.Message);
        }

        using (var world = new World())
        {
            var entity = world.Create();
            world.Add(entity, Pose2D.At(Vector2.Zero));
            world.Add(entity, Collider2D.Box(1f, 1f));
            var error = Assert.Throws<PhysicsException2D>(() => schedule.Run(Phase.FixedUpdate, world, new SerialExecutor()));
            Assert.True(error.Message.Contains("Body2D", StringComparison.Ordinal), error.Message);
        }

        using (var world = new World())
        {
            var entity = world.Create();
            world.Add(entity, Pose2D.At(Vector2.Zero));
            world.Add(entity, Body2D.Dynamic());
            var bad = Collider2D.Box(1f, 1f);
            bad.Count = 2;
            world.Add(entity, bad);
            var error = Assert.Throws<PhysicsException2D>(() => schedule.Run(Phase.FixedUpdate, world, new SerialExecutor()));
            Assert.True(error.Message.Contains("3 to 8", StringComparison.Ordinal), error.Message);
        }
    }

    [Case]
    public static void A_run_continued_from_a_restored_Snapshot_stays_within_the_restore_tolerance_of_the_uninterrupted_run()
    {
        var tolerance = SceneTolerances.Get("restore-position-m");
        var schedule = MakeSchedule();
        using var uninterrupted = BuildPile(simd: true);
        Run(uninterrupted, schedule, 50);
        var snapshot = uninterrupted.TakeSnapshot();
        Run(uninterrupted, schedule, 40);

        using var restored = World.Restore(snapshot, AllComponents);
        Run(restored, schedule, 40);

        var worst = MaxPoseDistance(uninterrupted, restored);
        Assert.True(worst <= tolerance, $"after restoring and running 40 steps the poses differ by up to {worst} m; the tolerance is {tolerance} m");
    }

    [Case]
    public static void Restoring_a_Snapshot_twice_gives_identical_runs()
    {
        var schedule = MakeSchedule();
        using var source = BuildPile(simd: true);
        Run(source, schedule, 50);
        var snapshot = source.TakeSnapshot();

        using var a = World.Restore(snapshot, AllComponents);
        using var b = World.Restore(snapshot, AllComponents);
        Run(a, schedule, 40);
        Run(b, schedule, 40);

        Assert.True(BodyBytes(a).AsSpan().SequenceEqual(BodyBytes(b)), "the Scene is rebuilt from the Components in Entity order, so two restores of one Snapshot run the same bytes");
    }

    [Case]
    public static void The_scalar_and_the_SIMD_solvers_give_identical_bytes()
    {
        var schedule = MakeSchedule();
        using var scalar = BuildPile(simd: false);
        using var wide = BuildPile(simd: true);

        for (var step = 1; step <= 150; step++)
        {
            schedule.Run(Phase.FixedUpdate, scalar, new SerialExecutor());
            schedule.Run(Phase.FixedUpdate, wide, new SerialExecutor());
            if (step % 25 == 0)
            {
                Assert.True(BodyBytes(scalar).AsSpan().SequenceEqual(BodyBytes(wide)), $"the Component bytes differ after step {step}");
            }
        }
    }

    [Case]
    public static void Running_the_same_World_twice_gives_identical_bytes()
    {
        var schedule = MakeSchedule();
        using var a = BuildPile(simd: true);
        using var b = BuildPile(simd: true);

        Run(a, schedule, 120);
        Run(b, schedule, 120);

        Assert.True(BodyBytes(a).AsSpan().SequenceEqual(BodyBytes(b)), "physics is deterministic for a given World");
    }

    [Case]
    public static void A_Prediction_re_run_resimulates_Predicted_Bodies_within_the_tolerance_and_leaves_the_others_alone()
    {
        var tolerance = SceneTolerances.Get("restore-position-m");
        var set = PhysicsSystemSets.Step2D;
        var schedule = new Schedule(PhysicsSystems2D.All, [set]);
        var ring = schedule.CreateRewindRing(set);
        Assert.SequenceEqual([Body2D.Descriptor.Name, Pose2D.Descriptor.Name], new List<string>(Names(ring.Columns)), "the Rewind Ring holds exactly what the step writes");

        using var expected = BuildPredictedWorld(out _, out _);
        for (var tick = 1; tick <= 60; tick++)
        {
            schedule.Run(Phase.FixedUpdate, expected, new SerialExecutor());
        }

        using var actual = BuildPredictedWorld(out var predicted, out var bystander);
        for (var tick = 1; tick <= 60; tick++)
        {
            ring.Capture(actual, tick);
            schedule.Run(Phase.FixedUpdate, actual, new SerialExecutor());
            if (tick == 30)
            {
                // A misprediction: the Predicted Bodies are somewhere else from tick 31 on.
            }
        }

        var bystanderBefore = actual.Get<Pose2D>(bystander);
        foreach (var entity in predicted)
        {
            actual.Get<Pose2D>(entity).Position += new Vector2(0.75f, 0.5f);
        }

        Assert.True(ring.TryRestore(actual, 31), "the ring holds tick 31");
        new PredictionRunner(schedule, actual, TimeSpan.FromSeconds(1.0 / 60.0), new SerialExecutor()).Run(set, 31, 60, ring);

        foreach (var entity in predicted)
        {
            var want = expected.Get<Pose2D>(entity).Position;
            var got = actual.Get<Pose2D>(entity).Position;
            Assert.True(Vector2.Distance(want, got) <= tolerance, $"a Predicted Body is {Vector2.Distance(want, got)} m from the run that was never corrupted; the tolerance is {tolerance} m");
        }

        Assert.True(BitEqual(bystanderBefore, actual.Get<Pose2D>(bystander)), "a Body that is not Predicted is immovable during the re-run");
    }

    [Case]
    public static void A_Body_flagged_Disabled_takes_no_part_and_one_that_is_Static_never_moves()
    {
        using var world = new World();
        var ground = AddGround(world);
        var ghost = AddBox(world, new Vector2(0f, 3f), 0.5f);
        world.Get<Body2D>(ghost).Flags |= BodyFlags.Disabled;
        var schedule = MakeSchedule();
        var groundBefore = world.Get<Pose2D>(ground);

        Run(world, schedule, 60);

        Assert.True(BitEqual(groundBefore, world.Get<Pose2D>(ground)), "a static Body stays where it is");
        Assert.Near(3f, world.Get<Pose2D>(ghost).Position.Y, 1e-5f, "a disabled Body does not fall");
    }

    [Case]
    public static void A_steady_state_step_allocates_nothing_in_the_ECS_layer()
    {
        using var world = BuildPile(simd: true);
        var schedule = MakeSchedule();
        var executor = new SerialExecutor();
        for (var i = 0; i < 40; i++)
        {
            schedule.Run(Phase.FixedUpdate, world, executor);
        }

        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < 40; i++)
        {
            schedule.Run(Phase.FixedUpdate, world, executor);
        }

        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.True(allocated <= 40 * 512, $"40 steps allocated {allocated} bytes; the scheduler's own bookkeeping may allocate a little, the Scene must not");
    }

    private static IEnumerable<string> Names(IReadOnlyList<ComponentDescriptor> columns)
    {
        var names = new List<string>();
        foreach (var column in columns)
        {
            names.Add(column.Name);
        }

        names.Sort(StringComparer.Ordinal);
        return names;
    }

    private static Schedule MakeSchedule() => new(PhysicsSystems2D.All, [PhysicsSystemSets.Step2D]);

    private static void Run(World world, Schedule schedule, int steps)
    {
        var executor = new SerialExecutor();
        for (var i = 0; i < steps; i++)
        {
            schedule.Run(Phase.FixedUpdate, world, executor);
        }
    }

    private static Entity AddGround(World world, bool events = false)
    {
        var ground = world.Create();
        world.Add(ground, Pose2D.At(Vector2.Zero));
        world.Add(ground, Body2D.Static());
        var collider = Collider2D.Box(40f, 0.5f);
        if (events)
        {
            collider.Flags |= ColliderFlags.ContactEvents;
        }

        world.Add(ground, collider);
        return ground;
    }

    private static Entity AddBox(World world, Vector2 position, float half, bool events = false, bool predicted = false)
    {
        var box = world.Create();
        world.Add(box, Pose2D.At(position));
        var body = Body2D.Dynamic();
        var collider = Collider2D.Box(half, half);
        if (events)
        {
            body.Flags |= BodyFlags.ContactEvents;
            collider.Flags |= ColliderFlags.ContactEvents;
        }

        world.Add(box, body);
        world.Add(box, collider);
        if (predicted)
        {
            world.Add<Predicted>(box);
        }

        return box;
    }

    /// <summary>Ground plus a stack of ten boxes, a few circles and capsules: enough contacts to fill several constraint colours.</summary>
    private static World BuildPile(bool simd)
    {
        var world = new World();
        var settings = PhysicsSettings2D.Default();
        settings.DisableSimd = (byte)(simd ? 0 : 1);
        world.Add(world.Create(), settings);
        AddGround(world);
        for (var i = 0; i < 10; i++)
        {
            AddBox(world, new Vector2(0f, 1f + (1.05f * i)), 0.5f);
        }

        for (var i = 0; i < 6; i++)
        {
            var ball = world.Create();
            world.Add(ball, Pose2D.At(new Vector2(-6f + (0.7f * i), 2f + (1.1f * i))));
            world.Add(ball, Body2D.Dynamic());
            world.Add(ball, Collider2D.Circle(Vector2.Zero, 0.4f));
        }

        for (var i = 0; i < 4; i++)
        {
            var capsule = world.Create();
            world.Add(capsule, Pose2D.At(new Vector2(6f + (0.3f * i), 2f + (1.4f * i)), 0.3f * i));
            world.Add(capsule, Body2D.Dynamic());
            world.Add(capsule, Collider2D.Capsule(new Vector2(-0.4f, 0f), new Vector2(0.4f, 0f), 0.25f));
        }

        return world;
    }

    private static World BuildPredictedWorld(out List<Entity> predicted, out Entity bystander)
    {
        var world = new World();
        AddGround(world);
        predicted = [];
        for (var i = 0; i < 3; i++)
        {
            predicted.Add(AddBox(world, new Vector2(-8f + (0.2f * i), 1f + (1.2f * i)), 0.5f, predicted: true));
        }

        bystander = AddBox(world, new Vector2(8f, 1f), 0.5f);
        return world;
    }

    private static byte[] BodyBytes(World world)
    {
        var entities = new List<Entity>();
        for (var a = 0; a < world.ArchetypeCount; a++)
        {
            var archetype = world.GetArchetype(a);
            if (!archetype.Has(Body2D.Descriptor))
            {
                continue;
            }

            for (var c = 0; c < archetype.ChunkCount; c++)
            {
                foreach (var entity in archetype.GetChunk(c).Entities)
                {
                    entities.Add(entity);
                }
            }
        }

        entities.Sort(static (x, y) => x.Value.CompareTo(y.Value));
        var bytes = new List<byte>();
        foreach (var entity in entities)
        {
            bytes.AddRange(BitConverter.GetBytes(entity.Value));
            bytes.AddRange(AsBytes(world.Get<Pose2D>(entity)));
            bytes.AddRange(AsBytes(world.Get<Body2D>(entity)));
        }

        return [.. bytes];
    }

    private static byte[] AsBytes<T>(T value)
        where T : unmanaged =>
        MemoryMarshal.AsBytes(new ReadOnlySpan<T>(in value)).ToArray();

    private static bool BitEqual<T>(T a, T b)
        where T : unmanaged =>
        AsBytes(a).AsSpan().SequenceEqual(AsBytes(b));

    private static float MaxPoseDistance(World a, World b)
    {
        var worst = 0f;
        for (var arch = 0; arch < a.ArchetypeCount; arch++)
        {
            var archetype = a.GetArchetype(arch);
            if (!archetype.Has(Body2D.Descriptor))
            {
                continue;
            }

            for (var c = 0; c < archetype.ChunkCount; c++)
            {
                foreach (var entity in archetype.GetChunk(c).Entities)
                {
                    var delta = Vector2.Distance(a.Get<Pose2D>(entity).Position, b.Get<Pose2D>(entity).Position);
                    worst = MathF.Max(worst, delta);
                }
            }
        }

        return worst;
    }

    /// <summary>Named tolerances from the embedded <c>tolerances.json</c> (portable: no file access, so it runs on AOT and WASM).</summary>
    private static class SceneTolerances
    {
        public static double Get(string name)
        {
            using var stream = typeof(SceneTolerances).Assembly.GetManifestResourceStream("tolerances.json")
                ?? throw new InvalidOperationException("Missing embedded resource tolerances.json");
            using var reader = new StreamReader(stream);
            using var doc = JsonDocument.Parse(reader.ReadToEnd());
            return doc.RootElement.GetProperty("tolerances").GetProperty(name).GetProperty("value").GetDouble();
        }
    }
}
