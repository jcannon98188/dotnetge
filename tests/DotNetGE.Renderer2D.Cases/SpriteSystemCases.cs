using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Runtime.InteropServices;
using DotNetGE.Ecs;
using DotNetGE.Graphics;
using DotNetGE.Graphics.Cases;
using DotNetGE.Hosting;
using DotNetGE.Rhi.CommandStream;
using DotNetGE.Systems;
using DotNetGE.Testing.Cases;
using DotNetGE.Transforms;

namespace DotNetGE.Renderer2D.Cases;

/// <summary>The 2D Renderer as a Render System (ADR 0010): what it takes out of a World, how it blends the Transforms of Interpolated sprites, and that it draws a World end to end.</summary>
public static class SpriteSystemCases
{
    private static Entity AddSprite(World world, string name, WorldTransform at, int sortLayer = 0)
    {
        var entity = world.Create();
        var sprite = Sprite.Create(SpriteRig.Sprite(name));
        sprite.SortLayer = sortLayer;
        world.Add(entity, sprite);
        world.Add(entity, at);
        return entity;
    }

    private static void MakeInterpolated(World world, Entity entity, Vector3 previous)
    {
        world.Add<Interpolated>(entity);
        world.Add(entity, new PreviousWorldTransform { Position = previous, Rotation = Quaternion.Identity, Scale = Vector3.One });
    }

    private static Entity AddCamera(World world, float size = 5)
    {
        var entity = world.Create();
        world.Add(entity, Camera.Orthographic(size));
        world.Add(entity, Fixtures.Identity);
        return entity;
    }

    [Case]
    public static void An_interpolated_sprite_is_drawn_between_its_last_two_Fixed_Update_positions()
    {
        var rig = Fixtures.OnePage();
        var world = new World();
        var sprite = AddSprite(world, "sprites/a", Fixtures.At(10, 0, 0));
        MakeInterpolated(world, sprite, new Vector3(0, 0, 0));
        var cameras = new List<SpriteCameraInput>();
        var sprites = new List<SpriteCandidate>();

        SpriteSystems.Gather(world, rig.Assets, 0.25f, cameras, sprites);

        Assert.Equal(1, sprites.Count);
        Assert.Equal(2.5f, sprites[0].World.Translation.X, "a quarter of the way from 0 to 10");
        Assert.Equal(sprite.Value, sprites[0].Entity);
        Assert.Equal(rig.Get("sprites/a"), sprites[0].Asset);
    }

    [Case]
    public static void The_blend_matches_the_reference_for_random_inputs()
    {
        var seed = CaseSeed.Use();
        var rng = new SeededRandom(seed);
        var tolerance = Renderer2DTolerances.Get("interpolated-position");
        var rig = Fixtures.OnePage();
        var cameras = new List<SpriteCameraInput>();
        var sprites = new List<SpriteCandidate>();
        for (var trial = 0; trial < 200; trial++)
        {
            var previous = new Vector3((float)((rng.NextDouble() * 200) - 100), (float)((rng.NextDouble() * 200) - 100), (float)((rng.NextDouble() * 20) - 10));
            var current = new Vector3((float)((rng.NextDouble() * 200) - 100), (float)((rng.NextDouble() * 200) - 100), (float)((rng.NextDouble() * 20) - 10));
            var alpha = rng.NextDouble();
            var world = new World();
            var entity = AddSprite(world, "sprites/b", Fixtures.At(current.X, current.Y, current.Z));
            MakeInterpolated(world, entity, previous);

            SpriteSystems.Gather(world, rig.Assets, (float)alpha, cameras, sprites);

            // The reference blends in double precision from the same single-precision inputs.
            var drawn = sprites.Single().World.Translation;
            Assert.Near(previous.X + ((double)(current.X - previous.X) * alpha), drawn.X, tolerance, $"trial {trial}, alpha {alpha}, seed {seed}.");
            Assert.Near(previous.Y + ((double)(current.Y - previous.Y) * alpha), drawn.Y, tolerance, $"trial {trial}, alpha {alpha}, seed {seed}.");
            Assert.Near(previous.Z + ((double)(current.Z - previous.Z) * alpha), drawn.Z, tolerance, $"trial {trial}, alpha {alpha}, seed {seed}.");
        }
    }

