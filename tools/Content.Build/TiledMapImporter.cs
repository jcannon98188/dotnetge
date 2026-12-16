using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text;
using DotNetGE.Assets;
using DotNetGE.Graphics;

namespace DotNetGE.Content.Build;

/// <summary>
/// The importer of <c>tilemap</c> Assets (ADR 0023): reads a Tiled map (<c>.tmj</c> JSON or <c>.tmx</c> XML, by its extension), its external tilesets (<c>.tsj</c>, <c>.tsx</c>) and the tileset images, and writes
/// the map's grid, tile layers, occluder polygons and the tileset images baked as uncompressed sRGB textures. It reads orthogonal, isometric and hexagonal maps of fixed size; infinite maps, image-collection
/// tilesets and image layers are refused with a message that says so. The same files give the same bytes.
/// </summary>
public sealed class TiledMapImporter : IAssetImporter
{
    private const int MaxCells = 4 * 1024 * 1024;
    private const int MaxSide = 16384;
    private const string OccluderClass = "occluder";

    private readonly ISourceFiles _files;

    /// <summary>Creates the importer over the content folder the map's tilesets and images are read from.</summary>
    public TiledMapImporter(ISourceFiles files)
    {
        _files = files ?? throw new ArgumentNullException(nameof(files));
    }

    /// <inheritdoc />
    public string Kind => "tilemap";

    /// <inheritdoc />
    public int Version => 1;

    /// <inheritdoc />
    public byte[] Import(ImportContext context)
    {
        if (context is null)
        {
            throw new ArgumentNullException(nameof(context));
        }

        var root = TiledMapSources.ReadMap(context.Path, TiledMapSources.Text(context.Source));
        return TilemapFormat.Write(Build(context.Path, root));
    }

    private TilemapData Build(string mapPath, TiledNode map)
    {
        if (map.Flag("infinite"))
        {
            throw new TiledMapException("A map of infinite size is not supported; turn off 'Infinite' in the map's properties and give the map a fixed size.");
        }

        var orientation = ReadOrientation(map.Get("orientation") ?? "orthogonal");
        var renderOrder = ReadRenderOrder(map.Get("renderorder") ?? "right-down");
        var width = Dimension(map, "width");
        var height = Dimension(map, "height");
        var tileWidth = Dimension(map, "tilewidth");
        var tileHeight = Dimension(map, "tileheight");
        if ((long)width * height > MaxCells)
        {
            throw new TiledMapException("The map is " + width + " by " + height + " cells; the importer reads at most " + MaxCells + " cells.");
        }

        var staggerAxis = (map.Get("staggeraxis") ?? "y") switch
        {
            "x" => TilemapStaggerAxisKind.X,
            "y" => TilemapStaggerAxisKind.Y,
            var other => throw new TiledMapException("The map's staggeraxis '" + other + "' is not x or y."),
        };
        var staggerIndex = (map.Get("staggerindex") ?? "odd") switch
        {
            "odd" => TilemapStaggerIndexKind.Odd,
            "even" => TilemapStaggerIndexKind.Even,
            var other => throw new TiledMapException("The map's staggerindex '" + other + "' is not odd or even."),
        };
        var hexSide = map.Int("hexsidelength", 0, "map");
        if (hexSide < 0 || hexSide > MaxSide)
        {
            throw new TiledMapException("The map's hexsidelength is " + hexSide + "; it must be from 0 to " + MaxSide + ".");
        }

        var tilesets = BuildTilesets(mapPath, map);
        var layers = new List<TileLayerData>();
        var occluders = new List<float[]>();
        Flatten(map.Children, LayerState.Root, new CellCount(width, height), tilesets, layers, occluders);
        return new TilemapData(orientation, renderOrder, staggerAxis, staggerIndex, width, height, tileWidth, tileHeight, hexSide, tilesets, layers, occluders);
    }

