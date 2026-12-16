using System;
using System.Collections.Generic;
using DotNetGE.Text.Fonts;
using DotNetGE.Text.Rasterization;

namespace DotNetGE.Text.Rendering.Cases;

/// <summary>One flattened closed contour: its vertices in order, in the units of the outline it came from.</summary>
internal sealed class Polyline
{
    public List<(double X, double Y)> Points { get; } = [];
}

/// <summary>
/// Reference models for the rasteriser and the MTSDF generator: deliberately naive double-precision code that shares nothing with the product
/// code except the outline data. Curves are flattened into thousands of straight edges, so the polygon is the curve to well under a thousandth
/// of a pixel; areas come from the shoelace formula and distances from a brute-force search over every edge.
/// </summary>
internal static class ReferenceModel
{
    private const int StepsPerCurve = 2000;

    public static double QuadSplineArea(GlyphOutline outline) => Area(Flatten(outline));

    public static double CubicArea(GlyphOutline outline) => Area(Flatten(outline));

    public static double Area(List<Polyline> contours)
    {
        double sum = 0;
        foreach (var contour in contours)
        {
            var p = contour.Points;
            double a = 0;
            for (var i = 0; i < p.Count; i++)
            {
                var (x0, y0) = p[i];
                var (x1, y1) = p[(i + 1) % p.Count];
                a += (x0 * y1) - (x1 * y0);
            }

            sum += a / 2;
        }

        return Math.Abs(sum);
    }

    /// <summary>Flattens every contour of an outline (TrueType on/off quadratics with implied midpoints, or CFF cubics) into a closed polyline.</summary>
    public static List<Polyline> Flatten(GlyphOutline outline, int steps = StepsPerCurve)
    {
        var result = new List<Polyline>();
        var x = outline.X.ToArray();
        var y = outline.Y.ToArray();
        var kind = outline.Kind.ToArray();
        var first = 0;
        foreach (var last in outline.ContourEnds)
        {
            var poly = new Polyline();
            var n = last - first + 1;
            if (n >= 2)
            {
                FlattenContour(x, y, kind, first, n, poly, steps);
            }

            result.Add(poly);
            first = last + 1;
        }

        return result;
    }

    private static void FlattenContour(double[] x, double[] y, byte[] kind, int first, int n, Polyline poly, int steps)
    {
        (double X, double Y) P(int i) => (x[first + (((i % n) + n) % n)], y[first + (((i % n) + n) % n)]);
        byte K(int i) => kind[first + (((i % n) + n) % n)];

        // Find a start on the curve: an on point, or the midpoint between two off points.
        var start = -1;
        for (var i = 0; i < n; i++)
        {
            if (K(i) == PointKind.On)
            {
                start = i;
                break;
            }
        }

        (double X, double Y) cursor;
        int index;
        int count;
        if (start >= 0)
        {
            cursor = P(start);
            index = start + 1;
            count = n;
        }
        else
        {
            var a = P(0);
            var b = P(n - 1);
            cursor = ((a.X + b.X) / 2, (a.Y + b.Y) / 2);
            index = 0;
            count = n;
        }

        poly.Points.Add(cursor);
        var startPoint = cursor;
        var consumed = start >= 0 ? 1 : 0;
        while (consumed < count)
        {
            var kindHere = K(index);
            if (kindHere == PointKind.On)
            {
                cursor = P(index);
                poly.Points.Add(cursor);
                index++;
                consumed++;
            }
            else if (kindHere == PointKind.QuadControl)
            {
                var control = P(index);
                (double X, double Y) end;
                var next = index + 1;
                if (consumed + 1 >= count)
                {
                    end = startPoint;
                    consumed += 1;
                }
                else if (K(next) == PointKind.On)
                {
                    end = P(next);
                    consumed += 2;
                    index += 2;
                }
                else
                {
                    var nc = P(next);
                    end = ((control.X + nc.X) / 2, (control.Y + nc.Y) / 2);
                    consumed += 1;
                    index += 1;
                }

                for (var s = 1; s <= steps; s++)
                {
                    var t = (double)s / steps;
                    var u = 1 - t;
                    poly.Points.Add(((u * u * cursor.X) + (2 * u * t * control.X) + (t * t * end.X), (u * u * cursor.Y) + (2 * u * t * control.Y) + (t * t * end.Y)));
                }

                cursor = end;
            }
            else
            {
                var c1 = P(index);
                var c2 = P(index + 1);
                var end = consumed + 2 >= count ? startPoint : P(index + 2);
                for (var s = 1; s <= steps; s++)
                {
                    var t = (double)s / steps;
                    var u = 1 - t;
                    poly.Points.Add((
                        (u * u * u * cursor.X) + (3 * u * u * t * c1.X) + (3 * u * t * t * c2.X) + (t * t * t * end.X),
                        (u * u * u * cursor.Y) + (3 * u * u * t * c1.Y) + (3 * u * t * t * c2.Y) + (t * t * t * end.Y)));
                }

                cursor = end;
                index += 3;
                consumed += 3;
            }
        }
    }

