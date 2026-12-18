using System;
using System.IO;

namespace DotNetGE.Graphics;

/// <summary>
/// Decodes the block formats the baker writes (BC4, BC5 and BC7 in mode 6, ADR 0023) to plain bytes, for a Device that cannot sample them: the browser on a GPU without <c>texture-compression-bc</c> (ADR 0037).
/// A block is 4x4 pixels, read row by row; an image whose size is not a multiple of four keeps only the pixels it has from the blocks on its right and bottom edge.
/// It is written from the D3D11 functional specification's BC chapters and reads only the one BC7 mode the baker emits, so a block in another mode is refused by name.
/// </summary>
internal static class BlockDecoder
{
    private static readonly int[] Weights4 = [0, 4, 9, 13, 17, 21, 26, 30, 34, 38, 43, 47, 51, 55, 60, 64];

    /// <summary>The bytes the blocks of a <paramref name="width"/> by <paramref name="height"/> image take, at <paramref name="blockBytes"/> a block.</summary>
    public static long BlockBytes(int width, int height, int blockBytes) => (long)((width + 3) / 4) * ((height + 3) / 4) * blockBytes;

    /// <summary>Decodes BC4 blocks (8 bytes each) to one byte per pixel.</summary>
    public static byte[] DecodeBc4(ReadOnlySpan<byte> blocks, int width, int height)
    {
        Check(blocks, width, height, 8);
        var pixels = new byte[width * height];
        DecodeChannel(blocks, width, height, 8, 0, pixels, 1, 0);
        return pixels;
    }

    /// <summary>Decodes BC5 blocks (16 bytes each, a BC4 block for red then one for green) to two bytes, red and green, per pixel.</summary>
    public static byte[] DecodeBc5(ReadOnlySpan<byte> blocks, int width, int height)
    {
        Check(blocks, width, height, 16);
        var pixels = new byte[width * height * 2];
        DecodeChannel(blocks, width, height, 16, 0, pixels, 2, 0);
        DecodeChannel(blocks, width, height, 16, 8, pixels, 2, 1);
        return pixels;
    }

    /// <summary>Decodes BC7 blocks (16 bytes each, all in mode 6) to four bytes, red, green, blue and alpha, per pixel.</summary>
    public static byte[] DecodeBc7(ReadOnlySpan<byte> blocks, int width, int height)
    {
        Check(blocks, width, height, 16);
        var pixels = new byte[width * height * 4];
        var across = (width + 3) / 4;
        var down = (height + 3) / 4;
        Span<int> low = stackalloc int[4];
        Span<int> high = stackalloc int[4];
        for (var by = 0; by < down; by++)
        {
            for (var bx = 0; bx < across; bx++)
            {
                var block = blocks.Slice(((by * across) + bx) * 16, 16);
                var at = 0;
                var mode = 0;
                while (mode < 8 && Bits(block, ref at, 1) == 0)
                {
                    mode++;
                }

                if (mode != 6)
                {
                    throw new InvalidDataException($"The BC7 block at ({bx}, {by}) is in mode {mode}; the engine reads only mode 6, the one the baker writes, when it has to decode a block texture itself.");
                }

                for (var channel = 0; channel < 4; channel++)
                {
                    low[channel] = Bits(block, ref at, 7);
                    high[channel] = Bits(block, ref at, 7);
                }

                var lowP = Bits(block, ref at, 1);
                var highP = Bits(block, ref at, 1);
                for (var channel = 0; channel < 4; channel++)
                {
                    low[channel] = (low[channel] << 1) | lowP;
                    high[channel] = (high[channel] << 1) | highP;
                }

                for (var p = 0; p < 16; p++)
                {
                    var weight = Weights4[Bits(block, ref at, p == 0 ? 3 : 4)];
                    var x = (bx * 4) + (p & 3);
                    var y = (by * 4) + (p >> 2);
                    if (x >= width || y >= height)
                    {
                        continue;
                    }

                    var target = ((y * width) + x) * 4;
                    for (var channel = 0; channel < 4; channel++)
                    {
                        pixels[target + channel] = (byte)(((low[channel] * (64 - weight)) + (high[channel] * weight) + 32) >> 6);
                    }
                }
            }
        }

        return pixels;
    }

    private static void Check(ReadOnlySpan<byte> blocks, int width, int height, int blockBytes)
    {
        var expected = BlockBytes(width, height, blockBytes);
        if (blocks.Length != expected)
        {
            throw new InvalidDataException($"The block texture has {blocks.Length} bytes where {expected} were expected for {width}x{height}.");
        }
    }

    private static int Bits(ReadOnlySpan<byte> block, ref int at, int count)
    {
        var value = 0;
        for (var i = 0; i < count; i++)
        {
            value |= ((block[at >> 3] >> (at & 7)) & 1) << i;
            at++;
        }

        return value;
    }

    /// <summary>One BC4 block per 4x4 pixels, starting <paramref name="offset"/> bytes into each <paramref name="blockBytes"/>-byte block, written into <paramref name="channel"/> of each pixel of <paramref name="pixels"/>.</summary>
    private static void DecodeChannel(ReadOnlySpan<byte> blocks, int width, int height, int blockBytes, int offset, byte[] pixels, int channels, int channel)
    {
        var across = (width + 3) / 4;
        var down = (height + 3) / 4;
        Span<int> palette = stackalloc int[8];
        for (var by = 0; by < down; by++)
        {
            for (var bx = 0; bx < across; bx++)
            {
                var block = blocks.Slice((((by * across) + bx) * blockBytes) + offset, 8);
                int e0 = block[0], e1 = block[1];
                palette[0] = e0;
                palette[1] = e1;
                if (e0 > e1)
                {
                    for (var k = 1; k <= 6; k++)
                    {
                        palette[1 + k] = (((7 - k) * e0) + (k * e1)) / 7;
                    }
                }
                else
                {
                    for (var k = 1; k <= 4; k++)
                    {
                        palette[1 + k] = (((5 - k) * e0) + (k * e1)) / 5;
                    }

                    palette[6] = 0;
                    palette[7] = 255;
                }

                ulong indices = 0;
                for (var i = 0; i < 6; i++)
                {
                    indices |= (ulong)block[2 + i] << (8 * i);
                }

                for (var p = 0; p < 16; p++)
                {
                    var x = (bx * 4) + (p & 3);
                    var y = (by * 4) + (p >> 2);
                    if (x < width && y < height)
                    {
                        pixels[(((y * width) + x) * channels) + channel] = (byte)palette[(int)((indices >> (3 * p)) & 7)];
                    }
                }
            }
        }
    }
}