    private static TilemapOrientationKind ReadOrientation(string text)
    {
        switch (text)
        {
            case "orthogonal":
                return TilemapOrientationKind.Orthogonal;
            case "isometric":
                return TilemapOrientationKind.Isometric;
            case "hexagonal":
                return TilemapOrientationKind.Hexagonal;
            default:
                throw new TiledMapException("The map's orientation '" + text + "' is not supported; the importer reads orthogonal, isometric and hexagonal maps.");
        }
    }

    private static TilemapRenderOrderKind ReadRenderOrder(string text)
    {
        switch (text)
        {
            case "right-down":
                return TilemapRenderOrderKind.RightDown;
            case "right-up":
                return TilemapRenderOrderKind.RightUp;
            case "left-down":
                return TilemapRenderOrderKind.LeftDown;
            case "left-up":
                return TilemapRenderOrderKind.LeftUp;
            default:
                throw new TiledMapException("The map's renderorder '" + text + "' is not one of right-down, right-up, left-down and left-up.");
        }
    }

    private static int Dimension(TiledNode map, string key)
    {
        var value = map.Int(key, 0, "map");
        if (value < 1 || value > MaxSide)
        {
            throw new TiledMapException("The map's " + key + " is " + value + "; it must be from 1 to " + MaxSide + ".");
        }

        return value;
    }

    private List<TilesetData> BuildTilesets(string mapPath, TiledNode map)
    {
        var tilesets = new List<TilesetData>();
        foreach (var reference in TiledMapSources.ResolveTilesets(mapPath, map, _files))
        {
            tilesets.Add(BuildTileset(reference));
        }

        tilesets.Sort((a, b) => a.FirstGid.CompareTo(b.FirstGid));
        for (var i = 1; i < tilesets.Count; i++)
        {
            if ((ulong)tilesets[i - 1].FirstGid + (ulong)tilesets[i - 1].TileCount > tilesets[i].FirstGid)
            {
                throw new TiledMapException("The tilesets starting at tile id " + tilesets[i - 1].FirstGid + " and " + tilesets[i].FirstGid + " overlap; every tileset needs its own range of ids.");
            }
        }

        return tilesets;
    }

    private TilesetData BuildTileset(ResolvedTileset reference)
    {
        var node = reference.Node;
        var label = "The tileset" + (reference.Name.Length > 0 ? " '" + reference.Name + "'" : string.Empty);
        if (node.Get("image") is null)
        {
            var collection = node.Children.Exists(c => c.Kind == "tile" && c.Get("image") is not null);
            throw new TiledMapException(collection
                ? label + " is a collection of images, which is not supported; use a tileset made from one image."
                : label + " has no image.");
        }

        var tileWidth = node.Int("tilewidth", 0, "tileset");
        var tileHeight = node.Int("tileheight", 0, "tileset");
        var margin = node.Int("margin", 0, "tileset");
        var spacing = node.Int("spacing", 0, "tileset");
        if (tileWidth < 1 || tileHeight < 1 || margin < 0 || spacing < 0)
        {
            throw new TiledMapException(label + " has a tile size of " + tileWidth + " by " + tileHeight + ", a margin of " + margin + " and a spacing of " + spacing + "; the size must be at least 1 and the others at least 0.");
        }

        var imagePath = reference.ImagePath;
        var bytes = _files.Read(imagePath) ?? throw new TiledMapException(label + " uses the image '" + imagePath + "', which does not exist in the content folder.");
        RgbaImage image;
        try
        {
            image = PngDecoder.Decode(bytes);
        }
        catch (InvalidDataException exception)
        {
            throw new TiledMapException("The image '" + imagePath + "' cannot be read: " + exception.Message);
        }

        var declaredWidth = node.Int("imagewidth", image.Width, "tileset");
        var declaredHeight = node.Int("imageheight", image.Height, "tileset");
        if (declaredWidth != image.Width || declaredHeight != image.Height)
        {
            throw new TiledMapException("The image '" + imagePath + "' is " + image.Width + " by " + image.Height + " pixels, but the tileset declares " + declaredWidth + " by " + declaredHeight + "; save the tileset again in Tiled.");
        }

        var fits = (image.Width - (2 * margin) + spacing) / (tileWidth + spacing);
        var columns = node.Int("columns", 0, "tileset");
        if (columns == 0)
        {
            columns = fits;
        }

        if (columns < 1 || margin + (columns * tileWidth) + ((columns - 1) * spacing) > image.Width)
        {
            throw new TiledMapException(label + " claims " + columns + " columns of " + tileWidth + " pixel tiles, which the " + image.Width + " pixel wide image cannot hold.");
        }

        var tileCount = node.Int("tilecount", 0, "tileset");
        if (tileCount == 0)
        {
            var rowsFit = (image.Height - (2 * margin) + spacing) / (tileHeight + spacing);
            tileCount = columns * rowsFit;
        }

        var rows = (tileCount + columns - 1) / columns;
        if (tileCount < 1 || margin + (rows * tileHeight) + ((rows - 1) * spacing) > image.Height)
        {
            throw new TiledMapException(label + " claims " + tileCount + " tiles in " + columns + " columns, which the " + image.Width + " by " + image.Height + " pixel image cannot hold.");
        }

        var offsetX = 0;
        var offsetY = 0;
        foreach (var child in node.Children)
        {
            if (child.Kind == "tileoffset")
            {
                offsetX = child.Int("x", 0, "tileset offset");
                offsetY = child.Int("y", 0, "tileset offset");
            }
        }

        var page = TextureImporter.Bake(image, new TextureImportSettings { Usage = TextureUsage.Color, GenerateMips = false, Srgb = true }, TextureCompression.None);
        return new TilesetData(reference.FirstGid, tileWidth, tileHeight, columns, tileCount, margin, spacing, offsetX, offsetY, image.Width, image.Height, page);
    }

