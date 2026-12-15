using System;

namespace DotNetGE.Content.Cases;

/// <summary>Synthetic source images and the error measure the BC Cases use. Everything is integer arithmetic, so every host builds the same pixels.</summary>
internal static class BcImages
{
    /// <summary>
    /// The named tolerances (see the Content.Build README): a decoded BC texture must stay at or above these peak signal-to-noise ratios, in decibels, against
    /// its source. They are set from the measured quality of the encoder on <see cref="Color"/>, <see cref="Normals"/>, <see cref="Mask"/> and <see cref="Hdr"/>
    /// with a margin, and a regression in the encoder is a failing Case.
    /// </summary>
    public const double Bc7MinPsnrDb = 42.0;

    public const double Bc5MinPsnrDb = 55.0;

    public const double Bc4MinPsnrDb = 46.0;

    public const double Bc6HMinPsnrDb = 38.0;

    /// <summary>A colour image with smooth gradients, a hard-edged disc and an alpha ramp: the shapes a texture has.</summary>
    public static byte[] Color(int width, int height)
    {
        var pixels = new byte[width * height * 4];
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                var o = ((y * width) + x) * 4;
                var inDisc = (((x - (width / 2)) * (x - (width / 2))) + ((y - (height / 2)) * (y - (height / 2)))) < (width * height / 10);
                pixels[o + 0] = (byte)(inDisc ? 230 : (x * 255) / Math.Max(1, width - 1));
                pixels[o + 1] = (byte)(inDisc ? 40 + ((y * 60) / height) : (y * 255) / Math.Max(1, height - 1));
                pixels[o + 2] = (byte)(inDisc ? 30 : 255 - (((x + y) * 255) / Math.Max(1, width + height - 2)));
                pixels[o + 3] = (byte)(128 + (((x * 127) / Math.Max(1, width - 1))));
            }
        }

        return pixels;
    }

    /// <summary>A tangent-space normal map: the red and green channels hold a gently curved surface, blue and alpha are unused.</summary>
    public static byte[] Normals(int width, int height)
    {
        var pixels = new byte[width * height * 4];
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                var o = ((y * width) + x) * 4;
                var dx = x - (width / 2);
                var dy = y - (height / 2);
                pixels[o + 0] = (byte)(128 + Math.Max(-100, Math.Min(100, dx * 3)));
                pixels[o + 1] = (byte)(128 + Math.Max(-100, Math.Min(100, ((dy * 2) + (dx / 2)))));
                pixels[o + 2] = 255;
                pixels[o + 3] = 255;
            }
        }

        return pixels;
    }

    /// <summary>A single-channel mask in the red channel: soft ramps with a few hard steps.</summary>
    public static byte[] Mask(int width, int height)
    {
        var pixels = new byte[width * height * 4];
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                var o = ((y * width) + x) * 4;
                var value = ((x / 8) + (y / 8)) % 3 == 0 ? 255 : (x * 200 / Math.Max(1, width - 1)) + (y % 50);
                pixels[o + 0] = (byte)value;
                pixels[o + 1] = (byte)(255 - value);
                pixels[o + 2] = 0;
                pixels[o + 3] = 255;
            }
        }

        return pixels;
    }

    /// <summary>A linear-light image in half floats, three per pixel, in [0, 1] with a bright smooth highlight.</summary>
    public static ushort[] Hdr(int width, int height)
    {
        var halves = new ushort[width * height * 3];
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                var o = ((y * width) + x) * 3;
                var glow = 1f - (((((x - (width / 3)) * (x - (width / 3))) + ((y - (height / 2)) * (y - (height / 2)))) * 1f) / (width * width));
                halves[o + 0] = FloatToHalf(Math.Max(0f, glow));
                halves[o + 1] = FloatToHalf((x * 0.9f) / Math.Max(1, width - 1));
                halves[o + 2] = FloatToHalf(0.05f + ((y * 0.25f) / Math.Max(1, height - 1)));
            }
        }

        return halves;
    }

    /// <summary>Converts a non-negative float below 65504 to half bits by truncation (the sources here are not near a rounding edge that matters).</summary>
    public static ushort FloatToHalf(float value)
    {
        if (value <= 0f)
        {
            return 0;
        }

        var bits = BitConverter.ToInt32(BitConverter.GetBytes(value), 0);
        var exponent = ((bits >> 23) & 0xFF) - 127 + 15;
        var mantissa = bits & 0x7FFFFF;
        if (exponent <= 0)
        {
            return (ushort)(((mantissa | 0x800000) >> (14 - exponent)) & 0x3FF);
        }

        return (ushort)((exponent << 10) | (mantissa >> 13));
    }

    /// <summary>The peak signal-to-noise ratio, in decibels, of <paramref name="actual"/> against <paramref name="expected"/>, over the given channels of an interleaved image. Identical images give infinity.</summary>
    public static double Psnr(byte[] expected, int expectedStride, byte[] actual, int actualStride, int pixels, params int[] channels)
    {
        double squared = 0;
        foreach (var channel in channels)
        {
            for (var i = 0; i < pixels; i++)
            {
                double difference = expected[(i * expectedStride) + channel] - actual[(i * actualStride) + channel];
                squared += difference * difference;
            }
        }

        var mean = squared / (pixels * channels.Length);
        return mean == 0 ? double.PositiveInfinity : 10 * Math.Log10(255.0 * 255.0 / mean);
    }

    /// <summary>The peak signal-to-noise ratio of a float image against the half-float source it was made from, with a peak of 1.0.</summary>
    public static double Psnr(ushort[] expectedHalves, float[] actual)
    {
        double squared = 0;
        for (var i = 0; i < expectedHalves.Length; i++)
        {
            double difference = BcDecoder.HalfToSingle(expectedHalves[i]) - actual[i];
            squared += difference * difference;
        }

        var mean = squared / expectedHalves.Length;
        return mean == 0 ? double.PositiveInfinity : 10 * Math.Log10(1.0 / mean);
    }
}
