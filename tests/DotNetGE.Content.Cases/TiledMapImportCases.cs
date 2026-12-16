using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using DotNetGE.Content.Build;
using DotNetGE.Graphics;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Content.Cases;

/// <summary>
/// Importing a Tiled map (ADR 0023): the JSON and XML forms, every data encoding, external tilesets, the three projections, groups and occluders, and the diagnostics. The oracle for the encodings
/// is the list of tile ids the Cases started from; the oracle for the two file forms is that one map written both ways bakes to the same bytes. There is no Tiled application on the
/// machine, so what the Cases check is the documented file format, not Tiled's own behaviour.
/// </summary>
public static class TiledMapImportCases
{
    /// <summary>
    /// The largest difference between a rotated occluder corner and the value worked out by hand. A rotation is made with a double-precision sine and cosine and the result is stored as a single, so
    /// a corner of a few hundred pixels is good to about 3e-5; a ten-thousandth of a pixel is the smallest margin that does not flake.
    /// </summary>
    private const float OccluderTolerance = 1e-4f;

    private const string TilesPng = "art/tiles.png";

    /// <summary>A 48 by 32 image: six 16 by 16 tiles, three across and two down.</summary>
    private static MemoryFiles Files() => new MemoryFiles().AddPng(TilesPng, 48, 32, 7);

    private const string Tileset = "{ \"firstgid\": 1, \"name\": \"tiles\", \"tilewidth\": 16, \"tileheight\": 16, \"tilecount\": 6, \"columns\": 3, \"margin\": 0, \"spacing\": 0, \"image\": \"../art/tiles.png\", \"imagewidth\": 48, \"imageheight\": 32 }";

    private const string DataArray = "[1, 2, 3, 4, 5, 6, 0, 1, 2147483650, 1073741827, 536870916, 3758096390]";

    private const string OrthoJson = $$"""
        {
          "type": "map", "version": "1.10", "orientation": "orthogonal", "renderorder": "right-down", "infinite": false,
          "width": 4, "height": 3, "tilewidth": 16, "tileheight": 16,
          "tilesets": [ {{Tileset}} ],
          "layers": [ { "type": "tilelayer", "name": "ground", "width": 4, "height": 3, "visible": true, "opacity": 1, "data": {{DataArray}} } ]
        }
        """;

    private static readonly uint[] OrthoGids = [1, 2, 3, 4, 5, 6, 0, 1, 0x80000002, 0x40000003, 0x20000004, 0xE0000006];

    private static byte[] Import(string path, string text, MemoryFiles files) => Import(path, text, files, TextureCompression.BC);

    private static byte[] Import(string path, string text, MemoryFiles files, TextureCompression compression)
    {
        var source = TiledMapSources.Expand(path, Encoding.UTF8.GetBytes(text), files).Single();
        return new TiledMapImporter(files).Import(new ImportContext(path, null, source.Source, "win-x64", compression));
    }

    private static TilemapData Read(string path, string text, MemoryFiles files) => TilemapFormat.Read(Import(path, text, files));

    private static TiledMapException Refused(string path, string text, MemoryFiles files) => Assert.Throws<TiledMapException>(() => Import(path, text, files));

    [Case]
    public static void An_orthogonal_JSON_map_imports_its_grid_layer_and_tileset()
    {
        var files = Files();

        var map = Read("maps/level.tmj", OrthoJson, files);

        Assert.Equal(TilemapOrientationKind.Orthogonal, map.Orientation);
        Assert.Equal(TilemapRenderOrderKind.RightDown, map.RenderOrder);
        Assert.Equal(4, map.Width);
        Assert.Equal(3, map.Height);
        Assert.Equal(16, map.TileWidth);
        Assert.Equal(16, map.TileHeight);
        Assert.Equal(1, map.Layers.Count);
        Assert.Equal("ground", map.Layers[0].Name);
        Assert.True(map.Layers[0].Visible, "visible");
        Assert.Equal(1f, map.Layers[0].Opacity);
        Assert.Equal(0xFFFFFFFFu, map.Layers[0].Tint);
        Assert.SequenceEqual(OrthoGids, map.Layers[0].Gids);

        Assert.Equal(1, map.Tilesets.Count);
        var tileset = map.Tilesets[0];
        Assert.Equal(1u, tileset.FirstGid);
        Assert.Equal(16, tileset.TileWidth);
        Assert.Equal(3, tileset.Columns);
        Assert.Equal(6, tileset.TileCount);
        Assert.Equal(48, tileset.ImageWidth);
        Assert.Equal(32, tileset.ImageHeight);
    }