    private static void Flatten(List<TiledNode> nodes, LayerState parent, CellCount size, List<TilesetData> tilesets, List<TileLayerData> layers, List<float[]> occluders)
    {
        foreach (var node in nodes)
        {
            switch (node.Kind)
            {
                case "tilelayer":
                case "group":
                case "objectgroup":
                    var name = node.Get("name") ?? string.Empty;
                    var state = parent.With(
                        node.Bool("visible", true, "layer '" + name + "'"),
                        (float)node.Number("opacity", 1, "layer '" + name + "'"),
                        (float)node.Number("offsetx", 0, "layer '" + name + "'"),
                        (float)node.Number("offsety", 0, "layer '" + name + "'"),
                        node.Get("tintcolor") is { } tint ? ParseTint(tint, name) : 0xFFFFFFFFu);
                    if (state.Opacity < 0 || state.Opacity > 1)
                    {
                        throw new TiledMapException("The layer '" + name + "' has an opacity of " + state.Opacity.ToString(CultureInfo.InvariantCulture) + "; it must be from 0 to 1.");
                    }

                    if (node.Kind == "tilelayer")
                    {
                        var gids = DecodeGids(node, size, name);
                        CheckGids(gids, tilesets, name);
                        layers.Add(new TileLayerData(name, state.Visible, state.Opacity, state.OffsetX, state.OffsetY, state.Tint, gids));
                    }
                    else if (node.Kind == "group")
                    {
                        Flatten(node.Children, state, size, tilesets, layers, occluders);
                    }
                    else
                    {
                        foreach (var child in node.Children)
                        {
                            if (child.Kind == "object" && (child.Get("class") == OccluderClass || child.Get("type") == OccluderClass))
                            {
                                occluders.Add(Occluder(child, state.OffsetX, state.OffsetY));
                            }
                        }
                    }

                    break;
                case "imagelayer":
                    throw new TiledMapException("The image layer '" + (node.Get("name") ?? string.Empty) + "' is not supported; remove it or draw its image as sprites.");
            }
        }
    }

    private static uint ParseTint(string text, string layer)
    {
        var digits = text.StartsWith("#", StringComparison.Ordinal) ? text.Substring(1) : text;
        if ((digits.Length != 6 && digits.Length != 8) || !uint.TryParse(digits, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var value))
        {
            throw new TiledMapException("The layer '" + layer + "' has a tint color '" + text + "' that is not #RRGGBB or #AARRGGBB.");
        }

        return digits.Length == 6 ? 0xFF000000u | value : value;
    }

