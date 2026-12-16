using System;
using System.Collections.Generic;
using DotNetGE.Text.Atlas;

namespace DotNetGE.Text.Layout;

/// <summary>Where a paragraph's lines sit in the width constraint.</summary>
internal enum TextAlign : byte
{
    /// <summary>The start edge: left in a left-to-right style, right in a right-to-left one.</summary>
    Start = 0,

    /// <summary>Centred.</summary>
    Center = 1,

    /// <summary>The end edge.</summary>
    End = 2,
}

/// <summary>How lines are broken to fit the width constraint.</summary>
internal enum TextWrap : byte
{
    /// <summary>Lines end only at hard line breaks.</summary>
    None = 0,

    /// <summary>Lines also end at the UAX #14 break opportunities that keep them within the width.</summary>
    Word = 1,
}

/// <summary>The base direction of a style (ADR 0026's <c>direction</c> property).</summary>
internal enum TextDirection : byte
{
    /// <summary>Left to right.</summary>
    Ltr = 0,

    /// <summary>Right to left.</summary>
    Rtl = 1,
}

/// <summary>Which side of a line wrap a caret at a shared offset belongs to.</summary>
internal enum CaretAffinity : byte
{
    /// <summary>The caret sits before the character at its offset: at the start of the next line where a wrap puts the offset on two lines.</summary>
    Downstream = 0,

    /// <summary>The caret sits after the character before its offset: at the end of the earlier line where a wrap puts the offset on two lines.</summary>
    Upstream = 1,
}

/// <summary>
/// What shapes a layout beyond the text and its spans (ADR 0015): the default font, size, line height as a multiple of the font's natural
/// line, alignment, wrap mode, direction and the atlas mode glyphs are drawn from. Spans override font, size and colour per range.
/// </summary>
internal readonly record struct TextStyle(ulong Font, float Size, float LineHeight, TextAlign Align, TextWrap Wrap, TextDirection Direction, AtlasMode Mode)
{
    /// <summary>A left-aligned, left-to-right, wrapping style at the font's natural line height, drawn from the bitmap atlas.</summary>
    public static TextStyle Plain(ulong font, float size) => new(font, size, 1f, TextAlign.Start, TextWrap.Word, TextDirection.Ltr, AtlasMode.Bitmap);
}

/// <summary>A glyph with its place in a layout: the origin is on the baseline, in layout pixels, Y down.</summary>
internal readonly record struct PlacedGlyph(uint GlyphId, ulong Font, float X, float Y, float Size, uint Color, int SourceStart, int SourceEnd, int Line, AtlasMode Mode);

/// <summary>One line of a layout: its source range, box and the glyphs it holds.</summary>
internal readonly record struct LineBox(int Start, int End, float X, float Y, float Width, float Height, float Baseline, int FirstGlyph, int GlyphCount, bool EndsWithHardBreak);

/// <summary>A place a caret can stop: a UTF-16 offset on a grapheme boundary, the line it is drawn on and its x there.</summary>
internal readonly record struct CaretStop(int Offset, int Line, float X, CaretAffinity Affinity, TextDirection Direction);

/// <summary>A rectangle of a selection, in layout pixels.</summary>
internal readonly record struct SelectionRect(float X, float Y, float Width, float Height, int Line);

/// <summary>
/// An immutable Text Layout (ADR 0015 and 0026): line boxes, placed glyphs with their source ranges, caret stops with direction and affinity, a point
/// hit-test, selection rectangles for a range and line edges. It is derived data, never part of a Snapshot, and is rebuilt after Reload or restore.
/// </summary>
internal sealed class TextLayout
{
    private readonly CaretStop[][] _stopsByLine;

    internal TextLayout(string text, TextStyle style, float constraint, LineBox[] lines, PlacedGlyph[] glyphs, CaretStop[][] stopsByLine, float width, float height)
    {
        Text = text;
        Style = style;
        Constraint = constraint;
        Lines = lines;
        Glyphs = glyphs;
        _stopsByLine = stopsByLine;
        Width = width;
        Height = height;
    }

    /// <summary>The laid out text.</summary>
    public string Text { get; }

    /// <summary>The style it was laid out with.</summary>
    public TextStyle Style { get; }

    /// <summary>The width constraint it was laid out for (infinity for none).</summary>
    public float Constraint { get; }

