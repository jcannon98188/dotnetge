using System;

namespace DotNetGE.Content.Build;

/// <summary>An 8-bit RGBA image: four bytes per pixel (red, green, blue, alpha), rows from the top, no padding.</summary>
public sealed class RgbaImage
{
    /// <summary>Wraps <paramref name="pixels"/>, which must hold exactly <c>width * height * 4</c> bytes. The array is used as is, not copied.</summary>
    public RgbaImage(int width, int height, byte[] pixels)
    {
        if (width <= 0 || height <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(width), "An image has at least one pixel.");
        }

        Pixels = pixels ?? throw new ArgumentNullException(nameof(pixels));
        if (pixels.Length != width * height * 4)
        {
            throw new ArgumentException("A " + width + "x" + height + " RGBA8 image holds " + (width * height * 4) + " bytes, not " + pixels.Length + ".", nameof(pixels));
        }

        Width = width;
        Height = height;
    }

    /// <summary>The width in pixels.</summary>
    public int Width { get; }

    /// <summary>The height in pixels.</summary>
    public int Height { get; }

    /// <summary>The pixels.</summary>
    public byte[] Pixels { get; }
}