    private static float[] Occluder(TiledNode node, float offsetX, float offsetY)
    {
        var id = node.Get("id") ?? "?";
        var x = node.Number("x", 0, "object " + id);
        var y = node.Number("y", 0, "object " + id);
        var rotation = node.Number("rotation", 0, "object " + id);
        List<double> local;
        if (node.Points is not null)
        {
            local = node.Points;
        }
        else
        {
            var w = node.Number("width", 0, "object " + id);
            var h = node.Number("height", 0, "object " + id);
            if (w <= 0 || h <= 0 || node.Flag("ellipse") || node.Flag("point") || node.Flag("polyline"))
            {
                throw new TiledMapException("The occluder object " + id + " must be a rectangle with a size or a polygon.");
            }

            local = new List<double> { 0, 0, w, 0, w, h, 0, h };
        }

        if (local.Count < 6)
        {
            throw new TiledMapException("The occluder object " + id + " has fewer than three points.");
        }

        var radians = rotation * Math.PI / 180.0;
        var cos = Math.Cos(radians);
        var sin = Math.Sin(radians);
        var result = new float[local.Count];
        for (var i = 0; i < local.Count; i += 2)
        {
            var px = local[i];
            var py = local[i + 1];
            result[i] = (float)(x + (px * cos) - (py * sin) + offsetX);
            result[i + 1] = (float)(y + (px * sin) + (py * cos) + offsetY);
        }

        return result;
    }

    private static uint[] DecodeGids(TiledNode layer, CellCount size, string name)
    {
        uint[] gids;
        if (layer.Numbers is not null)
        {
            gids = new uint[layer.Numbers.Count];
            for (var i = 0; i < gids.Length; i++)
            {
                var number = layer.Numbers[i];
                if (number < 0 || number > uint.MaxValue || number != Math.Floor(number))
                {
                    throw new TiledMapException("The layer '" + name + "' has the tile id " + number.ToString(CultureInfo.InvariantCulture) + ", which is not a valid id.");
                }

                gids[i] = (uint)number;
            }
        }
        else if (layer.Text is not null)
        {
            var encoding = layer.Get("encoding");
            if (encoding == "csv")
            {
                gids = ParseCsv(layer.Text, name);
            }
            else if (encoding == "base64")
            {
                gids = ParseBase64(layer.Text, layer.Get("compression") ?? string.Empty, size.Cells, name);
            }
            else
            {
                throw new TiledMapException("The layer '" + name + "' stores its data as '" + (encoding ?? "plain text") + "'; use CSV or Base64 as the tile layer format.");
            }
        }
        else
        {
            throw new TiledMapException("The tile layer '" + name + "' has no data.");
        }

        if (gids.Length != size.Cells)
        {
            throw new TiledMapException("The layer '" + name + "' has " + gids.Length + " cells of data, but the map is " + size.Width + " by " + size.Height + " = " + size.Cells + " cells.");
        }

        return gids;
    }

    private static uint[] ParseCsv(string text, string name)
    {
        var parts = text.Trim().Split(',');
        var gids = new uint[parts.Length];
        for (var i = 0; i < parts.Length; i++)
        {
            if (!uint.TryParse(parts[i].Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out gids[i]))
            {
                throw new TiledMapException("The layer '" + name + "' has the value '" + parts[i].Trim() + "' in its data, which is not a tile id.");
            }
        }

        return gids;
    }

