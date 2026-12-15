using System;
using System.Buffers;

namespace DotNetGE.Text.Unicode;

/// <summary>
/// Line break opportunities, UAX #14 default rules LB1 to LB31 (Unicode 17), with no tailoring. Characters are grouped into clusters
/// by LB9 (a base followed by its combining marks and joiners), so each rule looks at the class of the cluster, not of its marks.
/// </summary>
internal static class LineBreaker
{
    /// <summary>Stands for sot (before the first cluster) or eot (after the last) in a class lookup.</summary>
    private const LineBreakClass Edge = (LineBreakClass)255;

    private const int DottedCircle = 0x25CC;

    private struct Cluster
    {
        public int Start;
        public LineBreakClass Class;

        /// <summary>The class before LB10, so a lone combining mark can still take marks after it.</summary>
        public LineBreakClass Original;
        public int CodePoint;
        public GeneralCategory Category;
        public bool EastAsian;
        public bool PictographicUnassigned;
        public bool EndsWithZwj;
    }

    public static void Find(ReadOnlySpan<char> text, Span<LineBreakOpportunity> result)
    {
        result.Slice(0, text.Length + 1).Clear();
        if (text.Length == 0)
        {
            return;
        }

        var clusters = ArrayPool<Cluster>.Shared.Rent(text.Length);
        try
        {
            var count = 0;
            var index = 0;
            while (index < text.Length)
            {
                var codePoint = CodePoints.Decode(text, index, out var length);
                var resolved = Resolve(codePoint, out var category);
                if (resolved is LineBreakClass.CM or LineBreakClass.ZWJ && count > 0 && CanTakeMarks(clusters[count - 1].Original))
                {
                    clusters[count - 1].EndsWithZwj = resolved == LineBreakClass.ZWJ;
                }
                else
                {
                    clusters[count++] = new Cluster
                    {
                        Start = index,
                        Class = resolved is LineBreakClass.CM or LineBreakClass.ZWJ ? LineBreakClass.AL : resolved,
                        Original = resolved,
                        CodePoint = codePoint,
                        Category = category,
                        EastAsian = UnicodeData.IsEastAsianFullWideOrHalf(codePoint),
                        PictographicUnassigned = category == GeneralCategory.Cn && UnicodeData.IsExtendedPictographic(codePoint),
                        EndsWithZwj = resolved == LineBreakClass.ZWJ,
                    };
                }

                index += length;
            }

            for (var k = 1; k < count; k++)
            {
                result[clusters[k].Start] = Classify(clusters, count, k);
            }

            result[text.Length] = LineBreakOpportunity.Mandatory;
        }
        finally
        {
            ArrayPool<Cluster>.Shared.Return(clusters);
        }
    }

    /// <summary>LB1: resolves the classes that depend on context outside the algorithm, as the default (untailored) algorithm does.</summary>
    private static LineBreakClass Resolve(int codePoint, out GeneralCategory category)
    {
        category = UnicodeData.GetGeneralCategory(codePoint);
        var raw = UnicodeData.GetLineBreakClass(codePoint);
        return raw switch
        {
            LineBreakClass.AI or LineBreakClass.SG or LineBreakClass.XX => LineBreakClass.AL,
            LineBreakClass.SA => category is GeneralCategory.Mn or GeneralCategory.Mc ? LineBreakClass.CM : LineBreakClass.AL,
            LineBreakClass.CJ => LineBreakClass.NS,
            _ => raw,
        };
    }

    /// <summary>LB9: X (CM | ZWJ)* is X, where X is any class except BK, CR, LF, NL, SP and ZW.</summary>
    private static bool CanTakeMarks(LineBreakClass value) =>
        value is not (LineBreakClass.BK or LineBreakClass.CR or LineBreakClass.LF or LineBreakClass.NL or LineBreakClass.SP or LineBreakClass.ZW);

    private static LineBreakClass At(Cluster[] clusters, int count, int index) => index < 0 || index >= count ? Edge : clusters[index].Class;

