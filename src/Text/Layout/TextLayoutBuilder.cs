using System;
using System.Collections.Generic;
using DotNetGE.Ecs;
using DotNetGE.Text.Fonts;
using DotNetGE.Text.Shaping;
using DotNetGE.Text.Unicode;

namespace DotNetGE.Text.Layout;

/// <summary>Finds the font a style or span names by its id (fonts come only from game assets, ADR 0015).</summary>
internal interface IFontProvider
{
    /// <summary>The font, or null when it is not loaded.</summary>
    FontFace? GetFont(ulong font);
}

/// <summary>
/// Builds a <see cref="TextLayout"/>: splits the text at hard line breaks and attribute changes, shapes each run, breaks lines greedily at the
/// UAX #14 opportunities, aligns them, and derives the caret stops from the UAX #29 grapheme boundaries. V1 shapes left-to-right text; a right-to-left
/// style mirrors alignment but does not reorder glyphs yet.
/// </summary>
internal static class TextLayoutBuilder
{
    private const uint DefaultColor = 0xFFFFFFFF;

    private struct Atom
    {
        public uint Glyph;
        public int Cluster;
        public int ClusterEnd;
        public float Advance;
        public float XOffset;
        public float YOffset;
        public ulong Font;
        public float Size;
        public uint Color;
        public bool IsSpace;
        public float Ascent;
        public float Descent;
        public float Gap;
    }

    private readonly record struct Paragraph(int AtomStart, int AtomEnd, int SourceStart, int SourceEnd);

