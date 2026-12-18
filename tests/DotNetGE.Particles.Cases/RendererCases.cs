using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Runtime.InteropServices;
using DotNetGE.Ecs;
using DotNetGE.Graphics;
using DotNetGE.Hosting;
using DotNetGE.Rhi;
using DotNetGE.Systems;
using DotNetGE.Rhi.CommandStream;
using DotNetGE.Rhi.Null;
using DotNetGE.Testing.Cases;
using DotNetGE.Transforms;

namespace DotNetGE.Particles.Cases;

/// <summary>
/// The Particle Renderer's logic on the null Backend (ADR 0020): what it asks the RHI to do is the Command Stream the Backend records, so these Cases read the writes, the one dispatch and the draws a frame made.
/// Whether the kernel and the draw shader do the right thing is the GPU Cases' business (DotNetGE.Images.Cases).
/// </summary>
public static class RendererCases
{
    private const int PoolBlocks = 8;
    private const uint Size = 64;

    private sealed class Stage
    {
        public Stage(NullBackendOptions? options = null)
        {
            Backend = new NullBackend(options);
            Device = DeviceFactory.Create(Backend);
            Renderer = new ParticleRenderer(Device, ParticleKernel.Module(), ParticleDrawShader.Module(), TextureFormat.Rgba8Unorm, PoolBlocks);
            Target = new ParticleRenderTarget(
                Device.CreateTexture(new TextureDescriptor(Size, Size, TextureFormat.Rgba8Unorm, TextureUsage.RenderAttachment | TextureUsage.CopySrc, Label: "target")),
                Size,
                Size);
            Device.EndFrame();
        }

        public NullBackend Backend { get; }

        public Device Device { get; }

        public ParticleRenderer Renderer { get; }

        public ParticleRenderTarget Target { get; }

        /// <summary>Records one frame of simulating and drawing, submits it and ends the frame; returns what the null Backend recorded and what the renderer reports.</summary>
        public (RecordedFrame Frame, ParticleRenderStats Stats) Run(ParticleEmitterFrame[] emitters, ParticleCameraInput[] cameras)
        {
            var encoder = Device.CreateCommandEncoder("test");
            Renderer.Simulate(encoder, emitters);
            var stats = Renderer.Draw(encoder, Target, cameras);
            encoder.Finish();
            Device.Queue.Submit(encoder);
            Device.EndFrame();
            var diagnostics = Device.TakeDiagnostics();
            Assert.True(diagnostics.Count == 0, "the RHI reported: " + string.Join("; ", diagnostics));
            return (Backend.LastFrame, stats);
        }
    }

    private static ParticleEmitterFrame Frame(EmitterDefinition definition, int firstBlock, uint spawnStart = 0, uint spawnCount = 0, bool clear = false) =>
        new(definition, 1, firstBlock, spawnStart, spawnCount, 1f / 64, 0, clear, Matrix4x4.Identity);

    private static ParticleCameraInput Camera(int order = 0, ulong entity = 1)
    {
        var camera = DotNetGE.Graphics.Camera.Orthographic(4);
        camera.Order = order;
        return new ParticleCameraInput(camera, new WorldTransform { Matrix = Matrix4x4.Identity }, entity);
    }

    private static EmitterDefinition Define(string name, int max, ParticleBlend blend = ParticleBlend.Alpha) => new() { Name = name, MaxParticles = max, Blend = blend };

