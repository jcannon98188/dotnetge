namespace DotNetGE.Text.Rasterization;

/// <summary>
/// An 8-bit coverage bitmap of one glyph at one pixel size. <see cref="Left"/> is the pixel column of the first bitmap column relative to the
/// glyph origin, and <see cref="Top"/> the pixel row of the first bitmap row above the baseline (positive up), so the glyph's pixel at
/// bitmap (x, y) is at (Left + x, -Top + y) relative to the origin on a Y-down surface. Rows are stored top to bottom.
/// </summary>
internal sealed class GlyphBitmap
{
    /// <summary>Creates a bitmap that owns <paramref name="pixels"/> (Width * Height bytes).</summary>
    public GlyphBitmap(int left, int top, int width, int height, byte[] pixels)
    {
        Left = left;
        Top = top;
        Width = width;
        Height = height;
        Pixels = pixels;
    }

    /// <summary>The empty bitmap of a glyph that draws nothing.</summary>
    public static GlyphBitmap Empty { get; } = new(0, 0, 0, 0, []);

    /// <summary>The column of the bitmap's left edge, in pixels right of the origin.</summary>
    public int Left { get; }

    /// <summary>The row of the bitmap's top edge, in pixels above the baseline.</summary>
    public int Top { get; }

    /// <summary>The bitmap width in pixels.</summary>
    public int Width { get; }

    /// <summary>The bitmap height in pixels.</summary>
    public int Height { get; }

    /// <summary>The coverage values, row-major from the top row, 0 to 255.</summary>
    public byte[] Pixels { get; }

    /// <summary>True when the bitmap has no pixels.</summary>
    public bool IsEmpty => Width == 0 || Height == 0;
}
