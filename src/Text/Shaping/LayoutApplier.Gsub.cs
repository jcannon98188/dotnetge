using System;
using System.Numerics;
using DotNetGE.Text.Fonts;

namespace DotNetGE.Text.Shaping;

internal sealed partial class LayoutApplier
{
    private bool ApplyGsub(int type, int s) => type switch
    {
        1 => ApplySingleSubst(s),
        2 => ApplyMultipleSubst(s),
        3 => ApplyAlternateSubst(s),
        4 => ApplyLigatureSubst(s),
        5 => ApplyContext(s),
        6 => ApplyChainContext(s),
        8 => ApplyReverseChainSubst(s),
        _ => false,
    };

    private bool ApplySingleSubst(int s)
    {
        var glyph = _b.Cur().Codepoint;
        var index = Coverage.Via16(_d, s, s + 2).Get(glyph);
        if (index < 0)
        {
            return false;
        }

        switch (Be.U16(_d, s))
        {
            case 1:
                ReplaceGlyph((glyph + (uint)Be.I16(_d, s + 4)) & 0xFFFF);
                return true;
            case 2:
                if (index >= Be.U16(_d, s + 4))
                {
                    return false;
                }

                ReplaceGlyph((uint)Be.U16(_d, s + 6 + index * 2));
                return true;
            default:
                return false;
        }
    }

    private bool ApplyMultipleSubst(int s)
    {
        var index = Coverage.Via16(_d, s, s + 2).Get(_b.Cur().Codepoint);
        if (index < 0 || index >= Be.U16(_d, s + 4))
        {
            return false;
        }

        var seq = s + Be.U16(_d, s + 6 + index * 2);
        var count = Be.U16(_d, seq);
        if (count == 1)
        {
            ReplaceGlyph((uint)Be.U16(_d, seq + 2));
            return true;
        }

        if (count == 0)
        {
            _b.DeleteGlyph();
            return true;
        }

        var klass = GlyphProps.IsLigature(_b.Cur()) ? GlyphProps.BaseGlyph : 0;
        var ligId = GlyphProps.GetLigId(_b.Cur());
        for (var i = 0; i < count; i++)
        {
            if (ligId == 0)
            {
                GlyphProps.SetLigPropsForComponent(ref _b.Cur(), i);
            }

            OutputGlyphForComponent((uint)Be.U16(_d, seq + 2 + i * 2), klass);
        }

        _b.SkipGlyph();
        return true;
    }

    private bool ApplyAlternateSubst(int s)
    {
        var index = Coverage.Via16(_d, s, s + 2).Get(_b.Cur().Codepoint);
        if (index < 0 || index >= Be.U16(_d, s + 4))
        {
            return false;
        }

        var set = s + Be.U16(_d, s + 6 + index * 2);
        var count = Be.U16(_d, set);
        if (count == 0)
        {
            return false;
        }

        var shift = BitOperations.TrailingZeroCount(_lookupMask);
        var altIndex = (int)((_lookupMask & _b.Cur().Mask) >> shift);
        if (altIndex == MaxFeatureValue && _random)
        {
            altIndex = (int)(_b.NextRandom() % (uint)count) + 1;
        }

        if (altIndex > count || altIndex == 0)
        {
            return false;
        }

        ReplaceGlyph((uint)Be.U16(_d, set + 2 + (altIndex - 1) * 2));
        return true;
    }

    private bool ApplyLigatureSubst(int s)
    {
        var index = Coverage.Via16(_d, s, s + 2).Get(_b.Cur().Codepoint);
        if (index < 0 || index >= Be.U16(_d, s + 4))
        {
            return false;
        }

        var set = s + Be.U16(_d, s + 6 + index * 2);
        var num = Be.U16(_d, set);
        for (var i = 0; i < num; i++)
        {
            var lig = set + Be.U16(_d, set + 2 + i * 2);
            var ligGlyph = (uint)Be.U16(_d, lig);
            var count = Be.U16(_d, lig + 2);
            if (count == 0)
            {
                continue;
            }

            if (count == 1)
            {
                ReplaceGlyph(ligGlyph);
                return true;
            }

            if (MatchInput(count, lig + 4, MatchSpec.Glyphs, out var matchEnd, out var total))
            {
                LigateInput(count, matchEnd, ligGlyph, total);
                return true;
            }
        }

        return false;
    }

