using System;
using System.Collections.Generic;
using DotNetGE.Text.Fonts;

namespace DotNetGE.Text.Rasterization;

/// <summary>
/// Generates the multi-channel signed distance field of a glyph outline, the way msdfgen does: the contours are cut into edges at corners, the
/// edges are coloured so that the two edges at a corner never share all three channels, and each channel keeps the pseudo-distance of the
/// nearest edge among the edges that carry it. The median of the three channels reconstructs sharp corners that a single distance cannot, and
/// the alpha channel keeps the true signed distance (the "T" of MTSDF) for outlines, shadows and glows.
/// </summary>
/// <remarks>
/// Curves are flattened to polylines first, finely enough that the flattening error is a few hundredths of a pixel, and distances are then taken
/// against the polylines in double precision. Every pixel is compared with every edge, which is fine for the glyph sizes an atlas holds (a few dozen
/// pixels) and keeps the code simple enough to verify against the brute-force reference model of the test suite.
/// </remarks>
internal static class MtsdfGenerator
{
    /// <summary>The default distance range, in pixels of the generation size, that the channels span in total.</summary>
    public const double DefaultRange = 4;

    private const byte Red = 1;
    private const byte Green = 2;
    private const byte Blue = 4;
    private const byte Cyan = Green | Blue;
    private const byte Magenta = Red | Blue;
    private const byte Yellow = Red | Green;
    private const byte White = Red | Green | Blue;

    // msdfgen's corner threshold: edges turn by more than this angle (3 radians in its sine form) at a corner.
    private static readonly double CornerCross = Math.Sin(3.0);

    /// <summary>Generates the field of <paramref name="outline"/> (font units) for em size <paramref name="pixelSize"/> pixels.</summary>
    public static MtsdfBitmap Generate(GlyphOutline outline, int unitsPerEm, float pixelSize, double range = DefaultRange)
    {
        if (outline.IsEmpty)
        {
            return MtsdfBitmap.Empty;
        }

        var scale = pixelSize / (double)unitsPerEm;
        var contours = BuildContours(outline, scale);
        var edges = new List<Edge>();
        double minX = double.MaxValue, minY = double.MaxValue, maxX = double.MinValue, maxY = double.MinValue;
        double area = 0;
        foreach (var contour in contours)
        {
            Colour(contour);
            foreach (var edge in contour)
            {
                edges.Add(edge);
                for (var i = 0; i < edge.X.Length; i++)
                {
                    minX = Math.Min(minX, edge.X[i]);
                    maxX = Math.Max(maxX, edge.X[i]);
                    minY = Math.Min(minY, edge.Y[i]);
                    maxY = Math.Max(maxY, edge.Y[i]);
                }

                for (var i = 0; i + 1 < edge.X.Length; i++)
                {
                    area += (edge.X[i] * edge.Y[i + 1]) - (edge.X[i + 1] * edge.Y[i]);
                }
            }
        }

        if (edges.Count == 0)
        {
            return MtsdfBitmap.Empty;
        }

        // TrueType fills the right of the direction of travel, CFF the left; the dominant orientation says which.
        var fillSign = area < 0 ? -1.0 : 1.0;
        var pad = (range / 2) + 1;
        var left = (int)Math.Floor(minX - pad);
        var right = (int)Math.Ceiling(maxX + pad);
        var top = (int)Math.Ceiling(maxY + pad);
        var bottom = (int)Math.Floor(minY - pad);
        var width = right - left;
        var height = top - bottom;
        var pixels = new byte[width * height * 4];
        for (var row = 0; row < height; row++)
        {
            var py = top - row - 0.5;
            for (var col = 0; col < width; col++)
            {
                var px = left + col + 0.5;
                Sample(edges, fillSign, px, py, range, pixels.AsSpan(((row * width) + col) * 4, 4));
            }
        }

        CorrectClashes(pixels, range);
        return new MtsdfBitmap(left, top, width, height, range, pixels);
    }

