using System;

namespace DotNetGE.Content.Build;

/// <summary>The block formats of the BC family the baker can write.</summary>
public enum BcFormat
{
    /// <summary>BC4 (unsigned): one 8-bit channel, 8 bytes per 4x4 block.</summary>
    Bc4 = 1,

    /// <summary>BC5 (unsigned): two 8-bit channels, 16 bytes per block; the format for tangent-space normals.</summary>
    Bc5 = 2,

    /// <summary>BC6H (unsigned float): three half-float channels, 16 bytes per block; the format for HDR colour.</summary>
    Bc6HUnsigned = 3,

    /// <summary>BC7: four 8-bit channels, 16 bytes per block; the format for colour with or without alpha.</summary>
    Bc7 = 4,
}

/// <summary>
/// The managed BC encoder (ADR 0023). Every method is a pure function of its pixels: the output is byte-identical whenever and wherever it runs, which is
/// what lets a re-bake reproduce a Content Pack bit for bit. Blocks are written row by row, left to right, each 4x4 block taking its pixels from the
/// source with the edge replicated when the image is not a multiple of four. Quality targets are named in this project's README.
/// </summary>
public static partial class BcEncoder
{
    /// <summary>The bytes one 4x4 block of <paramref name="format"/> takes.</summary>
    public static int BlockBytes(BcFormat format) => format == BcFormat.Bc4 ? 8 : 16;

    /// <summary>The bytes the blocks of a <paramref name="width"/> by <paramref name="height"/> image of <paramref name="format"/> take.</summary>
    public static int ByteLength(BcFormat format, int width, int height) => ((width + 3) / 4) * ((height + 3) / 4) * BlockBytes(format);

    /// <summary>Encodes the red channel of an RGBA8 image as BC4.</summary>
    public static byte[] EncodeBc4(byte[] rgba, int width, int height) => EncodeChannels(rgba, width, height, 1, 8);

    /// <summary>Encodes the red and green channels of an RGBA8 image as BC5.</summary>
    public static byte[] EncodeBc5(byte[] rgba, int width, int height) => EncodeChannels(rgba, width, height, 2, 16);

    private static byte[] EncodeChannels(byte[] rgba, int width, int height, int channels, int blockBytes)
    {
        CheckImage(rgba, width, height, 4);
        var blocksX = (width + 3) / 4;
        var blocksY = (height + 3) / 4;
        var output = new byte[blocksX * blocksY * blockBytes];
        var values = new int[16];
        for (var by = 0; by < blocksY; by++)
        {
            for (var bx = 0; bx < blocksX; bx++)
            {
                var offset = ((by * blocksX) + bx) * blockBytes;
                for (var channel = 0; channel < channels; channel++)
                {
                    for (var p = 0; p < 16; p++)
                    {
                        var x = Math.Min((bx * 4) + (p & 3), width - 1);
                        var y = Math.Min((by * 4) + (p >> 2), height - 1);
                        values[p] = rgba[(((y * width) + x) * 4) + channel];
                    }

                    EncodeBc4Block(values, output, offset + (channel * 8));
                }
            }
        }

        return output;
    }

    internal static void CheckImage(Array pixels, int width, int height, int stride)
    {
        if (pixels is null)
        {
            throw new ArgumentNullException(nameof(pixels));
        }

        if (width <= 0 || height <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(width), "An image has at least one pixel.");
        }

        if (pixels.Length != width * height * stride)
        {
            throw new ArgumentException("The pixel array is " + pixels.Length + " long; a " + width + "x" + height + " image of " + stride + " values per pixel needs " + (width * height * stride) + ".", nameof(pixels));
        }
    }

    /// <summary>
    /// One BC4 block from 16 values. It tries the 8-value form (the endpoints are the extremes) and, when the block holds a 0 or a 255, the 6-value form with
    /// those two as the extra palette entries, and keeps whichever has the smaller squared error, the 8-value form on a tie.
    /// </summary>
    private static void EncodeBc4Block(int[] values, byte[] output, int offset)
    {
        int min = 255, max = 0;
        var hasExtreme = false;
        for (var i = 0; i < 16; i++)
        {
            min = Math.Min(min, values[i]);
            max = Math.Max(max, values[i]);
            hasExtreme |= values[i] == 0 || values[i] == 255;
        }

        var palette = new int[8];
        var indices = new int[16];
        var bestError = int.MaxValue;
        int bestE0 = 0, bestE1 = 0;
        var bestIndices = new int[16];

        if (max > min)
        {
            BuildBc4Palette(palette, max, min);
            var error = AssignBc4(values, palette, indices);
            bestError = error;
            bestE0 = max;
            bestE1 = min;
            Array.Copy(indices, bestIndices, 16);
        }

        if (max == min || hasExtreme)
        {
            // The 6-value form: endpoints are the extremes of the values that are not 0 or 255 (those two are in the palette already).
            int low = 255, high = 0;
            for (var i = 0; i < 16; i++)
            {
                if (values[i] != 0 && values[i] != 255)
                {
                    low = Math.Min(low, values[i]);
                    high = Math.Max(high, values[i]);
                }
            }

            if (low > high)
            {
                low = high = min == max ? min : 0;
            }

            BuildBc4Palette(palette, low, high);
            var error = AssignBc4(values, palette, indices);
            if (error < bestError)
            {
                bestError = error;
                bestE0 = low;
                bestE1 = high;
                Array.Copy(indices, bestIndices, 16);
            }
        }

        output[offset] = (byte)bestE0;
        output[offset + 1] = (byte)bestE1;
        ulong bits = 0;
        for (var i = 0; i < 16; i++)
        {
            bits |= (ulong)bestIndices[i] << (3 * i);
        }

        for (var i = 0; i < 6; i++)
        {
            output[offset + 2 + i] = (byte)(bits >> (8 * i));
        }
    }

    /// <summary>The palette the decoder derives from two endpoints: eight values when <paramref name="e0"/> is the larger, otherwise six plus 0 and 255.</summary>
    private static void BuildBc4Palette(int[] palette, int e0, int e1)
    {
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
    }

    /// <summary>Picks the nearest palette entry for every value (the lowest index on a tie) and returns the squared error.</summary>
    private static int AssignBc4(int[] values, int[] palette, int[] indices)
    {
        var total = 0;
        for (var i = 0; i < 16; i++)
        {
            var best = 0;
            var bestDistance = int.MaxValue;
            for (var k = 0; k < 8; k++)
            {
                var distance = Math.Abs(values[i] - palette[k]);
                if (distance < bestDistance)
                {
                    bestDistance = distance;
                    best = k;
                }
            }

            indices[i] = best;
            total += bestDistance * bestDistance;
        }

        return total;
    }
}
