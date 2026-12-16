using System.Numerics;
using DotNetGE.Ecs;
using DotNetGE.Physics;
using DotNetGE.Physics2D;
using DotNetGE.Systems;

namespace CrateDash;

/// <summary>
/// The rules of Crate Dash as [System] methods (ADR 0004, ADR 0027): the Hero runs and jumps on 2D physics, crates fall from the sky at seeded positions, a crate that touches the
/// Hero is collected, and the round ends when its time is up. Everything the rules know is in Components, so the dev launcher can reload them between two Frames and keep the World.
/// The physics step is wrapped in a System of this module (<see cref="Physics"/>) rather than added by the host, so that a reload takes the step with it.
/// </summary>
public static class CrateRules
{
    /// <summary>The Fixed Update rate of the Game.</summary>
    public const int Hz = 50;

    /// <summary>Half the width of the arena in metres: the walls stand at plus and minus this.</summary>
    public const float ArenaHalfWidth = 10f;

    /// <summary>How fast the Hero runs, in metres per second.</summary>
    public const float RunSpeed = 6f;

    /// <summary>The upward speed of a jump, in metres per second.</summary>
    public const float JumpSpeed = 8f;

    /// <summary>A round lasts this many Fixed Updates: 30 seconds.</summary>
    public const int RoundTicks = 30 * Hz;

    /// <summary>A crate drops every this many Fixed Updates: 0.6 seconds.</summary>
    public const int SpawnEveryTicks = 30;

    /// <summary>A crate nobody touches goes away after this many Fixed Updates: 8 seconds.</summary>
    public const int CrateLifeTicks = 8 * Hz;

    /// <summary>What one crate scores.</summary>
    public const int CrateValue = 10;

    /// <summary>The height crates drop from, in metres.</summary>
    public const float DropHeight = 9f;

    /// <summary>The seed of the crate generator.</summary>
    public const uint Seed = 12345;

    /// <summary>The System Set that holds the control Systems, which run before the physics step.</summary>
    public const string ControlSet = "CrateDash.Control";

    /// <summary>The System Set of the Systems that read the step's contacts, which run after it.</summary>
    public const string ContactSet = "CrateDash.Contacts";

    /// <summary>Builds the arena: physics settings, the ground, the two walls, the crate spawner and the Hero.</summary>
    [System(Phase.Startup)]
    public static void Build(CommandBuffer commands)
    {
        var settings = commands.Create();
        var physics = PhysicsSettings2D.Default();
        physics.TimeStep = 1f / Hz;
        commands.Add(settings, physics);

        Wall(commands, new Vector2(0f, -0.5f), ArenaHalfWidth + 1f, 0.5f);
        Wall(commands, new Vector2(-ArenaHalfWidth - 0.5f, 5f), 0.5f, 6f);
        Wall(commands, new Vector2(ArenaHalfWidth + 0.5f, 5f), 0.5f, 6f);

        var spawner = commands.Create();
        commands.Add(spawner, new Spawner { Seed = Seed, Countdown = SpawnEveryTicks });

        var hero = commands.Create();
        commands.Add(hero, Pose2D.At(new Vector2(0f, 0.5f)));
        var body = Body2D.Dynamic();
        body.Flags |= BodyFlags.FixedRotation | BodyFlags.DisableSleep | BodyFlags.ContactEvents;
        commands.Add(hero, body);
        commands.Add(hero, Collider2D.Box(0.4f, 0.5f));
        commands.Add(hero, new Hero());
        commands.Add(hero, new PlayerInput());
        commands.Add(hero, new Visual { HalfWidth = 0.4f, HalfHeight = 0.5f, Kind = VisualKind.Hero, X = 0f, Y = 0.5f });
    }

    private static void Wall(CommandBuffer commands, Vector2 centre, float halfWidth, float halfHeight)
    {
        var wall = commands.Create();
        commands.Add(wall, Pose2D.At(centre));
        commands.Add(wall, Body2D.Static());
        commands.Add(wall, Collider2D.Box(halfWidth, halfHeight));
        commands.Add(wall, new Visual { X = centre.X, Y = centre.Y, HalfWidth = halfWidth, HalfHeight = halfHeight, Kind = VisualKind.Wall });
    }