    [Case]
    public static void Every_Emitter_in_a_frame_is_one_dispatch_over_the_blocks_in_use_and_one_instanced_draw_over_its_slice()
    {
        var stage = new Stage();
        var small = Define("small", 64);
        var large = Define("large", 100);

        var (frame, stats) = stage.Run([Frame(small, 0, 0, 5, clear: true), Frame(large, 1, 0, 9, clear: true)], [Camera()]);

        Assert.Equal(1, frame.Of(Opcode.BeginComputePass).Count, "one compute pass for every Emitter");
        var dispatches = frame.Of(Opcode.Dispatch);
        Assert.Equal(1, dispatches.Count, "one dispatch for every Emitter");
        Assert.Equal(3u, dispatches[0].U32("x"), "one workgroup for each of the 1 + 2 blocks in use");
        Assert.Equal(1u, dispatches[0].U32("y"));
        Assert.Equal(1u, dispatches[0].U32("z"));
        var draws = frame.Of(Opcode.Draw);
        Assert.SequenceEqual(new uint[] { 6, 6 }, draws.Select(d => d.U32("vertexCount")), "a quad of two triangles for each slot");
        Assert.SequenceEqual(new uint[] { 64, 128 }, draws.Select(d => d.U32("instanceCount")), "an instance for every slot of the slice, alive or not");
        Assert.SequenceEqual(new uint[] { 0, 64 }, draws.Select(d => d.U32("firstInstance")), "each Emitter starts at its slice");
        Assert.Equal(1, stats.Passes);
        Assert.Equal(2, stats.Draws);
        Assert.Equal(1, frame.Of(Opcode.BeginRenderPass).Count);
    }

    [Case]
    public static void The_block_owner_table_names_the_Emitter_of_each_block_and_leaves_free_blocks_at_zero()
    {
        var stage = new Stage();
        var a = Define("a", 64);
        var b = Define("b", 128);

        // Emitter 2 sits at blocks 3 and 4; blocks 0 to 2 belong to Emitter 1 (one block) or to nobody.
        var (frame, _) = stage.Run([Frame(a, 1), Frame(b, 3)], [Camera()]);

        var owners = frame.Of(Opcode.WriteBuffer).Select(w => w.Bytes("data").ToArray()).Single(d => d.Length == 5 * 4);
        Assert.SequenceEqual(new uint[] { 0, 1, 0, 2, 2 }, MemoryMarshal.Cast<byte, uint>(owners).ToArray(), "block owners, one more than the Emitter's index and 0 for a free block");
        Assert.Equal(5u, frame.Of(Opcode.Dispatch).Single().U32("x"), "the dispatch covers up to the last block in use");
    }

    [Case]
    public static void An_Emitters_over_lifetime_tables_are_written_baked_from_its_curves()
    {
        var stage = new Stage();
        var definition = new EmitterDefinition
        {
            Name = "baked",
            MaxParticles = 64,
            SizeOverLife = new ParticleCurve([new ParticleCurveKey(0, 0), new ParticleCurveKey(1, 3.1f)]),
            ColorOverLife = new ParticleGradient([new ParticleGradientKey(0, new Vector4(0, 0, 0, 1)), new ParticleGradientKey(1, new Vector4(1, 0.5f, 0.25f, 0))]),
        };

        var (frame, _) = stage.Run([Frame(definition, 0)], [Camera()]);

        var writes = frame.Of(Opcode.WriteBuffer).Select(w => w.Bytes("data").ToArray()).ToArray();
        var sizes = writes.Single(d => d.Length == EmitterDefinition.LutSize * 4);
        var colors = writes.Single(d => d.Length == EmitterDefinition.LutSize * 16);
        var tolerance = Tolerances.Of("lut-bake");
        var sizeSamples = MemoryMarshal.Cast<byte, float>(sizes);
        var colorSamples = MemoryMarshal.Cast<byte, Vector4>(colors);
        for (var i = 0; i < EmitterDefinition.LutSize; i++)
        {
            var t = i / (double)(EmitterDefinition.LutSize - 1);
            Assert.Near(3.1 * t, sizeSamples[i], tolerance, $"size sample {i}");
            Assert.Near(t, colorSamples[i].X, tolerance, $"red sample {i}");
            Assert.Near(0.5 * t, colorSamples[i].Y, tolerance, $"green sample {i}");
            Assert.Near(0.25 * t, colorSamples[i].Z, tolerance, $"blue sample {i}");
            Assert.Near(1 - t, colorSamples[i].W, tolerance, $"alpha sample {i}");
        }
    }

