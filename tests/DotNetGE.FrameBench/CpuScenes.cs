using System;
using System.Numerics;
using DotNetGE.Ecs;
using DotNetGE.Physics;
using DotNetGE.Physics2D;
using DotNetGE.Systems;

namespace DotNetGE.FrameBench;

/// <summary>An Entity's place in the ECS scene.</summary>
[Component]
public partial struct ScenePosition
{
    public float X;
    public float Y;
}

/// <summary>An Entity's velocity in the ECS scene.</summary>
[Component]
public partial struct SceneVelocity
{
    public float Dx;
    public float Dy;
}

/// <summary>How many frames an Entity of the ECS scene has lived; at <see cref="EcsScene.Lifetime"/> it is retired and replaced.</summary>
[Component]
public partial struct SceneAge
{
    public int Frames;
}

/// <summary>The Systems of the ECS scene.</summary>
public static class EcsSceneSystems
{
    /// <summary>Moves every Entity by its velocity: a plain write Query over every chunk.</summary>
    [System(Phase.FixedUpdate)]
    public static void Move(ref ScenePosition position, in SceneVelocity velocity)
    {
        position.X += velocity.Dx;
        position.Y += velocity.Dy;
    }

    /// <summary>Ages every Entity, and retires the ones that reach the end of their life through a Command Buffer, which also spawns the replacement: the structural-change load of a busy game.</summary>
    [System(Phase.FixedUpdate)]
    public static void Age(ref SceneAge age, Entity entity, CommandBuffer commands)
    {
        age.Frames++;
        if (age.Frames < EcsScene.Lifetime)
        {
            return;
        }

        commands.Destroy(entity);
        var replacement = commands.Create();
        commands.Add(replacement, new ScenePosition());
        commands.Add(replacement, new SceneVelocity { Dx = 0.5f, Dy = 0.25f });
        commands.Add(replacement, new SceneAge());
    }
}

/// <summary>
/// The ECS and Command Buffer scene: <c>count</c> Entities with a position, a velocity and an age, stepped by two generated Systems on the serial executor (the reference executor, which is also the one the
/// browser uses). Ages are staggered by index, so every frame one Entity in <see cref="Lifetime"/> is destroyed and replaced and the count never changes.
/// </summary>
internal sealed class EcsScene : IFrameScene
{
    /// <summary>Frames an Entity lives: one in this many is retired each frame.</summary>
    public const int Lifetime = 100;

    private readonly World _world = new();
    private readonly Schedule _schedule = new(GeneratedSystems.All, null);
    private readonly SerialExecutor _executor = new();

    public EcsScene(int count)
    {
        Count = count;
        for (var i = 0; i < count; i++)
        {
            var entity = _world.Create();
            _world.Add(entity, new ScenePosition { X = i, Y = -i });
            _world.Add(entity, new SceneVelocity { Dx = 0.5f, Dy = 0.25f });
            _world.Add(entity, new SceneAge { Frames = i % Lifetime });
        }
    }

    public int Count { get; }

    public int Processed { get; private set; }

    public void Frame()
    {
        _schedule.Run(Phase.FixedUpdate, _world, _executor);
        Processed = _world.EntityCount;
    }

    public ulong StateHash()
    {
        // Order-sensitive on purpose: a sum of positions and ages settles to a constant once every Entity has been replaced (the ages are a uniform stagger), which would let a frame
        // that changed nothing look like a frame that changed everything. Entities are visited in the World's archetype, chunk and row order, which a replacement changes.
        var hash = 14695981039346656037UL;
        for (var a = 0; a < _world.ArchetypeCount; a++)
        {
            var archetype = _world.GetArchetype(a);
            if (!archetype.Has(ScenePosition.Descriptor) || !archetype.Has(SceneAge.Descriptor))
            {
                continue;
            }

            for (var c = 0; c < archetype.ChunkCount; c++)
            {
                var chunk = archetype.GetChunk(c);
                var positions = chunk.GetColumn<ScenePosition>();
                var life = chunk.GetColumn<SceneAge>();
                for (var i = 0; i < chunk.Count; i++)
                {
                    hash = (hash ^ (uint)BitConverter.SingleToInt32Bits(positions[i].X)) * 1099511628211UL;
                    hash = (hash ^ (uint)BitConverter.SingleToInt32Bits(positions[i].Y)) * 1099511628211UL;
                    hash = (hash ^ (uint)life[i].Frames) * 1099511628211UL;
                }
            }
        }

        return hash ^ (ulong)_world.EntityCount;
    }

    public void Dispose() => _world.Dispose();
}

/// <summary>
/// The 2D physics scene: <c>count</c> dynamic boxes and circles dropped in a grid, with a seeded jitter, into an arena of three static boxes, stepped once a frame through the ECS layer on the serial executor.
/// Sleeping is off, so a body that has come to rest still costs what it costs in a game that keeps shoving it; otherwise the pile would go quiet and the frame time would fall as the run went on.
/// </summary>
internal sealed class Physics2DScene : IFrameScene
{
    private readonly World _world = new();
    private readonly Schedule _schedule = new(PhysicsSystems2D.All, [PhysicsSystemSets.Step2D]);
    private readonly SerialExecutor _executor = new();

