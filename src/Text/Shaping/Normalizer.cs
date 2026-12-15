using DotNetGE.Text.Fonts;
using DotNetGE.Text.Unicode;

namespace DotNetGE.Text.Shaping;

/// <summary>
/// The shaper's normalization step (<c>hb-ot-shape-normalize.cc</c>, composed-diacritics mode): maps code points to glyphs,
/// decomposing and recomposing so that the font's own precomposed glyphs are used where it has them, reorders combining
/// marks by class and handles variation selectors.
/// </summary>
internal sealed class Normalizer
{
    private const int MaxCombiningMarks = 32;

    private readonly ShapeBuffer _b;
    private readonly FontFace _font;

    private Normalizer(ShapeBuffer buffer, FontFace font)
    {
        _b = buffer;
        _font = font;
    }

    public static void Run(ShapeBuffer buffer, FontFace font) => new Normalizer(buffer, font).Normalize();

    private void Normalize()
    {
        var b = _b;
        if (b.Len == 0)
        {
            return;
        }

        var allSimple = true;
        b.ClearOutput();
        var count = b.Len;
        b.Idx = 0;
        do
        {
            int end;
            for (end = b.Idx + 1; end < count; end++)
            {
                if (GlyphProps.IsUnicodeMark(b.Info[end]))
                {
                    break;
                }
            }

            if (end < count)
            {
                end--;
            }

            var done = 0;
            for (var k = b.Idx; k < end; k++)
            {
                if (!_font.TryGetNominalGlyph(b.Info[k].Codepoint, out var g))
                {
                    break;
                }

                b.Info[k].NormalizerGlyph = g;
                done++;
            }

            b.NextGlyphs(done);
            while (b.Idx < end && b.Successful)
            {
                DecomposeCurrentCharacter(true);
            }

            if (b.Idx == count || !b.Successful)
            {
                break;
            }

            allSimple = false;
            for (end = b.Idx + 1; end < count; end++)
            {
                if (!GlyphProps.IsUnicodeMark(b.Info[end]))
                {
                    break;
                }
            }

            DecomposeMultiCharCluster(end, false);
        }
        while (b.Idx < count && b.Successful);

        if (b.Successful && b.OutLen != count)
        {
            allSimple = false;
        }

        b.Sync();

        if (!allSimple)
        {
            Reorder();
        }

        if (b.HasCgj)
        {
            UnhideCgj();
        }

        if (!allSimple && b.Successful)
        {
            Compose();
        }
    }

    private void Reorder()
    {
        var b = _b;
        var count = b.Len;
        var info = b.Info;
        for (var i = 0; i < count; i++)
        {
            if (GlyphProps.GetModifiedCombiningClass(info[i]) == 0)
            {
                continue;
            }

            int end;
            for (end = i + 1; end < count; end++)
            {
                if (GlyphProps.GetModifiedCombiningClass(info[end]) == 0)
                {
                    break;
                }
            }

            if (end - i > MaxCombiningMarks)
            {
                i = end;
                continue;
            }

            SortByCombiningClass(i, end);
            i = end;
        }
    }

    /// <summary>A stable insertion sort that merges the clusters of everything it moves, as <c>hb_buffer_t::sort</c> does.</summary>
    private void SortByCombiningClass(int start, int end)
    {
        var b = _b;
        var info = b.Info;
        for (var i = start + 1; i < end; i++)
        {
            var j = i;
            while (j > start && GlyphProps.GetModifiedCombiningClass(info[j - 1]) > GlyphProps.GetModifiedCombiningClass(info[i]))
            {
                j--;
            }

            if (i == j)
            {
                continue;
            }

            b.MergeClusters(j, i + 1);
            var t = info[i];
            System.Array.Copy(info, j, info, j + 1, i - j);
            info[j] = t;
        }
    }

    private void UnhideCgj()
    {
        var info = _b.Info;
        var count = _b.Len;
        for (var i = 1; i + 1 < count; i++)
        {
            if (info[i].Codepoint == 0x034F
                && (GlyphProps.GetModifiedCombiningClass(info[i + 1]) == 0
                    || GlyphProps.GetModifiedCombiningClass(info[i - 1]) <= GlyphProps.GetModifiedCombiningClass(info[i + 1])))
            {
                GlyphProps.Unhide(ref info[i]);
            }
        }
    }

    private void Compose()
    {
        var b = _b;
        b.ClearOutput();
        var count = b.Len;
        var starter = 0;
        b.NextGlyph();
        while (b.Idx < count)
        {
            if (GlyphProps.IsUnicodeMark(b.Cur()))
            {
                if ((starter == b.OutLen - 1
                        || GlyphProps.GetModifiedCombiningClass(b.Prev()) < GlyphProps.GetModifiedCombiningClass(b.Cur()))
                    && UnicodeProperties.Compose(b.OutInfo[starter].Codepoint, b.Cur().Codepoint, out var composed)
                    && _font.TryGetNominalGlyph(composed, out var glyph))
                {
                    b.NextGlyph();
                    b.MergeOutClusters(starter, b.OutLen);
                    b.OutLen--;
                    b.OutInfo[starter].Codepoint = composed;
                    b.OutInfo[starter].NormalizerGlyph = glyph;
                    Shaper.SetUnicodeProps(ref b.OutInfo[starter], b);
                    continue;
                }
            }

            b.NextGlyph();
            if (GlyphProps.GetModifiedCombiningClass(b.Prev()) == 0)
            {
                starter = b.OutLen - 1;
            }
        }

        b.Sync();
    }