    [Case]
    public static void A_draw_pipeline_is_set_only_when_the_blend_mode_changes()
    {
        var stage = new Stage();
        var alpha1 = Define("alpha 1", 64);
        var alpha2 = Define("alpha 2", 64);
        var additive = Define("additive", 64, ParticleBlend.Additive);
        var premultiplied = Define("premultiplied", 64, ParticleBlend.Premultiplied);

        var (frame, stats) = stage.Run([Frame(alpha1, 0), Frame(alpha2, 1), Frame(additive, 2), Frame(premultiplied, 3)], [Camera()]);

        Assert.Equal(4, stats.Draws);
        var names = frame.Commands.SkipWhile(c => c.Opcode != Opcode.BeginRenderPass).Select(c => c.Name).ToArray();
        Assert.SequenceEqual(
            new[] { "BeginRenderPass", "SetBindGroup", "SetBindGroup", "SetPipeline", "Draw", "Draw", "SetPipeline", "Draw", "SetPipeline", "Draw", "EndRenderPass" },
            names,
            "the two Alpha Emitters share a pipeline; Additive and Premultiplied each get their own");
    }

    [Case]
    public static void Every_camera_draws_the_pool_in_its_own_pass_in_increasing_order_and_keeps_what_the_target_holds()
    {
        var stage = new Stage();
        var definition = Define("one", 64);

        var (frame, stats) = stage.Run([Frame(definition, 0)], [Camera(order: 2, entity: 1), Camera(order: 1, entity: 2)]);

        Assert.Equal(2, stats.Passes);
        Assert.Equal(2, stats.Draws);
        var passes = frame.Of(Opcode.BeginRenderPass);
        Assert.Equal(2, passes.Count);
        foreach (var pass in passes)
        {
            Assert.SequenceEqual(new[] { stage.Target.Texture.Value }, pass.U64Array("colorTextures").ToArray(), "each pass draws into the target");
        }

        var offsets = frame.Commands.SkipWhile(c => c.Opcode != Opcode.BeginRenderPass).Where(c => c.Opcode == Opcode.SetBindGroup && c.U32("index") == 0).Select(c => c.U32Array("dynamicOffsets")[0]).ToArray();
        Assert.Equal(2, offsets.Length);
        Assert.True(offsets[0] < offsets[1], "the camera with the lower order was written first and is bound first");
    }

    [Case]
    public static void With_nothing_to_simulate_nothing_is_recorded_and_a_camera_with_no_viewport_draws_nothing()
    {
        var stage = new Stage();

        var (empty, emptyStats) = stage.Run([], [Camera()]);

        Assert.Equal(0, empty.Of(Opcode.Dispatch).Count);
        Assert.Equal(0, empty.Of(Opcode.BeginRenderPass).Count);
        Assert.Equal(0, emptyStats.Passes);

        var hidden = DotNetGE.Graphics.Camera.Orthographic(4);
        hidden.ViewportWidth = 0;
        var (frame, stats) = stage.Run([Frame(Define("one", 64), 0)], [new ParticleCameraInput(hidden, new WorldTransform { Matrix = Matrix4x4.Identity }, 1)]);

        Assert.Equal(1, frame.Of(Opcode.Dispatch).Count, "the Particles still simulate");
        Assert.Equal(0, frame.Of(Opcode.BeginRenderPass).Count, "but there is nothing to draw them with");
        Assert.Equal(0, stats.Draws);
    }