    /// <summary>
    /// Where the median of the colour channels cannot be right, drops that pixel back to the true distance in all four channels. The pseudo-distance
    /// of an edge never exceeds its true distance, so a median that is farther from the outline than the true distance, or on the other side of it,
    /// is an artefact of the edge colouring (msdfgen's error correction finds the same pixels by looking at interpolation too; this is the per-pixel part).
    /// </summary>
    private static void CorrectClashes(byte[] pixels, double range)
    {
        const double slack = 0.05;
        for (var i = 0; i < pixels.Length; i += 4)
        {
            var r = pixels[i];
            var g = pixels[i + 1];
            var b = pixels[i + 2];
            var median = Math.Max(Math.Min(r, g), Math.Min(Math.Max(r, g), b));
            var dm = ((median / 255.0) - 0.5) * range;
            var dt = ((pixels[i + 3] / 255.0) - 0.5) * range;
            var oppositeSides = (dm > slack && dt < -slack) || (dm < -slack && dt > slack);
            if (oppositeSides || Math.Abs(dm) > Math.Abs(dt) + slack)
            {
                pixels[i] = pixels[i + 1] = pixels[i + 2] = pixels[i + 3];
            }
        }
    }

    private sealed class Edge
    {
        public Edge(double[] x, double[] y)
        {
            X = x;
            Y = y;
        }

        public double[] X { get; }

        public double[] Y { get; }

        public byte Channels { get; set; } = White;

        public (double X, double Y) StartDirection()
        {
            for (var i = 0; i + 1 < X.Length; i++)
            {
                if (Direction(i, out var d))
                {
                    return d;
                }
            }

            return (1, 0);
        }

        public (double X, double Y) EndDirection()
        {
            for (var i = X.Length - 2; i >= 0; i--)
            {
                if (Direction(i, out var d))
                {
                    return d;
                }
            }

            return (1, 0);
        }

        public bool Direction(int segment, out (double X, double Y) direction)
        {
            var dx = X[segment + 1] - X[segment];
            var dy = Y[segment + 1] - Y[segment];
            var len = Math.Sqrt((dx * dx) + (dy * dy));
            if (len < 1e-12)
            {
                direction = default;
                return false;
            }

            direction = (dx / len, dy / len);
            return true;
        }
    }

    private static List<List<Edge>> BuildContours(GlyphOutline outline, double scale)
    {
        var result = new List<List<Edge>>();
        var x = outline.X.ToArray();
        var y = outline.Y.ToArray();
        var kind = outline.Kind.ToArray();
        var first = 0;
        foreach (var last in outline.ContourEnds)
        {
            var n = last - first + 1;
            if (n >= 2)
            {
                var edges = new List<Edge>();
                WalkContour(x, y, kind, first, n, scale, edges);
                if (edges.Count > 0)
                {
                    result.Add(edges);
                }
            }

            first = last + 1;
        }

        return result;
    }

    private static void WalkContour(double[] x, double[] y, byte[] kind, int first, int n, double scale, List<Edge> edges)
    {
        (double X, double Y) P(int i)
        {
            var k = first + (((i % n) + n) % n);
            return (x[k] * scale, y[k] * scale);
        }

        byte K(int i) => kind[first + (((i % n) + n) % n)];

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
        int consumed;
        if (start >= 0)
        {
            cursor = P(start);
            index = start + 1;
            consumed = 1;
        }
        else
        {
            var a = P(0);
            var b = P(n - 1);
            cursor = ((a.X + b.X) / 2, (a.Y + b.Y) / 2);
            index = 0;
            consumed = 0;
        }

        var startPoint = cursor;
        while (consumed < n)
        {
            var here = K(index);
            if (here == PointKind.On)
            {
                var end = P(index);
                AddLine(edges, cursor, end);
                cursor = end;
                index++;
                consumed++;
            }
            else if (here == PointKind.QuadControl)
            {
                var control = P(index);
                (double X, double Y) end;
                if (consumed + 1 >= n)
                {
                    end = startPoint;
                    consumed++;
                    index++;
                }
                else if (K(index + 1) == PointKind.On)
                {
                    end = P(index + 1);
                    consumed += 2;
                    index += 2;
                }
                else
                {
                    var next = P(index + 1);
                    end = ((control.X + next.X) / 2, (control.Y + next.Y) / 2);
                    consumed++;
                    index++;
                }

                AddQuad(edges, cursor, control, end);
                cursor = end;
            }
            else
            {
                var c1 = P(index);
                var c2 = P(index + 1);
                var end = consumed + 2 >= n ? startPoint : P(index + 2);
                AddCubic(edges, cursor, c1, c2, end);
                cursor = end;
                index += 3;
                consumed += 3;
            }
        }

        AddLine(edges, cursor, startPoint);
    }

