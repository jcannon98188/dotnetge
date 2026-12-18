using System;
using System.Numerics;
using DotNetGE.Audio;
using DotNetGE.Ecs;
using DotNetGE.Gui.Layout;
using DotNetGE.Hosting;
using DotNetGE.Physics;
using DotNetGE.Physics2D;
using DotNetGE.Systems;

namespace DotNetGE.Benchmarks;

/// <summary>A benchmark Component: where an entity is.</summary>
[Component]
public partial struct BenchPosition
{
    public float X;
    public float Y;
}

/// <summary>A benchmark Component: how fast an entity moves.</summary>
[Component]
public partial struct BenchVelocity
{
    public float Dx;
    public float Dy;
}

/// <summary>
/// One timed scene. <see cref="Prepare"/> builds the scene (untimed) and returns the work that is timed; <see cref="TimedWork.Dispose"/> of the result frees it. <paramref name="Operations"/> is how many
/// of the thing the scene is named for one run does (layouts, for the text scenes), so the runner can report time and allocation for one. <paramref name="Unavailable"/> says why the scene cannot run
/// on this machine (a missing fetched font), or null when it can; the runner then leaves it out and the benchmarks lane reports the scene missing.
/// </summary>
internal sealed record Scene(string Name, Func<TimedWork> Prepare, int Operations = 1, string Description = "", Func<string?>? Unavailable = null);

/// <summary>The work of one timed run, and what to free afterwards.</summary>
internal sealed class TimedWork : IDisposable
{
    private readonly Action _run;
    private readonly IDisposable? _owner;

    public TimedWork(Action run, IDisposable? owner = null)
    {
        _run = run;
        _owner = owner;
    }

    public void Run() => _run();

    public void Dispose() => _owner?.Dispose();
}

/// <summary>The scenes of ADR 0027's wall-clock list that the engine can run today. Each is fixed: the same work every night, so the medians are comparable.</summary>
internal static class Scenes
{
    public static readonly Scene[] All =
    [
        new("ecs-iteration", EcsIteration),
        new("mixer", Mixer),
        new("physics2d-step", Physics2DStep),
        new("gui-layout", GuiLayout),
        .. TextScenes.All,
    ];

    /// <summary>50,000 entities with a position and a velocity, every chunk of that archetype visited ten times, each position advanced by its velocity.</summary>
    private static TimedWork EcsIteration()
    {
        var world = new World();
        for (var i = 0; i < 50_000; i++)
        {
            var entity = world.Create();
            world.Add(entity, new BenchPosition { X = i, Y = -i });
            world.Add(entity, new BenchVelocity { Dx = 0.5f, Dy = 0.25f });
        }

        return new TimedWork(
            () =>
            {
                for (var pass = 0; pass < 10; pass++)
                {
                    for (var a = 0; a < world.ArchetypeCount; a++)
                    {
                        var archetype = world.GetArchetype(a);
                        if (!archetype.Has(BenchPosition.Descriptor) || !archetype.Has(BenchVelocity.Descriptor))
                        {
                            continue;
                        }

                        for (var c = 0; c < archetype.ChunkCount; c++)
                        {
                            var chunk = archetype.GetChunk(c);
                            var positions = chunk.GetColumn<BenchPosition>();
                            var velocities = chunk.GetColumn<BenchVelocity>();
                            for (var i = 0; i < chunk.Count; i++)
                            {
                                positions[i].X += velocities[i].Dx;
                                positions[i].Y += velocities[i].Dy;
                            }
                        }
                    }
                }
            },
            world);
    }

    /// <summary>Sixteen looping Voices of a one-second sine mixed to stereo for ten seconds of audio on the Offline Backend.</summary>
    private static TimedWork Mixer()
    {
        var backend = new OfflineAudioBackend(AudioLayout.Stereo);
        var service = new AudioService(backend);
        var samples = new short[AudioFormat.MixRate];
        for (var i = 0; i < samples.Length; i++)
        {
            samples[i] = (short)Math.Round(Math.Sin(2 * Math.PI * 220 * i / AudioFormat.MixRate) * 0.05 * 32767);
        }

        var clip = new AudioClip(samples, 1, AudioFormat.MixRate);
        var parameters = PlayParameters.Default;
        parameters.Loop = true;
        for (var voice = 0; voice < 16; voice++)
        {
            service.Play(clip, parameters);
        }

        service.Update(TimeSpan.Zero, LifecycleState.Active, null);
        var buffer = new float[AudioFormat.MixRate * 2];
        return new TimedWork(
            () =>
            {
                for (var second = 0; second < 10; second++)
                {
                    backend.Render(buffer, AudioFormat.MixRate);
                }
            },
            service);
    }

    /// <summary>The ground, ten boxes stacked, a few circles and capsules: 120 fixed steps (two seconds) through the ECS layer on the serial executor.</summary>
    private static TimedWork Physics2DStep()
    {
        var world = new World();
        world.Add(world.Create(), PhysicsSettings2D.Default());
        var ground = world.Create();
        world.Add(ground, Pose2D.At(Vector2.Zero));
        world.Add(ground, Body2D.Static());
        world.Add(ground, Collider2D.Box(40f, 0.5f));
        for (var column = 0; column < 4; column++)
        {
            for (var i = 0; i < 10; i++)
            {
                var box = world.Create();
                world.Add(box, Pose2D.At(new Vector2((column * 3f) - 6f, 1f + (1.05f * i))));
                world.Add(box, Body2D.Dynamic());
                world.Add(box, Collider2D.Box(0.5f, 0.5f));
            }
        }

        for (var i = 0; i < 8; i++)
        {
            var ball = world.Create();
            world.Add(ball, Pose2D.At(new Vector2(8f + (0.7f * i), 2f + (1.1f * i))));
            world.Add(ball, Body2D.Dynamic());
            world.Add(ball, Collider2D.Circle(Vector2.Zero, 0.4f));
        }

        var schedule = new Schedule(PhysicsSystems2D.All, [PhysicsSystemSets.Step2D]);
        var executor = new SerialExecutor();
        return new TimedWork(
            () =>
            {
                for (var step = 0; step < 120; step++)
                {
                    schedule.Run(Phase.FixedUpdate, world, executor);
                }
            },
            world);
    }

    /// <summary>A column of 40 rows of 25 fixed-size items each, laid out in full twenty times (the root's size changes each time, so every node is dirty).</summary>
    private static TimedWork GuiLayout()
    {
        var tree = new LayoutTree();
        var rootStyle = Sized(1000, 800);
        rootStyle.FlexDirection = FlexDirection.Column;
        var root = Add(tree, rootStyle, -1);
        for (var row = 0; row < 40; row++)
        {
            var rowStyle = Sized(1000, 20);
            var rowNode = Add(tree, rowStyle, root);
            for (var item = 0; item < 25; item++)
            {
                Add(tree, Sized(30, 20), rowNode);
            }
        }

        return new TimedWork(() =>
        {
            for (var pass = 0; pass < 20; pass++)
            {
                var style = rootStyle;
                style.Width = Length.Px(1000 + (pass % 2));
                tree.SetStyle(root, style);
                tree.Compute(root, 1200, 900);
            }
        });
    }

    private static int Add(LayoutTree tree, LayoutStyle style, int parent)
    {
        var node = tree.CreateNode();
        tree.SetStyle(node, style);
        if (parent >= 0)
        {
            tree.AppendChild(parent, node);
        }

        return node;
    }

    private static LayoutStyle Sized(float width, float height)
    {
        var style = LayoutStyle.Default;
        style.Width = Length.Px(width);
        style.Height = Length.Px(height);
        return style;
    }
}
