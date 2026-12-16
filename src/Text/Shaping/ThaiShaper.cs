using System;
using DotNetGE.Text.Fonts;

namespace DotNetGE.Text.Shaping;

/// <summary>
/// The Thai and Lao shaper (<c>hb-ot-shaper-thai.cc</c>): SARA AM is decomposed into NIKHAHIT and SARA AA, with the NIKHAHIT moved
/// back over the above-base marks that precede it.
/// </summary>
/// <remarks>
/// Not ported, so the engine refuses rather than guesses: the Windows and Mac private-use fallback that HarfBuzz applies to a Thai font
/// without Thai GSUB. Such a font throws <see cref="NotSupportedException"/> when shaped.
/// </remarks>
internal sealed class ThaiShaper : ScriptShaper
{
    public static readonly ThaiShaper Instance = new();

    private ThaiShaper()
    {
    }

    public override string Name => "thai";

    // Thai and Lao share their layout at a fixed offset (Lao is Thai + 0x80), so one test serves both scripts.
    private static bool IsSaraAm(uint u) => (u & ~0x0080u) == 0x0E33;

    private static bool IsAboveBaseMark(uint u)
    {
        var x = u & ~0x0080u;
        return (x >= 0x0E34 && x <= 0x0E37) || (x >= 0x0E47 && x <= 0x0E4E) || x == 0x0E31 || x == 0x0E3B;
    }

    public override void PreprocessText(ShapePlan plan, ShapeBuffer buffer, FontFace font)
    {
        buffer.ClearOutput();
        var count = buffer.Len;
        while (buffer.Idx < count)
        {
            var u = buffer.Cur().Codepoint;
            if (!IsSaraAm(u))
            {
                buffer.NextGlyph();
                continue;
            }

            // SARA AM: decompose into NIKHAHIT + SARA AA and reorder.
            buffer.OutputGlyph(u - 0x0E33 + 0x0E4D);
            GlyphProps.SetContinuation(ref buffer.Prev());
            buffer.HasContinuations = true;
            buffer.ReplaceGlyph(u - 1);

            // Make the NIKHAHIT be recognized as a mark when zeroing widths.
            var end = buffer.OutLen;
            GlyphProps.SetGeneralCategory(ref buffer.OutInfo[end - 2], GeneralCategory.NonSpacingMark);

            var start = end - 2;
            while (start > 0 && IsAboveBaseMark(buffer.OutInfo[start - 1].Codepoint))
            {
                start--;
            }

            if (start + 2 < end)
            {
                // Move the NIKHAHIT (end - 2) to the beginning.
                buffer.MergeOutClusters(start, end);
                var moved = buffer.OutInfo[end - 2];
                Array.Copy(buffer.OutInfo, start, buffer.OutInfo, start + 1, end - start - 2);
                buffer.OutInfo[start] = moved;
            }

            // Since the SARA AM was decomposed and the NIKHAHIT is combining, merge clusters with the previous cluster.
            if (start > 0)
            {
                buffer.MergeOutClusters(start - 1, end);
            }
        }

        buffer.Sync();

        // A Thai font without Thai GSUB would get HarfBuzz's private-use fallback.
        if (plan.Props.Script == "Thai" && Array.IndexOf(plan.Props.ScriptTags, plan.ChosenScript[0]) < 0)
        {
            throw new NotSupportedException("The font has no Thai GSUB script; the private-use Thai fallback shaping is not supported.");
        }
    }
}
