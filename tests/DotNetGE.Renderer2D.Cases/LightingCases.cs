using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Runtime.InteropServices;
using DotNetGE.Graphics;
using DotNetGE.Graphics.Cases;
using DotNetGE.Rhi.CommandStream;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Renderer2D.Cases;

/// <summary>
/// 2D lighting by value and through the command stream (ADR 0010, ADR 0020): what is packed for the GPU from the lights and hulls of a frame, what the renderer records for a lit frame, and what the Render
/// System gathers from a World. What the lit shader makes of the packed lights is the image Cases' business.
/// </summary>
public static class LightingCases
{
    private static readonly float Tolerance = Renderer2DTolerances.Get("light-cone-cosine");

    private static LightCandidate Point(ulong entity, Vector2 position, float radius, float intensity = 1, bool shadows = true, Vector3? color = null) =>
        new(entity, position, Vector2.Zero, color ?? Vector3.One, intensity, radius, 0, 0, LightKind.Point, shadows);

    private static LightHull Hull(params Vector2[] outline)
    {
        Assert.Equal(LightHullStatus.Built, LightHullBuilder.Build(outline, out var hull));
        return hull!;
    }

    private static (List<LightInstance> Lights, List<HullInstance> Hulls, List<Vector4> Edges) Pack(SpriteLighting lighting)
    {
        var lights = new List<LightInstance> { default };
        var hulls = new List<HullInstance> { default };
        var edges = new List<Vector4> { default };
        lighting.Pack(lights, hulls, edges);
        return (lights, hulls, edges);
    }

    [Case]
    public static void A_point_light_is_packed_with_its_colour_scaled_by_its_intensity_and_its_radius_beside_it()
    {
        var lighting = new SpriteLighting();
        lighting.Lights.Add(Point(7, new Vector2(2, 3), 5, intensity: 2, color: new Vector3(1, 0.5f, 0.25f)));

        var (lights, _, _) = Pack(lighting);

        var light = lights.Single();
        Assert.Equal(new Vector2(2, 3), light.Position);
        Assert.Equal(new Vector2(1, 0), light.Direction, "a light with no direction points along +X");
        Assert.Equal(new Vector4(2, 1, 0.5f, 5), light.ColorRadius);
        Assert.Equal(new Vector4(1, -1, 0, 1), light.Cone, "a point light has a cone that covers everything, is no spot light and casts shadows");
    }

    [Case]
    public static void A_spot_light_is_packed_with_a_unit_direction_and_the_cosines_of_its_cone()
    {
        var lighting = new SpriteLighting();
        lighting.Lights.Add(new LightCandidate(1, new Vector2(-1, 4), new Vector2(3, 4), Vector3.One, 1, 10, MathF.PI / 6, MathF.PI / 3, LightKind.Spot, false));

        var (lights, _, _) = Pack(lighting);

        var light = lights.Single();
        Assert.Near(0.6f, light.Direction.X, Tolerance, "the direction (3, 4) is normalised to (0.6, 0.8)");
        Assert.Near(0.8f, light.Direction.Y, Tolerance);
        Assert.Equal(new Vector4(1, 1, 1, 10), light.ColorRadius);
        Assert.Near(0.8660254f, light.Cone.X, Tolerance, "cos 30 degrees");
        Assert.Near(0.5f, light.Cone.Y, Tolerance, "cos 60 degrees");
        Assert.Equal(1f, light.Cone.Z, "a spot light");
        Assert.Equal(0f, light.Cone.W, "a light that casts no shadows");
    }

    [Case]
    public static void A_cone_whose_inner_angle_reaches_the_outer_one_keeps_a_sliver_between_the_two()
    {
        var lighting = new SpriteLighting();
        lighting.Lights.Add(new LightCandidate(1, Vector2.Zero, Vector2.UnitX, Vector3.One, 1, 4, MathF.PI / 4, MathF.PI / 4, LightKind.Spot, false));
        lighting.Lights.Add(new LightCandidate(2, Vector2.Zero, Vector2.UnitX, Vector3.One, 1, 4, MathF.PI / 2, MathF.PI / 6, LightKind.Spot, false));

        var (lights, _, _) = Pack(lighting);

        // The shader divides by the difference of the two cosines, so it may never be zero: at least a ten-thousandth, and no more than that when the angles are equal.
        Assert.Near(1e-4f, lights[0].Cone.X - lights[0].Cone.Y, Tolerance, "equal angles");
        Assert.Near(0.8660254f, lights[1].Cone.Y, Tolerance, "the outer angle is kept");
        Assert.Near(1e-4f, lights[1].Cone.X - lights[1].Cone.Y, Tolerance, "an inner angle past the outer one is brought back to it");
    }

