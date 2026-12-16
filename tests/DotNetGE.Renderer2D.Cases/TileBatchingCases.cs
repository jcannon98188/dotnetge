using System;
using System.Collections.Generic;
using System.Numerics;
using DotNetGE.Graphics;
using DotNetGE.Graphics.Cases;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Renderer2D.Cases;

/// <summary>
/// The batcher draws tile layers among the sprites (ADR 0010, ADR 0023): one instance per filled cell that the camera can see, in the order of the layers, each placed in its cell. The oracles are
/// cells worked out by hand on a map whose tiles are one world unit across (16 pixels at 16 to the unit, which is exact in binary), the corner a flip sends the image's own corner to, and a brute-force
/// test of every cell of random maps against the view.
/// </summary>
public static class TileBatchingCases
{
    private static TilemapRig Rig(string orientation, int width, int height, int tileWidth, int tileHeight, string layers, string? tilesets = null, string extra = "") =>
        TilemapRig.Load(TilemapRig.MapJson(orientation, width, height, tileWidth, tileHeight, tilesets ?? TilemapRig.TilesTileset(), layers, extra), TilemapRig.Files());

    private static TilemapCandidate Map(TilemapAsset map, ulong entity, Matrix4x4 world, Vector4? tint = null, int sortLayer = 0, byte renderLayer = 0, float pixelsPerUnit = 16) =>
        new(entity, world, map, tint ?? Vector4.One, sortLayer, renderLayer, pixelsPerUnit);

    /// <summary>The corners of an instance's quad in the world, as the smallest and the largest x and y.</summary>
    private static Vector4 Box(in SpriteInstance instance)
    {
        var min = new Vector2(float.MaxValue);
        var max = new Vector2(float.MinValue);
        for (var corner = 0; corner < 4; corner++)
        {
            var x = (corner & 1) == 0 ? instance.Rect.X : instance.Rect.Z;
            var y = (corner & 2) == 0 ? instance.Rect.Y : instance.Rect.W;
            var world = Vector3.Transform(new Vector3(x, y, 0), instance.Model);
            min = Vector2.Min(min, new Vector2(world.X, world.Y));
            max = Vector2.Max(max, new Vector2(world.X, world.Y));
        }

        return new Vector4(min.X, min.Y, max.X, max.Y);
    }

    private static Vector2 WorldOf(in SpriteInstance instance, float x, float y)
    {
        var world = Vector3.Transform(new Vector3(x, y, 0), instance.Model);
        return new Vector2(world.X, world.Y);
    }

    private static SpriteCameraView Wide() => Fixtures.View(Camera.Orthographic(100));

    [Case]
    public static void An_orthogonal_layer_becomes_one_instance_per_filled_cell_each_placed_in_its_cell()
    {
        // 4 by 3 cells of 16 pixels at 16 to the unit: the map hangs from the origin, x 0 to 4 and y 0 down to -3. Gid 1 is the tile at the top-left of the 48 by 32 image, 2 the next to the right, 4 the
        // first of the second row.
        uint[] gids = [1, 2, 3, 4, 5, 6, 0, 1, 2, 3, 4, 5];
        var rig = Rig("orthogonal", 4, 3, 16, 16, TilemapRig.Layer("ground", 4, 3, gids));
        var batcher = new SpriteBatcher();

        var count = batcher.Build(Wide(), [], [Map(rig.Map, 1, Matrix4x4.Identity)]);

        (int Column, int Row, int Gid)[] filled = [(0, 0, 1), (1, 0, 2), (2, 0, 3), (3, 0, 4), (0, 1, 5), (1, 1, 6), (3, 1, 1), (0, 2, 2), (1, 2, 3), (2, 2, 4), (3, 2, 5)];
        (int Left, int Top)[] imageCorner = [(0, 0), (16, 0), (32, 0), (0, 16), (16, 16), (32, 16)];
        Assert.Equal(filled.Length, count);
        Assert.Equal(filled.Length, batcher.Instances.Length);
        for (var i = 0; i < filled.Length; i++)
        {
            var (column, row, gid) = filled[i];
            var instance = batcher.Instances[i];
            Assert.Equal(new Vector4(column, -(row + 1), column + 1, -row), Box(instance), $"cell {column},{row}");
            var (left, top) = imageCorner[gid - 1];
            Assert.Equal(new Vector4(left / 48f, top / 32f, (left + 16) / 48f, (top + 16) / 32f), instance.Uv, $"cell {column},{row} shows tile {gid}");
            Assert.Equal(Vector4.One, instance.Tint, $"cell {column},{row}");
        }

        Assert.Equal(1, batcher.Batches.Count);
        var batch = batcher.Batches[0];
        Assert.True(ReferenceEquals(rig.Map, batch.Pages), "the batch samples the map's own pages");
        Assert.Equal(new SpriteBatch(rig.Map, 0, 0, filled.Length), batch);
    }

