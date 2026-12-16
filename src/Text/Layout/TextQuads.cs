using System;
using System.Collections.Generic;
using DotNetGE.Text.Atlas;

namespace DotNetGE.Text.Layout;

/// <summary>
/// One glyph to draw: its rectangle on the target in pixels (Y down), the texel rectangle it reads from its atlas page, its colour as
/// <c>0xRRGGBBAA</c> and the factor between a texel of the page and a pixel of the target (1 for a bitmap atlas, below or above 1 for an MTSDF atlas).
/// </summary>
internal readonly record struct GlyphQuad(float X0, float Y0, float X1, float Y1, int TexX, int TexY, int TexWidth, int TexHeight, uint Color, int PageId, float Scale);

/// <summary>Turns a Text Layout into the glyph quads of one Frame, asking the Glyph Atlas for every glyph it has not stored yet (ADR 0015).</summary>
internal static class TextQuads
{
    /// <summary>The size an MTSDF atlas generates its fields at, in pixels per em; text of any size scales these.</summary>
    public const float DefaultFieldSize = 32f;

    /// <summary>
    /// Appends a quad for every glyph of <paramref name="layout"/> that the atlas holds and queues the ones it does not. A bitmap atlas holds the glyph at its exact
    /// size, so the pen position is rounded to whole pixels as the rasteriser was told to expect; an MTSDF atlas scales a field made at <paramref name="fieldSize"/>.
    /// Returns how many glyphs are not stored yet: the caller runs <see cref="GlyphAtlas.Generate"/> and builds again for the next Frame.
    /// </summary>
    public static int Build(TextLayout layout, GlyphAtlas atlas, float originX, float originY, List<GlyphQuad> quads, float fieldSize = DefaultFieldSize)
    {
        var missing = 0;
        foreach (var glyph in layout.Glyphs)
        {
            var bitmap = atlas.Mode == AtlasMode.Bitmap;
            var size = bitmap ? glyph.Size : fieldSize;
            var key = new GlyphKey((int)glyph.Font, glyph.GlyphId, size);
            if (!atlas.TryGet(key, out var entry))
            {
                missing++;
                continue;
            }

            if (entry.PageId < 0)
            {
                continue;
            }

            var scale = bitmap ? 1f : glyph.Size / fieldSize;
            var penX = originX + glyph.X;
            var penY = originY + glyph.Y;
            if (bitmap)
            {
                penX = MathF.Round(penX);
                penY = MathF.Round(penY);
            }

            var x0 = penX + (entry.Left * scale);
            var y0 = penY - (entry.Top * scale);
            quads.Add(new GlyphQuad(x0, y0, x0 + (entry.Width * scale), y0 + (entry.Height * scale), entry.X, entry.Y, entry.Width, entry.Height, glyph.Color, entry.PageId, scale));
        }

        return missing;
    }
}
