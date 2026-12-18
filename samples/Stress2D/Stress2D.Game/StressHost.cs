using System;
using System.Collections.Generic;
using System.Numerics;
using DotNetGE.Ecs;
using DotNetGE.Hosting;
using DotNetGE.Physics2D;
using DotNetGE.Systems;

namespace Stress2D;

/// <summary>What a Launcher or a Case chooses about one session of the stress demo; the defaults are the ladder a person climbs.</summary>
public sealed class StressOptions
{
    /// <summary>The steps of the ladder; <see cref="StressLadder.Default"/> unless a Case brings a smaller one.</summary>
    public IReadOnlyList<StressStep> Steps { get; set; } = StressLadder.Default;

    /// <summary>How many Fixed Updates the demo stays on a step: six seconds at 50 Hz.</summary>
    public int StepTicks { get; set; } = 300;

    /// <summary>How many Fixed Updates into a step the frames start to count: the step's own sprites and bodies are put into the World in the first few, the pile of bodies needs a moment to land, and the Particles of a new Emitter take their two-second lifetime to fill its slice (two seconds at 50 Hz).</summary>
    public int SettleTicks { get; set; } = 100;

    /// <summary>The most sprites a Fixed Update adds to the World, so a step does not arrive as one enormous frame.</summary>
    public int SpritesPerTick { get; set; } = 2_500;

    /// <summary>The most bodies a Fixed Update adds.</summary>
    public int BodiesPerTick { get; set; } = 100;

    /// <summary>The seed of the generator that places sprites and bodies: the same seed gives the same demo.</summary>
    public uint Seed { get; set; } = 20_261_218;

    /// <summary>Called first thing in every Input Phase with what the Platform Layer handed the Frame: a recorder notes the Frame here.</summary>
    public Action<PlatformService>? OnInput { get; set; }

    /// <summary>Systems that run beside the host's own, which is how a Launcher with a screen adds what draws the Game: a Render System over the Graphics Service.</summary>
    public IReadOnlyList<SystemDescriptor>? ExtraSystems { get; set; }
}

/// <summary>
/// The stress demo as every Launcher runs it (ADR 0045): the Systems of <see cref="StressRules"/>, the ladder that puts more and more sprites, Particles' worth of Emitters and physics bodies into the World a step at a time,
/// and the arena the bodies pile up in. The host holds no state a World Snapshot would need: the ladder is a Component, so a Recording replays the same World. It reports what there is to draw as <see cref="DrawItem"/>s and
/// holds no renderer.
/// </summary>
public sealed class StressHost : IDisposable
{
    /// <summary>The Fixed Update rate of the Game.</summary>
    public const int Hz = StressRules.Hz;

    private const float GridSpacing = 0.45f;
    private const float GridLeft = -15f;
    private const int GridColumns = 67;
    private const float GridBottom = -8.5f;

    private readonly StressOptions _options;
    private Entity _ladder;

    /// <summary>Creates the Game with the module's Systems and the host's.</summary>
    /// <param name="gameOptions">How time is stepped; <see cref="DefaultOptions"/> for a Game that is played.</param>
    /// <param name="options">What this session adds; null means the ladder a person climbs.</param>
    public StressHost(GameOptions gameOptions, StressOptions? options = null)
    {
        _options = options ?? new StressOptions();
        if (_options.Steps.Count == 0)
        {
            throw new ArgumentException("The ladder has no steps.", nameof(options));
        }

        var systems = new List<SystemDescriptor>(GeneratedSystems.All)
        {
            new("Stress2D.Host.Input", Phase.Input, (_, _) => _options.OnInput?.Invoke(Game!.Services.Get<PlatformService>()), isExclusive: true),
            new("Stress2D.Host.Build", Phase.Startup, (world, _) => Build(world), isExclusive: true),
            new("Stress2D.Host.Climb", Phase.FixedUpdate, (world, _) => Climb(world), isExclusive: true, before: ["StressRules.Physics"]),
        };
        if (_options.ExtraSystems is { } extra)
        {
            systems.AddRange(extra);
        }

        Game = new Game(systems, gameOptions);
    }

