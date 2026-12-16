using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace DotNetGE.Graphics;

// The byte format of the baked <c>tilemap</c> Asset kind (ADR 0023). The baker (tools/Content.Build) writes it and the runtime loader reads it, from this one file: Content.Build links it
// into its own assembly as internal types, so it uses nothing newer than netstandard2.0. Little-endian throughout.

/// <summary>The projection of a tile grid, as the byte format stores it (the runtime's public <c>TilemapOrientationKind</c> has the same values).</summary>
internal enum TilemapOrientationKind : byte
{
    Orthogonal = 0,
    Isometric = 1,
    Hexagonal = 2,
}

/// <summary>The order a layer's cells are drawn in (<c>TilemapRenderOrderKind</c> at run time).</summary>
internal enum TilemapRenderOrderKind : byte
{
    RightDown = 0,
    RightUp = 1,
    LeftDown = 2,
    LeftUp = 3,
}

/// <summary>Which axis of a hexagonal grid is staggered (<c>TilemapStaggerAxisKind</c> at run time).</summary>
internal enum TilemapStaggerAxisKind : byte
{
    X = 0,
    Y = 1,
}

/// <summary>Which rows or columns of a hexagonal grid are shifted (<c>TilemapStaggerIndexKind</c> at run time).</summary>
internal enum TilemapStaggerIndexKind : byte
{
    Odd = 0,
    Even = 1,
}

/// <summary>The bits of a global tile id (Tiled's): the top four are flip flags, the rest is the id.</summary>
internal static class TilemapGid
{
    public const uint FlipHorizontal = 0x80000000;
    public const uint FlipVertical = 0x40000000;
    public const uint FlipDiagonal = 0x20000000;
    public const uint HexRotate = 0x10000000;
    public const uint IdMask = 0x0FFFFFFF;
}

/// <summary>One tileset of a baked tilemap: a grid of equally sized tiles cut from one image, which is baked as a texture page.</summary>
internal sealed class TilesetData
{
    public TilesetData(
        uint firstGid, int tileWidth, int tileHeight, int columns, int tileCount, int margin, int spacing, int offsetX, int offsetY, int imageWidth, int imageHeight, byte[] page)
    {
        FirstGid = firstGid;
        TileWidth = tileWidth;
        TileHeight = tileHeight;
        Columns = columns;
        TileCount = tileCount;
        Margin = margin;
        Spacing = spacing;
        OffsetX = offsetX;
        OffsetY = offsetY;
        ImageWidth = imageWidth;
        ImageHeight = imageHeight;
        Page = page;
    }

    /// <summary>The global tile id of the tileset's first tile.</summary>
    public uint FirstGid { get; }

    public int TileWidth { get; }

    public int TileHeight { get; }

    public int Columns { get; }

    public int TileCount { get; }

    /// <summary>Pixels between the image's edge and the first tile.</summary>
    public int Margin { get; }

    /// <summary>Pixels between two tiles.</summary>
    public int Spacing { get; }

    /// <summary>Pixels the tile is drawn to the right of its cell's bottom-left corner.</summary>
    public int OffsetX { get; }

    /// <summary>Pixels the tile is drawn below (Tiled's Y points down) its cell's bottom-left corner.</summary>
    public int OffsetY { get; }

    public int ImageWidth { get; }

    public int ImageHeight { get; }

    /// <summary>The baked texture (<c>DNTX</c>) of the tileset's image.</summary>
    public byte[] Page { get; }
}

/// <summary>One tile layer of a baked tilemap.</summary>
internal sealed class TileLayerData
{
    public TileLayerData(string name, bool visible, float opacity, float offsetX, float offsetY, uint tint, uint[] gids)
    {
        Name = name;
        Visible = visible;
        Opacity = opacity;
        OffsetX = offsetX;
        OffsetY = offsetY;
        Tint = tint;
        Gids = gids;
    }

    public string Name { get; }

    /// <summary>Whether the layer and every group above it is shown.</summary>
    public bool Visible { get; }

    public float Opacity { get; }

    public float OffsetX { get; }

    public float OffsetY { get; }

    /// <summary>The layer's tint as 0xAARRGGBB; white (0xFFFFFFFF) leaves the tiles as they are.</summary>
    public uint Tint { get; }

    /// <summary>One global tile id per cell, row by row from the top-left; 0 is an empty cell. The top four bits are flip flags.</summary>
    public uint[] Gids { get; }
}

/// <summary>The contents of a baked <c>tilemap</c> Asset.</summary>
internal sealed class TilemapData
{
    public TilemapData(
        TilemapOrientationKind orientation, TilemapRenderOrderKind renderOrder, TilemapStaggerAxisKind staggerAxis, TilemapStaggerIndexKind staggerIndex,
        int width, int height, int tileWidth, int tileHeight, int hexSideLength,
        IReadOnlyList<TilesetData> tilesets, IReadOnlyList<TileLayerData> layers, IReadOnlyList<float[]> occluders)
    {
        Orientation = orientation;
        RenderOrder = renderOrder;
        StaggerAxis = staggerAxis;
        StaggerIndex = staggerIndex;
        Width = width;
        Height = height;
        TileWidth = tileWidth;
        TileHeight = tileHeight;
        HexSideLength = hexSideLength;
        Tilesets = tilesets;
        Layers = layers;
        Occluders = occluders;
    }

