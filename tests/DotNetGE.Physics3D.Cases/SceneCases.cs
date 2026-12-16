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

namespace DotNetGE.Physics3D.Cases;

/// <summary>
/// The ECS layer of the 3D physics (ADR 0019): Components in, Physics Scene derived, Components out. Bodies fall, rest and sleep; the Scene follows Components that are
/// added, changed and destroyed; Snapshot restore and Prediction re-runs rebuild the Scene and continue within the named tolerance; the scalar and SIMD solvers agree to
/// the bit. The expected values are what the physics says (a box of half height 0.5 on a floor whose top is at 0.5 rests at 1.0) and never what the engine printed.
/// </summary>
public static class SceneCases
{
    private static readonly ComponentDescriptor[] AllComponents =
    [
        Pose3D.Descriptor, Body3D.Descriptor, Collider3D.Descriptor, Joint3D.Descriptor, PhysicsSettings3D.Descriptor, Predicted.Descriptor,
    ];

    [Case]
    public static void A_dropped_box_comes_to_rest_on_the_ground_and_falls_asleep()
    {
        using var world = new World();
        AddGround(world);
        var box = AddBox(world, new Vector3(0f, 3f, 0f), 0.5f);
        var schedule = MakeSchedule();

        Run(world, schedule, 240);

        var pose = world.Get<Pose3D>(box);
        Assert.Near(1.0f, pose.Position.Y, 0.02f, "the box rests on the ground's top face (y = 0.5) with its half height (0.5)");
        Assert.Near(0f, pose.Position.X, 0.01f, "a straight drop stays straight");
        Assert.Near(0f, pose.Position.Z, 0.01f, "a straight drop stays straight");
        Assert.False(world.Get<Body3D>(box).IsAwake, "a resting Body falls asleep");
    }

    [Case]
    public static void The_step_writes_pose_velocity_and_awake_state_back_to_the_Components()
    {
        using var world = new World();
        AddGround(world);
        var box = AddBox(world, new Vector3(0f, 6f, 0f), 0.5f);
        var schedule = MakeSchedule();

        Run(world, schedule, 12);

        var pose = world.Get<Pose3D>(box);
        var body = world.Get<Body3D>(box);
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
        var first = AddBox(world, new Vector3(-4f, 1f, 0f), 0.5f);
        var schedule = MakeSchedule();
        Run(world, schedule, 30);

        var second = AddBox(world, new Vector3(4f, 5f, 0f), 0.5f);
        Run(world, schedule, 120);
        Assert.Near(1.0f, world.Get<Pose3D>(second).Position.Y, 0.03f, "a Body added later falls onto the ground");

        world.Destroy(first);
        Run(world, schedule, 5);
        Span<PhysicsHit3D> hits = stackalloc PhysicsHit3D[8];
        var found = PhysicsQueries3D.OverlapBox(world, new Vector3(-5f, 0.6f, -1f), new Vector3(-3f, 2f, 1f), CollisionFilter.Default, hits);
        Assert.Equal(0, found, "a destroyed Entity's Collider is gone from the Scene");

        // A taller box in place of the second Body's Collider: the Collider changed, so the Body was rebuilt around it.
        world.Get<Collider3D>(second) = Collider3D.Box(new Vector3(0.5f, 1.5f, 0.5f));
        world.Get<Pose3D>(second) = Pose3D.At(new Vector3(4f, 3f, 0f));
        world.Get<Body3D>(second).Flags |= BodyFlags3D.Awake;
        Run(world, schedule, 120);
        Assert.Near(2.0f, world.Get<Pose3D>(second).Position.Y, 0.03f, "the new, taller Collider rests on the ground at half height 1.5 above the top face");
    }

