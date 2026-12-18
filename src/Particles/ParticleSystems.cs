using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using DotNetGE.Ecs;
using DotNetGE.Graphics;
using DotNetGE.Rhi;
using DotNetGE.Systems;
using DotNetGE.Transforms;

namespace DotNetGE.Particles;

/// <summary>
/// Particles as ordinary Systems (ADR 0014). The Update System advances every <see cref="Emitter"/> by the Frame's variable time on the CPU, from its Definition alone (<see cref="EmitterPlayback"/>), keeps the pool's
/// slices (an Emitter takes one when it first has to spawn, an Emitter that is gone or completed gives it back, and an Emitter that cannot get one does not spawn and raises a warning), and destroys the Entity of an
/// Emitter flagged <see cref="EmitterFlags.DestroyOnComplete"/> in the Frame it completes. The Render System runs the GPU step and draws the Particles for every camera. Nothing flows back from the GPU.
/// A Game registers the descriptors returned by <see cref="Create"/> next to the Transform Systems.
/// </summary>
[UnstableApi]
public static class ParticleSystems
{
    /// <summary>The name of the Update System <see cref="Create"/> returns.</summary>
    public const string UpdateSystemName = "DotNetGE.Particles.Update";

    /// <summary>The name of the Render System <see cref="Create"/> returns.</summary>
    public const string RenderSystemName = "DotNetGE.Particles.Render";

    /// <summary>
    /// Makes the Systems. <paramref name="delta"/> gives the time since the previous Frame and <paramref name="frameCount"/> the number of the Frame (the Time Service's <c>Delta</c> and <c>FrameCount</c>),
    /// <paramref name="target"/> the texture to draw into, or <c>null</c> when there is none this Frame (a minimized window: the Particles still simulate, they are just not drawn). <paramref name="warn"/>
    /// receives the dev-only warnings (an Emitter that could not get a slice, an Emitter whose Definition is not registered); a Game passes a sink in development builds and none in a shipped one. The Render System
    /// is Exclusive: it records into the Device, which one System at a time may use.
    /// </summary>
    public static IReadOnlyList<SystemDescriptor> Create(
        ParticleRenderer renderer,
        EmitterRegistry registry,
        Func<TimeSpan> delta,
        Func<long> frameCount,
        Func<ParticleRenderTarget?> target,
        Action<string>? warn = null)
    {
        ArgumentNullException.ThrowIfNull(renderer);
        ArgumentNullException.ThrowIfNull(target);
        return CreateSystems(renderer, registry, delta, frameCount, target, () => renderer.Device.CreateCommandEncoder("particles"), encoder => renderer.Device.Queue.Submit(encoder), warn);
    }

    /// <summary>
    /// Makes the Systems over the Graphics Service (ADR 0008): the Render System draws into the Service's backbuffer, or only simulates in a Frame that has none (a minimised window), and records into a Command
    /// Encoder the Service hands out and submits, in System order, at the end of the Render Phase. The Renderer must have been made on the Service's Device, with the Service's
    /// <see cref="GraphicsService.BackbufferFormat"/>.
    /// </summary>
    /// <exception cref="ArgumentException">The Renderer is on another Device than the Service, or draws into targets of another format than the Service's backbuffer.</exception>
    public static IReadOnlyList<SystemDescriptor> Create(
        ParticleRenderer renderer,
        EmitterRegistry registry,
        Func<TimeSpan> delta,
        Func<long> frameCount,
        GraphicsService graphics,
        Action<string>? warn = null)
    {
        ArgumentNullException.ThrowIfNull(renderer);
        ArgumentNullException.ThrowIfNull(graphics);
        if (renderer.Device != graphics.Device)
        {
            throw new ArgumentException("The Renderer draws on another Device than the Graphics Service.", nameof(renderer));
        }

        if (renderer.TargetFormat != graphics.BackbufferFormat)
        {
            throw new ArgumentException($"The Renderer draws into {renderer.TargetFormat} targets and the Graphics Service's backbuffer is {graphics.BackbufferFormat}.", nameof(renderer));
        }

        return CreateSystems(
            renderer,
            registry,
            delta,
            frameCount,
            () => graphics.HasBackbuffer ? new ParticleRenderTarget(graphics.Backbuffer, graphics.BackbufferWidth, graphics.BackbufferHeight) : null,
            () => graphics.CreateCommandEncoder("particles"),
            _ =>
            {
            },
            warn);
    }

    private static IReadOnlyList<SystemDescriptor> CreateSystems(
        ParticleRenderer renderer,
        EmitterRegistry registry,
        Func<TimeSpan> delta,
        Func<long> frameCount,
        Func<ParticleRenderTarget?> target,
        Func<CommandEncoder> beginEncoder,
        Action<CommandEncoder> submit,
        Action<string>? warn)
    {
        ArgumentNullException.ThrowIfNull(registry);
        ArgumentNullException.ThrowIfNull(delta);
        ArgumentNullException.ThrowIfNull(frameCount);
        var frames = new List<ParticleEmitterFrame>();
        var cameras = new List<ParticleCameraInput>();
        return
        [
            new SystemDescriptor(
                UpdateSystemName,
                Phase.Update,
                (world, commands) =>
                {
                    // Until the renderer's pipelines are ready (a browser makes them asynchronously) nothing advances: a step recorded now would be refused and the burst it spawned lost.
                    if (!renderer.IsReady)
                    {
                        frames.Clear();
                        return;
                    }

                    Update(world, commands, renderer.Pool, registry, delta().TotalSeconds, frameCount(), frames, warn);
                },
                reads: [WorldTransform.Descriptor],
                writes: [Emitter.Descriptor],
                isExclusive: true,
                usesCommands: true),
            new SystemDescriptor(
                RenderSystemName,
                Phase.Render,
                (world, _) =>
                {
                    if (frames.Count == 0)
                    {
                        return;
                    }

                    var encoder = beginEncoder();
                    renderer.Simulate(encoder, CollectionsMarshal.AsSpan(frames));
                    if (target() is { } texture)
                    {
                        GatherCameras(world, cameras);
                        renderer.Draw(encoder, texture, CollectionsMarshal.AsSpan(cameras));
                    }

                    encoder.Finish();
                    submit(encoder);
                },
                reads: [Camera.Descriptor, WorldTransform.Descriptor],
                isExclusive: true),
        ];
    }