    [Case]
    public static void A_sprite_is_drawn_where_it_is_unless_it_is_interpolated_and_has_a_previous_Transform()
    {
        var rig = Fixtures.OnePage();
        var world = new World();

        // Tagged, but no previous Transform component yet.
        var tagged = AddSprite(world, "sprites/a", Fixtures.At(10, 0, 0), sortLayer: 1);
        world.Add<Interpolated>(tagged);

        // Tagged, with a component that was never captured: the default value has a zero scale.
        var fresh = AddSprite(world, "sprites/a", Fixtures.At(20, 0, 0), sortLayer: 2);
        world.Add<Interpolated>(fresh);
        world.Add(fresh, new PreviousWorldTransform());

        // Has a previous Transform but is not tagged, so Renderers do not blend it.
        var untagged = AddSprite(world, "sprites/a", Fixtures.At(30, 0, 0), sortLayer: 3);
        world.Add(untagged, new PreviousWorldTransform { Position = Vector3.Zero, Rotation = Quaternion.Identity, Scale = Vector3.One });

        var cameras = new List<SpriteCameraInput>();
        var sprites = new List<SpriteCandidate>();
        SpriteSystems.Gather(world, rig.Assets, 0.5f, cameras, sprites);

        var byLayer = sprites.ToDictionary(s => s.SortLayer, s => s.World.Translation.X);
        Assert.Equal(10f, byLayer[1], "no previous component: drawn at the current Transform");
        Assert.Equal(20f, byLayer[2], "no captured value: drawn at the current Transform, with no slide in from the origin");
        Assert.Equal(30f, byLayer[3], "not Interpolated: drawn at the current Transform");
    }

    [Case]
    public static void Sprites_whose_image_is_not_loaded_and_entities_without_a_world_Transform_are_left_out()
    {
        var rig = Fixtures.OnePage();
        var world = new World();
        AddSprite(world, "sprites/a", Fixtures.At(1, 0, 0), sortLayer: 1);
        AddSprite(world, "sprites/not-there", Fixtures.At(2, 0, 0), sortLayer: 2);
        var placeless = world.Create();
        world.Add(placeless, Sprite.Create(SpriteRig.Sprite("sprites/b")));
        var blindCamera = world.Create();
        world.Add(blindCamera, Camera.Orthographic(5));
        var camera = AddCamera(world);
        var cameras = new List<SpriteCameraInput>();
        var sprites = new List<SpriteCandidate>();

        SpriteSystems.Gather(world, rig.Assets, 0f, cameras, sprites);

        Assert.SequenceEqual(new[] { 1 }, sprites.Select(s => s.SortLayer), "only the sprite that is loaded and placed is drawn");
        Assert.SequenceEqual(new[] { camera.Value }, cameras.Select(c => c.Entity), "a camera needs a world Transform too");
    }