    public TilemapOrientationKind Orientation { get; }

    public TilemapRenderOrderKind RenderOrder { get; }

    public TilemapStaggerAxisKind StaggerAxis { get; }

    public TilemapStaggerIndexKind StaggerIndex { get; }

    /// <summary>The map's width in cells.</summary>
    public int Width { get; }

    /// <summary>The map's height in cells.</summary>
    public int Height { get; }

    /// <summary>The grid's cell width in pixels.</summary>
    public int TileWidth { get; }

    /// <summary>The grid's cell height in pixels.</summary>
    public int TileHeight { get; }

    /// <summary>For a hexagonal map, the length of a hexagon's side along the staggered axis in pixels.</summary>
    public int HexSideLength { get; }

    public IReadOnlyList<TilesetData> Tilesets { get; }

    public IReadOnlyList<TileLayerData> Layers { get; }

    /// <summary>The occluder polygons, each as x, y pairs in the map's pixel space (origin top-left, Y down).</summary>
    public IReadOnlyList<float[]> Occluders { get; }
}

/// <summary>
/// The bytes of a <c>tilemap</c> Asset: <c>DNTM</c>, a u16 version (1), then u8 orientation, render order, stagger axis and stagger index; u32 width, height, tile width, tile height and hex side length;
/// u32 tileset, layer and occluder counts. Per tileset: u32 first gid, tile width, tile height, columns, tile count, margin and spacing, i32 offset x and y, u32 image width and height, then a u32 length and
/// the baked texture of the image. Per layer: its name (a u16 length and UTF-8), a u8 flags byte (bit 0 visible), f32 opacity, f32 offset x and y, u32 tint (0xAARRGGBB), then one u32 gid per cell. Per
/// occluder: a u32 point count and that many f32 x and y pairs.
/// </summary>
internal static class TilemapFormat
{
    public const int Version = 1;

    private const int MaxNameBytes = 4096;

