using System;
using System.Collections.Generic;

namespace DotNetGE.Content.Build;

/// <summary>
/// Builds the mip chain of an image: each level is half the size of the one above (rounded down, never below one pixel) down to 1x1, every pixel the
/// rounded average of the 2x2 block above it. It is integer arithmetic, so the chain is the same on every host. The averaging is on the stored values
/// (sRGB colour is not linearised first) and a normal map is not renormalised; a texture that needs better sets its own import settings once the importer
/// grows them. A side of odd length drops its last row or column from the average.
/// </summary>
public static class MipChain
{
    /// <summary>The image itself followed by every smaller level.</summary>
    public static IReadOnlyList<RgbaImage> Generate(RgbaImage image)
    {
        if (image is null)
        {
            throw new ArgumentNullException(nameof(image));
        }

        var levels = new List<RgbaImage> { image };
        var current = image;
        while (current.Width > 1 || current.Height > 1)
        {
            current = Halve(current);
            levels.Add(current);
        }

        return levels;
    }

    private static RgbaImage Halve(RgbaImage source)
    {
        var width = Math.Max(1, source.Width / 2);
        var height = Math.Max(1, source.Height / 2);
        var pixels = new byte[width * height * 4];
        for (var y = 0; y < height; y++)
        {
            var y0 = Math.Min(y * 2, source.Height - 1);
            var y1 = Math.Min((y * 2) + 1, source.Height - 1);
            for (var x = 0; x < width; x++)
            {
                var x0 = Math.Min(x * 2, source.Width - 1);
                var x1 = Math.Min((x * 2) + 1, source.Width - 1);
                for (var c = 0; c < 4; c++)
                {
                    var sum = source.Pixels[(((y0 * source.Width) + x0) * 4) + c]
                        + source.Pixels[(((y0 * source.Width) + x1) * 4) + c]
                        + source.Pixels[(((y1 * source.Width) + x0) * 4) + c]
                        + source.Pixels[(((y1 * source.Width) + x1) * 4) + c];
                    pixels[(((y * width) + x) * 4) + c] = (byte)((sum + 2) >> 2);
                }
            }
        }

        return new RgbaImage(width, height, pixels);
    }
}