    [Case]
    public static void A_light_that_could_light_nothing_is_left_out_and_the_others_keep_their_order()
    {
        var lighting = new SpriteLighting();
        lighting.Lights.Add(Point(1, new Vector2(1, 0), 0));
        lighting.Lights.Add(Point(2, new Vector2(2, 0), 3));
        lighting.Lights.Add(Point(3, new Vector2(3, 0), float.NaN));
        lighting.Lights.Add(Point(4, new Vector2(4, 0), 3, intensity: 0));
        lighting.Lights.Add(Point(5, new Vector2(5, 0), 3, intensity: -1));
        lighting.Lights.Add(Point(6, new Vector2(float.NaN, 0), 3));
        lighting.Lights.Add(Point(7, new Vector2(7, 0), 3, color: new Vector3(float.PositiveInfinity, 0, 0)));
        lighting.Lights.Add(Point(8, new Vector2(8, 0), -2));
        lighting.Lights.Add(Point(9, new Vector2(9, 0), 1));

        var (lights, _, _) = Pack(lighting);

        Assert.SequenceEqual(new float[] { 2, 9 }, lights.Select(l => l.Position.X));
    }

    [Case]
    public static void Hulls_are_packed_as_ranges_of_one_list_of_edges()
    {
        var lighting = new SpriteLighting();
        lighting.Hulls.Add(Hull(new Vector2(0, 0), new Vector2(2, 0), new Vector2(2, 2), new Vector2(0, 2)));
        lighting.Hulls.Add(Hull(new Vector2(10, 0), new Vector2(13, 0), new Vector2(10, 3)));

        var (_, hulls, edges) = Pack(lighting);

        Assert.Equal(2, hulls.Count);
        Assert.Equal(0u, hulls[0].FirstEdge);
        Assert.Equal(4u, hulls[0].EdgeCount);
        Assert.Equal(4u, hulls[1].FirstEdge);
        Assert.Equal(3u, hulls[1].EdgeCount);
        Assert.Equal(7, edges.Count);
        // Every edge is its two corners, start then end; where each hull starts is the builder's choice, so the edges are compared as sets.
        static string Key(Vector4 e) => $"{e.X},{e.Y}>{e.Z},{e.W}";
        Assert.SequenceEqual(new[] { "0,0>2,0", "0,2>0,0", "2,0>2,2", "2,2>0,2" }, edges.Take(4).Select(Key).OrderBy(k => k, StringComparer.Ordinal));
        Assert.SequenceEqual(new[] { "10,0>13,0", "10,3>10,0", "13,0>10,3" }, edges.Skip(4).Select(Key).OrderBy(k => k, StringComparer.Ordinal));
    }

    [Case]
    public static void Packing_replaces_what_the_lists_held()
    {
        var lighting = new SpriteLighting();

        var (lights, hulls, edges) = Pack(lighting);

        Assert.Equal(0, lights.Count);
        Assert.Equal(0, hulls.Count);
        Assert.Equal(0, edges.Count);
    }

    [Case]
    public static void Clearing_the_lighting_takes_away_the_ambient_colour_the_lights_and_the_hulls()
    {
        var lighting = new SpriteLighting { Ambient = new Vector3(0.1f, 0.2f, 0.3f) };
        lighting.Lights.Add(Point(1, Vector2.Zero, 1));
        lighting.Hulls.Add(Hull(new Vector2(0, 0), new Vector2(1, 0), new Vector2(0, 1)));

        lighting.Clear();

        Assert.Equal(Vector3.Zero, lighting.Ambient);
        Assert.Equal(0, lighting.Lights.Count);
        Assert.Equal(0, lighting.Hulls.Count);
    }

