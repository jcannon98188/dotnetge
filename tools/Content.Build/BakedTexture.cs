using System;
using System.Collections.Generic;
using System.IO;

namespace DotNetGE.Content.Build;

/// <summary>The pixel format of a baked texture's mip levels.</summary>
public enum BakedTextureFormat : byte
{
    /// <summary>Uncompressed RGBA8, four bytes per pixel (<c>TextureCompression=None</c>).</summary>
    Rgba8 = 0,

    /// <summary>BC4, one channel.</summary>
    Bc4 = 1,

    /// <summary>BC5, two channels.</summary>
    Bc5 = 2,

    /// <summary>BC6H, unsigned half-float RGB.</summary>
    Bc6HUnsigned = 3,

    /// <summary>BC7, RGBA.</summary>
    Bc7 = 4,
}

/// <summary>
/// The bytes of a baked <c>texture</c> Asset: a header and the mip levels in one block format, which is what the texture loader of the graphics layer reads
/// and uploads. Little-endian: the bytes <c>DNTX</c>, a u16 version (1), a u8 format, a u8 flags (bit 0: the colour is sRGB), the u32 width and height of
/// the top level, a u32 level count, then per level a u32 byte length and the bytes. A level's side is half the one before (rounded down, at least 1) and
/// its length is exactly what its format takes, so a reader needs no table to find a level.
/// </summary>
public sealed class BakedTexture
{
    private const int Version = 1;

    /// <summary>Describes a baked texture. Every level must be the length <paramref name="format"/> takes at its size.</summary>
    public BakedTexture(BakedTextureFormat format, bool isSrgb, int width, int height, IReadOnlyList<byte[]> mips)
    {
        if (mips is null)
        {
            throw new ArgumentNullException(nameof(mips));
        }

        Format = format;
        IsSrgb = isSrgb;
        Width = width;
        Height = height;
        Mips = mips;
        var problem = Validate();
        if (problem is not null)
        {
            throw new ArgumentException(problem, nameof(mips));
        }
    }

    /// <summary>The pixel format of every level.</summary>
    public BakedTextureFormat Format { get; }

    /// <summary>True when the colour channels are sRGB-encoded and the sampler should decode them.</summary>
    public bool IsSrgb { get; }

    /// <summary>The width of the top level, in pixels.</summary>
    public int Width { get; }

    /// <summary>The height of the top level, in pixels.</summary>
    public int Height { get; }

    /// <summary>The levels, the largest first.</summary>
    public IReadOnlyList<byte[]> Mips { get; }

    /// <summary>The bytes of the baked Asset.</summary>
    public byte[] ToBytes()
    {
        var length = 20;
        foreach (var mip in Mips)
        {
            length += 4 + mip.Length;
        }

        var bytes = new byte[length];
        bytes[0] = (byte)'D';
        bytes[1] = (byte)'N';
        bytes[2] = (byte)'T';
        bytes[3] = (byte)'X';
        WriteLittleEndian(bytes, 4, Version, 2);
        bytes[6] = (byte)Format;
        bytes[7] = (byte)(IsSrgb ? 1 : 0);
        WriteLittleEndian(bytes, 8, Width, 4);
        WriteLittleEndian(bytes, 12, Height, 4);
        WriteLittleEndian(bytes, 16, Mips.Count, 4);
        var position = 20;
        foreach (var mip in Mips)
        {
            WriteLittleEndian(bytes, position, mip.Length, 4);
            Array.Copy(mip, 0, bytes, position + 4, mip.Length);
            position += 4 + mip.Length;
        }

        return bytes;
    }

