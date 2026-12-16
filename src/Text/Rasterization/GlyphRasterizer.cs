using System;
using DotNetGE.Text.Fonts;

namespace DotNetGE.Text.Rasterization;

/// <summary>
/// The coverage rasteriser of the glyph atlas bitmap mode (ADR 0015): a managed port of the algorithm of FreeType's smooth rasteriser, so a
/// glyph at an exact physical pixel size comes out within a few coverage levels of FreeType's (the Oracle of ADR 0020). It scales outline
/// points to 26.6 fixed point the way FreeType does (<c>FT_MulFix</c> by a 16.16 scale), decomposes contours with FreeType's TrueType and
/// CFF rules, flattens curves to the same flatness, accumulates the exact signed area and cover of every line in 24.8 pixel cells, and sweeps
/// each row with the non-zero winding rule. Outlines are drawn unhinted, the way FreeType's <c>FT_LOAD_NO_HINTING</c> draws them.
/// </summary>
internal static class GlyphRasterizer
{
    private const int One = 256;
    private const int MaxDimension = 4096;

    /// <summary>
    /// Renders <paramref name="outline"/> (in font units of a font with <paramref name="unitsPerEm"/>) at <paramref name="pixelSize"/> pixels per em,
    /// with the origin at the pixel grid. The bitmap covers the outline's control box rounded out to whole pixels.
    /// </summary>
    public static GlyphBitmap Render(GlyphOutline outline, int unitsPerEm, float pixelSize)
    {
        if (outline.IsEmpty || unitsPerEm <= 0 || !(pixelSize > 0))
        {
            return GlyphBitmap.Empty;
        }

        var size = (long)Math.Round(pixelSize * 64.0);
        var scale = ((size << 16) + (unitsPerEm / 2)) / unitsPerEm;
        var n = outline.PointCount;
        var px = new int[n];
        var py = new int[n];
        var ox = outline.X;
        var oy = outline.Y;
        int minX = int.MaxValue, minY = int.MaxValue, maxX = int.MinValue, maxY = int.MinValue;
        for (var i = 0; i < n; i++)
        {
            px[i] = MulFix(ox[i], scale);
            py[i] = MulFix(oy[i], scale);
            minX = Math.Min(minX, px[i]);
            maxX = Math.Max(maxX, px[i]);
            minY = Math.Min(minY, py[i]);
            maxY = Math.Max(maxY, py[i]);
        }

        var left = FloorPixels(minX);
        var bottom = FloorPixels(minY);
        var right = CeilPixels(maxX);
        var top = CeilPixels(maxY);
        var width = right - left;
        var height = top - bottom;
        if (width <= 0 || height <= 0 || width > MaxDimension || height > MaxDimension)
        {
            return GlyphBitmap.Empty;
        }

        for (var i = 0; i < n; i++)
        {
            px[i] -= left << 6;
            py[i] -= bottom << 6;
        }

        var raster = new Raster(width, height);
        Decompose(outline, px, py, raster);
        return new GlyphBitmap(left, top, width, height, raster.Sweep());
    }

    /// <summary><c>FT_MulFix</c>: a font-unit value times a 16.16 scale, rounded half away from zero, giving 26.6.</summary>
    internal static int MulFix(double value, long scale)
    {
        var p = value * scale / 65536.0;
        return (int)Math.Round(p, MidpointRounding.AwayFromZero);
    }

    private static int FloorPixels(int v26) => v26 >> 6;

    private static int CeilPixels(int v26) => (v26 + 63) >> 6;

    private static void Decompose(GlyphOutline outline, int[] px, int[] py, Raster raster)
    {
        var kind = outline.Kind;
        var ends = outline.ContourEnds;
        var first = 0;
        foreach (var last in ends)
        {
            if (last < first || last >= px.Length)
            {
                first = Math.Max(first, last + 1);
                continue;
            }

            DecomposeContour(kind, px, py, first, last, raster);
            first = last + 1;
        }
    }

