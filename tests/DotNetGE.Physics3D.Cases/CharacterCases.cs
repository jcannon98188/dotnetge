using System;
using System.Numerics;
using DotNetGE.Ecs;
using DotNetGE.Physics;
using DotNetGE.Systems;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Physics3D.Cases;

/// <summary>
/// The kinematic character mover (ADR 0019) run through scripted movement scenarios: each one feeds the mover a desired velocity frame after frame, as a game's input
/// would, and checks where the character ends up against the geometry of the scene (a capsule of half height 0.5 and radius 0.3 stands with its centre 0.8 above a
/// surface). Nothing here is compared with a recording; the expected positions follow from where the surfaces are.
/// </summary>
public static class CharacterCases
{
    private const float HalfHeight = 0.5f;
    private const float Radius = 0.3f;
    private const float Dt = 1f / 60f;
    private const float Stand = HalfHeight + Radius;

    [Case]
    public static void Walking_on_a_flat_floor_covers_the_distance_and_keeps_standing_on_it()
    {
        using var world = new World();
        var floor = AddStatic(world, Vector3.Zero, new Vector3(40f, 0.5f, 40f));
        PrepareScene(world);

        var position = new Vector3(0f, 0.5f + Stand + 0.01f, 0f);
        CharacterMove3D move = default;
        for (var frame = 0; frame < 60; frame++)
        {
            move = CharacterController3D.Move(world, position, new Vector3(3f, -2f, 0f), Dt, HalfHeight, Radius, CollisionFilter.Default);
            position = move.Position;
        }

        Assert.Near(3f, position.X, 0.03f, "one second at 3 m/s");
        Assert.Near(0.5f + Stand, position.Y, 0.02f, "the character keeps its height on the floor's top face (y = 0.5) although gravity-like input pushes it down every frame");
        Assert.Near(0f, position.Z, 1e-3f, "and does not wander sideways");
        Assert.True(move.OnGround, "it stands on the floor");
        Assert.Near(1f, move.GroundNormal.Y, 1e-3f, "the floor's normal points up");
        Assert.Equal(floor, move.Ground, "the floor's Entity is reported");
        Assert.True(move.Velocity.Y > -0.1f, "the part of the velocity into the floor is removed");
        Assert.Near(3f, move.Velocity.X, 1e-3f, "and the part along it is kept");
    }

    [Case]
    public static void A_character_in_the_open_moves_by_its_whole_velocity()
    {
        using var world = new World();
        AddStatic(world, new Vector3(0f, -50f, 0f), new Vector3(1f, 1f, 1f));
        PrepareScene(world);

        var move = CharacterController3D.Move(world, new Vector3(2f, 10f, -1f), new Vector3(3f, 1f, 2f), 0.5f, HalfHeight, Radius, CollisionFilter.Default);

        Assert.Near(3.5f, move.Position.X, 1e-4f, "nothing is in the way, so the move is velocity times time");
        Assert.Near(10.5f, move.Position.Y, 1e-4f);
        Assert.Near(0f, move.Position.Z, 1e-4f);
        Assert.False(move.OnGround, "and nothing is stood on");
        Assert.True(move.Ground.IsNull, "so there is no ground Entity");
        Assert.True(move.Velocity == new Vector3(3f, 1f, 2f), "the velocity is unchanged");
    }

    [Case]
    public static void A_falling_character_lands_on_the_floor_and_stops_there()
    {
        using var world = new World();
        AddStatic(world, Vector3.Zero, new Vector3(40f, 0.5f, 40f));
        PrepareScene(world);

        var position = new Vector3(1f, 5f, 2f);
        var velocity = Vector3.Zero;
        CharacterMove3D move = default;
        var landedAt = -1;
        for (var frame = 0; frame < 180; frame++)
        {
            velocity.Y -= 9.81f * Dt;
            move = CharacterController3D.Move(world, position, velocity, Dt, HalfHeight, Radius, CollisionFilter.Default);
            position = move.Position;
            velocity = move.Velocity;
            if (move.OnGround && landedAt < 0)
            {
                landedAt = frame;
            }
        }

        // Free fall from 5 - (0.5 + 0.8) = 3.7 m takes sqrt(2 * 3.7 / 9.81) = 0.87 s = 52 frames.
        Assert.True(landedAt >= 50 && landedAt <= 56, $"the character touched down at frame {landedAt}; free fall of 3.7 m takes about 52 frames");
        Assert.Near(0.5f + Stand, position.Y, 0.02f, "it rests on the floor");
        Assert.Near(1f, position.X, 1e-4f, "a fall stays where it is horizontally");
        Assert.Near(2f, position.Z, 1e-4f);
        Assert.True(move.OnGround, "and is still standing there");
    }