    // DOTNETGE_FRAME_SPLIT=1 turns on the engine's step profile (StepProfile2D) and prints, when the scene is disposed, the median and mean time of each phase of a step and the bytes allocated in it,
    // over the last SplitWindow frames. It is a profiling aid and not a result: the timers cost a few tens of nanoseconds a phase, so a run with the split on is not a frame-time measurement.
    private const int SplitWindow = 300;
    private static readonly bool Split = Environment.GetEnvironmentVariable("DOTNETGE_FRAME_SPLIT") == "1";
    private readonly long[][] _splitTicks = Split ? NewWindows() : [];
    private readonly long[][] _splitBytes = Split ? NewWindows() : [];
    private readonly long[] _beforeTicks = new long[StepProfile2D.PhaseCount];
    private readonly long[] _beforeBytes = new long[StepProfile2D.PhaseCount];
    private int _splitCount;

    public Physics2DScene(int count)
    {
        Count = count;
        if (Split)
        {
            StepProfile2D.Enabled = true;
            StepProfile2D.Reset();
        }

        var settings = PhysicsSettings2D.Default();
        settings.EnableSleep = 0;
        _world.Add(_world.Create(), settings);

        var columns = Math.Max(4, (int)Math.Ceiling(Math.Sqrt(count / 2.0)));
        var half = ((columns * 1.1f) / 2) + 1;
        Static(Vector2.Zero, half + 1, 0.5f);
        Static(new Vector2(-half - 0.5f, half), 0.5f, half + 1);
        Static(new Vector2(half + 0.5f, half), 0.5f, half + 1);

        var random = new BenchRandom(0xD07_0001);
        for (var i = 0; i < count; i++)
        {
            var column = i % columns;
            var row = i / columns;
            var at = new Vector2(
                ((column - ((columns - 1) / 2f)) * 1.1f) + random.NextSingle(-0.05f, 0.05f),
                1.5f + (row * 1.05f) + random.NextSingle(-0.05f, 0.05f));
            var body = _world.Create();
            _world.Add(body, Pose2D.At(at));
            _world.Add(body, Body2D.Dynamic());
            _world.Add(body, i % 3 == 0 ? Collider2D.Circle(Vector2.Zero, 0.4f) : Collider2D.Box(0.4f, 0.4f));
        }
    }

    public int Count { get; }

    public int Processed { get; private set; }

    public void Frame()
    {
        if (Split)
        {
            Array.Copy(StepProfile2D.Ticks, _beforeTicks, _beforeTicks.Length);
            Array.Copy(StepProfile2D.Bytes, _beforeBytes, _beforeBytes.Length);
            _schedule.Run(Phase.FixedUpdate, _world, _executor);
            var slot = _splitCount++ % SplitWindow;
            for (var p = 0; p < StepProfile2D.PhaseCount; p++)
            {
                _splitTicks[p][slot] = StepProfile2D.Ticks[p] - _beforeTicks[p];
                _splitBytes[p][slot] = StepProfile2D.Bytes[p] - _beforeBytes[p];
            }
        }
        else
        {
            _schedule.Run(Phase.FixedUpdate, _world, _executor);
        }

        Processed = Count;
    }

    private static long[][] NewWindows()
    {
        var windows = new long[StepProfile2D.PhaseCount][];
        for (var p = 0; p < windows.Length; p++)
        {
            windows[p] = new long[SplitWindow];
        }

        return windows;
    }

    private void PrintSplit()
    {
        var window = Math.Min(_splitCount, SplitWindow);
        var toMs = 1000.0 / System.Diagnostics.Stopwatch.Frequency;
        var sum = 0.0;
        var lines = new System.Text.StringBuilder();
        for (var p = 0; p < StepProfile2D.PhaseCount; p++)
        {
            var ticks = _splitTicks[p].AsSpan(0, window).ToArray();
            double mean = 0;
            foreach (var t in ticks)
            {
                mean += t;
            }

            mean = mean / window * toMs;
            sum += mean;
            Array.Sort(ticks);
            var median = ticks[window / 2] * toMs;
            var bytes = 0.0;
            long maxBytes = 0;
            foreach (var b in _splitBytes[p].AsSpan(0, window))
            {
                bytes += b;
                maxBytes = Math.Max(maxBytes, b);
            }

            lines.AppendLine($"  {(StepPhase2D)p,-22} median {median,8:F4} ms  mean {mean,8:F4} ms  alloc mean {bytes / window,10:F0} B  max {maxBytes,9} B");
        }

        Console.Error.WriteLine($"split Physics2DScene {Count}: sum of phase means {sum:F3} ms over the last {window} frames (timers on)");
        Console.Error.Write(lines.ToString());
    }

    public ulong StateHash()
    {
        double x = 0;
        double y = 0;
        for (var a = 0; a < _world.ArchetypeCount; a++)
        {
            var archetype = _world.GetArchetype(a);
            if (!archetype.Has(Pose2D.Descriptor) || !archetype.Has(Body2D.Descriptor))
            {
                continue;
            }

            for (var c = 0; c < archetype.ChunkCount; c++)
            {
                var chunk = archetype.GetChunk(c);
                var poses = chunk.GetColumn<Pose2D>();
                for (var i = 0; i < chunk.Count; i++)
                {
                    x += poses[i].Position.X;
                    y += poses[i].Position.Y;
                }
            }
        }

        return (ulong)BitConverter.DoubleToInt64Bits(x) ^ ((ulong)BitConverter.DoubleToInt64Bits(y) * 31);
    }

    public void Dispose()
    {
        if (Split)
        {
            if (_splitCount > 0)
            {
                PrintSplit();
            }

            StepProfile2D.Enabled = false;
        }

        _world.Dispose();
    }

    private void Static(Vector2 at, float halfWidth, float halfHeight)
    {
        var wall = _world.Create();
        _world.Add(wall, Pose2D.At(at));
        _world.Add(wall, Body2D.Static());
        _world.Add(wall, Collider2D.Box(halfWidth, halfHeight));
    }
}
