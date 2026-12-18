using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using DotNetGE.Assets;
using DotNetGE.Ecs;
using DotNetGE.Graphics;
using DotNetGE.Graphics.Cases;
using DotNetGE.Hosting;
using DotNetGE.Rhi.CommandStream;
using DotNetGE.Systems;
using DotNetGE.Testing.Cases;
using DotNetGE.Transforms;

namespace DotNetGE.Renderer3D.Cases;

/// <summary>The 3D Renderer as a Render System (ADR 0010): what it takes out of a World, how it places Interpolated meshes and lights, and that it draws a World end to end.</summary>
public static class MeshSystemCases
{
    private static Entity AddMesh(World world, BakedModels models, string mesh, WorldTransform at)
    {
        var entity = world.Create();
        world.Add(entity, MeshInstance.Create(models.Mesh(mesh)));
        world.Add(entity, at);
        return entity;
    }

    private static Entity AddCamera(World world)
    {
        var entity = world.Create();
        world.Add(entity, Fixtures.Looking());
        world.Add(entity, Fixtures.Identity);
        return entity;
    }

    private static (List<MeshCameraInput> Cameras, List<MeshCandidate> Meshes, List<MeshLight> Lights) Lists() => ([], [], []);

    [Case]
    public static void Gather_carries_what_the_mesh_instance_and_the_camera_say()
    {
        var models = Fixtures.Scene();
        var world = new World();
        var entity = world.Create();
        var instance = MeshInstance.Create(models.Mesh("Pair"));
        instance.MaterialOverride = models.Material("Glass");
        instance.RenderLayer = 5;
        instance.Flags = MeshInstanceFlags.NoCastShadows | MeshInstanceFlags.NoReceiveShadows;
        world.Add(entity, instance);
        world.Add(entity, Fixtures.At(3, 4, 5));
        var cameraEntity = AddCamera(world);
        var (cameras, meshes, lights) = Lists();

        MeshSystems.Gather(world, models.Assets, 0f, cameras, meshes, lights);

        var drawn = meshes.Single();
        Assert.Equal(entity.Value, drawn.Entity);
        Assert.Equal(new Vector3(3, 4, 5), drawn.World.Translation);
        Assert.True(ReferenceEquals(models.GetMesh("Pair"), drawn.Mesh), "the loaded mesh");
        Assert.True(ReferenceEquals(models.GetMaterial("Glass"), drawn.MaterialOverride), "the loaded override");
        Assert.Equal((byte)5, drawn.RenderLayer);
        Assert.Equal(MeshInstanceFlags.NoCastShadows | MeshInstanceFlags.NoReceiveShadows, drawn.Flags);
        Assert.Equal(cameraEntity.Value, cameras.Single().Entity);
        Assert.Equal(0, lights.Count);
    }

    [Case]
    public static void Meshes_that_are_not_loaded_and_entities_without_a_world_Transform_are_left_out()
    {
        var models = Fixtures.Scene();
        var world = new World();
        AddMesh(world, models, "Copper", Fixtures.At(1, 0, 0));
        var unloaded = world.Create();
        world.Add(unloaded, MeshInstance.Create(new AssetRef<MeshAsset>(AssetId.FromPath("models/scene.gltf", "meshes/Nothing"))));
        world.Add(unloaded, Fixtures.At(2, 0, 0));
        var unloadedOverride = world.Create();
        var withOverride = MeshInstance.Create(models.Mesh("Steel"));
        withOverride.MaterialOverride = new AssetRef<MaterialAsset>(AssetId.FromPath("models/scene.gltf", "materials/Nothing"));
        world.Add(unloadedOverride, withOverride);
        world.Add(unloadedOverride, Fixtures.At(3, 0, 0));
        var placeless = world.Create();
        world.Add(placeless, MeshInstance.Create(models.Mesh("Glass")));
        var blindCamera = world.Create();
        world.Add(blindCamera, Fixtures.Looking());
        var (cameras, meshes, lights) = Lists();

        MeshSystems.Gather(world, models.Assets, 0f, cameras, meshes, lights);

        Assert.SequenceEqual(new[] { 1f }, meshes.Select(m => m.World.Translation.X), "only the mesh that is loaded, has its material and is placed is drawn");
        Assert.Equal(0, cameras.Count, "a camera needs a world Transform too");
    }

    [Case]
    public static void An_interpolated_mesh_is_drawn_between_its_last_two_Fixed_Update_positions()
    {
        var models = Fixtures.Scene();
        var world = new World();
        var moving = AddMesh(world, models, "Copper", Fixtures.At(10, 0, 0));
        world.Add<Interpolated>(moving);
        world.Add(moving, new PreviousWorldTransform { Position = Vector3.Zero, Rotation = Quaternion.Identity, Scale = Vector3.One });
        var fresh = AddMesh(world, models, "Steel", Fixtures.At(20, 0, 0));
        world.Add<Interpolated>(fresh);
        world.Add(fresh, new PreviousWorldTransform());
        var (cameras, meshes, lights) = Lists();

        MeshSystems.Gather(world, models.Assets, 0.25f, cameras, meshes, lights);

        var byEntity = meshes.ToDictionary(m => m.Entity, m => m.World.Translation.X);
        Assert.Near(2.5, byEntity[moving.Value], Renderer3DTolerances.Get("interpolated-position"), "a quarter of the way from 0 to 10");
        Assert.Equal(20f, byEntity[fresh.Value], "no captured previous Transform: drawn where it is, with no slide in from the origin");
    }