    /// <summary>The Game, for a Platform Layer to run.</summary>
    public Game Game { get; }

    /// <summary>The steps of the ladder this session climbs.</summary>
    public IReadOnlyList<StressStep> Steps => _options.Steps;

    /// <summary>Every Component the Game's Worlds hold: the module's and the physics'. A Recording replay and a Snapshot restore are given these.</summary>
    public static IReadOnlyList<ComponentDescriptor> Components { get; } =
    [
        .. GeneratedComponents.All,
        .. DotNetGE.Physics2D.GeneratedComponents.All,
    ];

    /// <summary>
    /// The options of a Game that is played: 50 Fixed Updates a second, and a few more of them to catch up after a slow Frame. The Game runs its Systems on the serial executor: every System of this module is a batch
    /// of its own (the Exclusive ones are sync points, and the swarm's one System has nothing to run beside), so threads would win nothing, and the parallel executor allocates a few hundred bytes for every batch of every Fixed Update.
    /// </summary>
    public static GameOptions DefaultOptions() => new() { FixedUpdatesPerSecond = Hz, MaxFixedUpdatesPerFrame = 5, Components = Components, Executor = new SerialExecutor() };

    /// <summary>What the demo carries now. Reading it allocates nothing.</summary>
    public StressCounts Counts()
    {
        if (_ladder.IsNull)
        {
            return new StressCounts(0, _options.Steps.Count, 0, 0, 0, false, false);
        }

        var ladder = Game.World.Get<Ladder>(_ladder);
        return new StressCounts(ladder.Step, _options.Steps.Count, ladder.Sprites, _options.Steps[ladder.Step].Particles, ladder.Bodies, ladder.Ticks >= _options.SettleTicks, ladder.Finished != 0);
    }

    /// <summary>The step the ladder is on.</summary>
    public int Step => _ladder.IsNull ? 0 : Game.World.Get<Ladder>(_ladder).Step;

    /// <summary>
    /// Replaces the contents of <paramref name="list"/> with everything there is to draw: the swarm's sprites, then the pile's balls. It walks the World's chunks and copies what they hold, so a frame of a step that has stopped adding to the
    /// World allocates nothing once the list has grown to fit it.
    /// </summary>
    public void Fill(DrawList list)
    {
        ArgumentNullException.ThrowIfNull(list);
        list.Clear();
        var world = Game.World;
        for (var a = 0; a < world.ArchetypeCount; a++)
        {
            var archetype = world.GetArchetype(a);
            var swarm = archetype.Has(Swarmer.Descriptor);
            var ball = archetype.Has(Ball.Descriptor) && archetype.Has(Pose2D.Descriptor);
            if (!swarm && !ball)
            {
                continue;
            }

            for (var c = 0; c < archetype.ChunkCount; c++)
            {
                var chunk = archetype.GetChunk(c);
                var count = chunk.Count;
                if (count == 0)
                {
                    continue;
                }

                var items = list.Reserve(count);
                if (swarm)
                {
                    var swarmers = chunk.GetColumn<Swarmer>();
                    for (var i = 0; i < count; i++)
                    {
                        items[i] = new DrawItem { X = swarmers[i].X, Y = swarmers[i].Y, Kind = DrawKind.Swarmer, Frame = swarmers[i].Frame };
                    }
                }
                else
                {
                    var poses = chunk.GetColumn<Pose2D>();
                    var balls = chunk.GetColumn<Ball>();
                    for (var i = 0; i < count; i++)
                    {
                        items[i] = new DrawItem { X = poses[i].Position.X, Y = poses[i].Position.Y, Kind = DrawKind.Ball, Frame = balls[i].Tint };
                    }
                }

                list.Commit(count);
            }
        }
    }