    [Case]
    public static void A_map_that_moves_and_scales_places_its_cells_by_its_world_matrix()
    {
        // At 8 pixels to the unit a 16 pixel tile is 2 units; the map is also doubled and moved to (3, 4), so its top-left corner is at (3, 4) and a cell is 4 units across.
        var rig = Rig("orthogonal", 2, 2, 16, 16, TilemapRig.Layer("ground", 2, 2, [1, 1, 1, 1]));
        var batcher = new SpriteBatcher();
        var world = Matrix4x4.CreateScale(2) * Matrix4x4.CreateTranslation(3, 4, 0);

        batcher.Build(Wide(), [], [Map(rig.Map, 1, world, pixelsPerUnit: 8)]);

        Assert.Equal(4, batcher.Instances.Length);
        Assert.Equal(new Vector4(3, 0, 7, 4), Box(batcher.Instances[0]));
        Assert.Equal(new Vector4(7, 0, 11, 4), Box(batcher.Instances[1]));
        Assert.Equal(new Vector4(3, -4, 7, 0), Box(batcher.Instances[2]));
        Assert.Equal(new Vector4(7, -4, 11, 0), Box(batcher.Instances[3]));
    }

    [Case]
    public static void An_isometric_map_places_cells_along_the_diagonals()
    {
        // 4 by 3 cells of 32 by 16 pixels at 16 to the unit, each tile 16 by 16 hung from the bottom left of its cell. Cell (c, r) is at x = (c - r + 2) * 16 and y = (c + r) * 8 pixels from the
        // map's top-left, so (0,0) is at (32, 0), (3,0) at (80, 24), (0,2) at (0, 16) and (3,2) at (48, 40); the tile hangs 16 from there, up from the cell's bottom (y + 16).
        var rig = Rig("isometric", 4, 3, 32, 16, TilemapRig.Layer("ground", 4, 3, [1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1]));
        var batcher = new SpriteBatcher();

        batcher.Build(Wide(), [], [Map(rig.Map, 1, Matrix4x4.Identity)]);

        Assert.Equal(12, batcher.Instances.Length);
        Assert.Equal(new Vector4(2, -1, 3, 0), Box(batcher.Instances[0]));
        Assert.Equal(new Vector4(5, -2.5f, 6, -1.5f), Box(batcher.Instances[3]));
        Assert.Equal(new Vector4(0, -2, 1, -1), Box(batcher.Instances[8]));
        Assert.Equal(new Vector4(3, -3.5f, 4, -2.5f), Box(batcher.Instances[11]));
    }

    [Case]
    public static void A_hexagonal_map_shifts_alternate_rows_by_half_a_tile()
    {
        // Pointy hexagons 26 by 30 with a side of 15, odd rows shifted: the cell at column 0 of row 1 is at (13, 22.5) pixels. The 16 by 16 tile hangs from the cell's bottom (y 22.5 + 30 = 52.5).
        var rig = Rig("hexagonal", 2, 2, 26, 30, TilemapRig.Layer("ground", 2, 2, [1, 1, 1, 1]), extra: "\"staggeraxis\": \"y\", \"staggerindex\": \"odd\", \"hexsidelength\": 15");
        var batcher = new SpriteBatcher();

        batcher.Build(Wide(), [], [Map(rig.Map, 1, Matrix4x4.Identity)]);

        Assert.Equal(4, batcher.Instances.Length);
        Assert.Equal(new Vector4(0, -(30 / 16f), 1, -(30 / 16f) + 1), Box(batcher.Instances[0]));
        Assert.Equal(new Vector4(26 / 16f, -(30 / 16f), (26 / 16f) + 1, -(30 / 16f) + 1), Box(batcher.Instances[1]));
        Assert.Equal(new Vector4(13 / 16f, -(52.5f / 16f), (13 / 16f) + 1, -(52.5f / 16f) + 1), Box(batcher.Instances[2]));
    }