    private static void AddLine(List<Edge> edges, (double X, double Y) a, (double X, double Y) b)
    {
        if (Math.Abs(a.X - b.X) < 1e-12 && Math.Abs(a.Y - b.Y) < 1e-12)
        {
            return;
        }

        edges.Add(new Edge([a.X, b.X], [a.Y, b.Y]));
    }

    private static void AddQuad(List<Edge> edges, (double X, double Y) a, (double X, double Y) c, (double X, double Y) b)
    {
        var dx = a.X - (2 * c.X) + b.X;
        var dy = a.Y - (2 * c.Y) + b.Y;
        var deviation = Math.Sqrt((dx * dx) + (dy * dy));
        var steps = Math.Clamp((int)Math.Ceiling(Math.Sqrt(deviation / 0.04)), 2, 64);
        var xs = new double[steps + 1];
        var ys = new double[steps + 1];
        for (var s = 0; s <= steps; s++)
        {
            var t = (double)s / steps;
            var u = 1 - t;
            xs[s] = (u * u * a.X) + (2 * u * t * c.X) + (t * t * b.X);
            ys[s] = (u * u * a.Y) + (2 * u * t * c.Y) + (t * t * b.Y);
        }

        xs[0] = a.X;
        ys[0] = a.Y;
        xs[steps] = b.X;
        ys[steps] = b.Y;
        edges.Add(new Edge(xs, ys));
    }

    private static void AddCubic(List<Edge> edges, (double X, double Y) a, (double X, double Y) c1, (double X, double Y) c2, (double X, double Y) b)
    {
        var d1 = Math.Sqrt(Math.Pow(a.X - (2 * c1.X) + c2.X, 2) + Math.Pow(a.Y - (2 * c1.Y) + c2.Y, 2));
        var d2 = Math.Sqrt(Math.Pow(c1.X - (2 * c2.X) + b.X, 2) + Math.Pow(c1.Y - (2 * c2.Y) + b.Y, 2));
        var steps = Math.Clamp((int)Math.Ceiling(Math.Sqrt(Math.Max(d1, d2) / 0.0133)), 3, 128);
        var xs = new double[steps + 1];
        var ys = new double[steps + 1];
        for (var s = 0; s <= steps; s++)
        {
            var t = (double)s / steps;
            var u = 1 - t;
            xs[s] = (u * u * u * a.X) + (3 * u * u * t * c1.X) + (3 * u * t * t * c2.X) + (t * t * t * b.X);
            ys[s] = (u * u * u * a.Y) + (3 * u * u * t * c1.Y) + (3 * u * t * t * c2.Y) + (t * t * t * b.Y);
        }

        xs[0] = a.X;
        ys[0] = a.Y;
        xs[steps] = b.X;
        ys[steps] = b.Y;
        edges.Add(new Edge(xs, ys));
    }

