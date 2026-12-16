using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace DotNetGE.Graphics;

// The byte formats of the 2D Renderer's two baked Asset kinds (ADR 0023). The baker (tools/Content.Build) writes them and the runtime loaders read them, from this one
// file: Content.Build links it into its own assembly as internal types, so it uses nothing newer than netstandard2.0. Little-endian throughout.

/// <summary>How an atlas is sampled and baked: smooth art is filtered, bled and mipmapped, pixel art is none of those.</summary>
internal enum AtlasPresetKind : byte
{
    /// <summary>Linear filtering, edge bleed into the padding, a mip chain.</summary>
    Smooth = 0,

    /// <summary>Nearest filtering, transparent padding, no mips.</summary>
    Pixel = 1,
}

/// <summary>One frame of an atlas: where its trimmed pixels sit in a page and how to put the original image back.</summary>
internal sealed class AtlasFrameData
{
    public AtlasFrameData(
        string name, int page, int x, int y, int width, int height, int trimX, int trimY, int originalWidth, int originalHeight,
        float pivotX, float pivotY, int borderLeft, int borderTop, int borderRight, int borderBottom)
    {
        Name = name;
        Page = page;
        X = x;
        Y = y;
        Width = width;
        Height = height;
        TrimX = trimX;
        TrimY = trimY;
        OriginalWidth = originalWidth;
        OriginalHeight = originalHeight;
        PivotX = pivotX;
        PivotY = pivotY;
        BorderLeft = borderLeft;
        BorderTop = borderTop;
        BorderRight = borderRight;
        BorderBottom = borderBottom;
    }

    /// <summary>The frame's name, which is also its sub-asset fragment.</summary>
    public string Name { get; }

    /// <summary>The index of the page that holds the frame.</summary>
    public int Page { get; }

    /// <summary>The left edge of the trimmed pixels in the page, in pixels from the left.</summary>
    public int X { get; }

    /// <summary>The top edge of the trimmed pixels in the page, in pixels from the top.</summary>
    public int Y { get; }

    /// <summary>The width of the trimmed pixels.</summary>
    public int Width { get; }

    /// <summary>The height of the trimmed pixels.</summary>
    public int Height { get; }

    /// <summary>How far the trimmed pixels sit from the left of the original image.</summary>
    public int TrimX { get; }

    /// <summary>How far the trimmed pixels sit from the top of the original image.</summary>
    public int TrimY { get; }

    /// <summary>The width of the image before trimming.</summary>
    public int OriginalWidth { get; }

    /// <summary>The height of the image before trimming.</summary>
    public int OriginalHeight { get; }

    /// <summary>The pivot as a fraction of the original width, from the left.</summary>
    public float PivotX { get; }

    /// <summary>The pivot as a fraction of the original height, from the bottom.</summary>
    public float PivotY { get; }

    /// <summary>The 9-slice border in pixels of the original image, or zeros.</summary>
    public int BorderLeft { get; }

    /// <summary>The 9-slice border in pixels of the original image, or zeros.</summary>
    public int BorderTop { get; }

    /// <summary>The 9-slice border in pixels of the original image, or zeros.</summary>
    public int BorderRight { get; }

    /// <summary>The 9-slice border in pixels of the original image, or zeros.</summary>
    public int BorderBottom { get; }
}

/// <summary>The contents of a baked <c>atlas</c> Asset: its pages (each the bytes of a baked texture) and its frames.</summary>
internal sealed class AtlasData
{
    public AtlasData(AtlasPresetKind preset, IReadOnlyList<byte[]> pages, IReadOnlyList<AtlasFrameData> frames)
    {
        Preset = preset;
        Pages = pages;
        Frames = frames;
    }

    public AtlasPresetKind Preset { get; }

    /// <summary>One baked texture (<c>DNTX</c>) per page.</summary>
    public IReadOnlyList<byte[]> Pages { get; }

    public IReadOnlyList<AtlasFrameData> Frames { get; }

    /// <summary>The frame called <paramref name="name"/>, or null.</summary>
    public AtlasFrameData? Find(string name)
    {
        for (var i = 0; i < Frames.Count; i++)
        {
            if (string.Equals(Frames[i].Name, name, StringComparison.Ordinal))
            {
                return Frames[i];
            }
        }

        return null;
    }
}

/// <summary>
/// The bytes of an <c>atlas</c> Asset: <c>DNAT</c>, a u16 version (1), a u8 preset, a u32 page count and a u32 frame count; then per page a u32 length and a baked
/// texture; then per frame its name (a u16 length and UTF-8), the u32 page, the u32 x, y, width and height of the trimmed pixels in that page, the u32 trim x and y
/// and the u32 original width and height, the pivot as two f32, and the border as four u32 (left, top, right, bottom). The bytes of a <c>sprite</c> Asset are
/// <c>DNSP</c>, a u16 version (1), and the name of its frame (a u16 length and UTF-8): the runtime finds the frame by name in the atlas it depends on.
/// </summary>
internal static class AtlasFormat
{
    public const int Version = 1;

    private const int MaxNameBytes = 4096;