    /// <summary>Lays <paramref name="value"/> out for <paramref name="style"/> within <paramref name="maxWidth"/> (infinity for no constraint).</summary>
    public static TextLayout Build(TextValue value, TextStyle style, float maxWidth, IFontProvider fonts, Dictionary<FontFace, Shaper> shapers)
    {
        var text = value.Text;
        var length = text.Length;
        var opportunities = new LineBreakOpportunity[length + 1];
        Segmentation.LineBreaks(text, opportunities);
        var graphemes = new bool[length + 1];
        Segmentation.GraphemeBoundaries(text, graphemes);

        var fontAt = new ulong[length];
        var sizeAt = new float[length];
        var colorAt = new uint[length];
        Array.Fill(fontAt, style.Font);
        Array.Fill(sizeAt, style.Size);
        Array.Fill(colorAt, DefaultColor);
        // Spans layer in order: a span changes only the attributes it sets (a zero font, size, size multiplier or colour inherits), so the spans of one
        // message's markup can each carry one attribute (ADR 0024) and overlap.
        foreach (var span in value.Spans)
        {
            for (var i = span.Start; i < span.Start + span.Length; i++)
            {
                if (span.Font != 0)
                {
                    fontAt[i] = span.Font;
                }

                if (span.Size > 0)
                {
                    sizeAt[i] = span.Size;
                }

                if (span.SizeMultiplier > 0)
                {
                    sizeAt[i] *= span.SizeMultiplier;
                }

                if (span.Color != 0)
                {
                    colorAt[i] = span.Color;
                }
            }
        }

        var atoms = new List<Atom>(length);
        var paragraphs = new List<Paragraph>();
        var paragraphStart = 0;
        var paragraphAtoms = 0;
        var position = 0;
        while (true)
        {
            if (position >= length)
            {
                paragraphs.Add(new Paragraph(paragraphAtoms, atoms.Count, paragraphStart, length));
                break;
            }

            var c = text[position];
            if (IsHardBreak(c))
            {
                var breakLength = c == '\r' && position + 1 < length && text[position + 1] == '\n' ? 2 : 1;
                paragraphs.Add(new Paragraph(paragraphAtoms, atoms.Count, paragraphStart, position));
                position += breakLength;
                paragraphStart = position;
                paragraphAtoms = atoms.Count;
                continue;
            }

            var end = position + 1;
            while (end < length && !IsHardBreak(text[end]) && fontAt[end] == fontAt[position] && sizeAt[end] == sizeAt[position] && colorAt[end] == colorAt[position])
            {
                end++;
            }

            ShapeRun(text, position, end, fontAt[position], sizeAt[position], colorAt[position], fonts, shapers, atoms);
            position = end;
        }

        // Lines: break each paragraph's atoms.
        var lineRanges = new List<(int First, int End, int Start, int Stop, bool Hard)>();
        foreach (var paragraph in paragraphs)
        {
            var first = lineRanges.Count;
            BreakParagraph(atoms, opportunities, paragraph, style.Wrap == TextWrap.Word ? maxWidth : float.PositiveInfinity, lineRanges);
            // Source ranges: a line starts where its first atom's cluster does (the paragraph start for the first) and ends where the next begins (the paragraph end for the last).
            for (var i = first; i < lineRanges.Count; i++)
            {
                var (f, e, _, _, _) = lineRanges[i];
                var start = i == first ? paragraph.SourceStart : atoms[f].Cluster;
                var stop = i == lineRanges.Count - 1 ? paragraph.SourceEnd : atoms[lineRanges[i + 1].First].Cluster;
                lineRanges[i] = (f, e, start, stop, i == lineRanges.Count - 1 && paragraph.SourceEnd < length);
            }
        }

        // Metrics and widths.
        var count = lineRanges.Count;
        var widths = new float[count];
        var heights = new float[count];
        var ascents = new float[count];
        var contents = new float[count];
        var widest = 0f;
        var defaultMetrics = Metrics(fonts, style.Font, style.Size);
        for (var i = 0; i < count; i++)
        {
            var (first, end, _, _, _) = lineRanges[i];
            float asc = 0, desc = 0, gap = 0, width = 0, pen = 0;
            for (var k = first; k < end; k++)
            {
                var a = atoms[k];
                asc = Math.Max(asc, a.Ascent);
                desc = Math.Max(desc, a.Descent);
                gap = Math.Max(gap, a.Gap);
                pen += a.Advance;
                if (!a.IsSpace)
                {
                    width = pen;
                }
            }

            if (first == end)
            {
                (asc, desc, gap) = defaultMetrics;
            }

            widths[i] = width;
            widest = Math.Max(widest, width);
            contents[i] = asc + desc;
            ascents[i] = asc;
            heights[i] = (asc + desc + gap) * style.LineHeight;
        }

        var available = float.IsFinite(maxWidth) ? maxWidth : widest;
        var glyphs = new List<PlacedGlyph>(atoms.Count);
        var lines = new LineBox[count];
        var stops = new CaretStop[count][];
        var top = 0f;
        for (var i = 0; i < count; i++)
        {
            var (first, end, start, stop, hard) = lineRanges[i];
            var x0 = style.Align switch
            {
                TextAlign.Center => (available - widths[i]) / 2,
                TextAlign.End => style.Direction == TextDirection.Ltr ? available - widths[i] : 0,
                _ => style.Direction == TextDirection.Ltr ? 0 : available - widths[i],
            };
            var baseline = top + ((heights[i] - contents[i]) / 2) + ascents[i];
            var firstGlyph = glyphs.Count;
            var lineStops = new List<CaretStop>();
            var softWrapped = i + 1 < count && !hard && lineRanges[i + 1].Start == stop;
            var pen = x0;
            lineStops.Add(new CaretStop(start, i, x0, CaretAffinity.Downstream, style.Direction));
            for (var k = first; k < end; k++)
            {
                var a = atoms[k];
                if (k > first && atoms[k - 1].Cluster != a.Cluster && graphemes[a.Cluster] && a.Cluster > start)
                {
                    lineStops.Add(new CaretStop(a.Cluster, i, pen, CaretAffinity.Downstream, style.Direction));
                }

                glyphs.Add(new PlacedGlyph(a.Glyph, a.Font, pen + a.XOffset, baseline - a.YOffset, a.Size, a.Color, a.Cluster, a.ClusterEnd, i, style.Mode));
                pen += a.Advance;
            }

            if (stop != start || lineStops.Count == 0)
            {
                lineStops.Add(new CaretStop(stop, i, pen, softWrapped ? CaretAffinity.Upstream : CaretAffinity.Downstream, style.Direction));
            }
            else if (softWrapped)
            {
                lineStops[^1] = lineStops[^1] with { Affinity = CaretAffinity.Upstream };
            }

            stops[i] = [.. lineStops];
            lines[i] = new LineBox(start, stop, x0, top, widths[i], heights[i], baseline, firstGlyph, glyphs.Count - firstGlyph, hard);
            top += heights[i];
        }

        return new TextLayout(text, style, maxWidth, lines, [.. glyphs], stops, widest, top);
    }