    [Case]
    public static void A_tileset_image_is_baked_uncompressed_whatever_the_profile_asks_for()
    {
        var files = Files();

        var map = Read("maps/level.tmj", OrthoJson, files);

        var page = BakedTexture.Parse(map.Tilesets[0].Page);
        Assert.Equal(BakedTextureFormat.Rgba8, page.Format);
        Assert.True(page.IsSrgb, "tiles are colour art");
        Assert.Equal(1, page.Mips.Count);
        Assert.Equal(48, page.Width);
        Assert.Equal(32, page.Height);
        Assert.SequenceEqual(MemoryFiles.Pixels(48, 32, 7), page.Mips[0]);
    }

    [Case]
    public static void One_map_written_as_XML_in_each_encoding_bakes_to_the_bytes_of_the_JSON_map()
    {
        var files = Files();
        var expected = Import("maps/level.tmj", OrthoJson, files);

        foreach (var encoding in new[] { "csv", "base64", "zlib", "gzip", "xml" })
        {
            var tmx = TmxOf(OrthoGids, 4, 3, encoding);
            Assert.SequenceEqual(expected, Import("maps/level.tmx", tmx, files), "TMX with " + encoding + " data");
        }

        // The JSON form carries the same encodings.
        foreach (var compression in new[] { "", "zlib", "gzip" })
        {
            var json = OrthoJson.Replace(DataArray, "\"" + Base64Of(OrthoGids, compression) + "\", \"encoding\": \"base64\", \"compression\": \"" + compression + "\"");
            Assert.SequenceEqual(expected, Import("maps/level.tmj", json, files), "TMJ with base64 data compressed as '" + compression + "'");
        }
    }

    [Case]
    public static void Random_tile_ids_survive_every_data_encoding_unchanged()
    {
        var files = Files();
        var rng = new SeededRandom(CaseSeed.Use());

        for (var trial = 0; trial < 30; trial++)
        {
            var width = 1 + rng.NextInt(9);
            var height = 1 + rng.NextInt(9);
            var gids = new uint[width * height];
            for (var i = 0; i < gids.Length; i++)
            {
                // Empty, or one of the six tiles with any of the three flip flags.
                gids[i] = rng.NextInt(4) == 0 ? 0u : (uint)(1 + rng.NextInt(6)) | ((uint)rng.NextInt(8) << 29);
            }

            foreach (var encoding in new[] { "csv", "base64", "zlib", "gzip", "xml" })
            {
                var map = Read("maps/random.tmx", TmxOf(gids, width, height, encoding), files);

                Assert.Equal(width, map.Width, $"trial {trial} {encoding}");
                Assert.Equal(height, map.Height, $"trial {trial} {encoding}");
                Assert.SequenceEqual(gids, map.Layers[0].Gids, $"trial {trial} with {width}x{height} {encoding} data");
            }
        }
    }