    public static byte[] WriteAtlas(AtlasData atlas)
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream, new UTF8Encoding(false));
        WriteMagic(writer, 'A', 'T');
        writer.Write((ushort)Version);
        writer.Write((byte)atlas.Preset);
        writer.Write((uint)atlas.Pages.Count);
        writer.Write((uint)atlas.Frames.Count);
        foreach (var page in atlas.Pages)
        {
            writer.Write((uint)page.Length);
            writer.Write(page);
        }

        foreach (var frame in atlas.Frames)
        {
            WriteName(writer, frame.Name);
            writer.Write((uint)frame.Page);
            writer.Write((uint)frame.X);
            writer.Write((uint)frame.Y);
            writer.Write((uint)frame.Width);
            writer.Write((uint)frame.Height);
            writer.Write((uint)frame.TrimX);
            writer.Write((uint)frame.TrimY);
            writer.Write((uint)frame.OriginalWidth);
            writer.Write((uint)frame.OriginalHeight);
            writer.Write(frame.PivotX);
            writer.Write(frame.PivotY);
            writer.Write((uint)frame.BorderLeft);
            writer.Write((uint)frame.BorderTop);
            writer.Write((uint)frame.BorderRight);
            writer.Write((uint)frame.BorderBottom);
        }

        writer.Flush();
        return stream.ToArray();
    }

    public static AtlasData ReadAtlas(byte[] bytes)
    {
        try
        {
            using var stream = new MemoryStream(bytes, false);
            using var reader = new BinaryReader(stream, new UTF8Encoding(false));
            ReadMagic(reader, 'A', 'T', "atlas");
            var version = reader.ReadUInt16();
            if (version != Version)
            {
                throw new InvalidDataException("The atlas is version " + version + "; this reader reads version " + Version + ".");
            }

            var preset = (AtlasPresetKind)reader.ReadByte();
            if (preset != AtlasPresetKind.Smooth && preset != AtlasPresetKind.Pixel)
            {
                throw new InvalidDataException("The atlas names preset " + (int)preset + ", which is not defined.");
            }

            var pageCount = Count(reader.ReadUInt32(), bytes.Length, 4, "pages");
            var frameCount = Count(reader.ReadUInt32(), bytes.Length, 64, "frames");
            var pages = new List<byte[]>(pageCount);
            for (var i = 0; i < pageCount; i++)
            {
                var length = Count(reader.ReadUInt32(), bytes.Length, 1, "page bytes");
                pages.Add(ReadExactly(reader, length));
            }

            var frames = new List<AtlasFrameData>(frameCount);
            for (var i = 0; i < frameCount; i++)
            {
                var name = ReadName(reader);
                var page = (int)reader.ReadUInt32();
                if (page < 0 || page >= pageCount)
                {
                    throw new InvalidDataException("The frame '" + name + "' is on page " + page + " of " + pageCount + ".");
                }

                var x = (int)reader.ReadUInt32();
                var y = (int)reader.ReadUInt32();
                var width = (int)reader.ReadUInt32();
                var height = (int)reader.ReadUInt32();
                var trimX = (int)reader.ReadUInt32();
                var trimY = (int)reader.ReadUInt32();
                var originalWidth = (int)reader.ReadUInt32();
                var originalHeight = (int)reader.ReadUInt32();
                var pivotX = reader.ReadSingle();
                var pivotY = reader.ReadSingle();
                var left = (int)reader.ReadUInt32();
                var top = (int)reader.ReadUInt32();
                var right = (int)reader.ReadUInt32();
                var bottom = (int)reader.ReadUInt32();
                frames.Add(new AtlasFrameData(name, page, x, y, width, height, trimX, trimY, originalWidth, originalHeight, pivotX, pivotY, left, top, right, bottom));
            }

            return new AtlasData(preset, pages, frames);
        }
        catch (EndOfStreamException)
        {
            throw new InvalidDataException("The atlas bytes are cut short.");
        }
    }

    public static byte[] WriteSprite(string frameName)
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream, new UTF8Encoding(false));
        WriteMagic(writer, 'S', 'P');
        writer.Write((ushort)Version);
        WriteName(writer, frameName);
        writer.Flush();
        return stream.ToArray();
    }

    public static string ReadSprite(byte[] bytes)
    {
        try
        {
            using var stream = new MemoryStream(bytes, false);
            using var reader = new BinaryReader(stream, new UTF8Encoding(false));
            ReadMagic(reader, 'S', 'P', "sprite");
            var version = reader.ReadUInt16();
            if (version != Version)
            {
                throw new InvalidDataException("The sprite is version " + version + "; this reader reads version " + Version + ".");
            }

            return ReadName(reader);
        }
        catch (EndOfStreamException)
        {
            throw new InvalidDataException("The sprite bytes are cut short.");
        }
    }

    private static void WriteMagic(BinaryWriter writer, char third, char fourth)
    {
        writer.Write((byte)'D');
        writer.Write((byte)'N');
        writer.Write((byte)third);
        writer.Write((byte)fourth);
    }

    private static void ReadMagic(BinaryReader reader, char third, char fourth, string what)
    {
        var a = reader.ReadByte();
        var b = reader.ReadByte();
        var c = reader.ReadByte();
        var d = reader.ReadByte();
        if (a != 'D' || b != 'N' || c != third || d != fourth)
        {
            throw new InvalidDataException("The bytes are not a baked " + what + ": the DN" + third + fourth + " header is missing.");
        }
    }

    private static void WriteName(BinaryWriter writer, string name)
    {
        var utf8 = new UTF8Encoding(false).GetBytes(name);
        if (utf8.Length > MaxNameBytes)
        {
            throw new InvalidDataException("The name '" + name + "' is longer than " + MaxNameBytes + " bytes.");
        }

        writer.Write((ushort)utf8.Length);
        writer.Write(utf8);
    }

    private static string ReadName(BinaryReader reader)
    {
        var length = reader.ReadUInt16();
        if (length > MaxNameBytes)
        {
            throw new InvalidDataException("A name claims " + length + " bytes.");
        }

        return new UTF8Encoding(false).GetString(ReadExactly(reader, length));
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

    private static int Count(uint value, int available, int minimumBytesEach, string what)
    {
        if (value > (uint)(available / minimumBytesEach))
        {
            throw new InvalidDataException("The atlas claims " + value + " " + what + " in " + available + " bytes.");
        }

        return (int)value;
    }
}