    private static uint[] ParseBase64(string text, string compression, int cells, string name)
    {
        byte[] bytes;
        try
        {
            bytes = Convert.FromBase64String(text.Trim());
        }
        catch (FormatException)
        {
            throw new TiledMapException("The layer '" + name + "' has data that is not valid Base64.");
        }

        var limit = (cells * 4) + 1;
        switch (compression)
        {
            case "":
                break;
            case "zlib":
                bytes = Inflate(bytes, 2, false, limit, name);
                break;
            case "gzip":
                bytes = Inflate(bytes, 0, true, limit, name);
                break;
            default:
                throw new TiledMapException("The layer '" + name + "' is compressed with '" + compression + "', which is not supported; use none, zlib or gzip as the tile layer compression.");
        }

        if (bytes.Length % 4 != 0)
        {
            throw new TiledMapException("The layer '" + name + "' has " + bytes.Length + " bytes of data, which is not a whole number of 4 byte tile ids.");
        }

        var gids = new uint[bytes.Length / 4];
        for (var i = 0; i < gids.Length; i++)
        {
            gids[i] = (uint)(bytes[i * 4] | (bytes[(i * 4) + 1] << 8) | (bytes[(i * 4) + 2] << 16) | (bytes[(i * 4) + 3] << 24));
        }

        return gids;
    }

    /// <summary>Decompresses zlib (a two byte header, then deflate, then a checksum this ignores) or gzip, reading no more than <paramref name="limit"/> bytes so a hostile file cannot fill memory.</summary>
    private static byte[] Inflate(byte[] bytes, int skip, bool gzip, int limit, string name)
    {
        try
        {
            if (!gzip && (bytes.Length < 6 || (bytes[0] & 0x0F) != 8 || ((bytes[0] << 8) | bytes[1]) % 31 != 0))
            {
                throw new InvalidDataException("the zlib header is wrong");
            }

            using var input = new MemoryStream(bytes, skip, bytes.Length - skip, false);
            using Stream decoder = gzip ? new GZipStream(input, CompressionMode.Decompress) : new DeflateStream(input, CompressionMode.Decompress);
            using var output = new MemoryStream();
            var buffer = new byte[4096];
            int read;
            while ((read = decoder.Read(buffer, 0, buffer.Length)) > 0)
            {
                output.Write(buffer, 0, read);
                if (output.Length > limit)
                {
                    throw new InvalidDataException("it holds more tiles than the map has cells");
                }
            }

            return output.ToArray();
        }
        catch (InvalidDataException exception)
        {
            throw new TiledMapException("The layer '" + name + "' has data that cannot be decompressed: " + exception.Message + ".");
        }
    }

    private static void CheckGids(uint[] gids, List<TilesetData> tilesets, string name)
    {
        foreach (var gid in gids)
        {
            if ((gid & TilemapGid.HexRotate) != 0)
            {
                throw new TiledMapException("The layer '" + name + "' uses the hexagonal rotation flag, which is not supported; remove the rotated hexagonal tiles.");
            }

            var id = gid & TilemapGid.IdMask;
            if (id != 0 && !Resolves(id, tilesets))
            {
                throw new TiledMapException("The layer '" + name + "' has the tile id " + id + ", which belongs to no tileset of the map.");
            }
        }
    }

    private static bool Resolves(uint id, List<TilesetData> tilesets)
    {
        foreach (var tileset in tilesets)
        {
            if (id >= tileset.FirstGid && id - tileset.FirstGid < (uint)tileset.TileCount)
            {
                return true;
            }
        }

        return false;
    }

    private readonly struct CellCount
    {
        public CellCount(int width, int height)
        {
            Width = width;
            Height = height;
        }

        public int Width { get; }

        public int Height { get; }

        public int Cells => Width * Height;
    }

    /// <summary>What a layer inherits from the groups around it: whether it is shown, its opacity, offset and tint, each combined with the layer's own.</summary>
    private readonly struct LayerState
    {
        private LayerState(bool visible, float opacity, float offsetX, float offsetY, uint tint)
        {
            Visible = visible;
            Opacity = opacity;
            OffsetX = offsetX;
            OffsetY = offsetY;
            Tint = tint;
        }

        public bool Visible { get; }

        public float Opacity { get; }

        public float OffsetX { get; }

        public float OffsetY { get; }

        public uint Tint { get; }

        /// <summary>The state outside every group: shown, opaque, not moved and not tinted.</summary>
        public static LayerState Root => new LayerState(true, 1f, 0f, 0f, 0xFFFFFFFFu);

        public LayerState With(bool visible, float opacity, float offsetX, float offsetY, uint tint) =>
            new LayerState(Visible && visible, Opacity * opacity, OffsetX + offsetX, OffsetY + offsetY, Multiply(Tint, tint));

        private static uint Multiply(uint a, uint b)
        {
            uint Channel(int shift) => (uint)((((a >> shift) & 0xFF) * ((b >> shift) & 0xFF)) + 127) / 255;
            return (Channel(24) << 24) | (Channel(16) << 16) | (Channel(8) << 8) | Channel(0);
        }
    }
}