    [Case]
    public static void A_slice_outside_the_pool_or_more_Emitters_than_blocks_are_refused()
    {
        var stage = new Stage();
        var big = Define("big", 64 * 3);
        var encoder = stage.Device.CreateCommandEncoder("test");

        Assert.Throws<ArgumentException>(() => stage.Renderer.Simulate(encoder, [Frame(big, PoolBlocks - 2)]));
        Assert.Throws<ArgumentException>(() => stage.Renderer.Simulate(encoder, [Frame(big, -1)]));
        var tiny = Define("tiny", 1);
        var many = new ParticleEmitterFrame[PoolBlocks + 1];
        Array.Fill(many, Frame(tiny, 0));
        Assert.Throws<ArgumentException>(() => stage.Renderer.Simulate(encoder, many));
        encoder.Finish();
        stage.Device.Queue.Submit(encoder);
        stage.Device.EndFrame();
    }

    [Case]
    public static void Disposing_the_renderer_destroys_its_objects_and_ends_its_use()
    {
        var stage = new Stage();
        stage.Run([Frame(Define("one", 64), 0)], [Camera()]);
        var before = stage.Backend.Frames.Sum(f => f.Of(Opcode.DestroyBuffer).Count);

        stage.Renderer.Dispose();
        stage.Renderer.Dispose();
        for (var i = 0; i <= stage.Device.FramesInFlight; i++)
        {
            stage.Device.EndFrame();
        }

        var destroyed = stage.Backend.Frames.Sum(f => f.Of(Opcode.DestroyBuffer).Count) - before;
        Assert.True(destroyed >= 5, $"the pool, the tables and the camera buffer are destroyed ({destroyed} buffers)");
        var encoder = stage.Device.CreateCommandEncoder("test");
        Assert.Throws<ObjectDisposedException>(() => stage.Renderer.Simulate(encoder, [Frame(Define("one", 64), 0)]));
        encoder.Finish();
    }

    private static (World World, EmitterRegistry Registry) Scene()
    {
        var registry = new EmitterRegistry();
        var handle = registry.Register(new EmitterDefinition { Name = "burst", Duration = 1f, Bursts = [new ParticleBurst(0, 10)], MaxParticles = 64, Lifetime = new ParticleRange(0.25f, 0.5f) });
        var world = new World();
        var emitter = world.Create();
        world.Add(emitter, Emitter.Create(handle, 1, false));
        world.Add(emitter, new WorldTransform { Matrix = Matrix4x4.Identity });
        var camera = world.Create();
        world.Add(camera, DotNetGE.Graphics.Camera.Orthographic(4));
        world.Add(camera, new WorldTransform { Matrix = Matrix4x4.Identity });
        return (world, registry);
    }

    private static void RunSystems(IReadOnlyList<SystemDescriptor> systems, World world)
    {
        foreach (var system in systems)
        {
            system.Run(world, null);
        }
    }

    [Case]
    public static void Made_over_the_Graphics_Service_the_Systems_draw_into_its_backbuffer_and_leave_the_submitting_to_the_Service()
    {
        var stage = new Stage();
        var (world, registry) = Scene();
        using var graphics = new GraphicsService(stage.Device, new GraphicsOptions { ClearColor = null });
        var systems = ParticleSystems.Create(stage.Renderer, registry, () => TimeSpan.FromSeconds(1.0 / 64), () => 1, graphics);

        graphics.BeginRender(new FrameRequest(TimeSpan.Zero, new SurfaceDescription((int)Size, (int)Size, 1f, 1)));
        var backbuffer = graphics.Backbuffer;
        var submittedBefore = stage.Backend.SubmittedEncoderCount;
        RunSystems(systems, world);

        Assert.Equal(submittedBefore, stage.Backend.SubmittedEncoderCount, "the System only records");
        graphics.EndRender();
        Assert.Equal(submittedBefore + 1, stage.Backend.SubmittedEncoderCount, "the Service submits at the end of the Render Phase");
        var frame = stage.Backend.LastFrame;
        Assert.Equal(1, frame.Of(Opcode.Dispatch).Count, "the Particles are simulated");
        Assert.SequenceEqual([backbuffer.Value], frame.Of(Opcode.BeginRenderPass).Single().U64Array("colorTextures").ToArray());
        Assert.Equal(1, frame.Of(Opcode.Draw).Count);
        world.Dispose();
    }

