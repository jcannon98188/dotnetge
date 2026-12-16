using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Runtime.InteropServices;
using DotNetGE.Assets;
using DotNetGE.Ecs;
using DotNetGE.Graphics;
using DotNetGE.Graphics.Cases;
using DotNetGE.Rhi.CommandStream;
using DotNetGE.Systems;
using DotNetGE.Testing.Cases;
using DotNetGE.Transforms;

namespace DotNetGE.Renderer2D.Cases;

/// <summary>The 2D Renderer's System with tilemaps (ADR 0010, ADR 0023): what it takes out of a World and that a World with a Tilemap is drawn end to end.</summary>
public static class TilemapSystemCases
{
    private static TilemapRig Rig(string layer, string? tilesets = null) =>
        TilemapRig.Load(TilemapRig.MapJson("orthogonal", 4, 1, 16, 16, tilesets ?? TilemapRig.TilesTileset(), layer), TilemapRig.Files());

    private static Entity AddMap(World world, WorldTransform at, int sortLayer = 0)
    {
        var entity = world.Create();
        var map = Tilemap.Create(TilemapRig.Ref);
        map.SortLayer = sortLayer;
        map.PixelsPerUnit = 16;
        world.Add(entity, map);
        world.Add(entity, at);
        return entity;
    }

    [Case]
    public static void A_Tilemap_with_a_Transform_and_a_loaded_asset_is_gathered_with_its_settings()
    {
        var rig = Rig(TilemapRig.Layer("l", 4, 1, [1, 1, 1, 1]));
        var world = new World();
        var entity = world.Create();
        world.Add(entity, new Tilemap { Map = TilemapRig.Ref, Tint = new Vector4(0.5f, 1, 1, 1), SortLayer = 3, RenderLayer = 4, PixelsPerUnit = 8 });
        world.Add(entity, Fixtures.At(3, 4, 0));
        var cameras = new List<SpriteCameraInput>();
        var sprites = new List<SpriteCandidate>();
        var maps = new List<TilemapCandidate>();

        SpriteSystems.Gather(world, rig.Assets, 0.5f, cameras, sprites, maps);

        var candidate = maps.Single();
        Assert.Equal(entity.Value, candidate.Entity);
        Assert.True(ReferenceEquals(rig.Map, candidate.Map), "the loaded map");
        Assert.Equal(new Vector3(3, 4, 0), candidate.World.Translation);
        Assert.Equal(new Vector4(0.5f, 1, 1, 1), candidate.Tint);
        Assert.Equal(3, candidate.SortLayer);
        Assert.Equal((byte)4, candidate.RenderLayer);
        Assert.Equal(8f, candidate.PixelsPerUnit);
        Assert.Equal(0, sprites.Count);
    }

    [Case]
    public static void A_Tilemap_without_a_Transform_or_whose_asset_is_not_loaded_is_not_gathered()
    {
        var rig = Rig(TilemapRig.Layer("l", 4, 1, [1, 1, 1, 1]));
        var world = new World();
        var placeless = world.Create();
        world.Add(placeless, Tilemap.Create(TilemapRig.Ref));
        var missing = world.Create();
        world.Add(missing, Tilemap.Create(new AssetRef<TilemapAsset>(AssetId.FromPath("nowhere.tmj"))));
        world.Add(missing, Fixtures.Identity);
        var maps = new List<TilemapCandidate>();

        SpriteSystems.Gather(world, rig.Assets, 0.5f, [], [], maps);

        Assert.Equal(0, maps.Count);
    }

    [Case]
    public static void An_interpolated_Tilemap_is_drawn_between_its_last_two_Fixed_Update_positions()
    {
        var rig = Rig(TilemapRig.Layer("l", 4, 1, [1, 1, 1, 1]));
        var world = new World();
        var entity = AddMap(world, Fixtures.At(10, 0, 0));
        world.Add<Interpolated>(entity);
        world.Add(entity, new PreviousWorldTransform { Position = Vector3.Zero, Rotation = Quaternion.Identity, Scale = Vector3.One });
        var maps = new List<TilemapCandidate>();

        SpriteSystems.Gather(world, rig.Assets, 0.25f, [], [], maps);

        Assert.Equal(2.5f, maps.Single().World.Translation.X, "a quarter of the way from 0 to 10");
    }

    [Case]
    public static void The_System_reads_Tilemaps()
    {
        var rig = Rig(TilemapRig.Layer("l", 4, 1, [1, 1, 1, 1]));
        var stage = Stage.Create(rig);

        var system = SpriteSystems.Create(stage.Renderer, rig.Assets, () => 0, () => stage.Target).Single();

        Assert.True(system.Reads.Contains(Tilemap.Descriptor), "the System reads what it draws");
        Assert.Equal(0, system.Writes.Count);
    }

    [Case]
    public static void The_System_draws_a_World_with_a_Tilemap_in_one_pass_binding_each_tileset_once_per_run()
    {
        // Four cells that alternate between the two tilesets, so each is its own run: the second tileset's first tile is gid 7.
        var tilesets = TilemapRig.TilesTileset() + "," + TilemapRig.MoreTileset(7);
        var rig = Rig(TilemapRig.Layer("l", 4, 1, [1, 7, 2, 8]), tilesets);
        var stage = Stage.Create(rig);
        var world = new World();
        var camera = world.Create();
        world.Add(camera, Camera.Orthographic(5));
        world.Add(camera, Fixtures.Identity);
        AddMap(world, Fixtures.At(0, 0, 0));
        var system = SpriteSystems.Create(stage.Renderer, rig.Assets, () => 0, () => stage.Target).Single();

        system.Run(world, null);
        rig.Device.EndFrame();

        var frame = rig.Backend.LastFrame;
        Assert.Equal(1, frame.Of(Opcode.BeginRenderPass).Count);
        Assert.SequenceEqual(new uint[] { 0, 1, 2, 3 }, frame.Of(Opcode.Draw).Select(d => d.U32("firstInstance")));
        Assert.SequenceEqual(new uint[] { 1, 1, 1, 1 }, frame.Of(Opcode.Draw).Select(d => d.U32("instanceCount")));
        var pages = frame.Of(Opcode.SetBindGroup).Where(c => c.U32("index") == 1).Select(c => c.U64("group")).ToArray();
        Assert.Equal(pages[0], pages[2], "the same tileset is the same group");
        Assert.Equal(pages[1], pages[3], "the same tileset is the same group");
        Assert.NotEqual(pages[0], pages[1]);
        Assert.Equal(3, frame.Of(Opcode.CreateBindGroup).Count, "the frame's group and one for each tileset");
        var instances = frame.Of(Opcode.WriteBuffer).Single(w => w.Bytes("data").Length == 4 * SpriteInstance.Size).Bytes("data").ToArray();
        var models = MemoryMarshal.Cast<byte, SpriteInstance>(instances).ToArray();
        Assert.SequenceEqual(new[] { 0f, 1f, 2f, 3f }, models.Select(m => m.Model.Translation.X), "the cells run left to right");
    }
}