    /// <summary>Reads the bytes of a baked texture.</summary>
    /// <exception cref="InvalidDataException">The bytes are not a baked texture of this version or are cut short or inconsistent.</exception>
    public static BakedTexture Parse(byte[] bytes)
    {
        if (bytes is null)
        {
            throw new ArgumentNullException(nameof(bytes));
        }

        if (bytes.Length < 20 || bytes[0] != 'D' || bytes[1] != 'N' || bytes[2] != 'T' || bytes[3] != 'X')
        {
            throw new InvalidDataException("The bytes are not a baked texture: the DNTX header is missing.");
        }

        var version = ReadLittleEndian(bytes, 4, 2);
        if (version != Version)
        {
            throw new InvalidDataException("The baked texture is version " + version + "; this reader reads version " + Version + ".");
        }

        var format = (BakedTextureFormat)bytes[6];
        var width = ReadLittleEndian(bytes, 8, 4);
        var height = ReadLittleEndian(bytes, 12, 4);
        var count = ReadLittleEndian(bytes, 16, 4);
        if (count < 1 || count > 32)
        {
            throw new InvalidDataException("The baked texture claims " + count + " mip levels.");
        }

        var mips = new List<byte[]>();
        var position = 20;
        for (var i = 0; i < count; i++)
        {
            if (position + 4 > bytes.Length)
            {
                throw new InvalidDataException("The baked texture is cut short before mip level " + i + ".");
            }

            var length = ReadLittleEndian(bytes, position, 4);
            position += 4;
            if (length < 0 || length > bytes.Length - position)
            {
                throw new InvalidDataException("The baked texture is cut short inside mip level " + i + ".");
            }

            var mip = new byte[length];
            Array.Copy(bytes, position, mip, 0, length);
            mips.Add(mip);
            position += length;
        }

        if (position != bytes.Length)
        {
            throw new InvalidDataException("The baked texture has " + (bytes.Length - position) + " bytes after its last mip level.");
        }

        try
        {
            return new BakedTexture(format, (bytes[7] & 1) != 0, width, height, mips);
        }
        catch (ArgumentException exception)
        {
            throw new InvalidDataException(exception.Message);
        }
    }

    /// <summary>The bytes one level takes in <paramref name="format"/>.</summary>
    public static int LevelByteLength(BakedTextureFormat format, int width, int height)
    {
        switch (format)
        {
            case BakedTextureFormat.Rgba8:
                return width * height * 4;
            case BakedTextureFormat.Bc4:
                return BcEncoder.ByteLength(BcFormat.Bc4, width, height);
            case BakedTextureFormat.Bc5:
                return BcEncoder.ByteLength(BcFormat.Bc5, width, height);
            case BakedTextureFormat.Bc6HUnsigned:
                return BcEncoder.ByteLength(BcFormat.Bc6HUnsigned, width, height);
            case BakedTextureFormat.Bc7:
                return BcEncoder.ByteLength(BcFormat.Bc7, width, height);
            default:
                return -1;
        }
    }

    private string? Validate()
    {
        if (Width <= 0 || Height <= 0)
        {
            return "A texture has at least one pixel.";
        }

        if (LevelByteLength(Format, 1, 1) < 0)
        {
            return "The texture format " + (int)Format + " is not defined.";
        }

        if (Mips.Count < 1)
        {
            return "A texture has at least one mip level.";
        }

        for (var level = 0; level < Mips.Count; level++)
        {
            var expected = LevelByteLength(Format, Math.Max(1, Width >> level), Math.Max(1, Height >> level));
            if (Mips[level].Length != expected)
            {
                return "Mip level " + level + " holds " + Mips[level].Length + " bytes; a " + Format + " level of that size takes " + expected + ".";
            }
        }

        return null;
    }

    private static void WriteLittleEndian(byte[] buffer, int offset, int value, int size)
    {
        for (var i = 0; i < size; i++)
        {
            buffer[offset + i] = (byte)(value >> (8 * i));
        }
    }

    private static int ReadLittleEndian(byte[] buffer, int offset, int size)
    {
        var value = 0;
        for (var i = 0; i < size; i++)
        {
            value |= buffer[offset + i] << (8 * i);
        }

        return value;
    }
}