    [Case]
    public static void A_flip_sends_the_corners_of_the_tiles_image_to_the_corners_of_its_cell_the_Tiled_flags_say()
    {
        // One row of eight cells with the eight flips. Where the image's own top-left and bottom-right corners land in the cell, as fractions across and down from the cell's top-left, worked out
        // from the flags' meaning: H mirrors left to right, V top to bottom, and D with H is a quarter turn clockwise, D with V a quarter turn the other way.
        const uint H = 0x80000000;
        const uint V = 0x40000000;
        const uint D = 0x20000000;
        uint[] flips = [0, H, V, H | V, D, D | H, D | V, D | H | V];
        (float X, float Y)[] topLeft = [(0, 0), (1, 0), (0, 1), (1, 1), (0, 0), (1, 0), (0, 1), (1, 1)];
        (float X, float Y)[] bottomRight = [(1, 1), (0, 1), (1, 0), (0, 0), (1, 1), (0, 1), (1, 0), (0, 0)];
        var gids = new uint[8];
        for (var i = 0; i < 8; i++)
        {
            gids[i] = 1 | flips[i];
        }

        var rig = Rig("orthogonal", 8, 1, 16, 16, TilemapRig.Layer("row", 8, 1, gids));
        var batcher = new SpriteBatcher();

        batcher.Build(Wide(), [], [Map(rig.Map, 1, Matrix4x4.Identity)]);

        Assert.Equal(8, batcher.Instances.Length);
        for (var i = 0; i < 8; i++)
        {
            var instance = batcher.Instances[i];
            // The quad's top-left and bottom-right in the image are the rectangle's (left, top) and (right, bottom) corners, which are the tile's own corners whatever the flip.
            var tl = WorldOf(instance, instance.Rect.X, instance.Rect.W);
            var br = WorldOf(instance, instance.Rect.Z, instance.Rect.Y);
            Assert.Equal(new Vector2(i + topLeft[i].X, -topLeft[i].Y), tl, $"flip {i}: the image's top-left");
            Assert.Equal(new Vector2(i + bottomRight[i].X, -bottomRight[i].Y), br, $"flip {i}: the image's bottom-right");
        }
    }

    [Case]
    public static void Layers_draw_in_order_among_the_sprites_by_the_maps_sort_layer()
    {
        var sprites = Fixtures.OnePage();
        var a = sprites.Get("sprites/a");
        var rig = Rig(
            "orthogonal", 2, 2, 16, 16,
            TilemapRig.Layer("under", 2, 2, [1, 2, 0, 0], opacity: 0.25) + "," + TilemapRig.Layer("over", 2, 2, [0, 0, 3, 0], opacity: 0.5));
        var batcher = new SpriteBatcher();

        // The map is on sort layer 0 and entity 5; sprites on layers -1 and 1 draw before and after its two layers.
        batcher.Build(
            Fixtures.View(Camera.Orthographic(5)),
            [Fixtures.Candidate(a, 9, 0, 0, 0, 9, sortLayer: 1), Fixtures.Candidate(a, 1, 0, 0, 0, 1, sortLayer: -1)],
            [Map(rig.Map, 5, Matrix4x4.CreateTranslation(0, 0, 3), new Vector4(5, 1, 1, 1))]);

        var marks = new List<(float Mark, float Alpha)>();
        foreach (var instance in batcher.Instances)
        {
            marks.Add((instance.Tint.X, instance.Tint.W));
        }

        Assert.SequenceEqual(new[] { (1f, 1f), (5f, 0.25f), (5f, 0.25f), (5f, 0.5f), (9f, 1f) }, marks);
    }

    [Case]
    public static void A_layers_opacity_and_tint_and_the_maps_tint_multiply_and_hidden_layers_draw_nothing()
    {
        var tolerance = Renderer2DTolerances.Get("tile-tint");
        var rig = Rig(
            "orthogonal", 1, 1, 16, 16,
            TilemapRig.Layer("tinted", 1, 1, [1], opacity: 0.5, tint: "#80FF00FF")
            + "," + TilemapRig.Layer("hidden", 1, 1, [1], visible: false)
            + "," + TilemapRig.Layer("clear", 1, 1, [1], opacity: 0)
            + "," + TilemapRig.Layer("plain", 1, 1, [2]));
        var batcher = new SpriteBatcher();

        var count = batcher.Build(Wide(), [], [Map(rig.Map, 1, Matrix4x4.Identity, new Vector4(0.5f, 1, 1, 1))]);

        // The first layer: red 0.5 * 1, green 1 * 0, blue 1 * 1, alpha 1 * (128 / 255) * 0.5. The plain layer is the map's tint alone.
        Assert.Equal(2, count);
        var tinted = batcher.Instances[0].Tint;
        Assert.Near(0.5f, tinted.X, tolerance, "red");
        Assert.Near(0f, tinted.Y, tolerance, "green");
        Assert.Near(1f, tinted.Z, tolerance, "blue");
        Assert.Near(128f / 255f * 0.5f, tinted.W, tolerance, "alpha");
        Assert.Equal(new Vector4(0.5f, 1, 1, 1), batcher.Instances[1].Tint);
    }