    [Case]
    public static void Gather_carries_what_the_sprite_and_the_camera_say()
    {
        var rig = Fixtures.OnePage();
        var world = new World();
        var entity = world.Create();
        var sprite = Sprite.Create(SpriteRig.Sprite("sprites/c"));
        sprite.Tint = new Vector4(0.1f, 0.2f, 0.3f, 0.4f);
        sprite.SortLayer = -7;
        sprite.RenderLayer = 5;
        sprite.Flags = SpriteFlags.FlipX | SpriteFlags.FlipY;
        sprite.PixelsPerUnit = 16;
        world.Add(entity, sprite);
        world.Add(entity, Fixtures.At(3, 4, 5));
        var cameraEntity = AddCamera(world, 7);
        var cameras = new List<SpriteCameraInput>();
        var sprites = new List<SpriteCandidate>();

        SpriteSystems.Gather(world, rig.Assets, 0f, cameras, sprites);

        var drawn = sprites.Single();
        Assert.Equal(new Vector4(0.1f, 0.2f, 0.3f, 0.4f), drawn.Tint);
        Assert.Equal(-7, drawn.SortLayer);
        Assert.Equal((byte)5, drawn.RenderLayer);
        Assert.Equal(SpriteFlags.FlipX | SpriteFlags.FlipY, drawn.Flags);
        Assert.Equal(16f, drawn.PixelsPerUnit);
        Assert.Equal(new Vector3(3, 4, 5), drawn.World.Translation);
        var camera = cameras.Single();
        Assert.Equal(cameraEntity.Value, camera.Entity);
        Assert.Equal(7f, camera.Camera.OrthographicSize);
    }

    [Case]
    public static void The_System_is_an_Exclusive_Render_System_that_reads_what_it_draws()
    {
        var rig = Fixtures.OnePage();
        var stage = Stage.Create(rig);

        var systems = SpriteSystems.Create(stage.Renderer, rig.Assets, () => 0, () => stage.Target);

        var system = systems.Single();
        Assert.Equal(SpriteSystems.DrawSystemName, system.Name);
        Assert.Equal(Phase.Render, system.Phase);
        Assert.True(system.IsExclusive, "it records into the Device, which one System at a time may use");
        Assert.True(system.Reads.Contains(Sprite.Descriptor) && system.Reads.Contains(Camera.Descriptor) && system.Reads.Contains(WorldTransform.Descriptor));
        Assert.Equal(0, system.Writes.Count);
    }

    [Case]
    public static void The_System_draws_a_World_end_to_end_at_the_Interpolation_Alpha()
    {
        var rig = Fixtures.OnePage();
        var stage = Stage.Create(rig);
        var world = new World();
        AddCamera(world);
        var moving = AddSprite(world, "sprites/a", Fixtures.At(10, 0, 0));
        MakeInterpolated(world, moving, Vector3.Zero);
        AddSprite(world, "sprites/b", Fixtures.At(-2, 1, 0));
        var system = SpriteSystems.Create(stage.Renderer, rig.Assets, () => 0.5, () => stage.Target).Single();

        system.Run(world, null);
        rig.Device.EndFrame();

        var frame = rig.Backend.LastFrame;
        Assert.Equal(1, frame.Of(Opcode.BeginRenderPass).Count);
        var draw = frame.Of(Opcode.Draw).Single();
        Assert.Equal(2u, draw.U32("instanceCount"));
        var instances = frame.Of(Opcode.WriteBuffer).Single(w => w.Bytes("data").Length == 2 * SpriteInstance.Size).Bytes("data").ToArray();
        var models = MemoryMarshal.Cast<byte, SpriteInstance>(instances).ToArray();
        Assert.SequenceEqual(new[] { -2f, 5f }, models.Select(m => m.Model.Translation.X).OrderBy(x => x), "the moving sprite is half way from 0 to 10");
    }

    [Case]
    public static void With_no_target_or_no_camera_the_System_records_nothing()
    {
        var rig = Fixtures.OnePage();
        var stage = Stage.Create(rig);
        var world = new World();
        AddSprite(world, "sprites/a", Fixtures.At(0, 0, 0));
        var hasTarget = false;
        var system = SpriteSystems.Create(stage.Renderer, rig.Assets, () => 0, () => hasTarget ? stage.Target : null).Single();

        system.Run(world, null);
        rig.Device.EndFrame();
        Assert.Equal(0, Stage.Encoded(rig.Backend.LastFrame).Count, "a minimized window has no target to draw into");

        hasTarget = true;
        system.Run(world, null);
        rig.Device.EndFrame();
        Assert.Equal(0, Stage.Encoded(rig.Backend.LastFrame).Count, "sprites and no camera draw nothing");

        AddCamera(world);
        system.Run(world, null);
        rig.Device.EndFrame();
        Assert.Equal(1, rig.Backend.LastFrame.Of(Opcode.Draw).Count, "with a camera they are drawn");
    }