    /// <summary>The line boxes, top to bottom.</summary>
    public IReadOnlyList<LineBox> Lines { get; }

    /// <summary>Every glyph, in line order and left to right within a line.</summary>
    public IReadOnlyList<PlacedGlyph> Glyphs { get; }

    /// <summary>The width of the widest line.</summary>
    public float Width { get; }

    /// <summary>The summed height of the lines.</summary>
    public float Height { get; }

    /// <summary>The caret stops of a line, left to right.</summary>
    public IReadOnlyList<CaretStop> StopsOfLine(int line) => _stopsByLine[line];

    /// <summary>The number of caret stops over all lines.</summary>
    public int CaretStopCount
    {
        get
        {
            var count = 0;
            foreach (var line in _stopsByLine)
            {
                count += line.Length;
            }

            return count;
        }
    }

    /// <summary>The caret for <paramref name="offset"/>: where it is drawn when it has <paramref name="affinity"/>. An offset inside a cluster that has no caret stop moves back to the stop before it.</summary>
    public CaretStop GetCaret(int offset, CaretAffinity affinity = CaretAffinity.Downstream)
    {
        offset = Math.Clamp(offset, 0, Text.Length);
        CaretStop? exact = null;
        CaretStop? before = null;
        foreach (var line in _stopsByLine)
        {
            foreach (var stop in line)
            {
                if (stop.Offset == offset)
                {
                    if (stop.Affinity == affinity)
                    {
                        return stop;
                    }

                    exact ??= stop;
                }
                else if (stop.Offset < offset && (before is null || stop.Offset > before.Value.Offset))
                {
                    before = stop;
                }
            }
        }

        return exact ?? before ?? _stopsByLine[0][0];
    }

    /// <summary>The caret stop nearest to a point: the line by y (clamped to the first and last), then the stop of that line nearest in x.</summary>
    public CaretStop HitTest(float x, float y)
    {
        var line = LineAt(y);
        var stops = _stopsByLine[line];
        var best = stops[0];
        var bestDistance = Math.Abs(best.X - x);
        for (var i = 1; i < stops.Length; i++)
        {
            var distance = Math.Abs(stops[i].X - x);
            if (distance < bestDistance)
            {
                best = stops[i];
                bestDistance = distance;
            }
        }

        return best;
    }

    /// <summary>The index of the line whose box contains <paramref name="y"/>, or the nearest line for a point above or below the text.</summary>
    public int LineAt(float y)
    {
        for (var i = 0; i < Lines.Count; i++)
        {
            if (y < Lines[i].Y + Lines[i].Height)
            {
                return i;
            }
        }

        return Lines.Count - 1;
    }

    /// <summary>The caret stop at the start of a line (Home).</summary>
    public CaretStop LineStart(int line) => _stopsByLine[line][0];

    /// <summary>The caret stop at the end of a line (End).</summary>
    public CaretStop LineEnd(int line) => _stopsByLine[line][^1];

    /// <summary>The rectangles that a selection from <paramref name="start"/> to <paramref name="end"/> covers: one per line the range touches.</summary>
    public List<SelectionRect> SelectionRectangles(int start, int end)
    {
        var result = new List<SelectionRect>();
        if (start > end)
        {
            (start, end) = (end, start);
        }

        start = Math.Clamp(start, 0, Text.Length);
        end = Math.Clamp(end, 0, Text.Length);
        if (start == end)
        {
            return result;
        }

        for (var i = 0; i < Lines.Count; i++)
        {
            var line = Lines[i];
            var from = Math.Max(start, line.Start);
            var to = Math.Min(end, line.End);
            if (from >= to)
            {
                continue;
            }

            var left = EdgeOnLine(i, from);
            var right = EdgeOnLine(i, to);
            if (right > left)
            {
                result.Add(new SelectionRect(left, line.Y, right - left, line.Height, i));
            }
        }

        return result;
    }

    private float EdgeOnLine(int line, int offset)
    {
        var stops = _stopsByLine[line];
        var found = stops[0];
        foreach (var stop in stops)
        {
            if (stop.Offset <= offset)
            {
                found = stop;
                if (stop.Offset == offset)
                {
                    break;
                }
            }
        }
        return found.X;
    }
}
