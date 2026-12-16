using System;
using System.Collections.Generic;
using System.Text;
using DotNetGE.Text.Fonts;
using DotNetGE.Text.Shaping;

namespace DotNetGE.Text.Shaping.Cases;

/// <summary>Shapes text and prints the result the way <c>hb-shape --no-glyph-names</c> does, so it can be compared with a recording.</summary>
internal static class HbShapeFormat
{
    /// <summary>The feature lists of the three recorded variants, as the recordings' <c>--features</c> arguments give them.</summary>
    public static string FeaturesOf(string variant) => variant switch
    {
        "default" => "",
        "nokern" => "-kern,-liga,-clig,-calt",
        "extra" => "+smcp,+c2sc,+onum,+frac,+dlig,+salt,+ss01,+case,+zero,+sups,+ordn,+swsh,+hist,+tnum,+numr,+dnom",
        _ => throw new ArgumentOutOfRangeException(nameof(variant), variant, "Unknown recording variant."),
    };

    /// <summary>Splits corpus text into its lines (a trailing newline ends the last line, it does not start another).</summary>
    public static List<string> Lines(string text)
    {
        var lines = new List<string>(text.Split('\n'));
        if (lines.Count > 0 && lines[^1].Length == 0)
        {
            lines.RemoveAt(lines.Count - 1);
        }

        for (var i = 0; i < lines.Count; i++)
        {
            lines[i] = lines[i].TrimEnd('\r');
        }

        return lines;
    }

    /// <summary>Shapes one line and prints it as <c>[gid=cluster@x,y+advance,yadvance|...]</c>, clusters being code point indices (hb-shape reads UTF-8 text through the UTF-32 entry point).</summary>
    public static string ShapeLine(Shaper shaper, ShapeProperties props, string line, UserFeature[] features)
    {
        var codepoints = new List<uint>();
        var clusters = new List<uint>();
        for (var i = 0; i < line.Length; i++)
        {
            int cp = line[i];
            if (char.IsHighSurrogate(line[i]) && i + 1 < line.Length && char.IsLowSurrogate(line[i + 1]))
            {
                cp = char.ConvertToUtf32(line[i], line[i + 1]);
                i++;
            }

            codepoints.Add((uint)cp);
            clusters.Add((uint)clusters.Count);
        }

        var glyphs = shaper.Shape(
            props,
            System.Runtime.InteropServices.CollectionsMarshal.AsSpan(codepoints),
            System.Runtime.InteropServices.CollectionsMarshal.AsSpan(clusters),
            features);

        var sb = new StringBuilder();
        sb.Append('[');
        for (var i = 0; i < glyphs.Length; i++)
        {
            if (i > 0)
            {
                sb.Append('|');
            }

            var g = glyphs[i];
            sb.Append(g.GlyphId).Append('=').Append(g.Cluster);
            if (g.XOffset != 0 || g.YOffset != 0)
            {
                sb.Append('@').Append(g.XOffset).Append(',').Append(g.YOffset);
            }

            sb.Append('+').Append(g.XAdvance);
            if (g.YAdvance != 0)
            {
                sb.Append(',').Append(g.YAdvance);
            }
        }

        sb.Append(']');
        return sb.ToString();
    }
}