    /// <summary>Turns what the player asks for into the Hero's velocity, keeps the round's clock and ends it when time is up. A finished round only waits for a restart.</summary>
    [System(Phase.FixedUpdate)]
    [InSet(ControlSet)]
    [Before(PhysicsSystemSets.Step2D)]
    public static void Drive(ref Hero hero, ref PlayerInput input, ref Pose2D pose, ref Body2D body)
    {
        if (input.Restart != 0)
        {
            hero = new Hero { Restarts = hero.Restarts + 1 };
            pose = Pose2D.At(new Vector2(0f, 0.5f));
            body.LinearVelocity = Vector2.Zero;
            input.Restart = 0;
            return;
        }

        if (hero.State != 0)
        {
            body.LinearVelocity = new Vector2(0f, body.LinearVelocity.Y);
            return;
        }

        hero.Ticks++;
        if (hero.Ticks >= RoundTicks)
        {
            hero.State = 1;
            return;
        }

        var move = input.Move < 0 ? -1 : input.Move > 0 ? 1 : 0;
        var velocity = new Vector2(move * RunSpeed, body.LinearVelocity.Y);
        if (input.Jump != 0 && global::System.MathF.Abs(velocity.Y) < 0.05f)
        {
            velocity.Y = JumpSpeed;
            hero.Jumps++;
        }

        body.LinearVelocity = velocity;
    }

    /// <summary>Drops a crate every <see cref="SpawnEveryTicks"/> Fixed Updates at an x from a linear congruential generator: the same seed gives the same crates.</summary>
    [System(Phase.FixedUpdate)]
    [InSet(ControlSet)]
    public static void Spawn(ref Spawner spawner, CommandBuffer commands)
    {
        if (--spawner.Countdown > 0)
        {
            return;
        }

        spawner.Countdown = SpawnEveryTicks;
        spawner.Seed = unchecked((spawner.Seed * 1664525u) + 1013904223u);
        var x = (((spawner.Seed >> 8) & 0xFFFF) / 65535f * ((ArenaHalfWidth - 1f) * 2f)) - (ArenaHalfWidth - 1f);
        spawner.Spawned++;

        var crate = commands.Create();
        commands.Add(crate, Pose2D.At(new Vector2(x, DropHeight)));
        var body = Body2D.Dynamic();
        body.Flags |= BodyFlags.ContactEvents;
        commands.Add(crate, body);
        commands.Add(crate, Collider2D.Box(0.3f, 0.3f));
        commands.Add(crate, new Crate { Value = CrateValue });
        commands.Add(crate, new Visual { X = x, Y = DropHeight, HalfWidth = 0.3f, HalfHeight = 0.3f, Kind = VisualKind.Crate });
    }

    /// <summary>Takes a crate away once it has lain about for <see cref="CrateLifeTicks"/> Fixed Updates.</summary>
    [System(Phase.FixedUpdate)]
    [InSet(ControlSet)]
    public static void Expire(ref Crate crate, Entity entity, CommandBuffer commands)
    {
        if (++crate.Age > CrateLifeTicks)
        {
            commands.Destroy(entity);
        }
    }

    /// <summary>The physics step, as a System of this module: one step per Fixed Update, after the control Systems and before the contact Systems.</summary>
    [System(Phase.FixedUpdate)]
    [InSet(PhysicsSystemSets.Step2D)]
    [After(ControlSet)]
    public static void Physics(World world) => PhysicsSystems2D.Step.Run(world, null);

    /// <summary>A crate that begins touching the Hero is collected: it scores for the Hero while the round is on, and is gone either way.</summary>
    [System(Phase.FixedUpdate)]
    [InSet(ContactSet)]
    [After(PhysicsSystemSets.Step2D)]
    public static void Collect(World world)
    {
        foreach (var contact in PhysicsQueries2D.ContactEvents(world))
        {
            if (contact.Kind != ContactEventKind.BeginContact)
            {
                continue;
            }

            Take(world, contact.ColliderA, contact.ColliderB);
            Take(world, contact.ColliderB, contact.ColliderA);
        }
    }

    private static void Take(World world, Entity heroEntity, Entity crateEntity)
    {
        if (!world.IsAlive(heroEntity) || !world.IsAlive(crateEntity) || !world.Has<Hero>(heroEntity) || !world.Has<Crate>(crateEntity))
        {
            return;
        }

        ref var hero = ref world.Get<Hero>(heroEntity);
        if (hero.State == 0)
        {
            hero.Collected += world.Get<Crate>(crateEntity).Value;
        }

        world.Destroy(crateEntity);
    }

    /// <summary>Keeps each <see cref="Visual"/> where its physics pose is: what a renderer draws, and what a network client is told.</summary>
    [System(Phase.Update)]
    public static void Mirror(in Pose2D pose, ref Visual visual)
    {
        visual.X = pose.Position.X;
        visual.Y = pose.Position.Y;
    }
}