    /// <summary>The index of the nearest cluster at or before <paramref name="index"/> that is not a space, or -1.</summary>
    private static int SkipSpaces(Cluster[] clusters, int index)
    {
        while (index >= 0 && clusters[index].Class == LineBreakClass.SP)
        {
            index--;
        }

        return index;
    }

    private static bool IsAksOrCircle(Cluster cluster) => cluster.Class == LineBreakClass.AK || cluster.CodePoint == DottedCircle;

    private static bool IsAksCircleOrAs(Cluster cluster) => IsAksOrCircle(cluster) || cluster.Class == LineBreakClass.AS;

    private static bool IsLetter(LineBreakClass value) => value is LineBreakClass.AL or LineBreakClass.HL;

    private static LineBreakOpportunity Classify(Cluster[] c, int count, int k)
    {
        var previous = c[k - 1];
        var next = c[k];
        var p = previous.Class;
        var n = next.Class;
        var afterNext = At(c, count, k + 1);
        var beforePrevious = At(c, count, k - 2);

        // LB4, LB5: hard line breaks
        if (p == LineBreakClass.BK)
        {
            return LineBreakOpportunity.Mandatory;
        }

        if (p == LineBreakClass.CR)
        {
            return n == LineBreakClass.LF ? LineBreakOpportunity.None : LineBreakOpportunity.Mandatory;
        }

        if (p is LineBreakClass.LF or LineBreakClass.NL)
        {
            return LineBreakOpportunity.Mandatory;
        }

        // LB6, LB7
        if (n is LineBreakClass.BK or LineBreakClass.CR or LineBreakClass.LF or LineBreakClass.NL or LineBreakClass.SP or LineBreakClass.ZW)
        {
            return LineBreakOpportunity.None;
        }

        // LB8: break after a zero width space, even across spaces
        var spaceEnd = SkipSpaces(c, k - 1);
        var beforeSpaces = At(c, count, spaceEnd);
        if (beforeSpaces == LineBreakClass.ZW)
        {
            return LineBreakOpportunity.Allowed;
        }

        // LB8a
        if (previous.EndsWithZwj)
        {
            return LineBreakOpportunity.None;
        }

        // LB11, LB12
        if (n == LineBreakClass.WJ || p is LineBreakClass.WJ or LineBreakClass.GL)
        {
            return LineBreakOpportunity.None;
        }

        // LB12a
        if (n == LineBreakClass.GL && p is not (LineBreakClass.SP or LineBreakClass.BA or LineBreakClass.HY or LineBreakClass.HH))
        {
            return LineBreakOpportunity.None;
        }

        // LB13
        if (n is LineBreakClass.CL or LineBreakClass.CP or LineBreakClass.EX or LineBreakClass.SY)
        {
            return LineBreakOpportunity.None;
        }

        // LB14
        if (beforeSpaces == LineBreakClass.OP)
        {
            return LineBreakOpportunity.None;
        }

        // LB15a: an initial quotation mark after the start, a space or an opening punctuation does not break, even before spaces
        if (beforeSpaces == LineBreakClass.QU && c[spaceEnd].Category == GeneralCategory.Pi)
        {
            var beforeQuote = At(c, count, spaceEnd - 1);
            if (beforeQuote is Edge or LineBreakClass.BK or LineBreakClass.CR or LineBreakClass.LF or LineBreakClass.NL or LineBreakClass.OP
                or LineBreakClass.QU or LineBreakClass.GL or LineBreakClass.SP or LineBreakClass.ZW)
            {
                return LineBreakOpportunity.None;
            }
        }

        // LB15b: a final quotation mark before the end, a space or a prohibited break does not break
        if (n == LineBreakClass.QU && next.Category == GeneralCategory.Pf
            && afterNext is Edge or LineBreakClass.SP or LineBreakClass.GL or LineBreakClass.WJ or LineBreakClass.CL or LineBreakClass.QU
                or LineBreakClass.CP or LineBreakClass.EX or LineBreakClass.IS or LineBreakClass.SY or LineBreakClass.BK or LineBreakClass.CR
                or LineBreakClass.LF or LineBreakClass.NL or LineBreakClass.ZW)
        {
            return LineBreakOpportunity.None;
        }

        // LB15c, LB15d
        if (p == LineBreakClass.SP && n == LineBreakClass.IS && afterNext == LineBreakClass.NU)
        {
            return LineBreakOpportunity.Allowed;
        }

        if (n == LineBreakClass.IS)
        {
            return LineBreakOpportunity.None;
        }

        // LB16, LB17
        if (beforeSpaces is LineBreakClass.CL or LineBreakClass.CP && n == LineBreakClass.NS)
        {
            return LineBreakOpportunity.None;
        }

        if (beforeSpaces == LineBreakClass.B2 && n == LineBreakClass.B2)
        {
            return LineBreakOpportunity.None;
        }

        // LB18
        if (p == LineBreakClass.SP)
        {
            return LineBreakOpportunity.Allowed;
        }

        // LB19
        if (n == LineBreakClass.QU && next.Category != GeneralCategory.Pi)
        {
            return LineBreakOpportunity.None;
        }

        if (p == LineBreakClass.QU && previous.Category != GeneralCategory.Pf)
        {
            return LineBreakOpportunity.None;
        }

        // LB19a: quotation marks do not break unless surrounded by East Asian characters
        if (n == LineBreakClass.QU && (!previous.EastAsian || k + 1 >= count || !c[k + 1].EastAsian))
        {
            return LineBreakOpportunity.None;
        }

        if (p == LineBreakClass.QU && (!next.EastAsian || k < 2 || !c[k - 2].EastAsian))
        {
            return LineBreakOpportunity.None;
        }

        // LB20
        if (n == LineBreakClass.CB || p == LineBreakClass.CB)
        {
            return LineBreakOpportunity.Allowed;
        }

        // LB20a: a word-initial hyphen
        if (p is LineBreakClass.HY or LineBreakClass.HH && IsLetter(n)
            && beforePrevious is Edge or LineBreakClass.BK or LineBreakClass.CR or LineBreakClass.LF or LineBreakClass.NL or LineBreakClass.SP
                or LineBreakClass.ZW or LineBreakClass.CB or LineBreakClass.GL)
        {
            return LineBreakOpportunity.None;
        }

        // LB21
        if (n is LineBreakClass.BA or LineBreakClass.HH or LineBreakClass.HY or LineBreakClass.NS || p == LineBreakClass.BB)
        {
            return LineBreakOpportunity.None;
        }

        // LB21a, LB21b
        if (p is LineBreakClass.HY or LineBreakClass.HH && beforePrevious == LineBreakClass.HL && n != LineBreakClass.HL)
        {
            return LineBreakOpportunity.None;
        }

        if (p == LineBreakClass.SY && n == LineBreakClass.HL)
        {
            return LineBreakOpportunity.None;
        }

        // LB22
        if (n == LineBreakClass.IN)
        {
            return LineBreakOpportunity.None;
        }

        // LB23, LB23a, LB24
        if ((IsLetter(p) && n == LineBreakClass.NU) || (p == LineBreakClass.NU && IsLetter(n)))
        {
            return LineBreakOpportunity.None;
        }

        if ((p == LineBreakClass.PR && n is LineBreakClass.ID or LineBreakClass.EB or LineBreakClass.EM)
            || (p is LineBreakClass.ID or LineBreakClass.EB or LineBreakClass.EM && n == LineBreakClass.PO))
        {
            return LineBreakOpportunity.None;
        }

        if ((p is LineBreakClass.PR or LineBreakClass.PO && IsLetter(n)) || (IsLetter(p) && n is LineBreakClass.PR or LineBreakClass.PO))
        {
            return LineBreakOpportunity.None;
        }

        // LB25: numbers
        var numberEnd = k - 1;
        while (numberEnd >= 0 && c[numberEnd].Class is LineBreakClass.SY or LineBreakClass.IS)
        {
            numberEnd--;
        }

        if (At(c, count, numberEnd) == LineBreakClass.NU && n is LineBreakClass.PO or LineBreakClass.PR or LineBreakClass.NU)
        {
            return LineBreakOpportunity.None;
        }

        if (p is LineBreakClass.CL or LineBreakClass.CP)
        {
            var closeEnd = k - 2;
            while (closeEnd >= 0 && c[closeEnd].Class is LineBreakClass.SY or LineBreakClass.IS)
            {
                closeEnd--;
            }

            if (At(c, count, closeEnd) == LineBreakClass.NU && n is LineBreakClass.PO or LineBreakClass.PR)
            {
                return LineBreakOpportunity.None;
            }
        }

        if (p is LineBreakClass.PO or LineBreakClass.PR)
        {
            if (n == LineBreakClass.NU)
            {
                return LineBreakOpportunity.None;
            }

            if (n == LineBreakClass.OP && (afterNext == LineBreakClass.NU || (afterNext == LineBreakClass.IS && At(c, count, k + 2) == LineBreakClass.NU)))
            {
                return LineBreakOpportunity.None;
            }
        }

        if (p is LineBreakClass.HY or LineBreakClass.IS && n == LineBreakClass.NU)
        {
            return LineBreakOpportunity.None;
        }

        // LB26, LB27: Korean syllable blocks
        if ((p == LineBreakClass.JL && n is LineBreakClass.JL or LineBreakClass.JV or LineBreakClass.H2 or LineBreakClass.H3)
            || (p is LineBreakClass.JV or LineBreakClass.H2 && n is LineBreakClass.JV or LineBreakClass.JT)
            || (p is LineBreakClass.JT or LineBreakClass.H3 && n == LineBreakClass.JT))
        {
            return LineBreakOpportunity.None;
        }

        if ((p is LineBreakClass.JL or LineBreakClass.JV or LineBreakClass.JT or LineBreakClass.H2 or LineBreakClass.H3 && n == LineBreakClass.PO)
            || (p == LineBreakClass.PR && n is LineBreakClass.JL or LineBreakClass.JV or LineBreakClass.JT or LineBreakClass.H2 or LineBreakClass.H3))
        {
            return LineBreakOpportunity.None;
        }

        // LB28
        if (IsLetter(p) && IsLetter(n))
        {
            return LineBreakOpportunity.None;
        }

        // LB28a: orthographic syllables of Brahmic scripts
        if (p == LineBreakClass.AP && IsAksCircleOrAs(next))
        {
            return LineBreakOpportunity.None;
        }

        if (IsAksCircleOrAs(previous) && n is LineBreakClass.VF or LineBreakClass.VI)
        {
            return LineBreakOpportunity.None;
        }

        if (p == LineBreakClass.VI && k >= 2 && IsAksCircleOrAs(c[k - 2]) && IsAksOrCircle(next))
        {
            return LineBreakOpportunity.None;
        }

        if (IsAksCircleOrAs(previous) && IsAksCircleOrAs(next) && afterNext == LineBreakClass.VF)
        {
            return LineBreakOpportunity.None;
        }

        // LB29
        if (p == LineBreakClass.IS && IsLetter(n))
        {
            return LineBreakOpportunity.None;
        }

        // LB30
        if ((IsLetter(p) || p == LineBreakClass.NU) && n == LineBreakClass.OP && !next.EastAsian)
        {
            return LineBreakOpportunity.None;
        }

        if (p == LineBreakClass.CP && !previous.EastAsian && (IsLetter(n) || n == LineBreakClass.NU))
        {
            return LineBreakOpportunity.None;
        }

        // LB30a: regional indicators pair up
        if (p == LineBreakClass.RI && n == LineBreakClass.RI)
        {
            var run = 0;
            for (var j = k - 1; j >= 0 && c[j].Class == LineBreakClass.RI; j--)
            {
                run++;
            }

            if (run % 2 == 1)
            {
                return LineBreakOpportunity.None;
            }
        }

        // LB30b
        if (n == LineBreakClass.EM && (p == LineBreakClass.EB || previous.PictographicUnassigned))
        {
            return LineBreakOpportunity.None;
        }

        // LB31
        return LineBreakOpportunity.Allowed;
    }
}