    [Case]
    public static void A_directional_light_shines_along_its_entitys_minus_Z_and_point_and_ambient_lights_carry_colour_times_intensity()
    {
        var models = Fixtures.Scene();
        var tolerance = Renderer3DTolerances.Get("direction");
        var world = new World();
        var sun = world.Create();
        var directional = DirectionalLight.Create();
        directional.Color = new Vector3(1, 0.5f, 0.25f);
        directional.Intensity = 2;
        directional.CastsShadows = false;
        world.Add(sun, directional);
        world.Add(sun, new WorldTransform { Matrix = Matrix4x4.CreateFromAxisAngle(Vector3.UnitY, -MathF.PI / 2) });
        var lamp = world.Create();
        var point = PointLight.Create(7);
        point.Color = new Vector3(0, 1, 0);
        point.Intensity = 3;
        world.Add(lamp, point);
        world.Add(lamp, Fixtures.At(1, 2, 3));
        var sky = world.Create();
        var ambient = AmbientLight.Create(0.5f);
        ambient.Color = new Vector3(0.5f, 1, 1);
        world.Add(sky, ambient);
        world.Add(sky, Fixtures.Identity);
        var (cameras, meshes, lights) = Lists();

        MeshSystems.Gather(world, models.Assets, 0f, cameras, meshes, lights);

        Assert.Equal(3, lights.Count);
        var sunLight = lights.Single(l => l.Kind == MeshLightKind.Directional);
        // A quarter turn about +Y takes +Z to +X, so the turn of minus a quarter takes -Z, the way the light shines, to +X.
        Assert.Near(1, sunLight.Direction.X, tolerance, "along +X");
        Assert.Near(0, sunLight.Direction.Y, tolerance);
        Assert.Near(0, sunLight.Direction.Z, tolerance);
        Assert.Equal(new Vector3(2, 1, 0.5f), sunLight.Color);
        Assert.Equal(false, sunLight.CastsShadows);
        var pointLight = lights.Single(l => l.Kind == MeshLightKind.Point);
        Assert.Equal(new Vector3(1, 2, 3), pointLight.Position);
        Assert.Equal(new Vector3(0, 3, 0), pointLight.Color);
        Assert.Equal(7f, pointLight.Range);
        var ambientLight = lights.Single(l => l.Kind == MeshLightKind.Ambient);
        Assert.Equal(new Vector3(0.25f, 0.5f, 0.5f), ambientLight.Color);
    }

    [Case]
    public static void The_System_is_an_Exclusive_Render_System_that_reads_what_it_draws()
    {
        var stage = Stage.Create(Fixtures.Scene());

        var systems = MeshSystems.Create(stage.Renderer, stage.Models.Assets, () => 0, () => stage.Target);

        var system = systems.Single();
        Assert.Equal(MeshSystems.DrawSystemName, system.Name);
        Assert.Equal(Phase.Render, system.Phase);
        Assert.True(system.IsExclusive, "it records into the Device, which one System at a time may use");
        Assert.True(
            system.Reads.Contains(MeshInstance.Descriptor) && system.Reads.Contains(Camera.Descriptor) && system.Reads.Contains(WorldTransform.Descriptor) && system.Reads.Contains(DirectionalLight.Descriptor),
            "it reads the meshes, the cameras, the lights and the Transforms");
        Assert.Equal(0, system.Writes.Count);
    }

    [Case]
    public static void The_System_draws_a_World_end_to_end_at_the_Interpolation_Alpha_with_the_lights_of_the_World()
    {
        var stage = Stage.Create(Fixtures.Scene());
        var world = new World();
        AddCamera(world);
        var moving = AddMesh(world, stage.Models, "Copper", Fixtures.At(-0.5f, -0.5f, -10));
        world.Add<Interpolated>(moving);
        world.Add(moving, new PreviousWorldTransform { Position = new Vector3(-0.5f, -0.5f, 0), Rotation = Quaternion.Identity, Scale = Vector3.One });
        AddMesh(world, stage.Models, "Steel", Fixtures.At(-0.5f, -0.5f, -6));
        var sun = world.Create();
        world.Add(sun, DirectionalLight.Create());
        world.Add(sun, new WorldTransform { Matrix = Matrix4x4.CreateFromAxisAngle(Vector3.UnitX, -MathF.PI / 4) });
        var system = MeshSystems.Create(stage.Renderer, stage.Models.Assets, () => 0.5, () => stage.Target).Single();

        system.Run(world, null);
        stage.Device.EndFrame();

        var frame = stage.Models.Backend!.LastFrame;
        Assert.Equal(3, frame.Of(Opcode.BeginRenderPass).Count, "the sun casts shadows: a shadow pass, the camera's pass and its resolve");
        Assert.Equal(4, frame.Of(Opcode.DrawIndexed).Count, "two meshes, in each pass");
        var objects = frame.Of(Opcode.WriteBuffer).Single(w => w.Bytes("data").Length == 2 * 144).Bytes("data").ToArray();
        var translations = System.Runtime.InteropServices.MemoryMarshal.Cast<byte, float>(objects).ToArray();
        // The order the World hands its entities over in is the World's business (one archetype after the other), so the two are compared as a set.
        Assert.SequenceEqual(new[] { -6f, -5f }, new[] { translations[14], translations[36 + 14] }.OrderBy(z => z), "the moving mesh is half way from 0 to -10, the still one stays at -6");
    }

