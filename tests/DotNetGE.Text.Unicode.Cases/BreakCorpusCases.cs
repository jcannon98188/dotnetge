using System;
using System.Collections.Generic;
using System.Text;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Text.Unicode.Cases;

/// <summary>
/// The exact-pass gates of ADR 0015 and ADR 0020 for the three break algorithms: every line of the Unicode conformance files
/// (<c>GraphemeBreakTest</c>, <c>WordBreakTest</c>, <c>LineBreakTest</c>) must produce exactly the break positions the file lists.
/// </summary>
public static class BreakCorpusCases
{
    [Case]
    public static void GraphemeBreakTest_passes_exactly()
    {
        RunCorpus("GraphemeBreakTest.txt", static (text, boundaries) => Segmentation.GraphemeBoundaries(text, boundaries));
    }

    [Case]
    public static void WordBreakTest_passes_exactly()
    {
        RunCorpus("WordBreakTest.txt", static (text, boundaries) => Segmentation.WordBoundaries(text, boundaries));
    }

    [Case]
    public static void LineBreakTest_passes_exactly()
    {
        // The file lists only where a break is allowed or forbidden; both kinds of break (Allowed and Mandatory) are a divide sign there.
        RunCorpus("LineBreakTest.txt", static (text, boundaries) =>
        {
            var opportunities = new LineBreakOpportunity[text.Length + 1];
            Segmentation.LineBreaks(text, opportunities);
            for (var i = 0; i < opportunities.Length; i++)
            {
                boundaries[i] = opportunities[i] != LineBreakOpportunity.None;
            }
        });
    }

    [Case]
    public static void Line_breaks_tell_mandatory_from_allowed()
    {
        // From the UAX #14 rules: LB5 (hard break after LF, none between CR and LF), LB18 (after a space), LB3 (always at the end).
        var opportunities = new LineBreakOpportunity[8];
        Segmentation.LineBreaks("a b\r\nc", opportunities);

        Assert.Equal(LineBreakOpportunity.None, opportunities[0]);
        Assert.Equal(LineBreakOpportunity.None, opportunities[1]);
        Assert.Equal(LineBreakOpportunity.Allowed, opportunities[2]);
        Assert.Equal(LineBreakOpportunity.None, opportunities[3]);
        Assert.Equal(LineBreakOpportunity.None, opportunities[4]);
        Assert.Equal(LineBreakOpportunity.Mandatory, opportunities[5]);
        Assert.Equal(LineBreakOpportunity.Mandatory, opportunities[6]);
    }

    private static void RunCorpus(string file, BoundaryFunction find)
    {
        var failures = new List<string>();
        var total = 0;
        foreach (var test in BreakTest.Parse(Corpus.Lines(file)))
        {
            total++;
            var actual = new bool[test.Text.Length + 1];
            find(test.Text, actual);
            if (!actual.AsSpan().SequenceEqual(test.Expected))
            {
                if (failures.Count < 10)
                {
                    failures.Add($"line {test.LineNumber}: {Render(test.Text, test.Expected)} expected, {Render(test.Text, actual)} actual ({test.Description})");
                }
                else if (failures.Count == 10)
                {
                    failures.Add("...");
                }
            }
        }

        Assert.True(total > 0, file + " had no test lines");
        if (failures.Count > 0)
        {
            Assert.Fail($"{file}: failures (first ten shown) out of {total} lines:\n" + string.Join('\n', failures));
        }
    }

    private static string Render(string text, bool[] breaks)
    {
        var builder = new StringBuilder();
        for (var i = 0; i <= text.Length; i++)
        {
            if (i > 0 && i < text.Length && char.IsLowSurrogate(text[i]))
            {
                continue;
            }

            builder.Append(breaks[i] ? '÷' : '×');
            if (i < text.Length)
            {
                var codePoint = char.ConvertToUtf32(text, i);
                builder.Append(' ').Append(codePoint.ToString("X4", System.Globalization.CultureInfo.InvariantCulture)).Append(' ');
            }
        }

        return builder.ToString();
    }

    private delegate void BoundaryFunction(ReadOnlySpan<char> text, Span<bool> boundaries);
}