/// <summary>A tileset the map names, with the node that describes it and the files it uses resolved to paths in the content folder.</summary>
internal sealed class ResolvedTileset
{
    public ResolvedTileset(uint firstGid, TiledNode node, string name, string? sourcePath, string imagePath)
    {
        FirstGid = firstGid;
        Node = node;
        Name = name;
        SourcePath = sourcePath;
        ImagePath = imagePath;
    }

    public uint FirstGid { get; }

    public TiledNode Node { get; }

    public string Name { get; }

    /// <summary>The path of the external tileset file, or null for a tileset written into the map.</summary>
    public string? SourcePath { get; }

    public string ImagePath { get; }
}

/// <summary>Turns a Tiled map into the one Asset it bakes to. The map's tilesets and images are read by the importer, so the source it hands the baker carries a digest of them.</summary>
public static class TiledMapSources
{
    /// <summary>
    /// The source of the <c>tilemap</c> Asset at <paramref name="mapPath"/>: the map file, ending with a comment holding a digest of the tileset files and images it uses, so that changing
    /// one of those changes the build. Add it to <see cref="BakeRequest.Sources"/> with a <see cref="TiledMapImporter"/>. A map that cannot be read is passed on unchanged and fails the
    /// bake, naming its path, when the importer reads it.
    /// </summary>
    public static IReadOnlyList<ContentSource> Expand(string mapPath, byte[] mapBytes, ISourceFiles files)
    {
        if (mapPath is null)
        {
            throw new ArgumentNullException(nameof(mapPath));
        }

        if (mapBytes is null)
        {
            throw new ArgumentNullException(nameof(mapBytes));
        }

        if (files is null)
        {
            throw new ArgumentNullException(nameof(files));
        }

        var path = AssetIdentity.Normalize(mapPath);
        var used = new List<string>();
        try
        {
            foreach (var tileset in ResolveTilesets(path, ReadMap(path, Text(mapBytes)), files))
            {
                if (tileset.SourcePath is not null)
                {
                    used.Add(tileset.SourcePath);
                }

                used.Add(tileset.ImagePath);
            }
        }
        catch (TiledMapException)
        {
            // The importer reports it, with the path of the map.
        }

        var xml = path.EndsWith(".tmx", StringComparison.OrdinalIgnoreCase);
        var trailer = Encoding.UTF8.GetBytes((xml ? "\n<!-- files " : "\n// files ") + Digest(used, files) + (xml ? " -->\n" : "\n"));
        var source = new byte[mapBytes.Length + trailer.Length];
        Buffer.BlockCopy(mapBytes, 0, source, 0, mapBytes.Length);
        Buffer.BlockCopy(trailer, 0, source, mapBytes.Length, trailer.Length);
        return new[] { new ContentSource(mapPath, source, "tilemap") };
    }

    internal static string Text(byte[] bytes)
    {
        var text = new UTF8Encoding(false).GetString(bytes);
        return text.Length > 0 && text[0] == '﻿' ? text.Substring(1) : text;
    }