    private static bool IsHardBreak(char c) => c is '\n' or '\r' or '\u000B' or '\u000C' or '\u0085' or '\u2028' or '\u2029';

    private static (float Ascent, float Descent, float Gap) Metrics(IFontProvider fonts, ulong font, float size)
    {
        var face = fonts.GetFont(font);
        if (face is null)
        {
            return default;
        }

        var scale = size / face.UnitsPerEm;
        return (face.Ascender * scale, -face.Descender * scale, face.LineGap * scale);
    }

    private static void ShapeRun(string text, int start, int end, ulong font, float size, uint color, IFontProvider fonts, Dictionary<FontFace, Shaper> shapers, List<Atom> atoms)
    {
        var face = fonts.GetFont(font) ?? throw new InvalidOperationException("The font " + font + " is not loaded.");
        if (!shapers.TryGetValue(face, out var shaper))
        {
            shaper = new Shaper(face);
            shapers[face] = shaper;
        }

        var shaped = shaper.Shape(text.Substring(start, end - start), default);
        var scale = size / face.UnitsPerEm;
        var (ascent, descent, gap) = Metrics(fonts, font, size);
        var first = atoms.Count;
        foreach (var glyph in shaped)
        {
            var cluster = start + (int)glyph.Cluster;
            atoms.Add(new Atom
            {
                Glyph = glyph.GlyphId,
                Cluster = cluster,
                Advance = glyph.XAdvance * scale,
                XOffset = glyph.XOffset * scale,
                YOffset = glyph.YOffset * scale,
                Font = font,
                Size = size,
                Color = color,
                IsSpace = char.IsWhiteSpace(text[cluster]),
                Ascent = ascent,
                Descent = descent,
                Gap = gap,
            });
        }

        // A cluster ends where the next one in the run begins.
        var next = end;
        for (var k = atoms.Count - 1; k >= first; k--)
        {
            if (k + 1 < atoms.Count && atoms[k + 1].Cluster != atoms[k].Cluster)
            {
                next = atoms[k + 1].Cluster;
            }

            var atom = atoms[k];
            atom.ClusterEnd = next;
            atoms[k] = atom;
        }
    }

    private static void BreakParagraph(List<Atom> atoms, LineBreakOpportunity[] opportunities, Paragraph paragraph, float maxWidth, List<(int First, int End, int Start, int Stop, bool Hard)> lines)
    {
        if (paragraph.AtomStart == paragraph.AtomEnd)
        {
            lines.Add((paragraph.AtomStart, paragraph.AtomEnd, 0, 0, false));
            return;
        }

        var s = paragraph.AtomStart;
        while (s < paragraph.AtomEnd)
        {
            float width = 0;
            var candidate = -1;
            var breakAt = -1;
            for (var k = s; k < paragraph.AtomEnd; k++)
            {
                var atom = atoms[k];
                if (k > s && atoms[k - 1].Cluster != atom.Cluster && opportunities[atom.Cluster] == LineBreakOpportunity.Allowed)
                {
                    candidate = k;
                }

                width += atom.Advance;
                if (!atom.IsSpace && width > maxWidth && candidate > s)
                {
                    breakAt = candidate;
                    break;
                }
            }

            if (breakAt < 0)
            {
                lines.Add((s, paragraph.AtomEnd, 0, 0, false));
                return;
            }

            lines.Add((s, breakAt, 0, 0, false));
            s = breakAt;
        }
    }
}