    [Case]
    public static void An_external_tileset_in_either_form_gives_the_same_map_as_an_embedded_one()
    {
        var embedded = Import("maps/level.tmj", OrthoJson, Files());

        var tsj = """
            { "type": "tileset", "name": "tiles", "tilewidth": 16, "tileheight": 16, "tilecount": 6, "columns": 3, "image": "../art/tiles.png", "imagewidth": 48, "imageheight": 32 }
            """;
        var tsx = """
            <?xml version="1.0" encoding="UTF-8"?>
            <tileset version="1.10" name="tiles" tilewidth="16" tileheight="16" tilecount="6" columns="3">
              <image source="../art/tiles.png" width="48" height="32"/>
            </tileset>
            """;
        var split = OrthoJson.Replace(
            Tileset,
            "{ \"firstgid\": 1, \"source\": \"../sets/tiles.TS\" }");
        Assert.True(split != OrthoJson, "the fixture replaced the embedded tileset");

        var withJson = Files().Add("sets/tiles.tsj", Encoding.UTF8.GetBytes(tsj));
        var withXml = Files().Add("sets/tiles.tsx", Encoding.UTF8.GetBytes(tsx));

        Assert.SequenceEqual(embedded, Import("maps/level.tmj", split.Replace("tiles.TS", "tiles.tsj"), withJson), "a .tsj tileset");
        Assert.SequenceEqual(embedded, Import("maps/level.tmj", split.Replace("tiles.TS", "tiles.tsx"), withXml), "a .tsx tileset");
    }

    [Case]
    public static void A_changed_tileset_or_image_changes_the_source_so_the_build_id_changes()
    {
        var tsj = """{ "name": "t", "tilewidth": 16, "tileheight": 16, "tilecount": 6, "columns": 3, "image": "../art/tiles.png", "imagewidth": 48, "imageheight": 32 }""";
        var text = OrthoJson.Replace(
            Tileset,
            "{ \"firstgid\": 1, \"source\": \"../sets/t.tsj\" }");
        byte[] SourceOf(MemoryFiles files) => TiledMapSources.Expand("maps/level.tmj", Encoding.UTF8.GetBytes(text), files).Single().Source;

        var baseline = SourceOf(Files().Add("sets/t.tsj", Encoding.UTF8.GetBytes(tsj)));
        var again = SourceOf(Files().Add("sets/t.tsj", Encoding.UTF8.GetBytes(tsj)));
        var otherImage = SourceOf(new MemoryFiles().AddPng(TilesPng, 48, 32, 8).Add("sets/t.tsj", Encoding.UTF8.GetBytes(tsj)));
        var otherSet = SourceOf(Files().Add("sets/t.tsj", Encoding.UTF8.GetBytes(tsj.Replace("\"name\": \"t\"", "\"name\": \"u\""))));

        Assert.SequenceEqual(baseline, again, "the same files give the same source");
        Assert.False(baseline.SequenceEqual(otherImage), "a changed image changes the source");
        Assert.False(baseline.SequenceEqual(otherSet), "a changed tileset file changes the source");
    }

    [Case]
    public static void Isometric_and_hexagonal_maps_keep_their_projection_and_stagger()
    {
        var files = Files();

        var iso = Read("maps/iso.tmj", Variant(OrthoJson, "orthogonal", "isometric"), files);
        Assert.Equal(TilemapOrientationKind.Isometric, iso.Orientation);

        var hexY = Read("maps/hex.tmj", Variant(OrthoJson, "orthogonal", "hexagonal").Replace("\"infinite\": false,", "\"infinite\": false, \"hexsidelength\": 8, \"staggeraxis\": \"y\", \"staggerindex\": \"odd\","), files);
        Assert.Equal(TilemapOrientationKind.Hexagonal, hexY.Orientation);
        Assert.Equal(TilemapStaggerAxisKind.Y, hexY.StaggerAxis);
        Assert.Equal(TilemapStaggerIndexKind.Odd, hexY.StaggerIndex);
        Assert.Equal(8, hexY.HexSideLength);

        var hexX = Read("maps/hex.tmj", Variant(OrthoJson, "orthogonal", "hexagonal").Replace("\"infinite\": false,", "\"infinite\": false, \"hexsidelength\": 6, \"staggeraxis\": \"x\", \"staggerindex\": \"even\","), files);
        Assert.Equal(TilemapStaggerAxisKind.X, hexX.StaggerAxis);
        Assert.Equal(TilemapStaggerIndexKind.Even, hexX.StaggerIndex);
        Assert.Equal(6, hexX.HexSideLength);
    }