    [Case]
    public static void A_map_on_a_render_layer_the_camera_does_not_show_or_with_no_alpha_is_left_out()
    {
        var rig = Rig("orthogonal", 2, 2, 16, 16, TilemapRig.Layer("ground", 2, 2, [1, 1, 1, 1]));
        var camera = Camera.Orthographic(5);
        camera.LayerMask = 1u << 2;
        var batcher = new SpriteBatcher();

        var count = batcher.Build(
            Fixtures.View(camera),
            [],
            [
                Map(rig.Map, 1, Matrix4x4.Identity, renderLayer: 2),
                Map(rig.Map, 2, Matrix4x4.Identity, renderLayer: 3),
                Map(rig.Map, 3, Matrix4x4.Identity, renderLayer: 2) with { Tint = new Vector4(1, 1, 1, 0) },
                Map(rig.Map, 4, Matrix4x4.Identity, renderLayer: 40),
                default,
            ]);

        Assert.Equal(4, count);
    }

    [Case]
    public static void Tiles_of_different_tilesets_batch_by_tileset_and_only_neighbours_share_a_batch()
    {
        // Gids 1 to 6 are the first tileset's, 7 and 8 the second's.
        var tilesets = TilemapRig.TilesTileset() + "," + TilemapRig.MoreTileset(7);
        var together = Rig("orthogonal", 4, 1, 16, 16, TilemapRig.Layer("l", 4, 1, [1, 2, 7, 8]), tilesets);
        var alternating = Rig("orthogonal", 4, 1, 16, 16, TilemapRig.Layer("l", 4, 1, [1, 7, 2, 8]), tilesets);
        var batcher = new SpriteBatcher();

        batcher.Build(Wide(), [], [Map(together.Map, 1, Matrix4x4.Identity)]);
        Assert.SequenceEqual(new[] { new SpriteBatch(together.Map, 0, 0, 2), new SpriteBatch(together.Map, 1, 2, 2) }, batcher.Batches);

        batcher.Build(Wide(), [], [Map(alternating.Map, 1, Matrix4x4.Identity)]);
        Assert.SequenceEqual(
            new[] { new SpriteBatch(alternating.Map, 0, 0, 1), new SpriteBatch(alternating.Map, 1, 1, 1), new SpriteBatch(alternating.Map, 0, 2, 1), new SpriteBatch(alternating.Map, 1, 3, 1) },
            batcher.Batches);
    }

    [Case]
    public static void A_sprite_never_shares_a_batch_with_a_tile()
    {
        var sprites = Fixtures.OnePage();
        var rig = Rig("orthogonal", 2, 1, 16, 16, TilemapRig.Layer("l", 2, 1, [1, 2]));
        var batcher = new SpriteBatcher();

        batcher.Build(
            Fixtures.View(Camera.Orthographic(5)),
            [Fixtures.Candidate(sprites.Get("sprites/a"), 1, 0, 0, 0, 1, sortLayer: -1), Fixtures.Candidate(sprites.Get("sprites/b"), 2, 0, 0, 0, 2, sortLayer: 1)],
            [Map(rig.Map, 5, Matrix4x4.Identity)]);

        Assert.Equal(3, batcher.Batches.Count);
        Assert.True(ReferenceEquals(sprites.Get("sprites/a").Atlas, batcher.Batches[0].Pages), "the first sprite");
        Assert.True(ReferenceEquals(rig.Map, batcher.Batches[1].Pages), "the tiles");
        Assert.True(ReferenceEquals(sprites.Get("sprites/b").Atlas, batcher.Batches[2].Pages), "the last sprite");
    }

    [Case]
    public static void Cells_outside_the_view_are_neither_drawn_nor_looked_at()
    {
        // A map of 200 by 200 cells with its top-left corner at (-9.5, 4.5); the camera sees x -10 to 10 and y -5 to 5, so columns 0 to 19 and rows 0 to 9 are in view: 200 cells of 40000.
        var rig = Rig("orthogonal", 200, 200, 16, 16, TilemapRig.Layer("big", 200, 200, Filled(200 * 200, 1)));
        var batcher = new SpriteBatcher();

        var count = batcher.Build(Fixtures.View(Camera.Orthographic(5)), [], [Map(rig.Map, 1, Matrix4x4.CreateTranslation(-9.5f, 4.5f, 0))]);

        Assert.Equal(200, count);
        Assert.True(batcher.TilesConsidered >= 200 && batcher.TilesConsidered <= 240, $"{batcher.TilesConsidered} cells were looked at");
    }