    [Case]
    public static void Made_over_the_Graphics_Service_the_System_draws_into_its_backbuffer_and_leaves_the_submitting_to_the_Service()
    {
        var rig = Fixtures.OnePage();
        var stage = Stage.Create(rig);
        using var graphics = new GraphicsService(rig.Device, new GraphicsOptions { OffscreenFormat = Rhi.TextureFormat.Rgba8UnormSrgb, ClearColor = null });
        var world = new World();
        AddCamera(world);
        AddSprite(world, "sprites/a", Fixtures.At(0, 0, 0));
        var system = SpriteSystems.Create(stage.Renderer, rig.Assets, () => 0, graphics).Single();

        graphics.BeginRender(new FrameRequest(TimeSpan.Zero, new SurfaceDescription(200, 100, 1f, 1)));
        var backbuffer = graphics.Backbuffer;
        var submittedBefore = rig.Backend.SubmittedEncoderCount;
        system.Run(world, null);

        Assert.Equal(submittedBefore, rig.Backend.SubmittedEncoderCount);
        graphics.EndRender();
        Assert.Equal(submittedBefore + 1, rig.Backend.SubmittedEncoderCount);
        var pass = rig.Backend.LastFrame.Of(Opcode.BeginRenderPass).Single();
        Assert.SequenceEqual([backbuffer.Value], pass.U64Array("colorTextures").ToArray());
        Assert.Equal(1, rig.Backend.LastFrame.Of(Opcode.Draw).Count);
    }

    [Case]
    public static void Made_over_the_Graphics_Service_the_System_draws_nothing_in_a_frame_with_no_backbuffer()
    {
        var rig = Fixtures.OnePage();
        var stage = Stage.Create(rig);
        using var graphics = new GraphicsService(rig.Device, new GraphicsOptions { OffscreenFormat = Rhi.TextureFormat.Rgba8UnormSrgb });
        var world = new World();
        AddCamera(world);
        AddSprite(world, "sprites/a", Fixtures.At(0, 0, 0));
        var system = SpriteSystems.Create(stage.Renderer, rig.Assets, () => 0, graphics).Single();

        graphics.BeginRender(new FrameRequest(TimeSpan.Zero, new SurfaceDescription(0, 0, 1f, 2), LifecycleState.Hidden));
        system.Run(world, null);
        graphics.EndRender();

        Assert.Equal(0, rig.Backend.LastFrame.Of(Opcode.BeginRenderPass).Count);
    }

    [Case]
    public static void A_System_made_over_a_Graphics_Service_of_another_Device_is_refused()
    {
        var rig = Fixtures.OnePage();
        var stage = Stage.Create(rig);
        using var other = new GraphicsService(Rhi.DeviceFactory.Create(new Rhi.Null.NullBackend()));

        Assert.Throws<ArgumentException>(() => SpriteSystems.Create(stage.Renderer, rig.Assets, () => 0, other));
    }

    [Case]
    public static void A_System_made_over_a_Graphics_Service_whose_backbuffer_is_of_another_format_is_refused()
    {
        var rig = Fixtures.OnePage();
        var stage = Stage.Create(rig);

        // The Renderer's pipelines are made for Rgba8UnormSrgb targets; this Service's backbuffer is Rgba8Unorm.
        using var graphics = new GraphicsService(rig.Device, new GraphicsOptions { OffscreenFormat = Rhi.TextureFormat.Rgba8Unorm });

        Assert.Throws<ArgumentException>(() => SpriteSystems.Create(stage.Renderer, rig.Assets, () => 0, graphics));
    }
}