    /// <summary>Releases the Game.</summary>
    public void Dispose() => Game.Dispose();

    private void Build(World world)
    {
        var settings = world.Create();
        var physics = PhysicsSettings2D.Default();
        physics.TimeStep = 1f / Hz;
        world.Add(settings, physics);

        Wall(world, new Vector2(0f, -StressRules.HalfHeight - 0.5f), StressRules.HalfWidth + 1f, 0.5f);
        Wall(world, new Vector2(-StressRules.HalfWidth - 0.5f, 0f), 0.5f, StressRules.HalfHeight + 4f);
        Wall(world, new Vector2(StressRules.HalfWidth + 0.5f, 0f), 0.5f, StressRules.HalfHeight + 4f);

        _ladder = world.Create();
        world.Add(_ladder, new Ladder { Seed = _options.Seed });
    }

    private static void Wall(World world, Vector2 centre, float halfWidth, float halfHeight)
    {
        var wall = world.Create();
        world.Add(wall, Pose2D.At(centre));
        world.Add(wall, Body2D.Static());
        world.Add(wall, Collider2D.Box(halfWidth, halfHeight));
    }

    private void Climb(World world)
    {
        if (_ladder.IsNull)
        {
            return;
        }

        var ladder = world.Get<Ladder>(_ladder);
        var step = _options.Steps[ladder.Step];
        var sprites = Math.Min(step.Sprites - ladder.Sprites, _options.SpritesPerTick);
        for (var i = 0; i < sprites; i++)
        {
            SpawnSwarmer(world, ref ladder);
        }

        var bodies = Math.Min(step.Bodies - ladder.Bodies, _options.BodiesPerTick);
        for (var i = 0; i < bodies; i++)
        {
            SpawnBall(world, ref ladder);
        }

        if (ladder.Finished == 0 && ++ladder.Ticks >= _options.StepTicks)
        {
            if (ladder.Step + 1 < _options.Steps.Count)
            {
                ladder.Step++;
                ladder.Ticks = 0;
            }
            else
            {
                ladder.Finished = 1;
            }
        }

        world.Get<Ladder>(_ladder) = ladder;
    }

    private static float Next(ref uint seed)
    {
        seed = unchecked((seed * 1664525u) + 1013904223u);
        return ((seed >> 8) & 0xFFFF) / 65535f;
    }

    private static void SpawnSwarmer(World world, ref Ladder ladder)
    {
        var swarmer = new Swarmer
        {
            X = (Next(ref ladder.Seed) * 2f - 1f) * StressRules.HalfWidth,
            Y = (Next(ref ladder.Seed) * 2f - 1f) * StressRules.HalfHeight,
            VX = (Next(ref ladder.Seed) * 2f - 1f) * 0.08f,
            VY = (Next(ref ladder.Seed) * 2f - 1f) * 0.08f,
            Frame = ladder.Sprites % StressRules.FlipbookFrames,
            Clock = ladder.Sprites % StressRules.FlipbookTicks,
        };
        var entity = world.Create();
        world.Add(entity, swarmer);
        ladder.Sprites++;
    }

    private static void SpawnBall(World world, ref Ladder ladder)
    {
        var n = ladder.Bodies;
        var jitter = (Next(ref ladder.Seed) - 0.5f) * 0.04f;
        var position = new Vector2(GridLeft + ((n % GridColumns) * GridSpacing) + jitter, GridBottom + ((n / GridColumns) * GridSpacing));
        var entity = world.Create();
        world.Add(entity, Pose2D.At(position));
        var body = Body2D.Dynamic();
        body.Flags |= BodyFlags.DisableSleep;
        world.Add(entity, body);
        world.Add(entity, Collider2D.Circle(Vector2.Zero, StressRules.BallRadius));
        world.Add(entity, new Ball { Tint = n % StressRules.BallTints });
        ladder.Bodies++;
    }
}