    /// <summary>Colours the edges of one closed contour (msdfgen's "simple" strategy).</summary>
    private static void Colour(List<Edge> contour)
    {
        var corners = new List<int>();
        for (var i = 0; i < contour.Count; i++)
        {
            var previous = contour[(i + contour.Count - 1) % contour.Count].EndDirection();
            var next = contour[i].StartDirection();
            var dot = (previous.X * next.X) + (previous.Y * next.Y);
            var cross = (previous.X * next.Y) - (previous.Y * next.X);
            if (dot <= 0 || Math.Abs(cross) > CornerCross)
            {
                corners.Add(i);
            }
        }

        if (corners.Count == 0)
        {
            foreach (var edge in contour)
            {
                edge.Channels = White;
            }

            return;
        }

        // Rotate so that the first edge starts at a corner.
        if (corners[0] != 0)
        {
            var rotated = new List<Edge>(contour.Count);
            for (var i = 0; i < contour.Count; i++)
            {
                rotated.Add(contour[(corners[0] + i) % contour.Count]);
            }

            for (var i = corners.Count - 1; i >= 0; i--)
            {
                corners[i] = (corners[i] - corners[0] + contour.Count) % contour.Count;
            }

            contour.Clear();
            contour.AddRange(rotated);
        }

        if (corners.Count == 1)
        {
            Teardrop(contour);
            return;
        }

        ReadOnlySpan<byte> palette = [Cyan, Magenta, Yellow];
        var paletteIndex = 0;
        var initial = palette[0];
        var colour = initial;
        var corner = 0;
        for (var i = 0; i < contour.Count; i++)
        {
            if (corner < corners.Count && corners[corner] == i)
            {
                if (corner > 0)
                {
                    var isLast = corner == corners.Count - 1;
                    var candidate = palette[(paletteIndex + 1) % 3];
                    if (isLast && candidate == initial)
                    {
                        candidate = palette[(paletteIndex + 2) % 3];
                    }

                    colour = candidate;
                    paletteIndex = palette.IndexOf(colour);
                }

                corner++;
            }

            contour[i].Channels = colour;
        }
    }

    /// <summary>A contour with a single corner (a teardrop) is cut in thirds by length, coloured outer, white, outer, so the corner still gets two different edges.</summary>
    private static void Teardrop(List<Edge> contour)
    {
        var xs = new List<double>();
        var ys = new List<double>();
        foreach (var edge in contour)
        {
            for (var i = xs.Count == 0 ? 0 : 1; i < edge.X.Length; i++)
            {
                xs.Add(edge.X[i]);
                ys.Add(edge.Y[i]);
            }
        }

        double total = 0;
        for (var i = 0; i + 1 < xs.Count; i++)
        {
            total += Math.Sqrt(Math.Pow(xs[i + 1] - xs[i], 2) + Math.Pow(ys[i + 1] - ys[i], 2));
        }

        var parts = new List<Edge>();
        var px = new List<double> { xs[0] };
        var py = new List<double> { ys[0] };
        double walked = 0;
        var next = total / 3;
        for (var i = 0; i + 1 < xs.Count; i++)
        {
            var segment = Math.Sqrt(Math.Pow(xs[i + 1] - xs[i], 2) + Math.Pow(ys[i + 1] - ys[i], 2));
            while (parts.Count < 2 && walked + segment >= next - 1e-12 && segment > 0)
            {
                var t = (next - walked) / segment;
                var cx = xs[i] + ((xs[i + 1] - xs[i]) * t);
                var cy = ys[i] + ((ys[i + 1] - ys[i]) * t);
                px.Add(cx);
                py.Add(cy);
                parts.Add(new Edge([.. px], [.. py]));
                px.Clear();
                py.Clear();
                px.Add(cx);
                py.Add(cy);
                next += total / 3;
                if (parts.Count == 2)
                {
                    break;
                }
            }

            px.Add(xs[i + 1]);
            py.Add(ys[i + 1]);
            walked += segment;
        }

        parts.Add(new Edge([.. px], [.. py]));
        contour.Clear();
        contour.AddRange(parts);
        if (contour.Count == 3)
        {
            contour[0].Channels = Magenta;
            contour[1].Channels = White;
            contour[2].Channels = Cyan;
        }
        else
        {
            foreach (var edge in contour)
            {
                edge.Channels = White;
            }
        }
    }

    private struct Nearest
    {
        public double Dist2;
        public double Orthogonality;
        public double Signed;
        public bool Set;
    }

