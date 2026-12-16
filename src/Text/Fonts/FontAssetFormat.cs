using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace DotNetGE.Text.Fonts;

/// <summary>One face of a baked Font Family: the Asset of the font and the weight and slant it stands for.</summary>
internal readonly struct FontFaceEntry
{
    internal FontFaceEntry(ulong font, int weight, bool italic)
    {
        Font = font;
        Weight = weight;
        Italic = italic;
    }

    /// <summary>The Asset Id of the font file (or of the TrueType collection face).</summary>
    internal ulong Font { get; }

    /// <summary>The weight, 1 to 1000.</summary>
    internal int Weight { get; }

    /// <summary>Whether the face is italic.</summary>
    internal bool Italic { get; }
}

/// <summary>One entry of a baked Font Stack: a Font Family or a bare font standing for a one-face family, and the locales it is limited to.</summary>
internal readonly struct FontStackItem
{
    internal FontStackItem(ulong asset, bool bareFont, string[] locales)
    {
        Asset = asset;
        BareFont = bareFont;
        Locales = locales;
    }

    /// <summary>The Asset Id of the Font Family, or of the font when <see cref="BareFont"/>.</summary>
    internal ulong Asset { get; }

    /// <summary>True when the entry names a font file, which is an implicit one-face family of weight 400.</summary>
    internal bool BareFont { get; }

    /// <summary>The locales the entry applies to; empty means every locale.</summary>
    internal string[] Locales { get; }
}

/// <summary>
/// The baked byte formats of Font Families and Font Stacks (ADR 0024). The baker and the runtime loaders compile this one file, so the bytes one writes are
/// the bytes the other reads. Keep it internal and free of APIs newer than netstandard2.0. Layout: a four-byte marker, a u16 version, a u16 entry count,
/// then the entries; integers are little-endian and strings are a u16 length and UTF-8.
/// </summary>
internal static class FontAssetFormat
{
    internal const ushort Version = 1;

    private static readonly byte[] FamilyMagic = { (byte)'D', (byte)'N', (byte)'F', (byte)'M' };
    private static readonly byte[] StackMagic = { (byte)'D', (byte)'N', (byte)'F', (byte)'S' };

    internal static byte[] WriteFamily(IReadOnlyList<FontFaceEntry> faces)
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream, new UTF8Encoding(false));
        writer.Write(FamilyMagic);
        writer.Write(Version);
        writer.Write((ushort)faces.Count);
        foreach (var face in faces)
        {
            writer.Write(face.Font);
            writer.Write((ushort)face.Weight);
            writer.Write(face.Italic ? (byte)1 : (byte)0);
        }

        writer.Flush();
        return stream.ToArray();
    }

    internal static FontFaceEntry[] ReadFamily(byte[] data)
    {
        var position = Header(data, FamilyMagic, "Font Family", out var count);
        var faces = new FontFaceEntry[count];
        for (var i = 0; i < faces.Length; i++)
        {
            var font = U64(data, ref position);
            var weight = U16(data, ref position);
            var italic = U8(data, ref position) != 0;
            faces[i] = new FontFaceEntry(font, weight, italic);
        }

        End(data, position, "Font Family");
        return faces;
    }

    internal static byte[] WriteStack(IReadOnlyList<FontStackItem> items)
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream, new UTF8Encoding(false));
        writer.Write(StackMagic);
        writer.Write(Version);
        writer.Write((ushort)items.Count);
        foreach (var item in items)
        {
            writer.Write(item.Asset);
            writer.Write(item.BareFont ? (byte)1 : (byte)0);
            writer.Write((ushort)item.Locales.Length);
            foreach (var locale in item.Locales)
            {
                var bytes = Encoding.UTF8.GetBytes(locale);
                writer.Write((ushort)bytes.Length);
                writer.Write(bytes);
            }
        }

        writer.Flush();
        return stream.ToArray();
    }

    internal static FontStackItem[] ReadStack(byte[] data)
    {
        var position = Header(data, StackMagic, "Font Stack", out var count);
        var items = new FontStackItem[count];
        for (var i = 0; i < items.Length; i++)
        {
            var asset = U64(data, ref position);
            var bare = U8(data, ref position) != 0;
            var localeCount = U16(data, ref position);
            var locales = new string[localeCount];
            for (var l = 0; l < locales.Length; l++)
            {
                var length = U16(data, ref position);
                if (length > data.Length - position)
                {
                    throw new InvalidDataException("The baked Font Stack is cut short in the middle of a locale.");
                }

                locales[l] = Encoding.UTF8.GetString(data, position, length);
                position += length;
            }

            items[i] = new FontStackItem(asset, bare, locales);
        }

        End(data, position, "Font Stack");
        return items;
    }

    private static int Header(byte[] data, byte[] magic, string what, out int count)
    {
        if (data.Length < 8 || data[0] != magic[0] || data[1] != magic[1] || data[2] != magic[2] || data[3] != magic[3])
        {
            throw new InvalidDataException("The bytes are not a baked " + what + " (the " + Encoding.ASCII.GetString(magic) + " marker is missing).");
        }

        var version = data[4] | (data[5] << 8);
        if (version != Version)
        {
            throw new InvalidDataException("The baked " + what + " is version " + version + "; this engine reads version " + Version + ".");
        }

        count = data[6] | (data[7] << 8);
        return 8;
    }

    private static void End(byte[] data, int position, string what)
    {
        if (position != data.Length)
        {
            throw new InvalidDataException("The baked " + what + " has " + (data.Length - position) + " unexpected bytes after its last entry.");
        }
    }

    private static void Need(byte[] data, int position, int count)
    {
        if (data.Length - position < count)
        {
            throw new InvalidDataException("The baked font data is cut short.");
        }
    }

    private static int U8(byte[] data, ref int position)
    {
        Need(data, position, 1);
        return data[position++];
    }

    private static int U16(byte[] data, ref int position)
    {
        Need(data, position, 2);
        var value = data[position] | (data[position + 1] << 8);
        position += 2;
        return value;
    }

    private static ulong U64(byte[] data, ref int position)
    {
        Need(data, position, 8);
        ulong value = 0;
        for (var i = 7; i >= 0; i--)
        {
            value = (value << 8) | data[position + i];
        }

        position += 8;
        return value;
    }
}
