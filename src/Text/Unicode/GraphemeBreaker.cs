using System;

namespace DotNetGE.Text.Unicode;

/// <summary>Grapheme cluster boundaries, UAX #29 extended grapheme clusters (rules GB1 to GB999, with GB9c and GB11 for Unicode 17).</summary>
internal static class GraphemeBreaker
{
    public static void Find(ReadOnlySpan<char> text, Span<bool> boundaries)
    {
        boundaries.Slice(0, text.Length + 1).Clear();
        if (text.Length == 0)
        {
            return;
        }

        // GB1: break at the start of text.
        boundaries[0] = true;

        var previous = GraphemeClusterBreak.Other;
        var regionalIndicators = 0; // consecutive Regional_Indicators before the current code point
        var pictographic = 0; // 1 after ExtPict Extend*, 2 after ExtPict Extend* ZWJ (GB11)
        var conjunct = 0; // 1 after InCB Consonant [Extend Linker]*, 2 once a Linker was seen in it (GB9c)

        var index = 0;
        while (index < text.Length)
        {
            var codePoint = CodePoints.Decode(text, index, out var length);
            var current = UnicodeData.GetGraphemeClusterBreak(codePoint);
            var conjunctBreak = UnicodeData.GetIndicConjunctBreak(codePoint);
            var isPictographic = UnicodeData.IsExtendedPictographic(codePoint);

            if (index > 0)
            {
                boundaries[index] = !NoBreak(previous, current, conjunctBreak, isPictographic, regionalIndicators, pictographic, conjunct);
            }

            regionalIndicators = current == GraphemeClusterBreak.RegionalIndicator ? regionalIndicators + 1 : 0;
            pictographic = isPictographic ? 1
                : current == GraphemeClusterBreak.Extend && pictographic == 1 ? 1
                : current == GraphemeClusterBreak.ZWJ && pictographic == 1 ? 2
                : 0;
            conjunct = conjunctBreak switch
            {
                IndicConjunctBreak.Consonant => 1,
                IndicConjunctBreak.Linker => conjunct >= 1 ? 2 : 0,
                IndicConjunctBreak.Extend => conjunct >= 1 ? conjunct : 0,
                _ => 0,
            };
            previous = current;
            index += length;
        }

        // GB2: break at the end of text.
        boundaries[text.Length] = true;
    }

    private static bool NoBreak(
        GraphemeClusterBreak previous,
        GraphemeClusterBreak current,
        IndicConjunctBreak conjunctBreak,
        bool isPictographic,
        int regionalIndicators,
        int pictographic,
        int conjunct)
    {
        // GB3
        if (previous == GraphemeClusterBreak.CR && current == GraphemeClusterBreak.LF)
        {
            return true;
        }

        // GB4, GB5
        if (IsControl(previous) || IsControl(current))
        {
            return false;
        }

        // GB6 to GB8: Hangul syllable sequences
        if (previous == GraphemeClusterBreak.L && current is GraphemeClusterBreak.L or GraphemeClusterBreak.V or GraphemeClusterBreak.LV or GraphemeClusterBreak.LVT)
        {
            return true;
        }

        if (previous is GraphemeClusterBreak.LV or GraphemeClusterBreak.V && current is GraphemeClusterBreak.V or GraphemeClusterBreak.T)
        {
            return true;
        }

        if (previous is GraphemeClusterBreak.LVT or GraphemeClusterBreak.T && current == GraphemeClusterBreak.T)
        {
            return true;
        }

        // GB9, GB9a, GB9b
        if (current is GraphemeClusterBreak.Extend or GraphemeClusterBreak.ZWJ or GraphemeClusterBreak.SpacingMark || previous == GraphemeClusterBreak.Prepend)
        {
            return true;
        }

        // GB9c: a conjunct (consonant, linker, consonant) stays together
        if (conjunct == 2 && conjunctBreak == IndicConjunctBreak.Consonant)
        {
            return true;
        }

        // GB11: emoji ZWJ sequences
        if (pictographic == 2 && isPictographic)
        {
            return true;
        }

        // GB12, GB13: regional indicators pair up
        if (previous == GraphemeClusterBreak.RegionalIndicator && current == GraphemeClusterBreak.RegionalIndicator && regionalIndicators % 2 == 1)
        {
            return true;
        }

        // GB999
        return false;
    }

    private static bool IsControl(GraphemeClusterBreak value) => value is GraphemeClusterBreak.Control or GraphemeClusterBreak.CR or GraphemeClusterBreak.LF;
}
