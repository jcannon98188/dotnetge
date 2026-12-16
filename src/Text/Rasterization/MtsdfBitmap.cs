namespace DotNetGE.Text.Rasterization;

/// <summary>
/// A multi-channel signed distance field of one glyph (ADR 0015's MTSDF atlas mode). The R, G and B channels hold msdfgen-style per-channel
/// pseudo-distances and the A channel the true signed distance, each encoded as <c>0.5 + distance / Range</c> in 8 bits, with distances in
/// pixels of the generation size and positive inside the glyph. <see cref="Left"/> and <see cref="Top"/> place the box as <see cref="GlyphBitmap"/> does.
/// </summary>
internal sealed class MtsdfBitmap
{
    /// <summary>Creates a field that owns <paramref name="pixels"/> (Width * Height * 4 bytes).</summary>
    public MtsdfBitmap(int left, int top, int width, int height, double range, byte[] pixels)
    {
        Left = left;
        Top = top;
        Width = width;
        Height = height;
        Range = range;
        Pixels = pixels;
    }

    /// <summary>The field of a glyph that draws nothing.</summary>
    public static MtsdfBitmap Empty { get; } = new(0, 0, 0, 0, 1, []);

    /// <summary>The column of the left edge, in pixels right of the origin.</summary>
    public int Left { get; }

    /// <summary>The row of the top edge, in pixels above the baseline.</summary>
    public int Top { get; }

    /// <summary>The width in pixels.</summary>
    public int Width { get; }

    /// <summary>The height in pixels.</summary>
    public int Height { get; }

    /// <summary>The distance, in pixels, that the 0 to 1 channel range spans in total (a value of 0.5 is on the edge).</summary>
    public double Range { get; }

    /// <summary>The RGBA bytes, row-major from the top row.</summary>
    public byte[] Pixels { get; }

    /// <summary>True when the field has no pixels.</summary>
    public bool IsEmpty => Width == 0 || Height == 0;
}
