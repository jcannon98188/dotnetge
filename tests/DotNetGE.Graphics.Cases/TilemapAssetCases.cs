using System.IO;
using System.Linq;
using System.Numerics;
using DotNetGE.Assets;
using DotNetGE.Rhi;
using DotNetGE.Rhi.CommandStream;
using DotNetGE.Testing.Cases;
using TextureUsage = DotNetGE.Rhi.TextureUsage;

namespace DotNetGE.Graphics.Cases;

/// <summary>The runtime half of tilemaps (ADR 0023): the byte format, the loader that turns it into an Asset, and the upload and release of the tileset pages.</summary>
public static class TilemapAssetCases
{
    private const uint FlipH = 0x80000000;
    private const uint FlipV = 0x40000000;
    private const uint FlipD = 0x20000000;

    /// <summary>A 3 by 2 map with both tilesets (gids 1 to 6 and 7 to 8) and two layers.</summary>
    private static TilemapRig TwoTilesets()
    {
        var layers = TilemapRig.Layer("ground", 3, 2, [1, 2, 3, FlipH | 7, 8, 0], opacity: 0.5, offsetX: 4, offsetY: -2, tint: "#80ff0000")
            + "," + TilemapRig.Layer("top", 3, 2, [0, 0, 0, 0, 0, 5], visible: false);
        return TilemapRig.Load(TilemapRig.MapJson("orthogonal", 3, 2, 16, 16, TilemapRig.TilesTileset() + "," + TilemapRig.MoreTileset(7), layers), TilemapRig.Files());
    }

    private static byte[] SmallMap(out TilemapData data)
    {
        data = new TilemapData(
            TilemapOrientationKind.Hexagonal, TilemapRenderOrderKind.RightUp, TilemapStaggerAxisKind.Y, TilemapStaggerIndexKind.Even,
            2, 1, 16, 16, 6,
            [new TilesetData(1, 16, 16, 2, 2, 0, 0, 3, -4, 32, 16, [1, 2, 3])],
            [new TileLayerData("a", true, 0.25f, 1.5f, -2.5f, 0xFF102030, [1, FlipV | 2])],
            [[0, 0, 4, 0, 4, 8]]);
        return TilemapFormat.Write(data);
    }

    [Case]
    public static void A_loaded_map_has_the_grid_the_tilesets_and_the_layers_of_its_file()
    {
        var map = TwoTilesets().Map;

        Assert.Equal(TilemapOrientation.Orthogonal, map.Orientation);
        Assert.Equal(TilemapRenderOrder.RightDown, map.RenderOrder);
        Assert.Equal(3, map.Width);
        Assert.Equal(2, map.Height);
        Assert.Equal(16, map.TileWidth);
        Assert.Equal(16, map.TileHeight);
        Assert.Equal(2, map.Tilesets.Count);
        Assert.Equal(1u, map.Tilesets[0].FirstGid);
        Assert.Equal(6, map.Tilesets[0].TileCount);
        Assert.Equal(3, map.Tilesets[0].Columns);
        Assert.Equal(48, map.Tilesets[0].ImageWidth);
        Assert.Equal(32, map.Tilesets[0].ImageHeight);
        Assert.Equal(7u, map.Tilesets[1].FirstGid);
        Assert.Equal(2, map.Tilesets[1].TileCount);
        Assert.Equal(2, map.Layers.Count);
        Assert.Equal("ground", map.Layers[0].Name);
        Assert.True(map.Layers[0].Visible, "the first layer is shown");
        Assert.Equal(0.5f, map.Layers[0].Opacity);
        Assert.Equal(4f, map.Layers[0].OffsetX);
        Assert.Equal(-2f, map.Layers[0].OffsetY);
        Assert.Equal("top", map.Layers[1].Name);
        Assert.False(map.Layers[1].Visible, "the second layer is hidden");
        Assert.SequenceEqual(new uint[] { 1, 2, 3, FlipH | 7, 8, 0 }, map.Layers[0].Gids.ToArray());
        Assert.Equal(5u, map.Layers[1].GidAt(2, 1));
    }

    [Case]
    public static void A_layer_tint_is_read_as_sRGB_and_held_as_linear_colour()
    {
        var map = TwoTilesets().Map;

        // Tiled wrote #80ff0000: alpha 128 of 255, full red; full red and none are the same in sRGB and linear.
        Assert.Equal(new Vector4(1, 0, 0, 128f / 255f), map.Layers[0].Tint);
        Assert.Equal(Vector4.One, map.Layers[1].Tint, "a layer without a tint leaves the tiles as they are");
    }