    /// <summary>
    /// What the Update System does, public for Cases and tools: advances the Emitters of <paramref name="world"/> by <paramref name="deltaSeconds"/> in the Frame numbered <paramref name="frame"/>, keeps
    /// <paramref name="pool"/>, and fills <paramref name="frames"/> with what the Renderer needs of each Emitter that has a slice. An Entity needs a <see cref="WorldTransform"/> as well as an Emitter to count.
    /// </summary>
    public static void Update(World world, CommandBuffer? commands, ParticlePool pool, EmitterRegistry registry, double deltaSeconds, long frame, List<ParticleEmitterFrame> frames, Action<string>? warn = null)
    {
        ArgumentNullException.ThrowIfNull(world);
        ArgumentNullException.ThrowIfNull(pool);
        ArgumentNullException.ThrowIfNull(registry);
        ArgumentNullException.ThrowIfNull(frames);
        frames.Clear();
        if (!(deltaSeconds > 0))
        {
            deltaSeconds = 0;
        }

        pool.BeginSweep();
        for (var a = 0; a < world.ArchetypeCount; a++)
        {
            var archetype = world.GetArchetype(a);
            if (!archetype.Has(Emitter.Descriptor) || !archetype.Has(WorldTransform.Descriptor))
            {
                continue;
            }

            for (var c = 0; c < archetype.ChunkCount; c++)
            {
                var chunk = archetype.GetChunk(c);
                var entities = chunk.Entities;
                var emitters = chunk.GetColumn<Emitter>();
                var worlds = chunk.GetColumn<WorldTransform>();
                for (var i = 0; i < emitters.Length; i++)
                {
                    ref var emitter = ref emitters[i];
                    if ((emitter.Flags & EmitterFlags.Completed) != 0)
                    {
                        // Done: its slice is not kept, so the sweep gives it back.
                        emitter.FirstBlock = -1;
                        continue;
                    }

                    if (!registry.TryGet(emitter.Definition, out var definition))
                    {
                        warn?.Invoke($"Emitter on Entity {entities[i].Value}: the Definition handle {emitter.Definition.Value} is not registered, so it plays nothing.");
                        continue;
                    }

                    var clear = false;
                    if (emitter.FirstBlock < 0)
                    {
                        if (!pool.TryAllocate(definition.Blocks, out var first))
                        {
                            warn?.Invoke($"Emitter '{definition.Name}' on Entity {entities[i].Value} could not get {definition.Blocks} blocks of the Particle pool ({pool.UsedBlocks} of {pool.Blocks} are taken), so it does not spawn.");
                            continue;
                        }

                        emitter.FirstBlock = first;
                        emitter.Flags &= ~EmitterFlags.SliceReady;
                    }

                    if ((emitter.Flags & EmitterFlags.SliceReady) == 0)
                    {
                        clear = true;
                        emitter.Flags |= EmitterFlags.SliceReady;
                    }

                    pool.Keep(emitter.FirstBlock);
                    var playing = (emitter.Flags & EmitterFlags.Playing) != 0;
                    EmitterPlayback.Advance(definition, ref emitter, deltaSeconds, frame);
                    frames.Add(new ParticleEmitterFrame(
                        definition,
                        emitter.Seed,
                        emitter.FirstBlock,
                        emitter.SpawnStart,
                        emitter.SpawnCount,
                        playing ? (float)deltaSeconds : 0f,
                        emitter.Time,
                        clear,
                        worlds[i].Matrix));
                    if ((emitter.Flags & (EmitterFlags.Completed | EmitterFlags.DestroyOnComplete)) == (EmitterFlags.Completed | EmitterFlags.DestroyOnComplete))
                    {
                        commands?.Destroy(entities[i]);
                    }
                }
            }
        }

        pool.EndSweep();
    }

    private static void GatherCameras(World world, List<ParticleCameraInput> cameras)
    {
        cameras.Clear();
        for (var a = 0; a < world.ArchetypeCount; a++)
        {
            var archetype = world.GetArchetype(a);
            if (!archetype.Has(Camera.Descriptor) || !archetype.Has(WorldTransform.Descriptor))
            {
                continue;
            }

            for (var c = 0; c < archetype.ChunkCount; c++)
            {
                var chunk = archetype.GetChunk(c);
                var entities = chunk.Entities;
                var columns = chunk.GetColumn<Camera>();
                var worlds = chunk.GetColumn<WorldTransform>();
                for (var i = 0; i < columns.Length; i++)
                {
                    cameras.Add(new ParticleCameraInput(columns[i], worlds[i], entities[i].Value));
                }
            }
        }
    }
}