    [Case]
    public static void Every_render_order_is_read()
    {
        var files = Files();
        var expected = new Dictionary<string, TilemapRenderOrderKind>
        {
            ["right-down"] = TilemapRenderOrderKind.RightDown,
            ["right-up"] = TilemapRenderOrderKind.RightUp,
            ["left-down"] = TilemapRenderOrderKind.LeftDown,
            ["left-up"] = TilemapRenderOrderKind.LeftUp,
        };

        foreach (var pair in expected)
        {
            Assert.Equal(pair.Value, Read("maps/level.tmj", OrthoJson.Replace("right-down", pair.Key), files).RenderOrder, pair.Key);
        }
    }

    [Case]
    public static void Groups_pass_their_offset_opacity_tint_and_visibility_down_and_object_layers_become_occluders()
    {
        var files = Files();
        var text = """
            {
              "type": "map", "orientation": "orthogonal", "renderorder": "right-down", "infinite": false, "width": 2, "height": 1, "tilewidth": 16, "tileheight": 16,
              "tilesets": [ { "firstgid": 1, "tilewidth": 16, "tileheight": 16, "tilecount": 6, "columns": 3, "image": "../art/tiles.png", "imagewidth": 48, "imageheight": 32,
                              "tileoffset": { "x": 3, "y": -2 }, "margin": 0, "spacing": 0 } ],
              "layers": [
                { "type": "tilelayer", "name": "bottom", "width": 2, "height": 1, "data": [1, 2], "offsetx": 4, "offsety": 6, "opacity": 0.5, "tintcolor": "#ff8040" },
                { "type": "group", "name": "fog", "offsetx": 10, "offsety": 20, "opacity": 0.5, "visible": true, "layers": [
                    { "type": "tilelayer", "name": "mist", "width": 2, "height": 1, "data": [3, 0], "offsetx": 1, "offsety": 2, "opacity": 0.5 },
                    { "type": "group", "name": "hidden", "visible": false, "layers": [ { "type": "tilelayer", "name": "secret", "width": 2, "height": 1, "data": [0, 4] } ] }
                ] },
                { "type": "objectgroup", "name": "walls", "objects": [
                    { "id": 1, "class": "occluder", "x": 32, "y": 16, "width": 16, "height": 8, "rotation": 90 },
                    { "id": 2, "type": "occluder", "x": 8, "y": 8, "polygon": [ { "x": 0, "y": 0 }, { "x": 10, "y": 0 }, { "x": 0, "y": 6 } ] },
                    { "id": 3, "class": "spawn", "x": 1, "y": 1, "width": 4, "height": 4 }
                ] }
              ]
            }
            """;

        var map = Read("maps/level.tmj", text, files);

        Assert.SequenceEqual(new[] { "bottom", "mist", "secret" }, map.Layers.Select(l => l.Name).ToArray());
        Assert.SequenceEqual(new[] { true, true, false }, map.Layers.Select(l => l.Visible).ToArray());
        Assert.SequenceEqual(new[] { 0.5f, 0.25f, 0.5f }, map.Layers.Select(l => l.Opacity).ToArray());
        Assert.SequenceEqual(new[] { 4f, 11f, 10f }, map.Layers.Select(l => l.OffsetX).ToArray());
        Assert.SequenceEqual(new[] { 6f, 22f, 20f }, map.Layers.Select(l => l.OffsetY).ToArray());
        Assert.Equal(0xFFFF8040u, map.Layers[0].Tint);
        Assert.Equal(0xFFFFFFFFu, map.Layers[1].Tint);
        Assert.Equal(3, map.Tilesets[0].OffsetX);
        Assert.Equal(-2, map.Tilesets[0].OffsetY);

        // Only the objects of class or type 'occluder' are kept. The rectangle turns 90 degrees clockwise (Y down) about its x, y: corners (32,16) (32,32) (24,32) (24,16).
        Assert.Equal(2, map.Occluders.Count);
        AssertPolygon(new float[] { 32, 16, 32, 32, 24, 32, 24, 16 }, map.Occluders[0]);
        AssertPolygon(new float[] { 8, 8, 18, 8, 8, 14 }, map.Occluders[1]);
    }