    private static uint SpawnCountOf(World world)
    {
        for (var a = 0; a < world.ArchetypeCount; a++)
        {
            var archetype = world.GetArchetype(a);
            if (archetype.Has(Emitter.Descriptor) && archetype.ChunkCount > 0)
            {
                return archetype.GetChunk(0).GetColumn<Emitter>()[0].SpawnCount;
            }
        }

        throw new InvalidOperationException("no Emitter");
    }

    [Case]
    public static void A_burst_before_the_pipelines_are_ready_waits_for_them_instead_of_being_lost()
    {
        // A browser makes pipelines asynchronously (the null Backend pretends with a delay of two Frames): a step recorded before they are ready is refused by the RHI, and the burst the Emitter spawned in it was lost.
        var stage = new Stage(new NullBackendOptions { PipelineReadyDelayFrames = 2 });
        var (world, registry) = Scene();
        var systems = ParticleSystems.Create(stage.Renderer, registry, () => TimeSpan.FromSeconds(1.0 / 64), () => 1, () => stage.Target);

        var spawnedWhenSimulated = new List<uint>();
        var diagnostics = new List<string>();
        for (var frame = 0; frame < 6; frame++)
        {
            RunSystems(systems, world);
            stage.Device.EndFrame();
            diagnostics.AddRange(stage.Device.TakeDiagnostics().Select(d => d.Name));
            if (stage.Backend.LastFrame.Of(Opcode.Dispatch).Count > 0)
            {
                spawnedWhenSimulated.Add(SpawnCountOf(world));
            }
        }

        Assert.True(diagnostics.Count == 0, "the RHI refused nothing: " + string.Join(", ", diagnostics));
        Assert.True(spawnedWhenSimulated.Count > 0, "the Particles were simulated once the pipelines were ready");
        Assert.Equal(10u, spawnedWhenSimulated[0], "the first step that was simulated is the one that carries the burst");
        world.Dispose();
    }

    [Case]
    public static void Made_over_the_Graphics_Service_the_Particles_still_simulate_in_a_frame_with_no_backbuffer_but_are_not_drawn()
    {
        var stage = new Stage();
        var (world, registry) = Scene();
        using var graphics = new GraphicsService(stage.Device);
        var systems = ParticleSystems.Create(stage.Renderer, registry, () => TimeSpan.FromSeconds(1.0 / 64), () => 1, graphics);

        graphics.BeginRender(new FrameRequest(TimeSpan.Zero, new SurfaceDescription(0, 0, 1f, 2), LifecycleState.Hidden));
        RunSystems(systems, world);
        graphics.EndRender();

        var frame = stage.Backend.LastFrame;
        Assert.Equal(1, frame.Of(Opcode.Dispatch).Count, "a minimised window still advances the simulation");
        Assert.Equal(0, frame.Of(Opcode.BeginRenderPass).Count);
        world.Dispose();
    }

    [Case]
    public static void A_System_made_over_a_Graphics_Service_of_another_Device_is_refused()
    {
        var stage = new Stage();
        using var other = new GraphicsService(DeviceFactory.Create(new NullBackend()));

        Assert.Throws<ArgumentException>(() => ParticleSystems.Create(stage.Renderer, new EmitterRegistry(), () => TimeSpan.Zero, () => 0, other));
    }

    [Case]
    public static void A_System_made_over_a_Graphics_Service_whose_backbuffer_is_of_another_format_is_refused()
    {
        var stage = new Stage();
        using var graphics = new GraphicsService(stage.Device, new GraphicsOptions { OffscreenFormat = TextureFormat.Rgba8UnormSrgb });

        Assert.Throws<ArgumentException>(() => ParticleSystems.Create(stage.Renderer, new EmitterRegistry(), () => TimeSpan.Zero, () => 0, graphics));
    }
}