    private static void DecomposeContour(ReadOnlySpan<byte> kind, int[] px, int[] py, int first, int last, Raster r)
    {
        int startX = px[first], startY = py[first];
        var limit = last;
        var point = first;
        if (kind[first] == PointKind.CubicControl)
        {
            return; // A contour cannot start with a cubic control point.
        }

        if (kind[first] == PointKind.QuadControl)
        {
            if (kind[last] == PointKind.On)
            {
                startX = px[last];
                startY = py[last];
                limit--;
            }
            else
            {
                startX = (startX + px[last]) / 2;
                startY = (startY + py[last]) / 2;
            }

            point--;
        }

        r.MoveTo(startX, startY);
        while (point < limit)
        {
            point++;
            switch (kind[point])
            {
                case PointKind.On:
                    r.LineTo(px[point], py[point]);
                    continue;
                case PointKind.QuadControl:
                {
                    int cx = px[point], cy = py[point];
                    while (true)
                    {
                        if (point < limit)
                        {
                            point++;
                            int vx = px[point], vy = py[point];
                            if (kind[point] == PointKind.On)
                            {
                                r.ConicTo(cx, cy, vx, vy);
                                break;
                            }

                            if (kind[point] != PointKind.QuadControl)
                            {
                                return;
                            }

                            r.ConicTo(cx, cy, (cx + vx) / 2, (cy + vy) / 2);
                            cx = vx;
                            cy = vy;
                            continue;
                        }

                        r.ConicTo(cx, cy, startX, startY);
                        return;
                    }

                    continue;
                }

                default:
                    if (point + 1 > limit || kind[point + 1] != PointKind.CubicControl)
                    {
                        return;
                    }

                    point += 2;
                    if (point <= limit)
                    {
                        r.CubicTo(px[point - 2], py[point - 2], px[point - 1], py[point - 1], px[point], py[point]);
                        continue;
                    }

                    r.CubicTo(px[point - 2], py[point - 2], px[point - 1], py[point - 1], startX, startY);
                    return;
            }
        }

        r.LineTo(startX, startY);
    }

    /// <summary>The cell grid: the cover and doubled area every line adds to each pixel, in 24.8 units.</summary>
    private sealed class Raster
    {
        private readonly int _w;
        private readonly int _h;
        private readonly int[] _cover;
        private readonly int[] _area;
        private long _x;
        private long _y;

        public Raster(int width, int height)
        {
            _w = width;
            _h = height;
            _cover = new int[width * height];
            _area = new int[width * height];
        }

        public void MoveTo(int x26, int y26)
        {
            _x = (long)x26 << 2;
            _y = (long)y26 << 2;
        }

        public void LineTo(int x26, int y26) => Line((long)x26 << 2, (long)y26 << 2);

        public void ConicTo(int cx26, int cy26, int x26, int y26) => Conic((long)cx26 << 2, (long)cy26 << 2, (long)x26 << 2, (long)y26 << 2);

        public void CubicTo(int c1x, int c1y, int c2x, int c2y, int x26, int y26) =>
            Cubic(_x, _y, (long)c1x << 2, (long)c1y << 2, (long)c2x << 2, (long)c2y << 2, (long)x26 << 2, (long)y26 << 2, 0);

        public byte[] Sweep()
        {
            var pixels = new byte[_w * _h];
            for (var ey = 0; ey < _h; ey++)
            {
                var cover = 0;
                var row = (_h - 1 - ey) * _w;
                for (var x = 0; x < _w; x++)
                {
                    var i = (ey * _w) + x;
                    cover += _cover[i];
                    var area = (cover << 9) - _area[i];
                    var c = area >> 9;
                    if (c < 0)
                    {
                        c = ~c;
                    }

                    pixels[row + x] = (byte)(c >= 256 ? 255 : c);
                }
            }

            return pixels;
        }

        private void Add(int ex, int ey, long cover, long area)
        {
            if ((uint)ex >= (uint)_w || (uint)ey >= (uint)_h)
            {
                return;
            }

            var i = (ey * _w) + ex;
            _cover[i] += (int)cover;
            _area[i] += (int)area;
        }

        private void Scanline(int ey, long x1, long y1, long x2, long y2)
        {
            var ex1 = (int)(x1 >> 8);
            var ex2 = (int)(x2 >> 8);
            var fx1 = x1 - ((long)ex1 << 8);
            var fx2 = x2 - ((long)ex2 << 8);
            if (y1 == y2)
            {
                return;
            }

            if (ex1 == ex2)
            {
                var d = y2 - y1;
                Add(ex1, ey, d, (fx1 + fx2) * d);
                return;
            }

            var dx = x2 - x1;
            var dy = y2 - y1;
            long p, first;
            int incr;
            if (dx > 0)
            {
                p = (One - fx1) * dy;
                first = One;
                incr = 1;
            }
            else
            {
                p = fx1 * dy;
                first = 0;
                incr = -1;
                dx = -dx;
            }

            var delta = p / dx;
            var mod = p % dx;
            if (mod < 0)
            {
                delta--;
                mod += dx;
            }

            Add(ex1, ey, delta, (fx1 + first) * delta);
            y1 += delta;
            ex1 += incr;
            if (ex1 != ex2)
            {
                p = One * dy;
                var lift = p / dx;
                var rem = p % dx;
                if (rem < 0)
                {
                    lift--;
                    rem += dx;
                }

                mod -= dx;
                while (ex1 != ex2)
                {
                    delta = lift;
                    mod += rem;
                    if (mod >= 0)
                    {
                        mod -= dx;
                        delta++;
                    }

                    Add(ex1, ey, delta, One * delta);
                    y1 += delta;
                    ex1 += incr;
                }
            }

            delta = y2 - y1;
            Add(ex1, ey, delta, (fx2 + One - first) * delta);
        }

