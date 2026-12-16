using System;
using System.Collections.Generic;
using DotNetGE.Text.Fonts;
using DotNetGE.Text.Unicode;

namespace DotNetGE.Text.Shaping;

/// <summary>One positioned glyph of a shaping result, in font units. <see cref="Cluster"/> is the cluster value supplied for the input it came from.</summary>
internal readonly record struct ShapedGlyph(uint GlyphId, uint Cluster, int XAdvance, int YAdvance, int XOffset, int YOffset);

/// <summary>
/// Shapes text by the same sequence of steps as HarfBuzz's default shaper: Unicode properties,
/// cluster formation, normalization, glyph mapping, GSUB, default advances, GPOS, mark and default-ignorable handling.
/// Output is in font units (the equivalent of HarfBuzz with the font scale equal to units per em).
/// </summary>
internal sealed class Shaper
{
    private readonly FontFace _font;

    public Shaper(FontFace font)
    {
        _font = font;
    }

    /// <summary>Shapes <paramref name="codepoints"/>, giving each the matching entry of <paramref name="clusters"/> as its initial cluster.</summary>
    public ShapedGlyph[] Shape(ReadOnlySpan<uint> codepoints, ReadOnlySpan<uint> clusters, ReadOnlySpan<UserFeature> features) =>
        Shape(ShapeProperties.Latin, codepoints, clusters, features);

    /// <summary>Shapes <paramref name="codepoints"/> as a run of the given script, direction and language.</summary>
    /// <exception cref="NotSupportedException">The script has no shaping engine that has passed its gate.</exception>
    public ShapedGlyph[] Shape(ShapeProperties props, ReadOnlySpan<uint> codepoints, ReadOnlySpan<uint> clusters, ReadOnlySpan<UserFeature> features)
    {
        if (codepoints.Length != clusters.Length)
        {
            throw new ArgumentException("Each code point needs a cluster value.", nameof(clusters));
        }

        var buffer = new ShapeBuffer();
        for (var i = 0; i < codepoints.Length; i++)
        {
            buffer.Add(codepoints[i], clusters[i]);
            if (codepoints[i] >= 0x80)
            {
                buffer.HasNonASCII = true;
            }
        }

        if (buffer.Len == 0)
        {
            return [];
        }

        var plan = ShapePlan.Create(_font, props, features);
        ShapeCore(buffer, plan);

        var result = new ShapedGlyph[buffer.Len];
        for (var i = 0; i < result.Length; i++)
        {
            ref readonly var info = ref buffer.Info[i];
            ref readonly var pos = ref buffer.Pos[i];
            result[i] = new ShapedGlyph(info.Codepoint, info.Cluster, pos.XAdvance, pos.YAdvance, pos.XOffset, pos.YOffset);
        }

        return result;
    }

    /// <summary>Shapes a string, using the UTF-16 index of each code point's first unit as its cluster.</summary>
    public ShapedGlyph[] Shape(string text, ReadOnlySpan<UserFeature> features) => Shape(ShapeProperties.Latin, text, features);

    /// <summary>Shapes a string as a run of the given script, direction and language.</summary>
    public ShapedGlyph[] Shape(ShapeProperties props, string text, ReadOnlySpan<UserFeature> features)
    {
        var codepoints = new List<uint>(text.Length);
        var clusters = new List<uint>(text.Length);
        for (var i = 0; i < text.Length; i++)
        {
            int cp = text[i];
            var start = i;
            if (char.IsHighSurrogate(text[i]) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]))
            {
                cp = char.ConvertToUtf32(text[i], text[i + 1]);
                i++;
            }

