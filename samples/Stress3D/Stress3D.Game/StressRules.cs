using DotNetGE.Ecs;
using DotNetGE.Systems;

namespace Stress3D;

/// <summary>
/// The rules of the stress demo as [System] methods (ADR 0004, ADR 0044): the Game keeps the number of props and characters the level asks for, walks the crowd and turns the camera. None of
/// it draws anything. The rules allocate nothing in steady state: a Frame that changes no level only moves the walkers, and the only work that grows with the level is the one Frame that
/// builds or removes the entities of a step.
/// </summary>
public static class StressRules
{
    /// <summary>The Fixed Update rate of the Game.</summary>
    public const int Hz = 50;

    /// <summary>How far the camera goes round the arena in one Fixed Update, in radians: a full turn in 60 seconds.</summary>
    public const float OrbitPerTick = (2f * 3.14159274f) / (60 * Hz);

    private const float Dt = 1f / Hz;
    private const float Diagonal = 0.70710678f;

    private static readonly float[] s_directionX = [1f, Diagonal, 0f, -Diagonal, -1f, -Diagonal, 0f, Diagonal];
    private static readonly float[] s_directionZ = [0f, Diagonal, 1f, Diagonal, 0f, -Diagonal, -1f, -Diagonal];

    /// <summary>Builds the first level's props and characters.</summary>
    [System(Phase.Startup)]
    public static void Build(ref Stage stage, CommandBuffer commands) => Reconcile(ref stage, commands);

    /// <summary>
    /// Advances the clock and the camera, takes a request to change the level and builds what a higher level adds. What a lower level removes is destroyed by <see cref="TrimProps"/> and
    /// <see cref="TrimWalkers"/>, which see the new level.
    /// </summary>
    [System(Phase.FixedUpdate)]
    public static void Step(ref Stage stage, ref StressInput input, CommandBuffer commands)
    {
        stage.Tick++;
        stage.Orbit += OrbitPerTick;
        if (input.Wanted != 0)
        {
            var level = Levels.Clamp(input.Wanted - 1);
            input.Wanted = 0;
            if (level != stage.Level)
            {
                stage.Level = level;
                stage.Changes++;
            }
        }

        Reconcile(ref stage, commands);
    }

    /// <summary>Destroys the props a lower level no longer has: those numbered at or above its count.</summary>
    [System(Phase.FixedUpdate)]
    [After("Stress3D.StressRules.Step")]
    public static void TrimProps(Entity entity, in Prop prop, in Stage stage, CommandBuffer commands)
    {
        if (prop.Index >= Levels.Props(stage.Level))
        {
            commands.Destroy(entity);
        }
    }

    /// <summary>Destroys the characters a lower level no longer has.</summary>
    [System(Phase.FixedUpdate)]
    [After("Stress3D.StressRules.Step")]
    public static void TrimWalkers(Entity entity, in Walker walker, in Stage stage, CommandBuffer commands)
    {
        if (walker.Index >= Levels.Characters(stage.Level))
        {
            commands.Destroy(entity);
        }
    }

    /// <summary>Walks a character a step along its direction, turning it back at the edge and giving it a new direction from its own generator when its countdown runs out.</summary>
    [System(Phase.FixedUpdate)]
    public static void Walk(ref Walker walker)
    {
        var limit = Layout.ArenaHalf - Layout.WalkMargin;
        walker.X += s_directionX[walker.Direction] * Layout.WalkSpeed * Dt;
        walker.Z += s_directionZ[walker.Direction] * Layout.WalkSpeed * Dt;
        if (walker.X > limit || walker.X < -limit || walker.Z > limit || walker.Z < -limit)
        {
            walker.X = Clamp(walker.X, limit);
            walker.Z = Clamp(walker.Z, limit);
            walker.Direction = (walker.Direction + 4) & 7;
        }

        if (--walker.Countdown <= 0)
        {
            walker.Seed = unchecked((walker.Seed * 1664525u) + 1013904223u);
            walker.Direction = (int)((walker.Seed >> 16) & 7);
            walker.Countdown = 50 + (int)((walker.Seed >> 8) & 63);
        }
    }

    private static float Clamp(float value, float limit) => value > limit ? limit : value < -limit ? -limit : value;

    /// <summary>Creates the props and characters the level has and the Stage does not yet count; a lower level only lowers the counts.</summary>
    private static void Reconcile(ref Stage stage, CommandBuffer commands)
    {
        var props = Levels.Props(stage.Level);
        for (var i = stage.PropsBuilt; i < props; i++)
        {
            var (x, z) = Layout.PropPosition(i);
            var prop = commands.Create();
            commands.Add(prop, new Prop { Index = i, Kind = Layout.PropKind(i), X = x, Z = z, Yaw = Layout.PropYaw(i), Scale = Layout.PropScale(i) });
        }

        stage.PropsBuilt = props;

        var characters = Levels.Characters(stage.Level);
        for (var i = stage.WalkersBuilt; i < characters; i++)
        {
            var (x, z) = Layout.WalkerStart(i);
            var walker = commands.Create();
            commands.Add(walker, new Walker { Index = i, X = x, Z = z, Direction = i & 7, Countdown = 25 + ((i * 7) % 50), Seed = unchecked((uint)((i * 2654435761L) + 1)) });
        }

        stage.WalkersBuilt = characters;
    }
}