    [Case]
    public static void With_no_target_or_no_camera_the_System_records_nothing()
    {
        var stage = Stage.Create(Fixtures.Scene());
        var world = new World();
        AddMesh(world, stage.Models, "Copper", Fixtures.At(-0.5f, -0.5f, -5));
        var hasTarget = false;
        var system = MeshSystems.Create(stage.Renderer, stage.Models.Assets, () => 0, () => hasTarget ? stage.Target : null).Single();

        system.Run(world, null);
        stage.Device.EndFrame();
        Assert.Equal(0, Stage.Encoded(stage.Models.Backend!.LastFrame).Count, "a minimized window has no target to draw into");

        hasTarget = true;
        system.Run(world, null);
        stage.Device.EndFrame();
        Assert.Equal(0, Stage.Encoded(stage.Models.Backend!.LastFrame).Count, "meshes and no camera draw nothing");

        AddCamera(world);
        system.Run(world, null);
        stage.Device.EndFrame();
        Assert.Equal(1, stage.Models.Backend!.LastFrame.Of(Opcode.DrawIndexed).Count, "with a camera they are drawn");
    }

    [Case]
    public static void Made_over_the_Graphics_Service_the_System_draws_into_its_backbuffer_and_leaves_the_submitting_to_the_Service()
    {
        var stage = Stage.Create(Fixtures.Scene());
        var backend = stage.Models.Backend!;
        using var graphics = new GraphicsService(stage.Device, new GraphicsOptions { OffscreenFormat = Rhi.TextureFormat.Rgba8UnormSrgb, ClearColor = null });
        var world = new World();
        AddCamera(world);
        AddMesh(world, stage.Models, "Copper", Fixtures.At(-0.5f, -0.5f, -5));
        var system = MeshSystems.Create(stage.Renderer, stage.Models.Assets, () => 0, graphics).Single();

        graphics.BeginRender(new FrameRequest(TimeSpan.Zero, new SurfaceDescription(200, 100, 1f, 1)));
        var backbuffer = graphics.Backbuffer;
        var submittedBefore = backend.SubmittedEncoderCount;
        system.Run(world, null);

        Assert.Equal(submittedBefore, backend.SubmittedEncoderCount);
        graphics.EndRender();
        Assert.Equal(submittedBefore + 1, backend.SubmittedEncoderCount);
        var passes = backend.LastFrame.Of(Opcode.BeginRenderPass);
        Assert.Equal(2, passes.Count, "the meshes and the resolve");
        Assert.SequenceEqual([backbuffer.Value], passes[1].U64Array("colorTextures").ToArray(), "the resolve draws into the backbuffer");
        Assert.Equal(1, backend.LastFrame.Of(Opcode.DrawIndexed).Count);
    }

    [Case]
    public static void Made_over_the_Graphics_Service_the_System_draws_nothing_in_a_frame_with_no_backbuffer()
    {
        var stage = Stage.Create(Fixtures.Scene());
        using var graphics = new GraphicsService(stage.Device, new GraphicsOptions { OffscreenFormat = Rhi.TextureFormat.Rgba8UnormSrgb });
        var world = new World();
        AddCamera(world);
        AddMesh(world, stage.Models, "Copper", Fixtures.At(-0.5f, -0.5f, -5));
        var system = MeshSystems.Create(stage.Renderer, stage.Models.Assets, () => 0, graphics).Single();

        graphics.BeginRender(new FrameRequest(TimeSpan.Zero, new SurfaceDescription(0, 0, 1f, 2), LifecycleState.Hidden));
        system.Run(world, null);
        graphics.EndRender();

        Assert.Equal(0, stage.Models.Backend!.LastFrame.Of(Opcode.BeginRenderPass).Count);
    }

    [Case]
    public static void A_System_made_over_a_Graphics_Service_whose_backbuffer_is_of_another_format_is_refused()
    {
        var stage = Stage.Create(Fixtures.Scene());
        using var graphics = new GraphicsService(stage.Device, new GraphicsOptions { OffscreenFormat = Rhi.TextureFormat.Rgba8Unorm });

        Assert.Throws<ArgumentException>(() => MeshSystems.Create(stage.Renderer, stage.Models.Assets, () => 0, graphics));
    }
}
