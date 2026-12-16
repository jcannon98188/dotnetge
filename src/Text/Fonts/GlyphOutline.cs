using System;

namespace DotNetGE.Text.Fonts;

/// <summary>How a point of a <see cref="GlyphOutline"/> takes part in its contour (the FreeType outline tag convention).</summary>
internal static class PointKind
{
    /// <summary>An on-curve point.</summary>
    public const byte On = 1;

    /// <summary>A quadratic (TrueType) off-curve control point.</summary>
    public const byte QuadControl = 0;

    /// <summary>A cubic (CFF) off-curve control point; two of them sit between each pair of on-curve points.</summary>
    public const byte CubicControl = 2;
}

/// <summary>
/// A glyph outline in font units: closed contours of points that are on the curve or quadratic or cubic control points, exactly the
/// information FreeType's <c>FT_Outline</c> carries. The rasteriser and the MTSDF generator both walk it, each converting to its own space.
/// </summary>
internal sealed class GlyphOutline
{
    private double[] _x = new double[32];
    private double[] _y = new double[32];
    private byte[] _kind = new byte[32];
    private int[] _contourEnds = new int[4];

    /// <summary>The number of points.</summary>
    public int PointCount { get; private set; }

    /// <summary>The number of contours.</summary>
    public int ContourCount { get; private set; }

    /// <summary>The X of each point.</summary>
    public ReadOnlySpan<double> X => _x.AsSpan(0, PointCount);

    /// <summary>The Y of each point.</summary>
    public ReadOnlySpan<double> Y => _y.AsSpan(0, PointCount);

    /// <summary>The <see cref="PointKind"/> of each point.</summary>
    public ReadOnlySpan<byte> Kind => _kind.AsSpan(0, PointCount);

    /// <summary>The index of the last point of each contour.</summary>
    public ReadOnlySpan<int> ContourEnds => _contourEnds.AsSpan(0, ContourCount);

    /// <summary>True when the glyph draws nothing (a space).</summary>
    public bool IsEmpty => PointCount == 0;

    /// <summary>Appends a point to the contour being built.</summary>
    public void AddPoint(double x, double y, byte kind)
    {
        if (PointCount == _x.Length)
        {
            var n = PointCount * 2;
            Array.Resize(ref _x, n);
            Array.Resize(ref _y, n);
            Array.Resize(ref _kind, n);
        }

        _x[PointCount] = x;
        _y[PointCount] = y;
        _kind[PointCount] = kind;
        PointCount++;
    }

    /// <summary>Closes the contour that ends at the last point added.</summary>
    public void EndContour()
    {
        if (ContourCount == _contourEnds.Length)
        {
            Array.Resize(ref _contourEnds, ContourCount * 2);
        }

        _contourEnds[ContourCount++] = PointCount - 1;
    }

    /// <summary>The number of points of the contours already closed; where the next contour starts.</summary>
    public int ClosedPointCount => ContourCount == 0 ? 0 : _contourEnds[ContourCount - 1] + 1;

    /// <summary>Appends <paramref name="other"/> transformed by a 2x2 matrix and an offset (a composite glyph component).</summary>
    public void Append(GlyphOutline other, double xx, double xy, double yx, double yy, double dx, double dy)
    {
        var first = PointCount;
        for (var i = 0; i < other.PointCount; i++)
        {
            var x = other._x[i];
            var y = other._y[i];
            AddPoint((x * xx) + (y * yx) + dx, (x * xy) + (y * yy) + dy, other._kind[i]);
        }

        for (var c = 0; c < other.ContourCount; c++)
        {
            if (ContourCount == _contourEnds.Length)
            {
                Array.Resize(ref _contourEnds, ContourCount * 2);
            }

            _contourEnds[ContourCount++] = first + other._contourEnds[c];
        }
    }

    /// <summary>The control box (all points, controls included) in font units.</summary>
    public (double MinX, double MinY, double MaxX, double MaxY) ControlBox()
    {
        if (PointCount == 0)
        {
            return default;
        }

        double minX = double.MaxValue, minY = double.MaxValue, maxX = double.MinValue, maxY = double.MinValue;
        for (var i = 0; i < PointCount; i++)
        {
            minX = Math.Min(minX, _x[i]);
            maxX = Math.Max(maxX, _x[i]);
            minY = Math.Min(minY, _y[i]);
            maxY = Math.Max(maxY, _y[i]);
        }

        return (minX, minY, maxX, maxY);
    }
}