    [Case]
    public static void A_pose_written_to_a_Body_teleports_it_and_a_velocity_written_to_it_moves_it()
    {
        using var world = new World();
        var settings = PhysicsSettings3D.Default();
        settings.Gravity = Vector3.Zero;
        world.Add(world.Create(), settings);
        var box = AddBox(world, Vector3.Zero, 0.5f);
        world.Get<Body3D>(box).LinearDamping = 0f;
        var schedule = MakeSchedule();
        Run(world, schedule, 3);
        Assert.Near(0f, world.Get<Pose3D>(box).Position.Y, 1e-5f, "without gravity a Body at rest stays");

        world.Get<Pose3D>(box) = Pose3D.At(new Vector3(10f, 10f, 10f));
        world.Get<Body3D>(box).LinearVelocity = new Vector3(6f, 0f, 0f);
        Run(world, schedule, 60);

        var pose = world.Get<Pose3D>(box);
        Assert.Near(10f + 6f, pose.Position.X, 0.01f, "the teleport took effect and the velocity carried the Body one second");
        Assert.Near(10f, pose.Position.Y, 1e-4f, "with no gravity it stays level");
        Assert.Near(10f, pose.Position.Z, 1e-4f, "and straight");
    }

    [Case]
    public static void Contact_Events_are_published_for_Colliders_that_ask_for_them_and_only_by_the_live_step()
    {
        using var world = new World();
        var ground = AddGround(world);
        var box = AddBox(world, new Vector3(0f, 1.2f, 0f), 0.5f, events: true);
        var quiet = AddBox(world, new Vector3(5f, 1.2f, 0f), 0.5f);
        var schedule = MakeSchedule();

        var begins = new List<ContactEvent>();
        for (var i = 0; i < 90; i++)
        {
            schedule.Run(Phase.FixedUpdate, world, new SerialExecutor());
            foreach (var e in PhysicsQueries3D.ContactEvents(world))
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
    public static void A_Sensor_reports_a_visitor_entering_and_leaving_and_has_no_physical_response()
    {
        using var world = new World();
        var sensor = world.Create();
        world.Add(sensor, Pose3D.At(new Vector3(0f, 3f, 0f)));
        world.Add(sensor, Body3D.Static());
        var sensorCollider = Collider3D.Box(new Vector3(2f, 0.5f, 2f));
        sensorCollider.Flags = ColliderFlags3D.Sensor | ColliderFlags3D.SensorEvents;
        world.Add(sensor, sensorCollider);
        var ball = world.Create();
        world.Add(ball, Pose3D.At(new Vector3(0f, 6f, 0f)));
        world.Add(ball, Body3D.Dynamic());
        var ballCollider = Collider3D.Sphere(0.25f);
        ballCollider.Flags = ColliderFlags3D.SensorEvents;
        world.Add(ball, ballCollider);
        var schedule = MakeSchedule();

        var seen = new List<ContactEvent>();
        for (var i = 0; i < 90; i++)
        {
            schedule.Run(Phase.FixedUpdate, world, new SerialExecutor());
            seen.AddRange(PhysicsQueries3D.ContactEvents(world).ToArray());
        }

        Assert.Equal(2, seen.Count, "one enter and one exit");
        Assert.Equal(ContactEventKind.SensorEnter, seen[0].Kind);
        Assert.Equal(ContactEventKind.SensorExit, seen[1].Kind);
        Assert.Equal(sensor, seen[0].ColliderA, "the Sensor comes first");
        Assert.Equal(ball, seen[0].ColliderB, "then its visitor");
        Assert.True(world.Get<Pose3D>(ball).Position.Y < 2f, "the ball fell through the Sensor: a Sensor does not push back");
    }

    [Case]
    public static void Physics_Queries_see_the_Scene_as_the_last_step_left_it_and_obey_the_filter()
    {
        using var world = new World();
        var ground = AddGround(world);
        var box = AddBox(world, new Vector3(0f, 1f, 0f), 0.5f);
        var schedule = MakeSchedule();
        Run(world, schedule, 1);

        Assert.True(PhysicsQueries3D.RayCastClosest(world, new Vector3(0f, 10f, 0f), new Vector3(0f, -20f, 0f), CollisionFilter.Default, out var hit), "a ray straight down hits the box first");
        Assert.Equal(box, hit.Collider, "the box is above the ground");
        Assert.Equal(box, hit.Body, "a Collider on its own Entity is part of that Entity's Body");
        Assert.Near(0f, hit.Normal.X, 1e-4f);
        Assert.Near(1f, hit.Normal.Y, 1e-4f);
        Assert.Near(0f, hit.Normal.Z, 1e-4f);
        Assert.Near((10f - 1.5f) / 20f, hit.Fraction, 0.01f, "the fraction is of the translation");
        Assert.Near(1.5f, hit.Point.Y, 0.02f, "the point is on the top face");

        var onlyOthers = new CollisionFilter(categories: 1, mask: 0);
        Assert.False(PhysicsQueries3D.RayCastClosest(world, new Vector3(0f, 10f, 0f), new Vector3(0f, -20f, 0f), onlyOthers, out _), "a filter whose mask is empty accepts nothing");

        Span<PhysicsHit3D> all = stackalloc PhysicsHit3D[4];
        var count = PhysicsQueries3D.RayCastAll(world, new Vector3(0f, 10f, 0f), new Vector3(0f, -20f, 0f), CollisionFilter.Default, all);
        Assert.Equal(2, count, "the ray goes through the box and then the ground");
        Assert.Equal(box, all[0].Collider, "nearest first");
        Assert.Equal(ground, all[1].Collider);
    }

    [Case]
    public static void Overlap_and_shape_cast_queries_report_the_Colliders_they_find()
    {
        using var world = new World();
        AddGround(world);
        var box = AddBox(world, new Vector3(0f, 1f, 0f), 0.5f);
        var schedule = MakeSchedule();
        Run(world, schedule, 1);

        Span<PhysicsHit3D> hits = stackalloc PhysicsHit3D[4];
        var inside = PhysicsQueries3D.OverlapShape(world, Collider3D.Sphere(0.3f), Pose3D.At(new Vector3(0.6f, 1f, 0f)), CollisionFilter.Default, hits);
        Assert.Equal(1, inside, "a ball 0.6 from the box centre overlaps its face at 0.5 (its radius is 0.3)");
        Assert.Equal(box, hits[0].Collider);

        var apart = PhysicsQueries3D.OverlapShape(world, Collider3D.Sphere(0.3f), Pose3D.At(new Vector3(2f, 1f, 0f)), CollisionFilter.Default, hits);
        Assert.Equal(0, apart, "a ball at 2 m touches nothing");

        Assert.True(PhysicsQueries3D.CastShape(world, Collider3D.Sphere(0.25f), Pose3D.At(new Vector3(5f, 1f, 0f)), new Vector3(-10f, 0f, 0f), CollisionFilter.Default, out var cast), "a ball swept along -X reaches the box");
        Assert.Equal(box, cast.Collider);
        Assert.Near((5f - 0.5f - 0.25f) / 10f, cast.Fraction, 0.005f, "it stops when its surface meets the box's +X face: 5 - 0.5 - 0.25 metres of the 10");
        Assert.Near(1f, cast.Normal.X, 1e-3f, "the normal faces the ball");
        Assert.False(PhysicsQueries3D.CastShape(world, Collider3D.Sphere(0.25f), Pose3D.At(new Vector3(5f, 1f, 4f)), new Vector3(-10f, 0f, 0f), CollisionFilter.Default, out _), "swept past the box on the Z side it hits nothing");
    }

    [Case]
    public static void A_Collider_on_another_Entity_makes_a_compound_Body()
    {
        using var world = new World();
        AddGround(world);
        var body = world.Create();
        world.Add(body, Pose3D.At(new Vector3(0f, 3f, 0f)));
        world.Add(body, Body3D.Dynamic());
        var left = world.Create();
        var right = world.Create();
        var leftCollider = Collider3D.Box(new Vector3(0.25f, 0.25f, 0.25f), new Vector3(-1f, 0f, 0f));
        leftCollider.Body = body;
        var rightCollider = Collider3D.Box(new Vector3(0.25f, 0.25f, 0.25f), new Vector3(1f, 0f, 0f));
        rightCollider.Body = body;
        world.Add(left, leftCollider);
        world.Add(right, rightCollider);
        var schedule = MakeSchedule();

        Run(world, schedule, 240);

        Assert.Near(0.75f, world.Get<Pose3D>(body).Position.Y, 0.03f, "the dumbbell rests on its two feet, a quarter-box-height plus the ground top above the origin");
        Span<PhysicsHit3D> hits = stackalloc PhysicsHit3D[4];
        var found = PhysicsQueries3D.OverlapBox(world, new Vector3(-1.1f, 0.6f, -0.1f), new Vector3(-0.9f, 1f, 0.1f), CollisionFilter.Default, hits);
        Assert.Equal(1, found);
        Assert.Equal(left, hits[0].Collider);
        Assert.Equal(body, hits[0].Body, "a query reports the Body the Collider belongs to");
    }

    [Case]
    public static void Hull_and_mesh_Colliders_come_from_the_registered_collision_assets()
    {
        using var world = new World();
        var floor = world.Create();
        world.Add(floor, Pose3D.At(Vector3.Zero));
        world.Add(floor, Body3D.Static());
        var tiles = CollisionAssets3D.RegisterMesh(
            [new Vector3(-20f, 0f, -20f), new Vector3(-20f, 0f, 20f), new Vector3(20f, 0f, -20f), new Vector3(20f, 0f, 20f)],
            [0, 1, 2, 2, 1, 3]);
        world.Add(floor, Collider3D.Mesh(tiles));

        var cube = CollisionAssets3D.RegisterHull(
        [
            new Vector3(-0.5f, -0.5f, -0.5f), new Vector3(0.5f, -0.5f, -0.5f), new Vector3(-0.5f, 0.5f, -0.5f), new Vector3(0.5f, 0.5f, -0.5f),
            new Vector3(-0.5f, -0.5f, 0.5f), new Vector3(0.5f, -0.5f, 0.5f), new Vector3(-0.5f, 0.5f, 0.5f), new Vector3(0.5f, 0.5f, 0.5f),
        ]);
        var block = world.Create();
        world.Add(block, Pose3D.At(new Vector3(0f, 2f, 0f)));
        world.Add(block, Body3D.Dynamic());
        world.Add(block, Collider3D.ConvexHull(cube));
        var ball = world.Create();
        world.Add(ball, Pose3D.At(new Vector3(5f, 2f, 0f)));
        world.Add(ball, Body3D.Dynamic());
        world.Add(ball, Collider3D.Sphere(0.4f));
        var schedule = MakeSchedule();

        Run(world, schedule, 240);

        Assert.Near(0.5f, world.Get<Pose3D>(block).Position.Y, 0.03f, "a unit cube hull rests flat on a mesh floor at half its edge");
        Assert.Near(0.4f, world.Get<Pose3D>(ball).Position.Y, 0.03f, "a ball rests on the mesh floor at its radius");
    }

    [Case]
    public static void A_hinge_Joint3D_swings_a_pendulum_on_a_circle_around_its_pivot()
    {
        using var world = new World();
        var pivot = world.Create();
        world.Add(pivot, Pose3D.At(new Vector3(0f, 5f, 0f)));
        world.Add(pivot, Body3D.Static());
        world.Add(pivot, Collider3D.Box(new Vector3(0.1f, 0.1f, 0.1f)));
        var bob = world.Create();
        world.Add(bob, Pose3D.At(new Vector3(2f, 5f, 0f)));
        world.Add(bob, Body3D.Dynamic());
        world.Add(bob, Collider3D.Sphere(0.25f));
        world.Add(world.Create(), Joint3D.Hinge(pivot, bob, Vector3.Zero, new Vector3(-2f, 0f, 0f), new Vector3(0f, 0f, 1f)));
        var schedule = MakeSchedule();

        var lowest = 5f;
        for (var i = 0; i < 90; i++)
        {
            schedule.Run(Phase.FixedUpdate, world, new SerialExecutor());
            var position = world.Get<Pose3D>(bob).Position;
            Assert.Near(2f, Vector3.Distance(position, new Vector3(0f, 5f, 0f)), 0.02f, "a rod of 2 m: the bob stays on the circle (step " + i + ")");
            Assert.Near(0f, position.Z, 1e-3f, "and in the plane the hinge axis leaves free");
            lowest = MathF.Min(lowest, position.Y);
        }

        Assert.True(lowest < 3.2f, "released level with the pivot, the bob swung down at least to the quarter of the circle (lowest was " + lowest + ")");
    }

    [Case]
    public static void Joined_Bodies_collide_with_each_other_only_when_the_joint_says_so()
    {
        var withoutCollision = CountBeginEvents(collideConnected: false, out var distanceApart);
        Assert.Equal(0, withoutCollision, "two joined overlapping Bodies ignore each other");
        Assert.Near(0.5f, distanceApart, 0.02f, "and stay where the joint holds them");

        var withCollision = CountBeginEvents(collideConnected: true, out _);
        Assert.True(withCollision >= 1, "with CollideConnected the same two Bodies touch each other");
    }

    [Case]
    public static void Components_the_step_cannot_use_raise_a_named_error_that_says_what_to_change()
    {
        var schedule = MakeSchedule();

        using (var world = new World())
        {
            var entity = world.Create();
            world.Add(entity, Body3D.Dynamic());
            var error = Assert.Throws<PhysicsException3D>(() => schedule.Run(Phase.FixedUpdate, world, new SerialExecutor()));
            Assert.True(error.Message.Contains("Pose3D", StringComparison.Ordinal), error.Message);
        }

        using (var world = new World())
        {
            var entity = world.Create();
            world.Add(entity, Pose3D.At(Vector3.Zero));
            world.Add(entity, Collider3D.Box(Vector3.One));
            var error = Assert.Throws<PhysicsException3D>(() => schedule.Run(Phase.FixedUpdate, world, new SerialExecutor()));
            Assert.True(error.Message.Contains("Body3D", StringComparison.Ordinal), error.Message);
        }

        using (var world = new World())
        {
            var entity = world.Create();
            world.Add(entity, Pose3D.At(Vector3.Zero));
            world.Add(entity, Body3D.Dynamic());
            world.Add(entity, Collider3D.Sphere(-1f));
            var error = Assert.Throws<PhysicsException3D>(() => schedule.Run(Phase.FixedUpdate, world, new SerialExecutor()));
            Assert.True(error.Message.Contains("radius", StringComparison.Ordinal), error.Message);
        }

        using (var world = new World())
        {
            var entity = world.Create();
            world.Add(entity, Pose3D.At(Vector3.Zero));
            world.Add(entity, Body3D.Dynamic());
            world.Add(entity, Collider3D.Mesh(CollisionAssets3D.RegisterMesh([new Vector3(0f, 0f, 0f), new Vector3(1f, 0f, 0f), new Vector3(0f, 0f, 1f)], [0, 1, 2])));
            var error = Assert.Throws<PhysicsException3D>(() => schedule.Run(Phase.FixedUpdate, world, new SerialExecutor()));
            Assert.True(error.Message.Contains("mesh", StringComparison.Ordinal) && error.Message.Contains("dynamic", StringComparison.Ordinal), error.Message);
        }

        using (var world = new World())
        {
            var entity = world.Create();
            world.Add(entity, Pose3D.At(Vector3.Zero));
            world.Add(entity, Body3D.Dynamic());
            world.Add(entity, Collider3D.ConvexHull(9999));
            var error = Assert.Throws<PhysicsException3D>(() => schedule.Run(Phase.FixedUpdate, world, new SerialExecutor()));
            Assert.True(error.Message.Contains("9999", StringComparison.Ordinal), error.Message);
        }

        using (var world = new World())
        {
            var body = world.Create();
            world.Add(body, Pose3D.At(Vector3.Zero));
            world.Add(body, Body3D.Dynamic());
            world.Add(body, Collider3D.Sphere(0.5f));
            var stranger = world.Create();
            world.Add(world.Create(), Joint3D.Point(body, stranger, Vector3.Zero, Vector3.Zero));
            var error = Assert.Throws<PhysicsException3D>(() => schedule.Run(Phase.FixedUpdate, world, new SerialExecutor()));
            Assert.True(error.Message.Contains("Body3D", StringComparison.Ordinal), error.Message);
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
    public static void The_scalar_and_the_SIMD_solvers_give_identical_bytes_through_the_Scene()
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
        var set = PhysicsSystemSets.Step3D;
        var schedule = new Schedule(PhysicsSystems3D.All, [set]);
        var ring = schedule.CreateRewindRing(set);
        Assert.SequenceEqual([Body3D.Descriptor.Name, Pose3D.Descriptor.Name], new List<string>(Names(ring.Columns)), "the Rewind Ring holds exactly what the step writes");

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
        }

        var bystanderBefore = actual.Get<Pose3D>(bystander);

        // A misprediction: the Predicted Bodies are somewhere else from tick 31 on.
        foreach (var entity in predicted)
        {
            actual.Get<Pose3D>(entity).Position += new Vector3(0.75f, 0.5f, 0.25f);
        }

        Assert.True(ring.TryRestore(actual, 31), "the ring holds tick 31");
        new PredictionRunner(schedule, actual, TimeSpan.FromSeconds(1.0 / 60.0), new SerialExecutor()).Run(set, 31, 60, ring);

        foreach (var entity in predicted)
        {
            var want = expected.Get<Pose3D>(entity).Position;
            var got = actual.Get<Pose3D>(entity).Position;
            Assert.True(Vector3.Distance(want, got) <= tolerance, $"a Predicted Body is {Vector3.Distance(want, got)} m from the run that was never corrupted; the tolerance is {tolerance} m");
        }

        Assert.True(BitEqual(bystanderBefore, actual.Get<Pose3D>(bystander)), "a Body that is not Predicted is immovable during the re-run");
    }

    [Case]
    public static void A_Body_flagged_Disabled_takes_no_part_and_one_that_is_Static_never_moves()
    {
        using var world = new World();
        var ground = AddGround(world);
        var ghost = AddBox(world, new Vector3(0f, 3f, 0f), 0.5f);
        world.Get<Body3D>(ghost).Flags |= BodyFlags3D.Disabled;
        var schedule = MakeSchedule();
        var groundBefore = world.Get<Pose3D>(ground);

        Run(world, schedule, 60);

        Assert.True(BitEqual(groundBefore, world.Get<Pose3D>(ground)), "a static Body stays where it is");
        Assert.Near(3f, world.Get<Pose3D>(ghost).Position.Y, 1e-5f, "a disabled Body does not fall");
    }

    [Case]
    public static void A_steady_state_step_of_a_resting_pile_allocates_next_to_nothing()
    {
        using var world = BuildPile(simd: true, sleep: false);
        var schedule = MakeSchedule();
        var executor = new SerialExecutor();
        for (var i = 0; i < 400; i++)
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

    private static int CountBeginEvents(bool collideConnected, out float distanceApart)
    {
        using var world = new World();
        var settings = PhysicsSettings3D.Default();
        settings.Gravity = Vector3.Zero;
        world.Add(world.Create(), settings);
        var a = AddBox(world, Vector3.Zero, 0.5f, events: true);
        var b = AddBox(world, new Vector3(0.5f, 0f, 0f), 0.5f, events: true);
        var joint = Joint3D.Point(a, b, new Vector3(0.25f, 0f, 0f), new Vector3(-0.25f, 0f, 0f));
        if (collideConnected)
        {
            joint.Flags |= JointFlags3D.CollideConnected;
        }

        world.Add(world.Create(), joint);
        var schedule = MakeSchedule();
        var begins = 0;
        for (var i = 0; i < 60; i++)
        {
            schedule.Run(Phase.FixedUpdate, world, new SerialExecutor());
            foreach (var e in PhysicsQueries3D.ContactEvents(world))
            {
                if (e.Kind == ContactEventKind.BeginContact)
                {
                    begins++;
                }
            }
        }

        distanceApart = Vector3.Distance(world.Get<Pose3D>(a).Position, world.Get<Pose3D>(b).Position);
        return begins;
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

    private static Schedule MakeSchedule() => new(PhysicsSystems3D.All, [PhysicsSystemSets.Step3D]);

    private static void Run(World world, Schedule schedule, int steps)
    {
        var executor = new SerialExecutor();
        for (var i = 0; i < steps; i++)
        {
            schedule.Run(Phase.FixedUpdate, world, executor);
        }
    }

    private static Entity AddGround(World world)
    {
        var ground = world.Create();
        world.Add(ground, Pose3D.At(Vector3.Zero));
        world.Add(ground, Body3D.Static());
        world.Add(ground, Collider3D.Box(new Vector3(40f, 0.5f, 40f)));
        return ground;
    }

    private static Entity AddBox(World world, Vector3 position, float half, bool events = false, bool predicted = false)
    {
        var box = world.Create();
        world.Add(box, Pose3D.At(position));
        var collider = Collider3D.Box(new Vector3(half, half, half));
        if (events)
        {
            collider.Flags |= ColliderFlags3D.ContactEvents;
        }

        world.Add(box, Body3D.Dynamic());
        world.Add(box, collider);
        if (predicted)
        {
            world.Add<Predicted>(box);
        }

        return box;
    }

    /// <summary>Ground plus a stack of boxes, a few balls and capsules and a tilted box: enough contacts and every shape pair of the solver.</summary>
    private static World BuildPile(bool simd, bool sleep = true)
    {
        var world = new World();
        var settings = PhysicsSettings3D.Default();
        settings.DisableSimd = (byte)(simd ? 0 : 1);
        settings.EnableSleep = (byte)(sleep ? 1 : 0);
        world.Add(world.Create(), settings);
        AddGround(world);
        for (var i = 0; i < 6; i++)
        {
            AddBox(world, new Vector3(0f, 1f + (1.05f * i), 0f), 0.5f);
        }

        for (var i = 0; i < 4; i++)
        {
            var ball = world.Create();
            world.Add(ball, Pose3D.At(new Vector3(-6f + (0.7f * i), 2f + (1.1f * i), 0.2f * i)));
            world.Add(ball, Body3D.Dynamic());
            world.Add(ball, Collider3D.Sphere(0.4f));
        }

        for (var i = 0; i < 3; i++)
        {
            var capsule = world.Create();
            world.Add(capsule, Pose3D.At(new Vector3(6f + (0.3f * i), 2f + (1.4f * i), 0f), Quaternion.CreateFromAxisAngle(Vector3.UnitZ, 0.4f * i)));
            world.Add(capsule, Body3D.Dynamic());
            world.Add(capsule, Collider3D.Capsule(0.4f, 0.25f));
        }

        var tilted = world.Create();
        world.Add(tilted, Pose3D.At(new Vector3(0f, 9f, 3f), Quaternion.Normalize(Quaternion.CreateFromYawPitchRoll(0.3f, 0.5f, 0.2f))));
        world.Add(tilted, Body3D.Dynamic());
        world.Add(tilted, Collider3D.Box(new Vector3(0.6f, 0.3f, 0.4f)));
        return world;
    }

    private static World BuildPredictedWorld(out List<Entity> predicted, out Entity bystander)
    {
        var world = new World();
        AddGround(world);
        predicted = [];
        for (var i = 0; i < 3; i++)
        {
            predicted.Add(AddBox(world, new Vector3(-8f + (0.2f * i), 1f + (1.2f * i), 0f), 0.5f, predicted: true));
        }

        bystander = AddBox(world, new Vector3(8f, 1f, 0f), 0.5f);
        return world;
    }

    private static byte[] BodyBytes(World world)
    {
        var entities = new List<Entity>();
        for (var a = 0; a < world.ArchetypeCount; a++)
        {
            var archetype = world.GetArchetype(a);
            if (!archetype.Has(Body3D.Descriptor))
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
            bytes.AddRange(AsBytes(world.Get<Pose3D>(entity)));
            bytes.AddRange(AsBytes(world.Get<Body3D>(entity)));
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
            if (!archetype.Has(Body3D.Descriptor))
            {
                continue;
            }

            for (var c = 0; c < archetype.ChunkCount; c++)
            {
                foreach (var entity in archetype.GetChunk(c).Entities)
                {
                    var delta = Vector3.Distance(a.Get<Pose3D>(entity).Position, b.Get<Pose3D>(entity).Position);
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
