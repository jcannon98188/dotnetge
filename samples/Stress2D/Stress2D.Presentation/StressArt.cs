using System;
using System.Collections.Generic;
using System.Globalization;

namespace Stress2D.Presentation;

/// <summary>One image of the demo's art: where it sits in the content folder and its pixels, RGBA8 row by row from the top.</summary>
/// <param name="Path">The path of the PNG in the content folder.</param>
/// <param name="Width">The width in pixels.</param>
/// <param name="Height">The height in pixels.</param>
/// <param name="Rgba">The pixels.</param>
public sealed record StressImage(string Path, int Width, int Height, byte[] Rgba);

/// <summary>
/// The art of the stress demo, drawn by code so the sample carries no image files: the four frames of the swarm's flipbook (a diamond whose bright quarter turns), a ball, a solid square for the counter's backing and the
/// glyphs of <see cref="StressFont"/>. Each image is a handful of pixels, so a frame of the demo reads a few sprites' worth of texture however many of them it draws.
/// </summary>
public static class StressArt
{
    /// <summary>Image pixels to a world unit for the swarm: its 8 pixel images are a quarter of a unit across.</summary>
    public const float SwarmPixelsPerUnit = 32f;

    /// <summary>Image pixels to a world unit for a ball: its 8 pixel image is the ball's diameter, 0.4 units.</summary>
    public const float BallPixelsPerUnit = 20f;

    /// <summary>Image pixels to a world unit for the glyphs: a 3 by 5 glyph is 0.3 by 0.5 units, so 4 screen pixels to a glyph pixel on a 720 pixel tall target.</summary>
    public const float GlyphPixelsPerUnit = 10f;

    /// <summary>Image pixels to a world unit for the backing square, which is stretched by its transform.</summary>
    public const float PanelPixelsPerUnit = 1f;

    /// <summary>The side of the backing square in pixels, which is also its side in world units at <see cref="PanelPixelsPerUnit"/> before it is stretched.</summary>
    public const int PanelSize = 2;

    /// <summary>The name of the ball's sprite in the atlas.</summary>
    public const string BallName = "sprites/ball";

    /// <summary>The name of the backing square's sprite in the atlas.</summary>
    public const string PanelName = "sprites/panel";

    /// <summary>The name of frame <paramref name="frame"/> of the swarm's flipbook in the atlas.</summary>
    public static string SwarmName(int frame) => "sprites/swarm" + frame.ToString(CultureInfo.InvariantCulture);

    /// <summary>The name of the glyph at <paramref name="index"/> of <see cref="StressFont.Characters"/> in the atlas.</summary>
    public static string GlyphName(int index) => "sprites/glyph-" + index.ToString("D2", CultureInfo.InvariantCulture);

    /// <summary>Every image of the demo, glyphs without ink excepted.</summary>
    public static IReadOnlyList<StressImage> Images()
    {
        var images = new List<StressImage>();
        for (var f = 0; f < StressRules.FlipbookFrames; f++)
        {
            images.Add(new StressImage(SwarmName(f) + ".png", 8, 8, Swarm(f)));
        }

        images.Add(new StressImage(BallName + ".png", 8, 8, Ball()));
        var panel = new byte[PanelSize * PanelSize * 4];
        Array.Fill(panel, (byte)255);
        images.Add(new StressImage(PanelName + ".png", PanelSize, PanelSize, panel));
        for (var g = 0; g < StressFont.Characters.Length; g++)
        {
            if (StressFont.HasInk(g))
            {
                images.Add(new StressImage(GlyphName(g) + ".png", StressFont.GlyphWidth, StressFont.GlyphHeight, Glyph(g)));
            }
        }

        return images;
    }

    /// <summary>The diamond of frame <paramref name="frame"/>: blue, with the quarter that is <paramref name="frame"/> places round from the top right turned gold.</summary>
    private static byte[] Swarm(int frame)
    {
        // Quarters in the order they are lit as the flipbook turns: top right, bottom right, bottom left, top left.
        var pixels = new byte[8 * 8 * 4];
        for (var y = 0; y < 8; y++)
        {
            for (var x = 0; x < 8; x++)
            {
                var dx = (2 * x) - 7;
                var dy = (2 * y) - 7;
                if (Math.Abs(dx) + Math.Abs(dy) > 7)
                {
                    continue;
                }

                var quarter = dx >= 0 ? (dy < 0 ? 0 : 1) : (dy >= 0 ? 2 : 3);
                var lit = quarter == (frame % StressRules.FlipbookFrames);
                Set(pixels, (y * 8) + x, lit ? (byte)255 : (byte)70, lit ? (byte)215 : (byte)170, lit ? (byte)90 : (byte)255);
            }
        }

        return pixels;
    }

    private static byte[] Ball()
    {
        var pixels = new byte[8 * 8 * 4];
        for (var y = 0; y < 8; y++)
        {
            for (var x = 0; x < 8; x++)
            {
                var dx = (2 * x) - 7;
                var dy = (2 * y) - 7;
                var d = (dx * dx) + (dy * dy);
                if (d > 49)
                {
                    continue;
                }

                // A lit upper left and a darker rim, so a pile of balls reads as balls.
                var shade = d > 36 ? (byte)170 : (dx + dy < -3 ? (byte)255 : (byte)225);
                Set(pixels, (y * 8) + x, shade, shade, shade);
            }
        }

        return pixels;
    }

    private static byte[] Glyph(int index)
    {
        var pixels = new byte[StressFont.GlyphWidth * StressFont.GlyphHeight * 4];
        for (var y = 0; y < StressFont.GlyphHeight; y++)
        {
            for (var x = 0; x < StressFont.GlyphWidth; x++)
            {
                if (StressFont.Pixel(index, x, y))
                {
                    Set(pixels, (y * StressFont.GlyphWidth) + x, 255, 255, 255);
                }
            }
        }

        return pixels;
    }

    private static void Set(byte[] pixels, int pixel, byte r, byte g, byte b)
    {
        pixels[pixel * 4] = r;
        pixels[(pixel * 4) + 1] = g;
        pixels[(pixel * 4) + 2] = b;
        pixels[(pixel * 4) + 3] = 255;
    }
}
