using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;

namespace DotNetGE.Graphics;

/// <summary>The pixel format of a baked texture's levels, as the baker writes it (<c>BakedTextureFormat</c> in the Content Build).</summary>
internal enum BakedPixelFormat : byte
{
    Rgba8 = 0,
    Bc4 = 1,
    Bc5 = 2,
    Bc6HUnsigned = 3,
    Bc7 = 4,
}

/// <summary>A baked texture read back: its format, colour space, size and the bytes of each level.</summary>
internal sealed class BakedTextureData
{
    public BakedTextureData(BakedPixelFormat format, bool isSrgb, int width, int height, IReadOnlyList<byte[]> mips)
    {
        Format = format;
        IsSrgb = isSrgb;
        Width = width;
        Height = height;
        Mips = mips;
    }

    public BakedPixelFormat Format { get; }

    public bool IsSrgb { get; }

    public int Width { get; }

    public int Height { get; }

    public IReadOnlyList<byte[]> Mips { get; }
}

/// <summary>
/// Reads the bytes of a baked <c>texture</c> (the layout is documented on <c>BakedTexture</c> in the Content Build): <c>DNTX</c>, a u16 version (1), a u8 format, a u8 flags (bit 0 sRGB),
/// the u32 width and height of the top level, a u32 level count, then per level a u32 length and the bytes. A Case holds this reader equal to the baker's writer.
/// </summary>
internal static class BakedTextureReader
{
    private const int Version = 1;
    private const int HeaderLength = 20;

    public static BakedTextureData Read(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length < HeaderLength || bytes[0] != 'D' || bytes[1] != 'N' || bytes[2] != 'T' || bytes[3] != 'X')
        {
            throw new InvalidDataException("The bytes are not a baked texture: the DNTX header is missing.");
        }

        var version = BinaryPrimitives.ReadUInt16LittleEndian(bytes[4..]);
        if (version != Version)
        {
            throw new InvalidDataException($"The baked texture is version {version}; this reader reads version {Version}.");
        }

        var format = (BakedPixelFormat)bytes[6];
        var isSrgb = (bytes[7] & 1) != 0;
        var width = BinaryPrimitives.ReadUInt32LittleEndian(bytes[8..]);
        var height = BinaryPrimitives.ReadUInt32LittleEndian(bytes[12..]);
        var count = BinaryPrimitives.ReadUInt32LittleEndian(bytes[16..]);
        if (width == 0 || height == 0 || width > 65536 || height > 65536)
        {
            throw new InvalidDataException($"The baked texture claims a size of {width}x{height}.");
        }

        if (count is < 1 or > 32)
        {
            throw new InvalidDataException($"The baked texture claims {count} mip levels.");
        }

        var mips = new byte[count][];
        var position = HeaderLength;
        for (var level = 0; level < mips.Length; level++)
        {
            if (position + 4 > bytes.Length)
            {
                throw new InvalidDataException($"The baked texture is cut short before mip level {level}.");
            }

            var length = BinaryPrimitives.ReadUInt32LittleEndian(bytes[position..]);
            position += 4;
            if (length > bytes.Length - position)
            {
                throw new InvalidDataException($"The baked texture is cut short inside mip level {level}.");
            }

            mips[level] = bytes.Slice(position, (int)length).ToArray();
            position += (int)length;
        }

        return new BakedTextureData(format, isSrgb, (int)width, (int)height, mips);
    }
}