    private bool ApplyReverseChainSubst(int s)
    {
        if (_nesting != MaxNestingLevel)
        {
            return false;
        }

        var b = _b;
        var index = Coverage.Via16(_d, s, s + 2).Get(b.Cur().Codepoint);
        if (index < 0)
        {
            return false;
        }

        var backtrackCount = Be.U16(_d, s + 4);
        var backtrackPos = s + 6;
        var lookaheadCountPos = backtrackPos + backtrackCount * 2;
        var lookaheadCount = Be.U16(_d, lookaheadCountPos);
        var lookaheadPos = lookaheadCountPos + 2;
        var substituteCountPos = lookaheadPos + lookaheadCount * 2;
        if (index >= Be.U16(_d, substituteCountPos))
        {
            return false;
        }

        var spec = MatchSpec.Covered(s);
        if (MatchBacktrack(backtrackCount, backtrackPos, in spec, out _)
            && MatchLookahead(lookaheadCount, lookaheadPos, in spec, b.Idx + 1, out _))
        {
            ReplaceGlyphInPlace((uint)Be.U16(_d, substituteCountPos + 2 + index * 2));
            return true;
        }

        return false;
    }

    // ---- context lookups, shared by GSUB 5/6 and GPOS 7/8 ----

    private bool ApplyContext(int s)
    {
        var glyph = _b.Cur().Codepoint;
        var format = Be.U16(_d, s);
        if (format == 3)
        {
            var glyphCount = Be.U16(_d, s + 2);
            var lookupCount = Be.U16(_d, s + 4);
            if (CoverageAt(s, Be.U16(_d, s + 6)).Get(glyph) < 0)
            {
                return false;
            }

            return ApplyContextRule(glyphCount, s + 8, lookupCount, s + 6 + glyphCount * 2, MatchSpec.Covered(s));
        }

        var index = Coverage.Via16(_d, s, s + 2).Get(glyph);
        if (index < 0)
        {
            return false;
        }

        MatchSpec spec;
        int set;
        if (format == 1)
        {
            if (index >= Be.U16(_d, s + 4))
            {
                return false;
            }

            set = Be.U16(_d, s + 6 + index * 2);
            spec = MatchSpec.Glyphs;
        }
        else if (format == 2)
        {
            var classDef = ClassDef.Via16(_d, s, s + 4);
            var klass = classDef.Get(glyph);
            if (klass >= Be.U16(_d, s + 6))
            {
                return false;
            }

            set = Be.U16(_d, s + 8 + klass * 2);
            spec = MatchSpec.Classified(classDef);
        }
        else
        {
            return false;
        }

        if (set == 0)
        {
            return false;
        }

        set += s;
        var rules = Be.U16(_d, set);
        for (var i = 0; i < rules; i++)
        {
            var rule = set + Be.U16(_d, set + 2 + i * 2);
            var inputCount = Be.U16(_d, rule);
            var lookupCount = Be.U16(_d, rule + 2);
            var records = rule + 4 + (inputCount != 0 ? inputCount - 1 : 0) * 2;
            if (ApplyContextRule(inputCount, rule + 4, lookupCount, records, spec))
            {
                return true;
            }
        }

        return false;
    }

    private bool ApplyContextRule(int inputCount, int inputPos, int lookupCount, int recordsPos, in MatchSpec spec)
    {
        if (inputCount > MaxContextLength || !_b.Successful)
        {
            return false;
        }

        if (MatchInput(inputCount, inputPos, in spec, out var matchEnd, out _))
        {
            ApplyLookups(inputCount, lookupCount, recordsPos, matchEnd);
            return true;
        }

        return false;
    }