        private void Line(long tx, long ty)
        {
            var ey1 = (int)(_y >> 8);
            var ey2 = (int)(ty >> 8);
            var fy1 = _y - ((long)ey1 << 8);
            var fy2 = ty - ((long)ey2 << 8);
            if (ey1 == ey2)
            {
                Scanline(ey1, _x, fy1, tx, fy2);
            }
            else if ((ey1 < 0 && ey2 < 0) || (ey1 >= _h && ey2 >= _h))
            {
                // Entirely above or below the bitmap: no cell is touched.
            }
            else
            {
                var dx = tx - _x;
                var dy = ty - _y;
                long p, first;
                int incr;
                if (dy > 0)
                {
                    p = (One - fy1) * dx;
                    first = One;
                    incr = 1;
                }
                else
                {
                    p = fy1 * dx;
                    first = 0;
                    incr = -1;
                    dy = -dy;
                }

                var delta = p / dy;
                var mod = p % dy;
                if (mod < 0)
                {
                    delta--;
                    mod += dy;
                }

                var x = _x + delta;
                Scanline(ey1, _x, fy1, x, first);
                ey1 += incr;
                if (ey1 != ey2)
                {
                    p = One * dx;
                    var lift = p / dy;
                    var rem = p % dy;
                    if (rem < 0)
                    {
                        lift--;
                        rem += dy;
                    }

                    mod -= dy;
                    while (ey1 != ey2)
                    {
                        delta = lift;
                        mod += rem;
                        if (mod >= 0)
                        {
                            mod -= dy;
                            delta++;
                        }

                        var x2 = x + delta;
                        Scanline(ey1, x, One - first, x2, first);
                        x = x2;
                        ey1 += incr;
                    }
                }

                Scanline(ey1, x, One - first, tx, fy2);
            }

            _x = tx;
            _y = ty;
        }

        private void Conic(long cx, long cy, long tx, long ty)
        {
            var dx = Math.Abs(_x + tx - (2 * cx));
            var dy = Math.Abs(_y + ty - (2 * cy));
            if (dx < dy)
            {
                dx = dy;
            }

            if (dx < One / 4)
            {
                Line(tx, ty);
                return;
            }

            // Each bisection reduces the deviation four-fold, so the number of lines is a power of two.
            var draw = 1;
            while (dx > One / 4)
            {
                dx >>= 2;
                draw <<= 1;
            }

            long x0 = _x, y0 = _y;
            long denom = (long)draw * draw;
            for (var i = 1; i < draw; i++)
            {
                long a = (long)(draw - i) * (draw - i);
                long b = 2L * i * (draw - i);
                long c = (long)i * i;
                var x = FloorDiv((a * x0) + (b * cx) + (c * tx) + (denom / 2), denom);
                var y = FloorDiv((a * y0) + (b * cy) + (c * ty) + (denom / 2), denom);
                Line(x, y);
            }

            Line(tx, ty);
        }

        private void Cubic(long x0, long y0, long x1, long y1, long x2, long y2, long x3, long y3, int depth)
        {
            var flat = Math.Abs((2 * x3) - (3 * x2) + x0) <= One / 2
                && Math.Abs((2 * y3) - (3 * y2) + y0) <= One / 2
                && Math.Abs(x3 - (3 * x1) + (2 * x0)) <= One / 2
                && Math.Abs(y3 - (3 * y1) + (2 * y0)) <= One / 2;
            if (flat || depth >= 16)
            {
                Line(x3, y3);
                return;
            }

            long ax = (x0 + x1) >> 1, ay = (y0 + y1) >> 1;
            long bx = (x1 + x2) >> 1, by = (y1 + y2) >> 1;
            long cx = (x2 + x3) >> 1, cy = (y2 + y3) >> 1;
            long dx = (ax + bx) >> 1, dy = (ay + by) >> 1;
            long ex = (bx + cx) >> 1, ey = (by + cy) >> 1;
            long mx = (dx + ex) >> 1, my = (dy + ey) >> 1;
            Cubic(x0, y0, ax, ay, dx, dy, mx, my, depth + 1);
            Cubic(mx, my, ex, ey, cx, cy, x3, y3, depth + 1);
        }

        private static long FloorDiv(long a, long b)
        {
            var q = a / b;
            return (a % b != 0 && (a < 0) != (b < 0)) ? q - 1 : q;
        }
    }
}