            codepoints.Add((uint)cp);
            clusters.Add((uint)start);
        }

        return Shape(props, System.Runtime.InteropServices.CollectionsMarshal.AsSpan(codepoints), System.Runtime.InteropServices.CollectionsMarshal.AsSpan(clusters), features);
    }

    /// <summary>Parses a comma-separated feature list such as <c>+smcp,-kern,ss01</c> into user features (a bare tag turns the feature on).</summary>
    public static UserFeature[] ParseFeatures(string? list)
    {
        if (string.IsNullOrWhiteSpace(list))
        {
            return [];
        }

        var result = new List<UserFeature>();
        foreach (var part in list.Split(','))
        {
            var item = part.Trim();
            if (item.Length == 0)
            {
                continue;
            }

            uint value = 1;
            if (item[0] == '-')
            {
                value = 0;
                item = item[1..];
            }
            else if (item[0] == '+')
            {
                item = item[1..];
            }

            if (item.Length != 4)
            {
                throw new FormatException($"Not a four-character feature tag: '{part}'.");
            }

            result.Add(new UserFeature(Be.Tag(item), value));
        }

        return [.. result];
    }

    /// <summary>Sets the Unicode-derived properties of one glyph (<c>_hb_glyph_info_set_unicode_props</c>), recording buffer-wide flags.</summary>
    public static void SetUnicodeProps(ref GlyphInfo info, ShapeBuffer b)
    {
        var u = info.Codepoint;
        int props = UnicodeProperties.GetGeneralCategory(u);
        if (u >= 0x80)
        {
            if (UnicodeProperties.IsDefaultIgnorable(u))
            {
                b.HasDefaultIgnorables = true;
                props |= GlyphProps.UIgnorable;
                if (u == 0x200C)
                {
                    props |= GlyphProps.UCfZwnj;
                }
                else if (u == 0x200D)
                {
                    props |= GlyphProps.UCfZwj;
                }
                else if (u is >= 0x180B and <= 0x180D or 0x180F)
                {
                    props |= GlyphProps.UHidden;
                }
                else if (u is >= 0xE0020 and <= 0xE007F)
                {
                    props |= GlyphProps.UHidden;
                }
                else if (u == 0x034F)
                {
                    b.HasCgj = true;
                    props |= GlyphProps.UHidden;
                }
            }

            if (GeneralCategory.IsMark(props & GlyphProps.UGenCat))
            {
                b.HasContinuations = true;
                props |= GlyphProps.UContinuation;
                props |= UnicodeProperties.GetModifiedCombiningClass(u) << 8;
            }
        }

        info.UnicodeProps = (ushort)props;
    }

    private void ShapeCore(ShapeBuffer b, ShapePlan plan)
    {
        b.Enter();
        b.Backward = plan.Backward;
        var shaper = plan.Shaper;

        SetUnicodeProperties(b, plan.GlobalMask);
        FormClusters(b);
        EnsureNativeDirection(b, plan);
        shaper.PreprocessText(plan, b, _font);

        // substitute_pre: rotate characters, normalize, set up masks, map to glyphs.
        if (plan.Backward)
        {
            RotateChars(b, plan);
        }

        Normalizer.Run(plan, b, _font);
        SetupFractionMasks(b, plan);
        shaper.SetupMasks(plan, b, _font);
        for (var i = 0; i < b.Len; i++)
        {
            b.Info[i].Codepoint = b.Info[i].NormalizerGlyph;
        }

        // substitute_plan.
        var gdef = _font.Gdef;
        for (var i = 0; i < b.Len; i++)
        {
            ref var info = ref b.Info[i];
            info.GlyphProps = gdef.GetGlyphProps(info.Codepoint);
            GlyphProps.ClearLigProps(ref info);
        }

        if (plan.FallbackGlyphClasses)
        {
            SynthesizeGlyphClasses(b);
        }

        var applier = new LayoutApplier(b, _font);
        applier.Apply(plan, 0);

        // position.
        b.ClearPositions();
        for (var i = 0; i < b.Len; i++)
        {
            b.Pos[i].XAdvance = _font.GetHorizontalAdvance(b.Info[i].Codepoint);
        }

        if (b.HasSpaceFallback)
        {
            FallbackSpaces(b);
        }

        // When the font has no GPOS and the text runs forward, a mark whose advance is zeroed moves with it so it hangs over the previous glyph.
        var adjustOffsetsWhenZeroing = plan.AdjustMarkPositioningWhenZeroing && !b.Backward;
        if (plan.ZeroMarks && shaper.ZeroWidthMarks == ZeroWidthMarks.ByGdefEarly)
        {
            ZeroMarkWidths(b, adjustOffsetsWhenZeroing);
        }

        if (plan.ApplyGpos)
        {
            applier.Apply(plan, 1);
        }

        if (plan.ZeroMarks && shaper.ZeroWidthMarks == ZeroWidthMarks.ByGdefLate)
        {
            ZeroMarkWidths(b, adjustOffsetsWhenZeroing);
        }

        ZeroWidthDefaultIgnorables(b);
        if (b.HasGposAttachment)
        {
            applier.PropagateAttachmentOffsets();
        }

        if (b.Backward)
        {
            b.Reverse();
        }

        // substitute_post.
        HideDefaultIgnorables(b);
        shaper.PostprocessGlyphs(plan, b, _font);
    }

    /// <summary>Reverses a run whose requested direction is not its script's native one, keeping each grapheme's characters in order (<c>hb_ensure_native_direction</c>).</summary>
    private static void EnsureNativeDirection(ShapeBuffer b, ShapePlan plan)
    {
        if (plan.Props.Rtl == ScriptEngines.Info(plan.Props.Script).NativeRtl || b.Len == 0)
        {
            return;
        }

        b.ReverseGroups(static (in GlyphInfo previous, in GlyphInfo current) => GlyphProps.IsContinuation(current));
        b.Backward = !b.Backward;
    }

    /// <summary>Replaces right-to-left characters by their mirror images, or marks them for the <c>rtlm</c> feature (<c>hb_ot_rotate_chars</c>).</summary>
    private void RotateChars(ShapeBuffer b, ShapePlan plan)
    {
        var rtlm = plan.RtlmMask;
        for (var i = 0; i < b.Len; i++)
        {
            var mirrored = UnicodeProperties.GetMirroring(b.Info[i].Codepoint);
            if (mirrored != b.Info[i].Codepoint && _font.TryGetNominalGlyph(mirrored, out _))
            {
                b.Info[i].Codepoint = mirrored;
            }
            else
            {
                b.Info[i].Mask |= rtlm;
            }
        }
    }

    private static void SetUnicodeProperties(ShapeBuffer b, uint globalMask)
    {
        var count = b.Len;
        var info = b.Info;
        for (var i = 0; i < count; i++)
        {
            info[i].Mask = globalMask;
            SetUnicodeProps(ref info[i], b);
            if (info[i].Codepoint < 0x80)
            {
                continue;
            }

            var category = GlyphProps.GetGeneralCategory(info[i]);
            if (category is GeneralCategory.LowercaseLetter or GeneralCategory.UppercaseLetter or GeneralCategory.TitlecaseLetter
                or GeneralCategory.OtherLetter or GeneralCategory.SpaceSeparator)
            {
                continue;
            }

            var u = info[i].Codepoint;
            if (category == GeneralCategory.ModifierSymbol && u is >= 0x1F3FB and <= 0x1F3FF)
            {
                GlyphProps.SetContinuation(ref info[i]);
                b.HasContinuations = true;
            }
            else if (i != 0 && IsRegionalIndicator(u))
            {
                if (IsRegionalIndicator(info[i - 1].Codepoint) && !GlyphProps.IsContinuation(info[i - 1]))
                {
                    GlyphProps.SetContinuation(ref info[i]);
                    b.HasContinuations = true;
                }
            }
            else if (GlyphProps.IsZwj(info[i]))
            {
                // A following Extended_Pictographic character joins the ZWJ's cluster too. The property comes from the shared
                // generated data (Unicode 17), HarfBuzz 15.2.0 uses 18; the difference is only newly added pictographs.
                GlyphProps.SetContinuation(ref info[i]);
                b.HasContinuations = true;
                if (i + 1 < count && UnicodeData.IsExtendedPictographic((int)info[i + 1].Codepoint))
                {
                    i++;
                    info[i].Mask = globalMask;
                    SetUnicodeProps(ref info[i], b);
                    GlyphProps.SetContinuation(ref info[i]);
                }
            }
            else if (u is 0xFF9E or 0xFF9F or (>= 0xE0020 and <= 0xE007F))
            {
                GlyphProps.SetContinuation(ref info[i]);
                b.HasContinuations = true;
            }
        }
    }

    private static bool IsRegionalIndicator(uint u) => u is >= 0x1F1E6 and <= 0x1F1FF;

    /// <summary>Merges the clusters of each grapheme: a starter and the continuation characters that follow it.</summary>
    private static void FormClusters(ShapeBuffer b)
    {
        if (!b.HasContinuations)
        {
            return;
        }

        var count = b.Len;
        var start = 0;
        while (start < count)
        {
            var end = start + 1;
            while (end < count && GlyphProps.IsContinuation(b.Info[end]))
            {
                end++;
            }

            b.MergeClusters(start, end);
            start = end;
        }
    }

    private static void SetupFractionMasks(ShapeBuffer b, ShapePlan plan)
    {
        if (!plan.HasFrac)
        {
            return;
        }

        var count = b.Len;
        var info = b.Info;
        var preMask = plan.NumrMask | plan.FracMask;
        var postMask = plan.FracMask | plan.DnomMask;
        for (var i = 0; i < count; i++)
        {
            if (info[i].Codepoint != 0x2044)
            {
                continue;
            }

            int start = i, end = i + 1;
            while (start > 0 && GlyphProps.GetGeneralCategory(info[start - 1]) == GeneralCategory.DecimalNumber)
            {
                start--;
            }

            while (end < count && GlyphProps.GetGeneralCategory(info[end]) == GeneralCategory.DecimalNumber)
            {
                end++;
            }

            if (start == i || end == i + 1)
            {
                continue;
            }

            for (var j = start; j < i; j++)
            {
                info[j].Mask |= preMask;
            }

            info[i].Mask |= plan.FracMask;
            for (var j = i + 1; j < end; j++)
            {
                info[j].Mask |= postMask;
            }

            i = end - 1;
        }
    }

    /// <summary>Gives glyphs without GDEF classes a class from their Unicode category, as <c>hb_synthesize_glyph_classes</c> does.</summary>
    private static void SynthesizeGlyphClasses(ShapeBuffer b)
    {
        for (var i = 0; i < b.Len; i++)
        {
            ref var info = ref b.Info[i];
            info.GlyphProps = GlyphProps.GetGeneralCategory(info) == GeneralCategory.NonSpacingMark && !GlyphProps.IsDefaultIgnorable(info)
                ? GlyphProps.Mark
                : GlyphProps.BaseGlyph;
        }
    }

    /// <summary>Widths for the Unicode space characters the font has no glyph of its own for (<c>_hb_ot_shape_fallback_spaces</c>).</summary>
    private void FallbackSpaces(ShapeBuffer b)
    {
        var upem = _font.UnitsPerEm;
        for (var i = 0; i < b.Len; i++)
        {
            ref var info = ref b.Info[i];
            if (!GlyphProps.IsUnicodeSpace(info) || (info.GlyphProps & GlyphProps.Ligated) != 0)
            {
                continue;
            }

            ref var pos = ref b.Pos[i];
            var type = GlyphProps.GetSpaceFallbackType(info);
            switch (type)
            {
                case SpaceTypes.Em:
                case SpaceTypes.Em2:
                case SpaceTypes.Em3:
                case SpaceTypes.Em4:
                case SpaceTypes.Em5:
                case SpaceTypes.Em6:
                case SpaceTypes.Em16:
                    pos.XAdvance = (upem + type / 2) / type;
                    break;
                case SpaceTypes.FourEm18:
                    pos.XAdvance = upem * 4 / 18;
                    break;
                case SpaceTypes.Figure:
                    for (uint c = '0'; c <= '9'; c++)
                    {
                        if (_font.TryGetNominalGlyph(c, out var glyph))
                        {
                            pos.XAdvance = _font.GetHorizontalAdvance(glyph);
                            break;
                        }
                    }

                    break;
                case SpaceTypes.Punctuation:
                    if (_font.TryGetNominalGlyph('.', out var punctuation) || _font.TryGetNominalGlyph(',', out punctuation))
                    {
                        pos.XAdvance = _font.GetHorizontalAdvance(punctuation);
                    }

                    break;
                case SpaceTypes.Narrow:
                    pos.XAdvance /= 2;
                    break;
            }
        }
    }

    private static void ZeroMarkWidths(ShapeBuffer b, bool adjustOffsets)
    {
        for (var i = 0; i < b.Len; i++)
        {
            if (!GlyphProps.IsMarkGlyph(b.Info[i]))
            {
                continue;
            }

            ref var pos = ref b.Pos[i];
            if (adjustOffsets)
            {
                pos.XOffset -= pos.XAdvance;
                pos.YOffset -= pos.YAdvance;
            }

            pos.XAdvance = 0;
            pos.YAdvance = 0;
        }
    }

    private static void ZeroWidthDefaultIgnorables(ShapeBuffer b)
    {
        if (!b.HasDefaultIgnorables)
        {
            return;
        }

        for (var i = 0; i < b.Len; i++)
        {
            if (GlyphProps.IsDefaultIgnorable(b.Info[i]))
            {
                b.Pos[i].XAdvance = 0;
                b.Pos[i].YAdvance = 0;
                b.Pos[i].XOffset = 0;
            }
        }
    }

    private void HideDefaultIgnorables(ShapeBuffer b)
    {
        if (!b.HasDefaultIgnorables)
        {
            return;
        }

        if (_font.TryGetNominalGlyph(' ', out var invisible))
        {
            for (var i = 0; i < b.Len; i++)
            {
                if (GlyphProps.IsDefaultIgnorable(b.Info[i]))
                {
                    b.Info[i].Codepoint = invisible;
                }
            }
        }
        else
        {
            b.DeleteGlyphsInplace(static g => GlyphProps.IsDefaultIgnorable(g));
        }
    }
}