    [Case]
    public static void An_XML_map_reads_tint_offsets_polygons_and_the_tileset_offset_like_the_JSON_one()
    {
        var files = Files();
        var tmx = """
            <?xml version="1.0" encoding="UTF-8"?>
            <map version="1.10" orientation="orthogonal" renderorder="left-up" width="2" height="1" tilewidth="16" tileheight="16" infinite="0">
              <tileset firstgid="1" name="t" tilewidth="16" tileheight="16" tilecount="6" columns="3">
                <tileoffset x="3" y="-2"/>
                <image source="../art/tiles.png" width="48" height="32"/>
              </tileset>
              <layer id="1" name="bottom" width="2" height="1" offsetx="4" offsety="6" opacity="0.5" tintcolor="#ff8040">
                <data encoding="csv">1,2</data>
              </layer>
              <objectgroup id="2" name="walls">
                <object id="1" type="occluder" x="8" y="8"><polygon points="0,0 10,0 0,6"/></object>
                <object id="2" class="occluder" x="32" y="16" width="16" height="8" rotation="90"/>
              </objectgroup>
            </map>
            """;

        var map = Read("maps/level.tmx", tmx, files);

        Assert.Equal(TilemapRenderOrderKind.LeftUp, map.RenderOrder);
        Assert.Equal(0xFFFF8040u, map.Layers[0].Tint);
        Assert.Equal(4f, map.Layers[0].OffsetX);
        Assert.Equal(0.5f, map.Layers[0].Opacity);
        Assert.Equal(3, map.Tilesets[0].OffsetX);
        AssertPolygon(new float[] { 8, 8, 18, 8, 8, 14 }, map.Occluders[0]);
        AssertPolygon(new float[] { 32, 16, 32, 32, 24, 32, 24, 16 }, map.Occluders[1]);
    }

    [Case]
    public static void Tileset_margin_and_spacing_are_read_and_the_image_must_hold_every_tile()
    {
        // A 40 by 20 image of 16 by 16 tiles with a margin of 2 and 4 between them: it holds two across and one down.
        var files = new MemoryFiles().AddPng(TilesPng, 40, 20, 3);
        var text = OrthoJson
            .Replace("\"tilecount\": 6, \"columns\": 3, \"margin\": 0, \"spacing\": 0", "\"tilecount\": 2, \"columns\": 2, \"margin\": 2, \"spacing\": 4")
            .Replace("\"imagewidth\": 48, \"imageheight\": 32", "\"imagewidth\": 40, \"imageheight\": 20")
            .Replace(DataArray, "[1, 2, 1, 2, 0, 0, 0, 0, 0, 0, 0, 0]");

        var map = Read("maps/level.tmj", text, files);

        Assert.Equal(2, map.Tilesets[0].Margin);
        Assert.Equal(4, map.Tilesets[0].Spacing);
        Assert.Equal(2, map.Tilesets[0].TileCount);

        // Claiming a third tile the image has no room for is refused.
        var tooMany = Refused("maps/level.tmj", text.Replace("\"tilecount\": 2", "\"tilecount\": 3"), files);
        Assert.True(tooMany.Message.Contains("tile", StringComparison.Ordinal), tooMany.Message);
    }