    [Case]
    public static void A_lit_frame_uses_the_lit_pipeline_and_writes_the_ambient_colour_and_the_counts_with_the_camera()
    {
        var stage = Stage.Create(Fixtures.OnePage());
        var a = stage.Rig.Get("sprites/a");
        var camera = new[] { new SpriteCameraInput(Camera.Orthographic(5), Fixtures.Identity, 1) };
        // Two sprites, so that their 224 bytes of instances are not mistaken for the camera's 112.
        var sprites = new[] { Fixtures.Candidate(a, 1, 0, 0, 0, 1), Fixtures.Candidate(a, 2, 1, 0, 0, 2) };
        var lighting = new SpriteLighting { Ambient = new Vector3(0.25f, 0.5f, 0.75f) };
        lighting.Lights.Add(Point(1, new Vector2(1, 1), 4));
        lighting.Lights.Add(Point(2, new Vector2(2, 2), 4));
        lighting.Lights.Add(Point(3, new Vector2(3, 3), 4));
        lighting.Hulls.Add(Hull(new Vector2(0, 0), new Vector2(1, 0), new Vector2(0, 1)));
        lighting.Hulls.Add(Hull(new Vector2(5, 0), new Vector2(6, 0), new Vector2(5, 1)));

        var (unlit, _) = stage.Draw(camera, sprites, []);
        var (lit, stats) = stage.Draw(camera, sprites, [], lighting);

        Assert.Equal(new SpriteRenderStats(Passes: 1, Batches: 1, Sprites: 2), stats);
        var unlitPipeline = unlit.Of(Opcode.SetPipeline).Single().U64("pipeline");
        var litPipeline = lit.Of(Opcode.SetPipeline).Single().U64("pipeline");
        Assert.NotEqual(unlitPipeline, litPipeline);
        var writes = lit.Of(Opcode.WriteBuffer);
        var cameraBytes = writes.Single(w => w.Bytes("data").Length == 112).Bytes("data").ToArray();
        Assert.SequenceEqual(new[] { 0.25f, 0.5f, 0.75f, 0f }, MemoryMarshal.Cast<byte, float>(cameraBytes.AsSpan(80, 16)).ToArray(), "the ambient colour follows the viewport");
        Assert.SequenceEqual(new uint[] { 3, 2, 0, 0 }, MemoryMarshal.Cast<byte, uint>(cameraBytes.AsSpan(96, 16)).ToArray(), "three lights and two hulls");
        Assert.Equal(1, writes.Count(w => w.Bytes("data").Length == 3 * LightInstance.Size), "the lights are written once");
        Assert.Equal(1, writes.Count(w => w.Bytes("data").Length == 2 * HullInstance.Size), "and the hulls");
        Assert.Equal(1, writes.Count(w => w.Bytes("data").Length == 6 * 16), "and the six edges");
        Assert.Equal(0, unlit.Of(Opcode.WriteBuffer).Count(w => w.Bytes("data").Length == 112), "an unlit frame writes the short camera only");
    }

    [Case]
    public static void A_lit_frame_binds_the_frame_group_with_the_lights_hulls_and_edges_and_makes_it_once()
    {
        var stage = Stage.Create(Fixtures.OnePage());
        var a = stage.Rig.Get("sprites/a");
        var camera = new[] { new SpriteCameraInput(Camera.Orthographic(5), Fixtures.Identity, 1) };
        var sprites = new[] { Fixtures.Candidate(a, 1, 0, 0, 0, 1) };
        var lighting = new SpriteLighting();
        lighting.Lights.Add(Point(1, new Vector2(1, 1), 4));

        var (first, _) = stage.Draw(camera, sprites, [], lighting);
        var (second, _) = stage.Draw(camera, sprites, [], lighting);

        Assert.Equal(3, first.Of(Opcode.CreateBuffer).Count(c => c.Utf8("label").StartsWith("sprite ", StringComparison.Ordinal) && c.Utf8("label") != "sprite cameras" && c.Utf8("label") != "sprite instances"),
            "a buffer each for the lights, the hulls and the edges, which are never empty");
        Assert.Equal(3, first.Of(Opcode.CreateBindGroup).Count, "the page's group, the unlit frame's group and the lit frame's group");
        Assert.Equal(0, second.Of(Opcode.CreateBindGroup).Count, "nothing is made again");
        Assert.Equal(0, second.Of(Opcode.CreateBuffer).Count, "nor any buffer");
        Assert.SequenceEqual(first.Of(Opcode.SetBindGroup).Select(c => c.U64("group")), second.Of(Opcode.SetBindGroup).Select(c => c.U64("group")), "the same groups are bound");
    }