    private bool ApplyChainContext(int s)
    {
        var glyph = _b.Cur().Codepoint;
        var format = Be.U16(_d, s);
        if (format == 3)
        {
            var backtrackCount = Be.U16(_d, s + 2);
            var backtrackPos = s + 4;
            var inputCountPos = backtrackPos + backtrackCount * 2;
            var inputCount = Be.U16(_d, inputCountPos);
            var inputPos = inputCountPos + 2;
            var lookaheadCountPos = inputPos + inputCount * 2;
            var lookaheadCount = Be.U16(_d, lookaheadCountPos);
            var lookaheadPos = lookaheadCountPos + 2;
            var lookupCountPos = lookaheadPos + lookaheadCount * 2;
            if (inputCount == 0 || CoverageAt(s, Be.U16(_d, inputPos)).Get(glyph) < 0)
            {
                return false;
            }

            var spec = MatchSpec.Covered(s);
            return ApplyChainRule(
                backtrackCount, backtrackPos, spec,
                inputCount, inputPos + 2, spec,
                lookaheadCount, lookaheadPos, spec,
                Be.U16(_d, lookupCountPos), lookupCountPos + 2);
        }

        var index = Coverage.Via16(_d, s, s + 2).Get(glyph);
        if (index < 0)
        {
            return false;
        }

        MatchSpec backtrackSpec, inputSpec, lookaheadSpec;
        int set;
        if (format == 1)
        {
            if (index >= Be.U16(_d, s + 4))
            {
                return false;
            }

            set = Be.U16(_d, s + 6 + index * 2);
            backtrackSpec = inputSpec = lookaheadSpec = MatchSpec.Glyphs;
        }
        else if (format == 2)
        {
            var backtrackClasses = ClassDef.Via16(_d, s, s + 4);
            var inputClasses = ClassDef.Via16(_d, s, s + 6);
            var lookaheadClasses = ClassDef.Via16(_d, s, s + 8);
            var klass = inputClasses.Get(glyph);
            if (klass >= Be.U16(_d, s + 10))
            {
                return false;
            }

            set = Be.U16(_d, s + 12 + klass * 2);
            backtrackSpec = MatchSpec.Classified(backtrackClasses);
            inputSpec = MatchSpec.Classified(inputClasses);
            lookaheadSpec = MatchSpec.Classified(lookaheadClasses);
        }
        else
        {
            return false;
        }

        if (set == 0)
        {
            return false;
        }

        set += s;
        var rules = Be.U16(_d, set);
        for (var i = 0; i < rules; i++)
        {
            var rule = set + Be.U16(_d, set + 2 + i * 2);
            var backtrackCount = Be.U16(_d, rule);
            var backtrackPos = rule + 2;
            var inputCountPos = backtrackPos + backtrackCount * 2;
            var inputCount = Be.U16(_d, inputCountPos);
            var inputPos = inputCountPos + 2;
            var lookaheadCountPos = inputPos + (inputCount != 0 ? inputCount - 1 : 0) * 2;
            var lookaheadCount = Be.U16(_d, lookaheadCountPos);
            var lookaheadPos = lookaheadCountPos + 2;
            var lookupCountPos = lookaheadPos + lookaheadCount * 2;
            if (ApplyChainRule(
                backtrackCount, backtrackPos, backtrackSpec,
                inputCount, inputPos, inputSpec,
                lookaheadCount, lookaheadPos, lookaheadSpec,
                Be.U16(_d, lookupCountPos), lookupCountPos + 2))
            {
                return true;
            }
        }

        return false;
    }

    private bool ApplyChainRule(
        int backtrackCount, int backtrackPos, in MatchSpec backtrackSpec,
        int inputCount, int inputPos, in MatchSpec inputSpec,
        int lookaheadCount, int lookaheadPos, in MatchSpec lookaheadSpec,
        int lookupCount, int recordsPos)
    {
        if (inputCount > MaxContextLength || !_b.Successful)
        {
            return false;
        }

        if (!MatchInput(inputCount, inputPos, in inputSpec, out var matchEnd, out _)
            || !MatchLookahead(lookaheadCount, lookaheadPos, in lookaheadSpec, matchEnd, out _))
        {
            return false;
        }

        if (!MatchBacktrack(backtrackCount, backtrackPos, in backtrackSpec, out _))
        {
            return false;
        }

        ApplyLookups(inputCount, lookupCount, recordsPos, matchEnd);
        return true;
    }

    /// <summary>The coverage table at <paramref name="baseOffset"/> + <paramref name="offset"/>; empty for a null offset.</summary>
    private Coverage CoverageAt(int baseOffset, int offset) => offset == 0 ? default : new Coverage(_d, baseOffset + offset);
}