    internal static TiledNode ReadMap(string path, string text)
    {
        if (path.EndsWith(".tmj", StringComparison.OrdinalIgnoreCase))
        {
            return TiledNodeReader.ReadJson(text, "The tiled map", "map");
        }

        if (path.EndsWith(".tmx", StringComparison.OrdinalIgnoreCase))
        {
            return TiledNodeReader.ReadXml(text, "The tiled map", "map");
        }

        var dot = path.LastIndexOf('.');
        throw new TiledMapException("The map '" + path + "' has the extension '" + (dot < 0 ? string.Empty : path.Substring(dot)) + "'; a Tiled map is a .tmj (JSON) or .tmx (XML) file.");
    }

    internal static List<ResolvedTileset> ResolveTilesets(string mapPath, TiledNode map, ISourceFiles files)
    {
        var result = new List<ResolvedTileset>();
        foreach (var entry in map.Children)
        {
            if (entry.Kind != "tileset")
            {
                continue;
            }

            var firstGid = entry.Int("firstgid", 0, "tileset");
            if (firstGid < 1)
            {
                throw new TiledMapException("A tileset of the map has no firstgid; save the map again in Tiled.");
            }

            var source = entry.Get("source");
            var node = entry;
            var basePath = mapPath;
            string? sourcePath = null;
            if (source is not null)
            {
                sourcePath = ResolveRelative(mapPath, source);
                var bytes = files.Read(sourcePath) ?? throw new TiledMapException("The map uses the tileset '" + sourcePath + "', which does not exist in the content folder.");
                var text = Text(bytes);
                var what = "The tileset '" + sourcePath + "'";
                if (sourcePath.EndsWith(".tsj", StringComparison.OrdinalIgnoreCase) || sourcePath.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
                {
                    node = TiledNodeReader.ReadJson(text, what, "tileset");
                }
                else if (sourcePath.EndsWith(".tsx", StringComparison.OrdinalIgnoreCase))
                {
                    node = TiledNodeReader.ReadXml(text, what, "tileset");
                }
                else
                {
                    throw new TiledMapException("The tileset '" + sourcePath + "' is not a .tsj (JSON) or .tsx (XML) file.");
                }

                basePath = sourcePath;
            }

            var image = node.Get("image");
            result.Add(new ResolvedTileset(
                (uint)firstGid, node, node.Get("name") ?? string.Empty, sourcePath, image is null ? string.Empty : ResolveRelative(basePath, image)));
        }

        return result;
    }

    /// <summary>The path a file the file at <paramref name="from"/> names by a relative path lives at, without <c>.</c> and <c>..</c> parts.</summary>
    internal static string ResolveRelative(string from, string relative)
    {
        var text = relative.Replace('\\', '/');
        if (text.Length == 0 || text[0] == '/' || (text.Length > 1 && text[1] == ':'))
        {
            throw new TiledMapException("The path '" + relative + "' in '" + from + "' is not relative; refer to files by a path relative to the file, so that it stays inside the content folder.");
        }

        var parts = new List<string>(from.Split('/'));
        parts.RemoveAt(parts.Count - 1);
        foreach (var part in text.Split('/'))
        {
            if (part.Length == 0 || part == ".")
            {
                continue;
            }

            if (part == "..")
            {
                if (parts.Count == 0)
                {
                    throw new TiledMapException("The path '" + relative + "' in '" + from + "' leads outside the content folder.");
                }

                parts.RemoveAt(parts.Count - 1);
            }
            else
            {
                parts.Add(part);
            }
        }

        return string.Join("/", parts);
    }

    /// <summary>A 64-bit FNV-1a hash of every file's path and bytes, as hex; a file that is missing hashes differently from an empty one.</summary>
    private static string Digest(List<string> paths, ISourceFiles files)
    {
        var hash = 14695981039346656037UL;
        foreach (var path in paths)
        {
            foreach (var c in path)
            {
                hash = (hash ^ c) * 1099511628211UL;
            }

            var bytes = files.Read(path);
            hash = (hash ^ (bytes is null ? ulong.MaxValue : (ulong)bytes.Length)) * 1099511628211UL;
            if (bytes is not null)
            {
                foreach (var b in bytes)
                {
                    hash = (hash ^ b) * 1099511628211UL;
                }
            }
        }

        return hash.ToString("x16", CultureInfo.InvariantCulture);
    }
}