    private void NextChar(uint glyph)
    {
        _b.Cur().NormalizerGlyph = glyph;
        _b.NextGlyph();
    }

    private void OutputChar(uint unichar, uint glyph)
    {
        _b.Cur().NormalizerGlyph = glyph;
        _b.OutputGlyph(unichar);
        Shaper.SetUnicodeProps(ref _b.Prev(), _b);
    }

    private void SetGlyph(ref GlyphInfo info)
    {
        _font.TryGetNominalGlyph(info.Codepoint, out var glyph);
        info.NormalizerGlyph = glyph;
    }

    private int Decompose(bool shortest, uint ab)
    {
        if (!UnicodeProperties.Decompose(ab, out var a, out var bb))
        {
            return 0;
        }

        uint bGlyph = 0;
        if (bb != 0 && !_font.TryGetNominalGlyph(bb, out bGlyph))
        {
            return 0;
        }

        var hasA = _font.TryGetNominalGlyph(a, out var aGlyph);
        if (shortest && hasA)
        {
            OutputChar(a, aGlyph);
            if (bb != 0)
            {
                OutputChar(bb, bGlyph);
                return 2;
            }

            return 1;
        }

        var ret = Decompose(shortest, a);
        if (ret != 0)
        {
            if (bb != 0)
            {
                OutputChar(bb, bGlyph);
                return ret + 1;
            }

            return ret;
        }

        if (hasA)
        {
            OutputChar(a, aGlyph);
            if (bb != 0)
            {
                OutputChar(bb, bGlyph);
                return 2;
            }

            return 1;
        }

        return 0;
    }

    private void DecomposeCurrentCharacter(bool shortest)
    {
        var b = _b;
        var u = b.Cur().Codepoint;
        uint glyph;
        if (shortest && _font.TryGetNominalGlyph(u, out glyph))
        {
            NextChar(glyph);
            return;
        }

        if (Decompose(shortest, u) != 0)
        {
            b.SkipGlyph();
            return;
        }

        if (!shortest && _font.TryGetNominalGlyph(u, out glyph))
        {
            NextChar(glyph);
            return;
        }

        glyph = 0;
        if (GlyphProps.IsUnicodeSpace(b.Cur()))
        {
            var spaceType = UnicodeProperties.GetSpaceFallbackType(u);
            if (spaceType != SpaceTypes.NotSpace && _font.TryGetNominalGlyph(0x0020, out var spaceGlyph))
            {
                GlyphProps.SetSpaceFallbackType(ref b.Cur(), spaceType);
                NextChar(spaceGlyph);
                b.HasSpaceFallback = true;
                return;
            }
        }

        if (u == 0x2011 && _font.TryGetNominalGlyph(0x2010, out var otherGlyph))
        {
            NextChar(otherGlyph);
            return;
        }

        NextChar(glyph);
    }

    private void DecomposeMultiCharCluster(int end, bool shortCircuit)
    {
        var b = _b;
        for (var i = b.Idx; i < end && b.Successful; i++)
        {
            if (UnicodeProperties.IsVariationSelector(b.Info[i].Codepoint))
            {
                HandleVariationSelectorCluster(end);
                return;
            }
        }

        while (b.Idx < end && b.Successful)
        {
            DecomposeCurrentCharacter(shortCircuit);
        }
    }

    private void HandleVariationSelectorCluster(int end)
    {
        var b = _b;
        while (b.Idx < end - 1 && b.Successful)
        {
            if (UnicodeProperties.IsVariationSelector(b.Cur(1).Codepoint))
            {
                if (_font.TryGetVariationGlyph(b.Cur().Codepoint, b.Cur(1).Codepoint, out var variantGlyph))
                {
                    b.Cur().NormalizerGlyph = variantGlyph;
                    System.Span<uint> unicode = [b.Cur().Codepoint];
                    b.ReplaceGlyphs(2, 1, unicode);
                }
                else
                {
                    SetGlyph(ref b.Cur());
                    b.NextGlyph();
                    GlyphProps.SetVariationSelector(ref b.Cur(), true);
                    SetGlyph(ref b.Cur());
                    b.NextGlyph();
                }

                while (b.Idx < end && b.Successful && UnicodeProperties.IsVariationSelector(b.Cur().Codepoint))
                {
                    SetGlyph(ref b.Cur());
                    b.NextGlyph();
                }
            }
            else
            {
                SetGlyph(ref b.Cur());
                b.NextGlyph();
            }
        }

        if (b.Idx < end)
        {
            SetGlyph(ref b.Cur());
            b.NextGlyph();
        }
    }
}