    [Case]
    public static void Walking_into_a_wall_stops_at_it_and_slides_along_it()
    {
        using var world = new World();
        AddStatic(world, Vector3.Zero, new Vector3(40f, 0.5f, 40f));
        AddStatic(world, new Vector3(3f, 3f, 0f), new Vector3(0.5f, 3f, 20f));
        PrepareScene(world);

        var position = new Vector3(0f, 0.5f + Stand + 0.01f, 0f);
        CharacterMove3D move = default;
        for (var frame = 0; frame < 60; frame++)
        {
            move = CharacterController3D.Move(world, position, new Vector3(3f, -2f, 3f), Dt, HalfHeight, Radius, CollisionFilter.Default);
            position = move.Position;
        }

        Assert.True(position.X <= 2.5f - Radius + 1e-3f, $"the wall's face is at x = 2.5; the character's centre never gets closer than its radius (x = {position.X})");
        Assert.True(position.X >= 2.5f - Radius - 0.03f, $"and it is held right at the wall, not away from it (x = {position.X})");
        Assert.Near(3f, position.Z, 0.05f, "the velocity along the wall is not slowed by it: one second at 3 m/s");
        Assert.Near(0.5f + Stand, position.Y, 0.02f, "it keeps standing on the floor");
        Assert.True(move.PlaneCount >= 2, "the wall and the floor are both touched");
        Assert.True(move.Velocity.X < 0.1f, "the velocity into the wall is removed");
        Assert.Near(3f, move.Velocity.Z, 1e-3f, "the sliding velocity is kept");
    }

    [Case]
    public static void Pushing_into_a_corner_stops_the_character_in_it_without_jitter()
    {
        using var world = new World();
        AddStatic(world, Vector3.Zero, new Vector3(40f, 0.5f, 40f));
        AddStatic(world, new Vector3(3f, 3f, 0f), new Vector3(0.5f, 3f, 20f));
        AddStatic(world, new Vector3(0f, 3f, 3f), new Vector3(20f, 3f, 0.5f));
        PrepareScene(world);

        var position = new Vector3(0f, 0.5f + Stand + 0.01f, 0f);
        for (var frame = 0; frame < 90; frame++)
        {
            position = CharacterController3D.Move(world, position, new Vector3(3f, -2f, 3f), Dt, HalfHeight, Radius, CollisionFilter.Default).Position;
        }

        var settled = position;
        for (var frame = 0; frame < 30; frame++)
        {
            position = CharacterController3D.Move(world, position, new Vector3(3f, -2f, 3f), Dt, HalfHeight, Radius, CollisionFilter.Default).Position;
        }

        Assert.Near(2.5f - Radius, position.X, 0.03f, "held a radius off the wall at x = 2.5");
        Assert.Near(2.5f - Radius, position.Z, 0.03f, "and a radius off the wall at z = 2.5");
        Assert.True(Vector3.Distance(settled, position) < 2e-3f, $"a character pushed into a corner stays put (it moved {Vector3.Distance(settled, position)} m in half a second)");
    }

    [Case]
    public static void A_ceiling_stops_a_rising_character()
    {
        using var world = new World();
        AddStatic(world, Vector3.Zero, new Vector3(40f, 0.5f, 40f));
        AddStatic(world, new Vector3(0f, 4f, 0f), new Vector3(10f, 0.5f, 10f));
        PrepareScene(world);

        var position = new Vector3(0f, 0.5f + Stand + 0.01f, 0f);
        CharacterMove3D move = default;
        for (var frame = 0; frame < 60; frame++)
        {
            move = CharacterController3D.Move(world, position, new Vector3(0f, 5f, 0f), Dt, HalfHeight, Radius, CollisionFilter.Default);
            position = move.Position;
        }

        Assert.True(position.Y <= 3.5f - Stand + 1e-3f, $"the ceiling's underside is at y = 3.5; the character's head never goes through it (centre y = {position.Y})");
        Assert.True(position.Y >= 3.5f - Stand - 0.03f, $"it rises right up to it (centre y = {position.Y})");
        Assert.False(move.OnGround, "a ceiling is not ground");
        Assert.True(move.Velocity.Y < 0.1f, "the upward velocity is removed");
    }

