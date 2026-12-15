using System;
using System.Buffers;

namespace DotNetGE.Text.Unicode;

/// <summary>Word boundaries, UAX #29 default word boundary rules WB1 to WB999. Dictionary segmentation is not in V1 (ADR 0026).</summary>
internal static class WordBreaker
{
    private struct Cluster
    {
        public int Start;
        public WordBreakClass Class;
        public WordBreakClass LastRaw;
        public bool IsPictographic;
    }

    public static void Find(ReadOnlySpan<char> text, Span<bool> boundaries)
    {
        boundaries.Slice(0, text.Length + 1).Clear();
        if (text.Length == 0)
        {
            return;
        }

        // WB4: X (Extend | Format | ZWJ)* is treated as X, unless X is sot, CR, LF or Newline. Each cluster is such an X with its absorbed marks.
        var clusters = ArrayPool<Cluster>.Shared.Rent(text.Length);
        try
        {
            var count = 0;
            var index = 0;
            while (index < text.Length)
            {
                var codePoint = CodePoints.Decode(text, index, out var length);
                var raw = UnicodeData.GetWordBreakClass(codePoint);
                if (raw is WordBreakClass.Extend or WordBreakClass.Format or WordBreakClass.ZWJ
                    && count > 0 && clusters[count - 1].Class is not (WordBreakClass.CR or WordBreakClass.LF or WordBreakClass.Newline))
                {
                    clusters[count - 1].LastRaw = raw;
                }
                else
                {
                    clusters[count++] = new Cluster { Start = index, Class = raw, LastRaw = raw, IsPictographic = UnicodeData.IsExtendedPictographic(codePoint) };
                }

                index += length;
            }

            boundaries[0] = true;
            boundaries[text.Length] = true;
            var regionalIndicators = raw0(clusters[0].Class);
            for (var k = 1; k < count; k++)
            {
                boundaries[clusters[k].Start] = !NoBreak(clusters, count, k, regionalIndicators);
                regionalIndicators = clusters[k].Class == WordBreakClass.RegionalIndicator ? regionalIndicators + 1 : 0;
            }
        }
        finally
        {
            ArrayPool<Cluster>.Shared.Return(clusters);
        }

        static int raw0(WordBreakClass first) => first == WordBreakClass.RegionalIndicator ? 1 : 0;
    }

    private static bool NoBreak(Cluster[] clusters, int count, int k, int regionalIndicators)
    {
        var previous = clusters[k - 1];
        var next = clusters[k];
        var p = previous.Class;
        var n = next.Class;

        // WB3
        if (p == WordBreakClass.CR && n == WordBreakClass.LF)
        {
            return true;
        }

        // WB3a, WB3b
        if (IsNewline(p) || IsNewline(n))
        {
            return false;
        }

        // WB3c: no break in emoji ZWJ sequences
        if (previous.LastRaw == WordBreakClass.ZWJ && next.IsPictographic)
        {
            return true;
        }

        // WB3d
        if (previous.LastRaw == WordBreakClass.WSegSpace && n == WordBreakClass.WSegSpace && IsUnmarked(clusters, k))
        {
            return true;
        }

        // WB5
        if (IsLetter(p) && IsLetter(n))
        {
            return true;
        }

        var afterNext = k + 1 < count ? clusters[k + 1].Class : (WordBreakClass?)null;
        var beforePrevious = k >= 2 ? clusters[k - 2].Class : (WordBreakClass?)null;

        // WB6, WB7
        if (IsLetter(p) && IsMidLetterOrQuote(n) && afterNext is { } a6 && IsLetter(a6))
        {
            return true;
        }

        if (IsLetter(n) && IsMidLetterOrQuote(p) && beforePrevious is { } b7 && IsLetter(b7))
        {
            return true;
        }

        // WB7a, WB7b, WB7c: Hebrew letters and quotes
        if (p == WordBreakClass.HebrewLetter && n == WordBreakClass.SingleQuote)
        {
            return true;
        }

        if (p == WordBreakClass.HebrewLetter && n == WordBreakClass.DoubleQuote && afterNext == WordBreakClass.HebrewLetter)
        {
            return true;
        }

        if (p == WordBreakClass.DoubleQuote && n == WordBreakClass.HebrewLetter && beforePrevious == WordBreakClass.HebrewLetter)
        {
            return true;
        }

        // WB8, WB9, WB10
        if ((p == WordBreakClass.Numeric && n == WordBreakClass.Numeric)
            || (IsLetter(p) && n == WordBreakClass.Numeric)
            || (p == WordBreakClass.Numeric && IsLetter(n)))
        {
            return true;
        }

        // WB11, WB12
        if (p is WordBreakClass.MidNum or WordBreakClass.MidNumLet or WordBreakClass.SingleQuote && n == WordBreakClass.Numeric && beforePrevious == WordBreakClass.Numeric)
        {
            return true;
        }

        if (p == WordBreakClass.Numeric && n is WordBreakClass.MidNum or WordBreakClass.MidNumLet or WordBreakClass.SingleQuote && afterNext == WordBreakClass.Numeric)
        {
            return true;
        }

        // WB13
        if (p == WordBreakClass.Katakana && n == WordBreakClass.Katakana)
        {
            return true;
        }

        // WB13a, WB13b
        if (IsExtenderBase(p) && n == WordBreakClass.ExtendNumLet)
        {
            return true;
        }

        if (p == WordBreakClass.ExtendNumLet && IsExtenderTarget(n))
        {
            return true;
        }

        // WB15, WB16
        if (p == WordBreakClass.RegionalIndicator && n == WordBreakClass.RegionalIndicator && regionalIndicators % 2 == 1)
        {
            return true;
        }

        // WB999
        return false;
    }

    /// <summary>True when the cluster before <paramref name="k"/> has no absorbed marks (its last raw character is its base).</summary>
    private static bool IsUnmarked(Cluster[] clusters, int k) => clusters[k - 1].LastRaw == clusters[k - 1].Class;

    private static bool IsNewline(WordBreakClass value) => value is WordBreakClass.CR or WordBreakClass.LF or WordBreakClass.Newline;

    private static bool IsLetter(WordBreakClass value) => value is WordBreakClass.ALetter or WordBreakClass.HebrewLetter;

    private static bool IsMidLetterOrQuote(WordBreakClass value) => value is WordBreakClass.MidLetter or WordBreakClass.MidNumLet or WordBreakClass.SingleQuote;

    private static bool IsExtenderBase(WordBreakClass value) =>
        value is WordBreakClass.ALetter or WordBreakClass.HebrewLetter or WordBreakClass.Numeric or WordBreakClass.Katakana or WordBreakClass.ExtendNumLet;

    private static bool IsExtenderTarget(WordBreakClass value) =>
        value is WordBreakClass.ALetter or WordBreakClass.HebrewLetter or WordBreakClass.Numeric or WordBreakClass.Katakana;
}