    /// <summary>The distance from a point to the nearest edge of the flattened contours.</summary>
    public static double DistanceToEdges(List<Polyline> contours, double px, double py)
    {
        var best = double.MaxValue;
        foreach (var contour in contours)
        {
            var p = contour.Points;
            for (var i = 0; i < p.Count; i++)
            {
                var (ax, ay) = p[i];
                var (bx, by) = p[(i + 1) % p.Count];
                var dx = bx - ax;
                var dy = by - ay;
                var len2 = (dx * dx) + (dy * dy);
                var t = len2 == 0 ? 0 : Math.Clamp((((px - ax) * dx) + ((py - ay) * dy)) / len2, 0, 1);
                var qx = ax + (t * dx) - px;
                var qy = ay + (t * dy) - py;
                best = Math.Min(best, Math.Sqrt((qx * qx) + (qy * qy)));
            }
        }

        return best;
    }

    /// <summary>True when a point is inside the contours by the non-zero winding rule.</summary>
    public static bool Contains(List<Polyline> contours, double px, double py)
    {
        var winding = 0;
        foreach (var contour in contours)
        {
            var p = contour.Points;
            for (var i = 0; i < p.Count; i++)
            {
                var (ax, ay) = p[i];
                var (bx, by) = p[(i + 1) % p.Count];
                if (ay <= py)
                {
                    if (by > py && (((bx - ax) * (py - ay)) - ((px - ax) * (by - ay))) > 0)
                    {
                        winding++;
                    }
                }
                else if (by <= py && (((bx - ax) * (py - ay)) - ((px - ax) * (by - ay))) < 0)
                {
                    winding--;
                }
            }
        }

        return winding != 0;
    }
}

/// <summary>How two rasters differ, compared on the union of their boxes.</summary>
internal readonly record struct RasterDifference(bool SameBox, int MaxDifference, double MeanDifference, int DifferingPixels, int InkPixels, int ThresholdMismatches);

internal static class RasterComparison
{
    public static RasterDifference Compare(GlyphBitmap actual, RecordedGlyph expected)
    {
        var left = Math.Min(actual.Left, expected.Left);
        var top = Math.Max(actual.Top, expected.Top);
        var right = Math.Max(actual.Left + actual.Width, expected.Left + expected.Width);
        var bottom = Math.Min(actual.Top - actual.Height, expected.Top - expected.Height);
        var max = 0;
        long sum = 0;
        var ink = 0;
        var differing = 0;
        var mismatches = 0;
        for (var y = 0; y < top - bottom; y++)
        {
            for (var x = 0; x < right - left; x++)
            {
                var a = Sample(actual.Pixels, actual.Left, actual.Top, actual.Width, actual.Height, left + x, top - y);
                var e = Sample(expected.Pixels, expected.Left, expected.Top, expected.Width, expected.Height, left + x, top - y);
                if (a == 0 && e == 0)
                {
                    continue;
                }

                ink++;
                if ((a > 127) != (e > 127))
                {
                    mismatches++;
                }

                var d = Math.Abs(a - e);
                max = Math.Max(max, d);
                sum += d;
                if (d != 0)
                {
                    differing++;
                }
            }
        }

        var sameBox = actual.Left == expected.Left && actual.Top == expected.Top && actual.Width == expected.Width && actual.Height == expected.Height;
        return new RasterDifference(sameBox, max, ink == 0 ? 0 : (double)sum / ink, differing, ink, mismatches);
    }

    private static int Sample(byte[] pixels, int left, int top, int width, int height, int x, int rowTop)
    {
        var col = x - left;
        var row = top - rowTop;
        return (uint)col < (uint)width && (uint)row < (uint)height ? pixels[(row * width) + col] : 0;
    }
}