    [Case]
    public static void Walking_up_a_mesh_slope_follows_the_surface_and_stands_on_it()
    {
        using var world = new World();
        var slope = world.Create();
        world.Add(slope, Pose3D.At(Vector3.Zero));
        world.Add(slope, Body3D.Static());

        // A plane rising 1 m for every 2 m in X (a normal of (-0.447, 0.894, 0), about 26.6 degrees), 10 m wide in Z.
        world.Add(slope, Collider3D.Mesh(CollisionAssets3D.RegisterMesh(
            [new Vector3(-20f, -10f, -5f), new Vector3(-20f, -10f, 5f), new Vector3(20f, 10f, -5f), new Vector3(20f, 10f, 5f)],
            [0, 1, 2, 2, 1, 3])));
        PrepareScene(world);

        // The bottom sphere's centre sits Radius / cos(angle) above the plane y = x / 2 measured vertically, and the capsule's centre HalfHeight above that.
        var up = Radius * MathF.Sqrt(1.25f);
        var position = new Vector3(0f, up + Stand - Radius + 0.01f, 0f);
        CharacterMove3D move = default;
        for (var frame = 0; frame < 60; frame++)
        {
            move = CharacterController3D.Move(world, position, new Vector3(2f, 0f, 0f), Dt, HalfHeight, Radius, CollisionFilter.Default);
            position = move.Position;
        }

        var sphereCentre = position - new Vector3(0f, HalfHeight, 0f);
        var distance = ((0.5f * sphereCentre.X) - sphereCentre.Y) * -1f / MathF.Sqrt(1.25f);
        Assert.Near(Radius, distance, 0.015f, "the lower end of the capsule rests on the slope: its centre is a radius from the plane");
        Assert.Near(1.6f, position.X, 0.1f, "pushing horizontally at 2 m/s, the part of the velocity along the slope is 2 cos(26.6 degrees) = 1.79 m/s, which advances x by 2 cos^2(26.6 degrees) = 1.6 m in a second");
        Assert.True(move.OnGround, "a slope of 26.6 degrees is ground");
        Assert.Near(-0.4472136f, move.GroundNormal.X, 0.01f, "the ground normal is the slope's");
        Assert.Near(0.8944272f, move.GroundNormal.Y, 0.01f);
        Assert.True(Vector3.Dot(move.Velocity, move.GroundNormal) > -0.05f, "no velocity into the slope is left");
    }

    [Case]
    public static void A_slope_steeper_than_the_limit_is_not_ground()
    {
        using var world = new World();
        var slope = world.Create();
        world.Add(slope, Pose3D.At(Vector3.Zero));
        world.Add(slope, Body3D.Static());

        // 63.4 degrees (rising 2 m for every 1 m in X): the normal's Y is 0.447, below the default limit of 0.7.
        world.Add(slope, Collider3D.Mesh(CollisionAssets3D.RegisterMesh(
            [new Vector3(-20f, -40f, -5f), new Vector3(-20f, -40f, 5f), new Vector3(20f, 40f, -5f), new Vector3(20f, 40f, 5f)],
            [0, 1, 2, 2, 1, 3])));
        PrepareScene(world);

        var position = new Vector3(0f, 2f, 0f);
        CharacterMove3D move = default;
        var touched = false;
        for (var frame = 0; frame < 60; frame++)
        {
            move = CharacterController3D.Move(world, position, new Vector3(0f, -4f, 0f), Dt, HalfHeight, Radius, CollisionFilter.Default);
            position = move.Position;
            touched |= move.PlaneCount > 0;
        }

        Assert.True(touched, "the falling character reached the slope");
        Assert.False(move.OnGround, "a surface this steep is not ground");
        Assert.True(position.X < -1f && position.Y < -1f, $"the character slid down and away along the slope instead of standing on it (position {position})");
        Assert.True(Vector3.Dot(move.Velocity, new Vector3(-2f, 1f, 0f) / MathF.Sqrt(5f)) > -0.05f, "no velocity into the slope is left");
    }