    public static byte[] Write(TilemapData map)
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream, new UTF8Encoding(false));
        writer.Write((byte)'D');
        writer.Write((byte)'N');
        writer.Write((byte)'T');
        writer.Write((byte)'M');
        writer.Write((ushort)Version);
        writer.Write((byte)map.Orientation);
        writer.Write((byte)map.RenderOrder);
        writer.Write((byte)map.StaggerAxis);
        writer.Write((byte)map.StaggerIndex);
        writer.Write((uint)map.Width);
        writer.Write((uint)map.Height);
        writer.Write((uint)map.TileWidth);
        writer.Write((uint)map.TileHeight);
        writer.Write((uint)map.HexSideLength);
        writer.Write((uint)map.Tilesets.Count);
        writer.Write((uint)map.Layers.Count);
        writer.Write((uint)map.Occluders.Count);
        foreach (var tileset in map.Tilesets)
        {
            writer.Write(tileset.FirstGid);
            writer.Write((uint)tileset.TileWidth);
            writer.Write((uint)tileset.TileHeight);
            writer.Write((uint)tileset.Columns);
            writer.Write((uint)tileset.TileCount);
            writer.Write((uint)tileset.Margin);
            writer.Write((uint)tileset.Spacing);
            writer.Write(tileset.OffsetX);
            writer.Write(tileset.OffsetY);
            writer.Write((uint)tileset.ImageWidth);
            writer.Write((uint)tileset.ImageHeight);
            writer.Write((uint)tileset.Page.Length);
            writer.Write(tileset.Page);
        }

        foreach (var layer in map.Layers)
        {
            var name = new UTF8Encoding(false).GetBytes(layer.Name);
            if (name.Length > MaxNameBytes)
            {
                throw new InvalidDataException("The layer name '" + layer.Name + "' is longer than " + MaxNameBytes + " bytes.");
            }

            writer.Write((ushort)name.Length);
            writer.Write(name);
            writer.Write((byte)(layer.Visible ? 1 : 0));
            writer.Write(layer.Opacity);
            writer.Write(layer.OffsetX);
            writer.Write(layer.OffsetY);
            writer.Write(layer.Tint);
            foreach (var gid in layer.Gids)
            {
                writer.Write(gid);
            }
        }

        foreach (var polygon in map.Occluders)
        {
            writer.Write((uint)(polygon.Length / 2));
            foreach (var value in polygon)
            {
                writer.Write(value);
            }
        }

        writer.Flush();
        return stream.ToArray();
    }

    public static TilemapData Read(byte[] bytes)
    {
        try
        {
            using var stream = new MemoryStream(bytes, false);
            using var reader = new BinaryReader(stream, new UTF8Encoding(false));
            if (reader.ReadByte() != 'D' || reader.ReadByte() != 'N' || reader.ReadByte() != 'T' || reader.ReadByte() != 'M')
            {
                throw new InvalidDataException("The bytes are not a baked tilemap: the DNTM header is missing.");
            }

            var version = reader.ReadUInt16();
            if (version != Version)
            {
                throw new InvalidDataException("The tilemap is version " + version + "; this reader reads version " + Version + ".");
            }

            var orientation = (TilemapOrientationKind)reader.ReadByte();
            var renderOrder = (TilemapRenderOrderKind)reader.ReadByte();
            var staggerAxis = (TilemapStaggerAxisKind)reader.ReadByte();
            var staggerIndex = (TilemapStaggerIndexKind)reader.ReadByte();
            if ((byte)orientation > 2 || (byte)renderOrder > 3 || (byte)staggerAxis > 1 || (byte)staggerIndex > 1)
            {
                throw new InvalidDataException("The tilemap names an orientation, render order or stagger that is not defined.");
            }

            var width = Dimension(reader.ReadUInt32(), "width");
            var height = Dimension(reader.ReadUInt32(), "height");
            var tileWidth = Dimension(reader.ReadUInt32(), "tile width");
            var tileHeight = Dimension(reader.ReadUInt32(), "tile height");
            var hexSide = (int)Math.Min(reader.ReadUInt32(), 65536);
            var tilesetCount = Count(reader.ReadUInt32(), bytes.Length, 52, "tilesets");
            var layerCount = Count(reader.ReadUInt32(), bytes.Length, 19, "layers");
            var occluderCount = Count(reader.ReadUInt32(), bytes.Length, 4, "occluders");

            var tilesets = new List<TilesetData>(tilesetCount);
            for (var i = 0; i < tilesetCount; i++)
            {
                var firstGid = reader.ReadUInt32();
                var tw = Dimension(reader.ReadUInt32(), "tileset tile width");
                var th = Dimension(reader.ReadUInt32(), "tileset tile height");
                var columns = Dimension(reader.ReadUInt32(), "tileset columns");
                var tileCount = (int)Math.Min(reader.ReadUInt32(), 0x0FFFFFFFu);
                var margin = (int)reader.ReadUInt32();
                var spacing = (int)reader.ReadUInt32();
                var offsetX = reader.ReadInt32();
                var offsetY = reader.ReadInt32();
                var imageWidth = Dimension(reader.ReadUInt32(), "tileset image width");
                var imageHeight = Dimension(reader.ReadUInt32(), "tileset image height");
                var length = Count(reader.ReadUInt32(), bytes.Length, 1, "page bytes");
                tilesets.Add(new TilesetData(firstGid, tw, th, columns, tileCount, margin, spacing, offsetX, offsetY, imageWidth, imageHeight, ReadExactly(reader, length)));
            }

            var cells = (long)width * height;
            var layers = new List<TileLayerData>(layerCount);
            for (var i = 0; i < layerCount; i++)
            {
                var nameLength = reader.ReadUInt16();
                if (nameLength > MaxNameBytes)
                {
                    throw new InvalidDataException("A layer name claims " + nameLength + " bytes.");
                }

                var name = new UTF8Encoding(false).GetString(ReadExactly(reader, nameLength));
                var visible = (reader.ReadByte() & 1) != 0;
                var opacity = reader.ReadSingle();
                var offsetX = reader.ReadSingle();
                var offsetY = reader.ReadSingle();
                var tint = reader.ReadUInt32();
                if (cells * 4 > bytes.Length - stream.Position)
                {
                    throw new InvalidDataException("The layer '" + name + "' claims " + cells + " cells in " + bytes.Length + " bytes.");
                }

                var gids = new uint[cells];
                for (var c = 0; c < gids.Length; c++)
                {
                    gids[c] = reader.ReadUInt32();
                }

                layers.Add(new TileLayerData(name, visible, opacity, offsetX, offsetY, tint, gids));
            }

            var occluders = new List<float[]>(occluderCount);
            for (var i = 0; i < occluderCount; i++)
            {
                var points = Count(reader.ReadUInt32(), bytes.Length, 8, "occluder points");
                var polygon = new float[points * 2];
                for (var p = 0; p < polygon.Length; p++)
                {
                    polygon[p] = reader.ReadSingle();
                }

                occluders.Add(polygon);
            }

            return new TilemapData(orientation, renderOrder, staggerAxis, staggerIndex, width, height, tileWidth, tileHeight, hexSide, tilesets, layers, occluders);
        }
        catch (EndOfStreamException)
        {
            throw new InvalidDataException("The tilemap bytes are cut short.");
        }
    }

    private static byte[] ReadExactly(BinaryReader reader, int length)
    {
        var bytes = reader.ReadBytes(length);
        if (bytes.Length != length)
        {
            throw new EndOfStreamException();
        }

        return bytes;
    }

    private static int Dimension(uint value, string what)
    {
        if (value == 0 || value > 65536)
        {
            throw new InvalidDataException("The tilemap claims a " + what + " of " + value + ".");
        }

        return (int)value;
    }

    private static int Count(uint value, int available, int minimumBytesEach, string what)
    {
        if (value > (uint)(available / minimumBytesEach))
        {
            throw new InvalidDataException("The tilemap claims " + value + " " + what + " in " + available + " bytes.");
        }

        return (int)value;
    }
}