    [Case]
    public static void Maps_the_importer_cannot_draw_are_refused_with_a_message_that_says_why()
    {
        var files = Files();
        var withoutImage = new MemoryFiles();
        var notAPng = Files().Add("art/tiles.png", [1, 2, 3, 4, 5, 6, 7, 8]);
        var wrongSize = new MemoryFiles().AddPng(TilesPng, 50, 32, 1);

        (string Text, MemoryFiles Files, string Mention)[] wrong =
        [
            (OrthoJson.Replace("\"infinite\": false", "\"infinite\": true"), files, "infinite"),
            (OrthoJson.Replace("\"orthogonal\"", "\"staggered\""), files, "staggered"),
            (OrthoJson.Replace("\"right-down\"", "\"sideways\""), files, "renderorder"),
            (OrthoJson.Replace("\"image\": \"../art/tiles.png\", ", string.Empty), files, "image"),
            (OrthoJson, withoutImage, "art/tiles.png"),
            (OrthoJson, notAPng, "art/tiles.png"),
            (OrthoJson, wrongSize, "50"),
            (OrthoJson.Replace("../art/tiles.png", "../../art/tiles.png"), files, "outside"),
            (OrthoJson.Replace("[1, 2, 3, 4,", "[1, 2, 3, 4, 9,"), files, "ground"),
            (OrthoJson.Replace("[1, 2, 3, 4,", "[1, 2, 3, 99,"), files, "99"),
            (OrthoJson.Replace("3758096390", "4026531846"), files, "hexagonal"),
            (OrthoJson.Replace("\"height\": 3, \"tilewidth\"", "\"height\": 0, \"tilewidth\""), files, "height"),
            (OrthoJson.Replace("\"width\": 4, \"height\": 3, \"tilewidth\": 16", "\"width\": 4, \"height\": 3, \"tilewidth\": 0"), files, "tilewidth"),
            ("{ \"type\": \"map\", ", files, "line"),
            (OrthoJson.Replace("\"layers\": [", "\"layers\": [ { \"type\": \"imagelayer\", \"name\": \"sky\", \"image\": \"sky.png\" },"), files, "sky"),
        ];

        foreach (var (text, memory, mention) in wrong)
        {
            var error = Refused("maps/level.tmj", text, memory);
            Assert.True(error.Message.Contains(mention, StringComparison.Ordinal), $"the message should mention '{mention}': {error.Message}");
        }
    }

    [Case]
    public static void A_collection_of_images_tileset_and_unknown_compression_are_refused()
    {
        var files = Files();
        var collection = OrthoJson.Replace("\"image\": \"../art/tiles.png\", \"imagewidth\": 48, \"imageheight\": 32", "\"tiles\": [ { \"id\": 0, \"image\": \"a.png\", \"imagewidth\": 16, \"imageheight\": 16 } ]");
        var zstd = OrthoJson.Replace(DataArray, "\"AAAA\", \"encoding\": \"base64\", \"compression\": \"zstd\"");
        var shortData = OrthoJson.Replace(DataArray, "\"" + Base64Of([1u, 2u, 3u], string.Empty) + "\", \"encoding\": \"base64\"");

        Assert.True(Refused("maps/level.tmj", collection, files).Message.Contains("collection", StringComparison.Ordinal), "an image collection tileset");
        Assert.True(Refused("maps/level.tmj", zstd, files).Message.Contains("zstd", StringComparison.Ordinal), "zstd");
        Assert.True(Refused("maps/level.tmj", shortData, files).Message.Contains("ground", StringComparison.Ordinal), "data of the wrong length names the layer");
        Assert.True(Refused("maps/level.tmx", "<map", files).Message.Contains("XML", StringComparison.Ordinal), "XML that is cut off");
        Assert.True(Refused("maps/level.txt", OrthoJson, files).Message.Contains(".txt", StringComparison.Ordinal), "an extension that is neither .tmj nor .tmx");
    }