    [Case]
    public static void A_map_larger_than_the_buffers_grows_them()
    {
        var rig = Rig("orthogonal", 100, 100, 16, 16, TilemapRig.Layer("big", 100, 100, Filled(100 * 100, 2)));
        var batcher = new SpriteBatcher();

        var count = batcher.Build(Wide(), [], [Map(rig.Map, 1, Matrix4x4.Identity)]);
        Assert.Equal(10000, count);
        Assert.Equal(10000, batcher.Instances.Length);
        Assert.Equal(new Vector4(99, -100, 100, -99), Box(batcher.Instances[9999]));

        // The same batcher then draws a smaller scene without the old tiles.
        Assert.Equal(0, batcher.Build(Wide(), [], []));
        Assert.Equal(0, batcher.Instances.Length);
    }

    [Case]
    public static void Random_maps_draw_every_tile_in_view_and_none_far_outside_it()
    {
        var tolerance = Renderer2DTolerances.Get("view-edge");
        var rng = new SeededRandom(CaseSeed.Use());
        var batcher = new SpriteBatcher();
        string[] orientations = ["orthogonal", "isometric", "hexagonal-y", "hexagonal-x"];
        float[] scales = [0.5f, 1, 2];
        float[] perUnit = [8, 16, 32];
        for (var trial = 0; trial < 24; trial++)
        {
            var kind = orientations[rng.NextInt(orientations.Length)];
            var width = 1 + rng.NextInt(24);
            var height = 1 + rng.NextInt(24);
            var tw = 2 * (8 + rng.NextInt(12));
            var th = 2 * (8 + rng.NextInt(12));
            var side = 2 * (1 + rng.NextInt(6));
            var odd = rng.NextInt(2) == 0;
            var extra = kind.StartsWith("hex", StringComparison.Ordinal)
                ? $"\"staggeraxis\": \"{(kind.EndsWith('y') ? "y" : "x")}\", \"staggerindex\": \"{(odd ? "odd" : "even")}\", \"hexsidelength\": {side}"
                : string.Empty;
            var orientation = kind.StartsWith("hex", StringComparison.Ordinal) ? "hexagonal" : kind;
            var rig = Rig(orientation, width, height, tw, th, TilemapRig.Layer("all", width, height, Filled(width * height, 1)), extra: extra);
            var scale = scales[rng.NextInt(scales.Length)];
            var ppu = perUnit[rng.NextInt(perUnit.Length)];
            var shift = new Vector2((rng.NextInt(121) - 60) / 4f, (rng.NextInt(81) - 40) / 4f);
            var world = Matrix4x4.CreateScale(scale) * Matrix4x4.CreateTranslation(shift.X, shift.Y, 0);

            batcher.Build(Fixtures.View(Camera.Orthographic(5)), [], [Map(rig.Map, 1, world, pixelsPerUnit: ppu)]);

            var drawn = new HashSet<(float, float)>();
            foreach (var instance in batcher.Instances)
            {
                drawn.Add((instance.Model.M41, instance.Model.M42));
            }

            Assert.Equal(batcher.Instances.Length, drawn.Count, "two tiles at one place");

            var grid = new TileGrid(rig.Map.Orientation, rig.Map.StaggerAxis, rig.Map.StaggerIndex, width, height, tw, th, rig.Map.HexSideLength);
            var tile = 16 * scale / ppu;
            for (var row = 0; row < height; row++)
            {
                for (var column = 0; column < width; column++)
                {
                    // The tile hangs from the bottom of its cell: its bottom-left is the cell's origin plus (0, the cell's height) in the map's pixels, y down.
                    var origin = grid.CellOrigin(column, row);
                    var anchor = (((origin.X) / ppu * scale) + shift.X, (-(origin.Y + th) / ppu * scale) + shift.Y);
                    var (x, y) = anchor;
                    var surelyInView = x <= 10 - tolerance && x + tile >= -10 + tolerance && y <= 5 - tolerance && y + tile >= -5 + tolerance;
                    var possiblyInView = x <= 10 + tolerance && x + tile >= -10 - tolerance && y <= 5 + tolerance && y + tile >= -5 - tolerance;
                    var context = $"{kind} {width}x{height} {tw}x{th} cell {column},{row} at {anchor}";
                    if (surelyInView)
                    {
                        Assert.True(drawn.Contains(anchor), "in view but not drawn: " + context);
                    }

                    if (!possiblyInView)
                    {
                        Assert.False(drawn.Contains(anchor), "out of view but drawn: " + context);
                    }
                }
            }
        }
    }

    private static uint[] Filled(int count, uint gid)
    {
        var gids = new uint[count];
        Array.Fill(gids, gid);
        return gids;
    }
}