    [Case]
    public static void A_global_tile_id_is_resolved_to_its_tileset_its_tile_and_its_flips()
    {
        var map = TwoTilesets().Map;

        Assert.True(map.TryResolve(1, out var first), "gid 1");
        Assert.Equal(new TileRef(0, 0, TileFlip.None), first);
        Assert.True(map.TryResolve(6, out var last), "gid 6");
        Assert.Equal(new TileRef(0, 5, TileFlip.None), last);
        Assert.True(map.TryResolve(7, out var second), "gid 7");
        Assert.Equal(new TileRef(1, 0, TileFlip.None), second);
        Assert.True(map.TryResolve(8, out var secondLast), "gid 8");
        Assert.Equal(new TileRef(1, 1, TileFlip.None), secondLast);
        Assert.True(map.TryResolve(FlipH | 3, out var mirrored), "gid 3 flipped");
        Assert.Equal(new TileRef(0, 2, TileFlip.Horizontal), mirrored);
        Assert.True(map.TryResolve(FlipH | FlipV | FlipD | 8, out var turned), "gid 8 with all three flags");
        Assert.Equal(new TileRef(1, 1, TileFlip.Horizontal | TileFlip.Vertical | TileFlip.Diagonal), turned);
        Assert.True(map.TryResolve(FlipV | 2, out var upside), "gid 2 flipped vertically");
        Assert.Equal(new TileRef(0, 1, TileFlip.Vertical), upside);
    }

    [Case]
    public static void An_empty_cell_and_an_id_no_tileset_holds_do_not_resolve()
    {
        var map = TwoTilesets().Map;

        Assert.False(map.TryResolve(0, out _), "0 is an empty cell");
        Assert.False(map.TryResolve(FlipH, out _), "flags without an id are an empty cell");
        Assert.False(map.TryResolve(9, out _), "one past the second tileset's last tile");
        Assert.False(map.TryResolve(0x0FFFFFFF, out _), "the largest id");
    }

    [Case]
    public static void A_tile_texture_rectangle_is_its_cell_of_the_image_in_texture_coordinates()
    {
        var map = TwoTilesets().Map;

        // The first image is 48 by 32 pixels in three columns: tile 4 is the second column of the second row, at pixels (16, 16) to (32, 32).
        Assert.Equal(new Vector4(16f / 48f, 16f / 32f, 32f / 48f, 1f), map.Tilesets[0].TileUv(4));
        Assert.Equal(new Vector4(0f, 0f, 16f / 48f, 0.5f), map.Tilesets[0].TileUv(0));
        // The second image is 32 by 16 in two columns: tile 1 is its right half.
        Assert.Equal(new Vector4(0.5f, 0f, 1f, 1f), map.Tilesets[1].TileUv(1));
    }

    [Case]
    public static void A_margin_and_spacing_move_the_tile_texture_rectangle()
    {
        // 38 by 38 pixels: a margin of 1, then tiles of 16 with 2 between them; tile 3 is the second column of the second row, at pixels (19, 19) to (35, 35).
        var tileset = new Tileset(new TilesetData(1, 16, 16, 2, 4, 1, 2, 0, 0, 38, 38, []));

        Assert.Equal(new Vector4(19f / 38f, 19f / 38f, 35f / 38f, 35f / 38f), tileset.TileUv(3));
        Assert.Equal(new Vector4(1f / 38f, 1f / 38f, 17f / 38f, 17f / 38f), tileset.TileUv(0));
    }

    [Case]
    public static void Loading_a_map_uploads_one_page_per_tileset_unfiltered_and_clamped()
    {
        var rig = TwoTilesets();
        rig.Device.EndFrame();

        var frame = rig.Backend.LastFrame;
        var textures = frame.Of(Opcode.CreateTexture);
        Assert.Equal(2, textures.Count);
        Assert.Equal(2, frame.Of(Opcode.WriteTexture).Count);
        Assert.Equal(1, frame.Of(Opcode.CreateSampler).Count, "one sampler for every page");
        Assert.SequenceEqual(new uint[] { 48, 32 }, new[] { textures[0].U32("width"), textures[0].U32("height") });
        Assert.SequenceEqual(new uint[] { 32, 16 }, new[] { textures[1].U32("width"), textures[1].U32("height") });
        foreach (var created in textures)
        {
            Assert.Equal((uint)TextureFormat.Rgba8UnormSrgb, created.U32("format"));
            Assert.Equal(1u, created.U32("mipLevels"), "tiles are not minified, so a page has no mips");
            Assert.True(((TextureUsage)created.U32("usage")).HasFlag(TextureUsage.TextureBinding | TextureUsage.CopyDst), "the page is sampled and written");
        }

        var sampler = frame.Of(Opcode.CreateSampler)[0];
        Assert.Equal((uint)FilterMode.Nearest, sampler.U32("magFilter"));
        Assert.Equal((uint)FilterMode.Nearest, sampler.U32("minFilter"));
        Assert.Equal((uint)AddressMode.ClampToEdge, sampler.U32("addressModeU"));
        Assert.Equal((uint)AddressMode.ClampToEdge, sampler.U32("addressModeV"));
        Assert.Equal(2, rig.Map.PageCount);
    }

    [Case]
    public static void Unloading_a_map_destroys_every_page_and_the_sampler()
    {
        var rig = TwoTilesets();
        rig.Device.EndFrame();

        rig.Assets.Unload(new AssetSetRef(AssetId.FromPath("all.set")));
        BakedSprites.Settle(rig.Assets);
        for (var i = 0; i < rig.Device.FramesInFlight + 2; i++)
        {
            rig.Device.EndFrame();
        }

        Assert.Equal(2, rig.Backend.Frames.SelectMany(f => f.Of(Opcode.DestroyTexture)).Count());
        Assert.Equal(1, rig.Backend.Frames.SelectMany(f => f.Of(Opcode.DestroySampler)).Count());
    }