    private static void Sample(List<Edge> edges, double fillSign, double px, double py, double range, Span<byte> destination)
    {
        Span<Nearest> channels = stackalloc Nearest[3];
        var trueDist2 = double.MaxValue;
        var winding = 0;
        foreach (var edge in edges)
        {
            // The nearest point of this edge, over its polyline.
            var bestD2 = double.MaxValue;
            var bestOrth = 0.0;
            var bestSegment = -1;
            var bestT = 0.0;
            var bestQx = 0.0;
            var bestQy = 0.0;
            var xs = edge.X;
            var ys = edge.Y;
            for (var i = 0; i + 1 < xs.Length; i++)
            {
                var ax = xs[i];
                var ay = ys[i];
                var dx = xs[i + 1] - ax;
                var dy = ys[i + 1] - ay;
                var len2 = (dx * dx) + (dy * dy);
                var tRaw = len2 == 0 ? 0 : (((px - ax) * dx) + ((py - ay) * dy)) / len2;
                var t = Math.Clamp(tRaw, 0, 1);
                var qx = ax + (t * dx);
                var qy = ay + (t * dy);
                var ex = px - qx;
                var ey = py - qy;
                var d2 = (ex * ex) + (ey * ey);

                // Non-zero winding of the point against the polyline, by the crossing rule.
                if (ay <= py)
                {
                    if (ys[i + 1] > py && ((dx * (py - ay)) - ((px - ax) * dy)) > 0)
                    {
                        winding++;
                    }
                }
                else if (ys[i + 1] <= py && ((dx * (py - ay)) - ((px - ax) * dy)) < 0)
                {
                    winding--;
                }

                if (len2 == 0)
                {
                    continue;
                }

                var orth = 1.0;
                if (d2 > 0)
                {
                    var len = Math.Sqrt(len2);
                    orth = Math.Abs(((dx / len) * ex) + ((dy / len) * ey)) / Math.Sqrt(d2);
                }

                if (d2 < bestD2 - 1e-12 || (d2 <= bestD2 + 1e-12 && orth < bestOrth))
                {
                    bestD2 = d2;
                    bestOrth = orth;
                    bestSegment = i;
                    bestT = tRaw;
                    bestQx = qx;
                    bestQy = qy;
                }
            }

            if (bestSegment < 0)
            {
                continue;
            }

            trueDist2 = Math.Min(trueDist2, bestD2);

            // Signed distance to the nearest point, positive on the filled side, and its pseudo-distance past the ends of the edge.
            edge.Direction(bestSegment, out var dir);
            var wx = px - bestQx;
            var wy = py - bestQy;
            var dist = Math.Sqrt(bestD2);
            var side = (dir.X * wy) - (dir.Y * wx);
            var signed = (side * fillSign) >= 0 ? dist : -dist;
            if (bestSegment == 0 && bestT <= 0)
            {
                var d = edge.StartDirection();
                var perp = fillSign * ((d.X * (py - ys[0])) - (d.Y * (px - xs[0])));
                if (Math.Abs(perp) < Math.Abs(signed))
                {
                    signed = perp;
                }
            }
            else if (bestSegment == xs.Length - 2 && bestT >= 1)
            {
                var d = edge.EndDirection();
                var last = xs.Length - 1;
                var perp = fillSign * ((d.X * (py - ys[last])) - (d.Y * (px - xs[last])));
                if (Math.Abs(perp) < Math.Abs(signed))
                {
                    signed = perp;
                }
            }

            for (var c = 0; c < 3; c++)
            {
                if ((edge.Channels & (1 << c)) == 0)
                {
                    continue;
                }

                ref var n = ref channels[c];
                if (!n.Set || bestD2 < n.Dist2 - 1e-12 || (bestD2 <= n.Dist2 + 1e-12 && bestOrth < n.Orthogonality))
                {
                    n.Set = true;
                    n.Dist2 = bestD2;
                    n.Orthogonality = bestOrth;
                    n.Signed = signed;
                }
            }
        }

        var trueDistance = Math.Sqrt(trueDist2) * (winding != 0 ? 1 : -1);
        destination[0] = Encode(channels[0].Set ? channels[0].Signed : trueDistance, range);
        destination[1] = Encode(channels[1].Set ? channels[1].Signed : trueDistance, range);
        destination[2] = Encode(channels[2].Set ? channels[2].Signed : trueDistance, range);
        destination[3] = Encode(trueDistance, range);
    }

    private static byte Encode(double distance, double range) => (byte)Math.Clamp((int)Math.Round((0.5 + (distance / range)) * 255), 0, 255);
}
