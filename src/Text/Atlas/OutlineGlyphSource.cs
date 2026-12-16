using System;
using DotNetGE.Text.Fonts;
using DotNetGE.Text.Rasterization;

namespace DotNetGE.Text.Atlas;

/// <summary>The glyph images of the product: coverage bitmaps from the rasteriser and distance fields from the MTSDF generator, both from the font's outlines.</summary>
internal sealed class OutlineGlyphSource : IGlyphSource
{
    private readonly Func<int, FontFace?> _fonts;
    private readonly double _range;

    /// <summary>Creates a source that finds fonts by the id a <see cref="GlyphKey"/> carries.</summary>
    public OutlineGlyphSource(Func<int, FontFace?> fonts, double range = MtsdfGenerator.DefaultRange)
    {
        _fonts = fonts;
        _range = range;
    }

    /// <inheritdoc />
    public GlyphImage Generate(GlyphKey key, AtlasMode mode)
    {
        var face = _fonts(key.Font) ?? throw new InvalidOperationException("The font " + key.Font + " is not loaded.");
        var outline = face.Outlines.Load(key.Glyph);
        if (mode == AtlasMode.Bitmap)
        {
            var bitmap = GlyphRasterizer.Render(outline, face.UnitsPerEm, key.Size);
            return new GlyphImage(bitmap.Left, bitmap.Top, bitmap.Width, bitmap.Height, bitmap.Pixels);
        }

        var field = MtsdfGenerator.Generate(outline, face.UnitsPerEm, key.Size, _range);
        return new GlyphImage(field.Left, field.Top, field.Width, field.Height, field.Pixels);
    }
}