    [Case]
    public static void A_baked_map_starts_with_DNTM_and_its_grid_in_little_endian()
    {
        var bytes = SmallMap(out _);

        // 'D' 'N' 'T' 'M', version 1, then orientation (hexagonal 2), render order (right-up 1), stagger axis (y 1), stagger index (even 1),
        // then u32 width 2, height 1, tile width 16, tile height 16, hex side 6, and the counts: one tileset, one layer, one occluder.
        byte[] expected =
        [
            0x44, 0x4E, 0x54, 0x4D, 1, 0, 2, 1, 1, 1,
            2, 0, 0, 0, 1, 0, 0, 0, 16, 0, 0, 0, 16, 0, 0, 0, 6, 0, 0, 0,
            1, 0, 0, 0, 1, 0, 0, 0, 1, 0, 0, 0,
        ];
        Assert.SequenceEqual(expected, bytes.Take(expected.Length));
    }

    [Case]
    public static void A_baked_map_reads_back_what_was_written()
    {
        var bytes = SmallMap(out var written);

        var read = TilemapFormat.Read(bytes);

        Assert.Equal(written.Orientation, read.Orientation);
        Assert.Equal(written.RenderOrder, read.RenderOrder);
        Assert.Equal(written.StaggerAxis, read.StaggerAxis);
        Assert.Equal(written.StaggerIndex, read.StaggerIndex);
        Assert.Equal(2, read.Width);
        Assert.Equal(1, read.Height);
        Assert.Equal(6, read.HexSideLength);
        var tileset = read.Tilesets.Single();
        Assert.Equal(1u, tileset.FirstGid);
        Assert.Equal(3, tileset.OffsetX);
        Assert.Equal(-4, tileset.OffsetY);
        Assert.SequenceEqual(new byte[] { 1, 2, 3 }, tileset.Page);
        var layer = read.Layers.Single();
        Assert.Equal("a", layer.Name);
        Assert.True(layer.Visible, "visible");
        Assert.Equal(0.25f, layer.Opacity);
        Assert.Equal(1.5f, layer.OffsetX);
        Assert.Equal(-2.5f, layer.OffsetY);
        Assert.Equal(0xFF102030u, layer.Tint);
        Assert.SequenceEqual(new uint[] { 1, FlipV | 2 }, layer.Gids);
        Assert.SequenceEqual(new float[] { 0, 0, 4, 0, 4, 8 }, read.Occluders.Single());
    }

    [Case]
    public static void Bytes_that_are_not_a_baked_map_are_refused_with_a_reason()
    {
        var bytes = SmallMap(out _);

        bytes[0] = (byte)'X';
        var wrongMagic = Assert.Throws<InvalidDataException>(() => TilemapFormat.Read(bytes));
        Assert.True(wrongMagic.Message.Contains("DNTM"), "names the header it wanted: " + wrongMagic.Message);
        bytes[0] = (byte)'D';
        bytes[4] = 2;
        var wrongVersion = Assert.Throws<InvalidDataException>(() => TilemapFormat.Read(bytes));
        Assert.True(wrongVersion.Message.Contains("version 2"), "names the version it met: " + wrongVersion.Message);
        bytes[4] = 1;
        bytes[6] = 9;
        Assert.Throws<InvalidDataException>(() => TilemapFormat.Read(bytes));
        bytes[6] = 2;
        Assert.Throws<InvalidDataException>(() => TilemapFormat.Read([]));
    }

    [Case]
    public static void Every_truncation_of_a_baked_map_is_refused_not_misread()
    {
        var bytes = SmallMap(out _);

        for (var length = 0; length < bytes.Length; length++)
        {
            var cut = bytes.Take(length).ToArray();
            Assert.Throws<InvalidDataException>(() => TilemapFormat.Read(cut));
        }
    }

    [Case]
    public static void Counts_that_claim_more_than_the_bytes_hold_are_refused_before_anything_is_allocated()
    {
        // The tileset, layer and occluder counts sit at bytes 30, 34 and 38: each set to over two billion is more than 42 bytes of file can hold.
        foreach (var offset in new[] { 30, 34, 38 })
        {
            var bytes = SmallMap(out _);
            bytes[offset + 3] = 0x7F;
            Assert.Throws<InvalidDataException>(() => TilemapFormat.Read(bytes));
        }

        // A width of 2 + 65536 cells is past the 65536 a map may be wide, and a width of 0 is no map.
        var wide = SmallMap(out _);
        wide[12] = 1;
        Assert.Throws<InvalidDataException>(() => TilemapFormat.Read(wide));
        var zero = SmallMap(out _);
        zero[10] = 0;
        Assert.Throws<InvalidDataException>(() => TilemapFormat.Read(zero));
    }
}