    [Case]
    public static void A_renderer_made_without_a_lit_shader_refuses_a_lit_frame_and_says_so()
    {
        var rig = Fixtures.OnePage();
        var renderer = new SpriteRenderer(rig.Device, SpriteShader.Module(), DotNetGE.Rhi.TextureFormat.Rgba8UnormSrgb);
        var texture = rig.Device.CreateTexture(new DotNetGE.Rhi.TextureDescriptor(8, 8, DotNetGE.Rhi.TextureFormat.Rgba8UnormSrgb, DotNetGE.Rhi.TextureUsage.RenderAttachment));
        var encoder = rig.Device.CreateCommandEncoder("test");

        Assert.False(renderer.CanLight, "no lit shader was given");
        var failure = Assert.Throws<InvalidOperationException>(() => renderer.Record(encoder, new SpriteRenderTarget(texture, 8, 8), [], [], [], new SpriteLighting()));
        Assert.True(failure.Message.Contains("lit shader"), failure.Message);
    }

    [Case]
    public static void A_light_a_shadow_caster_and_an_ambient_light_are_gathered_from_a_World_in_world_space()
    {
        var rig = Fixtures.OnePage();
        var world = new DotNetGE.Ecs.World();
        var light = world.Create();
        var spot = Light2D.Spot(6, 0.25f, 0.5f);
        spot.Color = new Vector3(1, 0.5f, 0);
        spot.Intensity = 3;
        spot.CastsShadows = false;
        world.Add(light, spot);
        // Turned a quarter turn about Z and moved to (2, 5): the local +X axis points along world +Y.
        world.Add(light, new DotNetGE.Transforms.WorldTransform { Matrix = Matrix4x4.CreateRotationZ(MathF.PI / 2) * Matrix4x4.CreateTranslation(2, 5, 0) });
        var wall = world.Create();
        world.Add(wall, ShadowCaster2D.Box(4, 2));
        world.Add(wall, Fixtures.At(10, 20, 0));
        var dim = world.Create();
        world.Add(dim, new AmbientLight2D { Color = new Vector3(0.1f, 0.2f, 0.3f) });
        var other = world.Create();
        world.Add(other, new AmbientLight2D { Color = new Vector3(0.1f, 0.1f, 0.1f) });
        var lighting = new SpriteLighting();

        var any = SpriteSystems.GatherLighting(world, 0.5f, [], lighting);

        Assert.True(any, "the World has lights");
        Assert.Near(0.2f, lighting.Ambient.X, Tolerance, "ambient lights add up");
        Assert.Near(0.3f, lighting.Ambient.Y, Tolerance);
        Assert.Near(0.4f, lighting.Ambient.Z, Tolerance);
        var gathered = lighting.Lights.Single();
        Assert.Equal(light.Value, gathered.Entity);
        Assert.Equal(LightKind.Spot, gathered.Kind);
        Assert.Equal(new Vector2(2, 5), gathered.Position);
        Assert.Near(0f, gathered.Direction.X, Tolerance, "a quarter turn takes +X to +Y");
        Assert.Near(1f, gathered.Direction.Y, Tolerance);
        Assert.Equal(new Vector3(1, 0.5f, 0), gathered.Color);
        Assert.Equal(3f, gathered.Intensity);
        Assert.Equal(6f, gathered.Radius);
        Assert.Equal(0.25f, gathered.InnerAngle);
        Assert.Equal(0.5f, gathered.OuterAngle);
        Assert.False(gathered.CastsShadows, "shadows are off");
        var hull = lighting.Hulls.Single();
        Assert.Equal(new Vector2(8, 19), hull.Min, "a box 4 by 2 centred on (10, 20)");
        Assert.Equal(new Vector2(12, 21), hull.Max);
        Assert.Equal(8f, hull.Area);
    }