    [Case]
    public static void The_same_map_bakes_to_the_same_bytes_and_a_bad_map_fails_the_bake_naming_its_path()
    {
        var files = Files();
        var baked = Bake(files, OrthoJson);
        var again = Bake(files, OrthoJson);

        Assert.Equal(baked.BuildId, again.BuildId);
        foreach (var file in baked.Files)
        {
            Assert.SequenceEqual(file.Value, again.Files[file.Key], file.Key);
        }

        var error = Assert.Throws<BakeException>(() => Bake(files, OrthoJson.Replace("\"infinite\": false", "\"infinite\": true")));
        Assert.True(error.Message.Contains("maps/level.tmj", StringComparison.Ordinal), error.Message);
    }

    private static BakeResult Bake(MemoryFiles files, string text)
    {
        var request = new BakeRequest { TargetProfile = "win-x64", EngineVersion = "0.1.0" };
        foreach (var source in TiledMapSources.Expand("maps/level.tmj", Encoding.UTF8.GetBytes(text), files))
        {
            request.Sources.Add(source);
        }

        request.Sets.Add(new AssetSetSource("all.set", "maps/level.tmj\n"));
        request.Importers.Add(new TiledMapImporter(files));
        return ContentBaker.Bake(request);
    }

    private static string Variant(string text, string from, string to) => text.Replace("\"" + from + "\"", "\"" + to + "\"");

    private static void AssertPolygon(float[] expected, float[] actual)
    {
        Assert.Equal(expected.Length, actual.Length);
        for (var i = 0; i < expected.Length; i++)
        {
            Assert.Near(expected[i], actual[i], OccluderTolerance, "coordinate " + i);
        }
    }

    private static string Base64Of(uint[] gids, string compression)
    {
        var raw = new byte[gids.Length * 4];
        for (var i = 0; i < gids.Length; i++)
        {
            raw[i * 4] = (byte)gids[i];
            raw[(i * 4) + 1] = (byte)(gids[i] >> 8);
            raw[(i * 4) + 2] = (byte)(gids[i] >> 16);
            raw[(i * 4) + 3] = (byte)(gids[i] >> 24);
        }

        if (compression.Length > 0)
        {
            using var output = new MemoryStream();
            using (Stream compressor = compression == "gzip" ? new GZipStream(output, CompressionLevel.Optimal, true) : new ZLibStream(output, CompressionLevel.Optimal, true))
            {
                compressor.Write(raw, 0, raw.Length);
            }

            raw = output.ToArray();
        }

        return Convert.ToBase64String(raw);
    }

    /// <summary>The same map as <see cref="OrthoJson"/>, but of the given size and tile ids, written as a TMX file with the data in the given encoding.</summary>
    private static string TmxOf(uint[] gids, int width, int height, string encoding)
    {
        string data;
        switch (encoding)
        {
            case "csv":
                data = "<data encoding=\"csv\">" + string.Join(",", gids) + "</data>";
                break;
            case "base64":
                data = "<data encoding=\"base64\">" + Base64Of(gids, string.Empty) + "</data>";
                break;
            case "zlib":
            case "gzip":
                data = "<data encoding=\"base64\" compression=\"" + encoding + "\">" + Base64Of(gids, encoding) + "</data>";
                break;
            default:
                data = "<data>" + string.Concat(gids.Select(g => "<tile gid=\"" + g + "\"/>")) + "</data>";
                break;
        }

        return "<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n"
            + "<map version=\"1.10\" orientation=\"orthogonal\" renderorder=\"right-down\" width=\"" + width + "\" height=\"" + height + "\" tilewidth=\"16\" tileheight=\"16\" infinite=\"0\">\n"
            + "  <tileset firstgid=\"1\" name=\"tiles\" tilewidth=\"16\" tileheight=\"16\" tilecount=\"6\" columns=\"3\" margin=\"0\" spacing=\"0\">\n"
            + "    <image source=\"../art/tiles.png\" width=\"48\" height=\"32\"/>\n"
            + "  </tileset>\n"
            + "  <layer id=\"1\" name=\"ground\" width=\"" + width + "\" height=\"" + height + "\" visible=\"1\" opacity=\"1\">" + data + "</layer>\n"
            + "</map>\n";
    }
}
