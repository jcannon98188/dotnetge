using System.Numerics;
using DotNetGE.Ecs;
using DotNetGE.Physics;
using DotNetGE.Systems;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Physics2D.Cases;

/// <summary>The kinematic character mover (ADR 0019): it slides along walls, lands on floors and reports what it stands on.</summary>
public static class CharacterCases
{
    // A capsule with an axis of 1 m and a radius of 0.25 m: it rests with its centre 0.75 m above a surface.
    private const float HalfLength = 0.5f;
    private const float Radius = 0.25f;

    [Case]
    public static void A_character_falling_onto_the_ground_stops_on_it_and_reports_the_ground()
    {
        using var world = new World();
        var ground = AddStatic(world, new Vector2(0f, 0f), 40f, 0.5f);
        PrepareScene(world);

        var move = CharacterController2D.Move(world, new Vector2(0f, 1.3f), new Vector2(0f, -6f), 1f / 60f, HalfLength, Radius, CollisionFilter.Default);

        Assert.True(move.OnGround, "the capsule touches a floor");
        Assert.Near(1.25f, move.Position.Y, 0.03f, "its centre rests half an axis plus a radius above the ground's top face (y = 0.5)");
        Assert.Near(1f, move.GroundNormal.Y, 1e-3f, "the ground's normal points up");
        Assert.True(move.Ground == ground, "the Entity of the ground Body is reported");
        Assert.True(move.Velocity.Y > -0.5f, "the part of the velocity into the floor is removed");
    }

    [Case]
    public static void A_character_walking_into_a_wall_stops_at_it_and_keeps_the_sliding_velocity()
    {
        using var world = new World();
        AddStatic(world, new Vector2(0f, 0f), 40f, 0.5f);
        AddStatic(world, new Vector2(5f, 5f), 0.5f, 5f);
        PrepareScene(world);

        var move = CharacterController2D.Move(world, new Vector2(0f, 1.25f), new Vector2(20f, -1f), 1f, HalfLength, Radius, CollisionFilter.Default);

        Assert.Near(4.25f, move.Position.X, 0.05f, "the capsule stops a radius short of the wall's face (x = 4.5)");
        Assert.True(move.Position.Y > 1.15f, "it slides along the floor and does not sink into it");
        Assert.True(move.Velocity.X < 0.5f, "the velocity into the wall is removed");
        Assert.True(move.PlaneCount >= 2, "the wall and the floor are both touched");
    }

    [Case]
    public static void A_character_in_the_open_moves_by_its_whole_velocity()
    {
        using var world = new World();
        AddStatic(world, new Vector2(0f, -50f), 1f, 1f);
        PrepareScene(world);

        var move = CharacterController2D.Move(world, new Vector2(2f, 10f), new Vector2(3f, 1f), 0.5f, HalfLength, Radius, CollisionFilter.Default);

        Assert.Near(3.5f, move.Position.X, 1e-4f, "nothing is in the way, so the move is velocity times time");
        Assert.Near(10.5f, move.Position.Y, 1e-4f, "in both axes");
        Assert.False(move.OnGround, "and nothing is stood on");
        Assert.True(move.Velocity == new Vector2(3f, 1f), "the velocity is unchanged");
    }

    [Case]
    public static void Whether_a_surface_counts_as_ground_depends_on_the_minimum_ground_normal()
    {
        using var world = new World();
        AddStatic(world, new Vector2(0f, 0f), 40f, 0.5f);
        PrepareScene(world);
        var floor = CharacterController2D.Move(world, new Vector2(0f, 1.25f), Vector2.Zero, 1f / 60f, HalfLength, Radius, CollisionFilter.Default);
        Assert.True(floor.OnGround, "standing on the flat floor is ground");

        var steep = CharacterController2D.Move(world, new Vector2(0f, 1.25f), Vector2.Zero, 1f / 60f, HalfLength, Radius, CollisionFilter.Default, minimumGroundNormalY: 1.5f);
        Assert.False(steep.OnGround, "with a limit no surface can meet, nothing counts as ground");
    }

    private static Entity AddStatic(World world, Vector2 position, float halfWidth, float halfHeight)
    {
        var entity = world.Create();
        world.Add(entity, Pose2D.At(position));
        world.Add(entity, Body2D.Static());
        world.Add(entity, Collider2D.Box(halfWidth, halfHeight));
        return entity;
    }

    /// <summary>Runs one step so that the Physics Scene exists, as it does in a game that has been running for a tick.</summary>
    private static void PrepareScene(World world)
    {
        var schedule = new Schedule(PhysicsSystems2D.All, [PhysicsSystemSets.Step2D]);
        schedule.Run(Phase.FixedUpdate, world, new SerialExecutor());
    }
}