    [Case]
    public static void A_World_with_no_light_and_no_ambient_light_is_not_lit()
    {
        var world = new DotNetGE.Ecs.World();
        var wall = world.Create();
        world.Add(wall, ShadowCaster2D.Box(4, 2));
        world.Add(wall, Fixtures.At(0, 0, 0));
        var unplaced = world.Create();
        world.Add(unplaced, Light2D.Point(3));
        var lighting = new SpriteLighting { Ambient = Vector3.One };

        var any = SpriteSystems.GatherLighting(world, 0, [], lighting);

        Assert.False(any, "a shadow caster alone, and a light that has no place, light nothing");
        Assert.Equal(Vector3.Zero, lighting.Ambient, "and what the lighting held before is gone");
        Assert.Equal(0, lighting.Lights.Count);
    }

    [Case]
    public static void The_occluders_of_a_tilemap_become_hulls_placed_by_the_maps_Transform_and_scale()
    {
        // A 4 by 1 map of 16 pixel tiles whose occluder is the rectangle from pixel (16, 0) to (48, 16) of the map; the pixels run down from the map's top-left corner.
        var layer = TilemapRig.Layer("l", 4, 1, [1, 1, 1, 1]);
        var json = TilemapRig.MapJson("orthogonal", 4, 1, 16, 16, TilemapRig.TilesTileset(), layer + "," + OccluderLayer());
        var rig = TilemapRig.Load(json, TilemapRig.Files());
        var maps = new List<TilemapCandidate> { new(1, Matrix4x4.CreateTranslation(100, 50, 0), rig.Map, Vector4.One, 0, 0, 16) };
        var lighting = new SpriteLighting();

        SpriteSystems.GatherLighting(new DotNetGE.Ecs.World(), 0, maps, lighting);

        var hull = lighting.Hulls.Single();
        // At 16 pixels to a unit the rectangle is 2 by 1 units; its top-left corner is 1 unit right of the map's top-left, which is at (100, 50), and the map hangs down.
        Assert.Equal(new Vector2(101, 49), hull.Min);
        Assert.Equal(new Vector2(103, 50), hull.Max);
    }

    [Case]
    public static void The_System_draws_lit_once_the_World_has_a_light_and_unlit_before()
    {
        var rig = TilemapRig.Load(TilemapRig.MapJson("orthogonal", 4, 1, 16, 16, TilemapRig.TilesTileset(), TilemapRig.Layer("l", 4, 1, [1, 1, 1, 1])), TilemapRig.Files());
        var stage = Stage.Create(rig);
        var world = new DotNetGE.Ecs.World();
        var camera = world.Create();
        world.Add(camera, Camera.Orthographic(5));
        world.Add(camera, Fixtures.Identity);
        var map = world.Create();
        world.Add(map, Tilemap.Create(TilemapRig.Ref));
        world.Add(map, Fixtures.Identity);
        var system = SpriteSystems.Create(stage.Renderer, rig.Assets, () => 0, () => stage.Target).Single();
        Assert.True(system.Reads.Contains(Light2D.Descriptor) && system.Reads.Contains(ShadowCaster2D.Descriptor) && system.Reads.Contains(AmbientLight2D.Descriptor), "the System reads what lights");

        system.Run(world, null);
        rig.Device.EndFrame();
        var dark = rig.Backend.LastFrame;
        var dim = world.Create();
        world.Add(dim, new AmbientLight2D { Color = new Vector3(0.5f, 0.5f, 0.5f) });
        system.Run(world, null);
        rig.Device.EndFrame();
        var lit = rig.Backend.LastFrame;

        Assert.NotEqual(dark.Of(Opcode.SetPipeline).Single().U64("pipeline"), lit.Of(Opcode.SetPipeline).Single().U64("pipeline"));
        var camera112 = lit.Of(Opcode.WriteBuffer).Single(w => w.Bytes("data").Length == 112).Bytes("data").ToArray();
        Assert.SequenceEqual(new[] { 0.5f, 0.5f, 0.5f }, MemoryMarshal.Cast<byte, float>(camera112.AsSpan(80, 12)).ToArray(), "the ambient colour is what the World's ambient light says");
    }

    private static string OccluderLayer() =>
        "{ \"type\": \"objectgroup\", \"name\": \"walls\", \"objects\": [ { \"id\": 1, \"class\": \"occluder\", \"x\": 16, \"y\": 0, \"width\": 32, \"height\": 16 } ] }";
}