    [Case]
    public static void Walking_across_the_diagonal_seam_of_a_mesh_floor_is_not_slowed_by_it()
    {
        using var world = new World();
        var floor = world.Create();
        world.Add(floor, Pose3D.At(Vector3.Zero));
        world.Add(floor, Body3D.Static());

        // Two triangles share the diagonal from (-10, -10) to (10, 10): the character crosses it a few metres from its start.
        world.Add(floor, Collider3D.Mesh(CollisionAssets3D.RegisterMesh(
            [new Vector3(-10f, 0f, -10f), new Vector3(-10f, 0f, 10f), new Vector3(10f, 0f, -10f), new Vector3(10f, 0f, 10f)],
            [0, 1, 3, 0, 3, 2])));
        PrepareScene(world);

        var position = new Vector3(-4f, Stand + 0.01f, -6f);
        for (var frame = 0; frame < 120; frame++)
        {
            position = CharacterController3D.Move(world, position, new Vector3(3f, -2f, 0f), Dt, HalfHeight, Radius, CollisionFilter.Default).Position;
        }

        Assert.Near(2f, position.X, 0.03f, "two seconds at 3 m/s from x = -4, with no catch on the seam");
        Assert.Near(Stand, position.Y, 0.02f, "standing on the mesh floor");
        Assert.Near(-6f, position.Z, 1e-3f, "and straight");
    }

    [Case]
    public static void Whether_a_surface_counts_as_ground_depends_on_the_minimum_ground_normal()
    {
        using var world = new World();
        AddStatic(world, Vector3.Zero, new Vector3(40f, 0.5f, 40f));
        PrepareScene(world);
        var start = new Vector3(0f, 0.5f + Stand + 0.01f, 0f);

        var floor = CharacterController3D.Move(world, start, Vector3.Zero, Dt, HalfHeight, Radius, CollisionFilter.Default);
        Assert.True(floor.OnGround, "standing on the flat floor is ground");

        var steep = CharacterController3D.Move(world, start, Vector3.Zero, Dt, HalfHeight, Radius, CollisionFilter.Default, minimumGroundNormalY: 1.5f);
        Assert.False(steep.OnGround, "with a limit no surface can meet, nothing counts as ground");
    }

    [Case]
    public static void A_character_stands_on_a_dynamic_Body_and_names_it_as_the_ground()
    {
        using var world = new World();
        AddStatic(world, Vector3.Zero, new Vector3(40f, 0.5f, 40f));
        var crate = world.Create();
        world.Add(crate, Pose3D.At(new Vector3(0f, 1f, 0f)));
        world.Add(crate, Body3D.Dynamic());
        world.Add(crate, Collider3D.Box(new Vector3(1f, 0.5f, 1f)));
        PrepareScene(world);

        var move = CharacterController3D.Move(world, new Vector3(0f, 1.5f + Stand + 0.01f, 0f), new Vector3(0f, -2f, 0f), Dt, HalfHeight, Radius, CollisionFilter.Default);

        Assert.True(move.OnGround, "the crate's top face is ground");
        Assert.Equal(crate, move.Ground, "the Entity of the crate's Body is reported");
        Assert.Near(1.5f + Stand, move.Position.Y, 0.02f, "the character stands on the crate's top face (y = 1.5)");
    }

    [Case]
    public static void A_filter_that_excludes_a_Collider_lets_the_character_walk_through_it()
    {
        using var world = new World();
        AddStatic(world, Vector3.Zero, new Vector3(40f, 0.5f, 40f));
        var wall = AddStatic(world, new Vector3(3f, 3f, 0f), new Vector3(0.5f, 3f, 20f));
        var collider = world.Get<Collider3D>(wall);
        collider.Filter = new CollisionFilter(categories: 2, mask: 0xFFFF);
        world.Get<Collider3D>(wall) = collider;
        PrepareScene(world);

        var position = new Vector3(0f, 0.5f + Stand + 0.01f, 0f);
        var ignoresWall = new CollisionFilter(categories: 1, mask: 1);
        for (var frame = 0; frame < 120; frame++)
        {
            position = CharacterController3D.Move(world, position, new Vector3(3f, -2f, 0f), Dt, HalfHeight, Radius, ignoresWall).Position;
        }

        Assert.Near(6f, position.X, 0.05f, "a wall of a category the character's mask does not include is not there");
    }

    private static Entity AddStatic(World world, Vector3 position, Vector3 halfExtents)
    {
        var entity = world.Create();
        world.Add(entity, Pose3D.At(position));
        world.Add(entity, Body3D.Static());
        world.Add(entity, Collider3D.Box(halfExtents));
        return entity;
    }

    /// <summary>Runs one step so that the Physics Scene exists, as it does in a game that has been running for a tick.</summary>
    private static void PrepareScene(World world)
    {
        var schedule = new Schedule(PhysicsSystems3D.All, [PhysicsSystemSets.Step3D]);
        schedule.Run(Phase.FixedUpdate, world, new SerialExecutor());
    }
}
