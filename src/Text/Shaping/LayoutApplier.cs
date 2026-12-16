using System;
using DotNetGE.Text.Fonts;

namespace DotNetGE.Text.Shaping;

/// <summary>
/// Applies the lookups of a <see cref="ShapePlan"/> to a <see cref="ShapeBuffer"/>: the GSUB and GPOS engine. This is a port
/// of HarfBuzz's apply context (<c>hb-ot-layout-gsubgpos.hh</c>), kept close to the original so that the results agree with
/// it glyph for glyph, including its limits and its handling of skippable glyphs.
/// </summary>
internal sealed partial class LayoutApplier
{
    private const int MaxNestingLevel = 64;
    private const int MaxContextLength = 64;
    private const int MaxFeatureValue = 255;

    private const int NoMatch = 0;
    private const int Matched = 1;
    private const int Skipped = 2;

    private readonly ShapeBuffer _b;
    private readonly FontFace _font;
    private readonly byte[] _d;
    private readonly Skipper _input;
    private readonly Skipper _context;
    private readonly int[] _mp = new int[MaxContextLength * 2];

    private LayoutTable _table = null!;
    private int _tableIndex;
    private bool _isGsub;
    private uint _lookupMask;
    private bool _autoZwnj = true;
    private bool _autoZwj = true;
    private bool _random;
    private bool _perSyllable;
    private uint _lookupProps;
    private int _nesting = MaxNestingLevel;
    private int _lastBase = -1;
    private int _lastBaseUntil;

    public LayoutApplier(ShapeBuffer buffer, FontFace font)
    {
        _b = buffer;
        _font = font;
        _d = font.Data;
        _input = new Skipper(this);
        _context = new Skipper(this);
    }

    /// <summary>Runs every stage of the plan's lookups for one table (0 = GSUB, 1 = GPOS) over the buffer.</summary>
    public void Apply(ShapePlan plan, int tableIndex)
    {
        var table = tableIndex == 0 ? _font.Gsub : _font.Gpos;
        if (table is null)
        {
            return;
        }

        _table = table;
        _tableIndex = tableIndex;
        _isGsub = tableIndex == 0;
        _nesting = MaxNestingLevel;
        var lookups = plan.Lookups(tableIndex);
        var i = 0;
        for (var stage = 0; stage < plan.StageCount(tableIndex); stage++)
        {
            var end = plan.StageEnd(tableIndex, stage);
            for (; i < end && _b.Successful; i++)
            {
                var map = lookups[i];
                if ((uint)map.Index >= (uint)table.LookupCount)
                {
                    continue;
                }

                SetLookupMask(map.Mask);
                _autoZwj = map.AutoZwj;
                _autoZwnj = map.AutoZwnj;
                _random = map.Random;
                _perSyllable = map.PerSyllable;
                ApplyString(table.GetLookup(map.Index));
            }

            plan.StagePause(tableIndex, stage)?.Invoke(plan, _font, _b);
        }
    }

    private void SetLookupMask(uint mask)
    {
        _lookupMask = mask;
        _lastBase = -1;
        _lastBaseUntil = 0;
    }

    private void SetLookupProps(uint props)
    {
        if ((props & Lookup.UseMarkFilteringSet) != 0 && (int)(props >> 16) >= _font.Gdef.MarkSetCount)
        {
            props &= ~(uint)Lookup.UseMarkFilteringSet;
        }

        _lookupProps = props;
        _input.Init(false);
        _context.Init(true);
    }

    private bool ApplyString(Lookup lookup)
    {
        var b = _b;
        if (b.Len == 0 || _lookupMask == 0)
        {
            return false;
        }

        b.MaxOps -= b.Len / 16;
        if (b.MaxOps < 0)
        {
            b.Successful = false;
            return false;
        }

        SetLookupProps(lookup.Props);
        bool ret;
        if (!(_isGsub && lookup.Type == 8))
        {
            if (_isGsub)
            {
                b.ClearOutput();
            }

            b.Idx = 0;
            ret = ApplyForward(lookup);
            if (_isGsub)
            {                b.Sync();
            }
        }
        else
        {
            b.Idx = b.Len - 1;
            ret = ApplyBackward(lookup);
        }

        return ret;
    }

    private bool ApplyForward(Lookup lookup)
    {
        var b = _b;
        var ret = false;
        while (b.Successful)
        {
            var j = b.Idx;
            while (j < b.Len && !((b.Info[j].Mask & _lookupMask) != 0 && CheckGlyphProperty(in b.Info[j], _lookupProps)))
            {
                j++;
            }

            if (j > b.Idx && !b.NextGlyphs(j - b.Idx))
            {
                break;
            }

            if (b.Idx >= b.Len)
            {
                break;
            }

            if (ApplySubtables(lookup))
            {
                ret = true;
            }
            else
            {
                b.NextGlyph();
            }
        }

        return ret;
    }

    private bool ApplyBackward(Lookup lookup)
    {
        var b = _b;
        var ret = false;
        do
        {
            if ((b.Info[b.Idx].Mask & _lookupMask) != 0 && CheckGlyphProperty(in b.Info[b.Idx], _lookupProps))
            {
                ret |= ApplySubtables(lookup);
            }

            b.Idx--;
        }
        while (b.Idx >= 0 && b.Successful);
        return ret;
    }

    private bool ApplySubtables(Lookup lookup)
    {
        var subtables = lookup.Subtables;
        var types = lookup.SubtableTypes;
        for (var i = 0; i < subtables.Length; i++)
        {
            if (_isGsub ? ApplyGsub(types[i], subtables[i]) : ApplyGpos(types[i], subtables[i]))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Applies another lookup at the current position (a nested lookup of a context rule).</summary>
    private bool Recurse(int lookupIndex)
    {
        var b = _b;
        if (_nesting == 0)
        {
            b.Successful = false;
            return false;
        }

        b.MaxOps--;
        if (b.MaxOps < 0)
        {
            b.Successful = false;
            return false;
        }

        _nesting--;
        var savedProps = _lookupProps;
        var ret = false;
        if ((uint)lookupIndex < (uint)_table.LookupCount)
        {
            var lookup = _table.GetLookup(lookupIndex);
            SetLookupProps(lookup.Props);
            ret = ApplySubtables(lookup);
            SetLookupProps(savedProps);
        }

        _nesting++;
        return ret;
    }

    private bool CheckGlyphProperty(in GlyphInfo info, uint matchProps)
    {
        uint glyphProps = info.GlyphProps;
        if ((glyphProps & matchProps & Lookup.IgnoreFlags) != 0)
        {
            return false;
        }

        if ((glyphProps & GlyphProps.Mark) != 0)
        {
            if ((matchProps & Lookup.UseMarkFilteringSet) != 0)
            {
                return _font.Gdef.MarkSetCovers((int)(matchProps >> 16), info.Codepoint);
            }

            if ((matchProps & Lookup.MarkAttachmentTypeMask) != 0)
            {
                return (matchProps & Lookup.MarkAttachmentTypeMask) == (glyphProps & Lookup.MarkAttachmentTypeMask);
            }
        }

        return true;
    }

    // ---- glyph class bookkeeping (hb_ot_apply_context_t::_set_glyph_class) ----

    private void SetGlyphClass(uint glyph, int classGuess = 0, bool ligature = false, bool component = false)
    {
        ref var cur = ref _b.Cur();
        var props = cur.GlyphProps | GlyphProps.Substituted;
        if (ligature)
        {
            props |= GlyphProps.Ligated;
            props &= ~GlyphProps.Multiplied;
        }

        if (component)
        {
            props |= GlyphProps.Multiplied;
        }

        if (_font.Gdef.HasGlyphClasses)
        {
            props = (props & GlyphProps.Preserve) | _font.Gdef.GetGlyphProps(glyph);
        }
        else if (classGuess != 0)
        {
            props = (props & GlyphProps.Preserve) | classGuess;
        }

        cur.GlyphProps = (ushort)props;
    }

    private void ReplaceGlyph(uint glyph)
    {
        SetGlyphClass(glyph);
        _b.ReplaceGlyph(glyph);
    }

    private void ReplaceGlyphInPlace(uint glyph)
    {
        SetGlyphClass(glyph);
        _b.Cur().Codepoint = glyph;
    }

    private void ReplaceGlyphWithLigature(uint glyph, int classGuess)
    {
        SetGlyphClass(glyph, classGuess, ligature: true);
        _b.ReplaceGlyph(glyph);
    }

    private void OutputGlyphForComponent(uint glyph, int classGuess)
    {
        SetGlyphClass(glyph, classGuess, component: true);
        _b.OutputGlyph(glyph);
    }

    // ---- matching ----

    /// <summary>
    /// Matches <paramref name="count"/> glyphs (the current one plus count-1 more) starting at the current position, skipping
    /// ignorable glyphs; records the matched positions in <c>_mp</c>.
    /// </summary>
    private bool MatchInput(int count, int inputPos, in MatchSpec spec, out int matchEnd, out int totalComponents)
    {
        var b = _b;
        matchEnd = 0;
        totalComponents = 0;
        if (count == 1)
        {
            matchEnd = b.Idx + 1;
            _mp[0] = b.Idx;
            totalComponents = GlyphProps.GetLigNumComps(b.Cur());
            return true;
        }

        if (count > MaxContextLength)
        {
            return false;
        }

        var it = _input;
        it.Reset(b.Idx);
        it.Set(in spec);
        var total = 0;
        var firstLigId = GlyphProps.GetLigId(b.Cur());
        var firstLigComp = GlyphProps.GetLigComp(b.Cur());
        var ligbase = 0; // 0 not checked, 1 may not skip, 2 may skip
        for (var i = 1; i < count; i++)
        {
            if (!it.Next(Be.U16(_d, inputPos + (i - 1) * 2)))
            {
                matchEnd = it.Idx;
                return false;
            }

            _mp[i] = it.Idx;
            ref var matched = ref b.Info[it.Idx];
            var thisLigId = GlyphProps.GetLigId(matched);
            var thisLigComp = GlyphProps.GetLigComp(matched);
            if (firstLigId != 0 && firstLigComp != 0)
            {
                if (firstLigId != thisLigId || firstLigComp != thisLigComp)
                {
                    if (ligbase == 0)
                    {
                        var found = false;
                        var j = b.OutLen;
                        while (j != 0 && GlyphProps.GetLigId(b.OutInfo[j - 1]) == firstLigId)
                        {
                            if (GlyphProps.GetLigComp(b.OutInfo[j - 1]) == 0)
                            {
                                j--;
                                found = true;
                                break;
                            }

                            j--;
                        }

                        b.MaxOps -= b.OutLen - j;
                        if (b.MaxOps < 0)
                        {
                            b.Successful = false;
                        }

                        ligbase = found && it.MaySkip(in b.OutInfo[j]) == SkipYes ? 2 : 1;
                    }

                    if (ligbase == 1)
                    {
                        return false;
                    }
                }
            }
            else if (thisLigId != 0 && thisLigComp != 0 && thisLigId != firstLigId)
            {
                return false;
            }

            total += GlyphProps.GetLigNumCompsInLigation(matched);
        }

        matchEnd = it.Idx + 1;
        total += GlyphProps.GetLigNumComps(b.Cur());
        totalComponents = total;
        _mp[0] = b.Idx;
        return true;
    }

    private bool MatchBacktrack(int count, int backtrackPos, in MatchSpec spec, out int matchStart)
    {
        var b = _b;
        if (count == 0)
        {
            matchStart = b.BacktrackLen;
            return true;
        }

        var it = _context;
        it.ResetBack(b.BacktrackLen);
        it.Set(in spec);
        for (var i = 0; i < count; i++)
        {
            if (!it.Prev(Be.U16(_d, backtrackPos + i * 2)))
            {
                matchStart = it.Idx;
                return false;
            }
        }

        matchStart = it.Idx;
        return true;
    }

    private bool MatchLookahead(int count, int lookaheadPos, in MatchSpec spec, int startIndex, out int endIndex)
    {
        if (count == 0)
        {
            endIndex = startIndex;
            return true;
        }

        var it = _context;
        it.Reset(startIndex - 1);
        it.Set(in spec);
        for (var i = 0; i < count; i++)
        {
            if (!it.Next(Be.U16(_d, lookaheadPos + i * 2)))
            {
                endIndex = it.Idx;
                return false;
            }
        }

        endIndex = it.Idx + 1;
        return true;
    }

    private byte AllocateLigId()
    {
        var id = _b.NextSerial() & 0x07;
        while (id == 0)
        {
            id = _b.NextSerial() & 0x07;
        }

        return (byte)id;
    }

    private void LigateInput(int count, int matchEnd, uint ligGlyph, int totalComponents)
    {
        var b = _b;
        b.MergeClusters(b.Idx, matchEnd);
        var isBaseLigature = GlyphProps.IsBaseGlyph(b.Info[_mp[0]]);
        var isMarkLigature = GlyphProps.IsMarkGlyph(b.Info[_mp[0]]);
        for (var i = 1; i < count; i++)
        {
            if (!GlyphProps.IsMarkGlyph(b.Info[_mp[i]]))
            {
                isBaseLigature = false;
                isMarkLigature = false;
                break;
            }
        }

        var isLigature = !isBaseLigature && !isMarkLigature;
        var klass = isLigature ? GlyphProps.Ligature : 0;
        var ligId = isLigature ? AllocateLigId() : 0;
        var lastLigId = GlyphProps.GetLigId(b.Cur());
        var lastNumComponents = GlyphProps.GetLigNumComps(b.Cur());
        var componentsSoFar = lastNumComponents;
        if (isLigature)
        {
            GlyphProps.SetLigPropsForLigature(ref b.Cur(), ligId, totalComponents);
            if (GlyphProps.GetGeneralCategory(b.Cur()) == GeneralCategory.NonSpacingMark)
            {
                GlyphProps.SetGeneralCategory(ref b.Cur(), GeneralCategory.OtherLetter);
            }
        }

        ReplaceGlyphWithLigature(ligGlyph, klass);
        for (var i = 1; i < count; i++)
        {
            while (b.Idx < _mp[i] && b.Successful)
            {
                if (isLigature)
                {
                    var thisComp = GlyphProps.GetLigComp(b.Cur());
                    if (thisComp == 0)
                    {
                        thisComp = lastNumComponents;
                    }

                    var newLigComp = componentsSoFar - lastNumComponents + Math.Min(thisComp, lastNumComponents);
                    GlyphProps.SetLigPropsForMark(ref b.Cur(), ligId, newLigComp);
                }

                b.NextGlyph();
            }

            lastLigId = GlyphProps.GetLigId(b.Cur());
            lastNumComponents = GlyphProps.GetLigNumCompsInLigation(b.Cur());
            componentsSoFar += lastNumComponents;
            b.Idx++;
        }

        if (!isMarkLigature && lastLigId != 0)
        {
            var i = b.Idx;
            for (; i < b.Len; ++i)
            {
                if (lastLigId != GlyphProps.GetLigId(b.Info[i]))
                {
                    break;
                }

                var thisComp = GlyphProps.GetLigComp(b.Info[i]);
                if (thisComp == 0)
                {
                    break;
                }

                var newLigComp = componentsSoFar - lastNumComponents + Math.Min(thisComp, lastNumComponents);
                GlyphProps.SetLigPropsForMark(ref b.Info[i], ligId, newLigComp);
            }

            b.MaxOps -= i - b.Idx;
            if (b.MaxOps < 0)
            {
                b.Successful = false;
            }
        }
    }

    /// <summary>
    /// Runs the nested lookups of a matched context rule (<c>apply_lookup</c>). <paramref name="recordsPos"/> points at the
    /// lookup records, <paramref name="count"/> is the number of matched input glyphs including the first.
    /// </summary>
    private void ApplyLookups(int count, int lookupCount, int recordsPos, int matchEnd)
    {
        var b = _b;

        // The matched positions are this rule's own: a nested context or ligature lookup refills the shared match array.
        Span<int> mp = stackalloc int[MaxContextLength * 2];
        _mp.AsSpan(0, count).CopyTo(mp);
        var bl = b.BacktrackLen;
        var end = bl + matchEnd - b.Idx;
        var delta0 = bl - b.Idx;
        for (var j = 0; j < count; j++)
        {
            mp[j] += delta0;
        }

        for (var i = 0; i < lookupCount && b.Successful; i++)
        {
            var idx = Be.U16(_d, recordsPos + i * 4);
            if (idx >= count)
            {
                if (--b.MaxOps < 0)
                {
                    b.Successful = false;
                }

                continue;
            }

            var origLen = b.BacktrackLen + b.LookaheadLen;
            if (mp[idx] >= origLen)
            {
                if (--b.MaxOps < 0)
                {
                    b.Successful = false;
                }

                continue;
            }

            if (!b.MoveTo(mp[idx]))
            {
                break;
            }

            if (b.MaxOps <= 0)
            {
                break;
            }

            var ret = Recurse(Be.U16(_d, recordsPos + i * 4 + 2));
            if (!ret)
            {
                continue;
            }

            var newLen = b.BacktrackLen + b.LookaheadLen;
            var delta = newLen - origLen;
            if (delta == 0)
            {
                continue;
            }

            end += delta;
            if (end < mp[idx])
            {
                delta += mp[idx] - end;
                end = mp[idx];
            }

            var next = idx + 1;
            if (delta > 0)
            {
                if (delta + count > MaxContextLength)
                {
                    break;
                }
            }
            else
            {
                delta = Math.Max(delta, next - count);
                next -= delta;
            }

            mp.Slice(next, count - next).CopyTo(mp.Slice(next + delta));
            next += delta;
            count += delta;
            for (var j = idx + 1; j < next; j++)
            {
                mp[j] = mp[j - 1] + 1;
            }

            for (; next < count; next++)
            {
                mp[next] += delta;
            }
        }

        b.MoveTo(end);
    }

    // ---- the skipping iterator ----

    private const int SkipNo = 0;
    private const int SkipYes = 1;
    private const int SkipMaybe = 2;

    private const int KindNone = 0;
    private const int KindGlyph = 1;
    private const int KindClass = 2;
    private const int KindCoverage = 3;

    private readonly record struct MatchSpec(int Kind, ClassDef Classes, int Base)
    {
        public static MatchSpec Glyphs => new(KindGlyph, default, 0);

        public static MatchSpec Classified(ClassDef classes) => new(KindClass, classes, 0);

        public static MatchSpec Covered(int baseOffset) => new(KindCoverage, default, baseOffset);
    }

    private sealed class Skipper(LayoutApplier c)
    {
        private bool _ignoreZwnj;
        private bool _ignoreZwj;
        private bool _ignoreHidden;
        private bool _perSyllable;
        private int _syllable;
        private uint _mask;
        private uint _props;
        private int _kind;
        private ClassDef _classDef;
        private int _coverageBase;

        public int Idx;
        public int End;

        public void Init(bool contextMatch)
        {
            _ignoreZwnj = c._tableIndex == 1 || (contextMatch && c._autoZwnj);
            _ignoreZwj = contextMatch || c._autoZwj;
            _ignoreHidden = c._tableIndex == 1;
            _mask = contextMatch ? ~0u : c._lookupMask;
            _props = c._lookupProps;
            _kind = KindNone;
            _perSyllable = c._tableIndex == 0 && c._perSyllable;
            _syllable = 0;
        }

        public void SetProps(uint props) => _props = props;

        public uint Props => _props;

        public void Set(in MatchSpec spec)
        {
            _kind = spec.Kind;
            _classDef = spec.Classes;
            _coverageBase = spec.Base;
        }

        public void Reset(int start)
        {
            Idx = start;
            End = c._b.Len;
            _syllable = c._b.Idx < c._b.Len ? c._b.Info[c._b.Idx].Syllable : 0;
        }

        public void ResetBack(int start)
        {
            Idx = start;
            _syllable = c._b.Idx < c._b.Len ? c._b.Info[c._b.Idx].Syllable : 0;
        }

        public void ResetFast(int start)
        {
            Idx = start;
            End = c._b.Len;
        }

        public int MaySkip(in GlyphInfo info)
        {
            if (!c.CheckGlyphProperty(in info, _props))
            {
                return SkipYes;
            }

            if (GlyphProps.IsDefaultIgnorable(info)
                && (_ignoreZwnj || !GlyphProps.IsZwnj(info))
                && (_ignoreZwj || !GlyphProps.IsZwj(info))
                && (_ignoreHidden || !GlyphProps.IsHidden(info)))
            {
                return SkipMaybe;
            }

            return SkipNo;
        }

        /// <summary>Returns <see cref="Matched"/>, <see cref="NoMatch"/> or <see cref="Skipped"/> for a glyph.</summary>
        public int Match(in GlyphInfo info, int value = 0)
        {
            if (_perSyllable && _syllable != 0 && _syllable != info.Syllable)
            {
                return NoMatch;
            }

            var skip = MaySkip(in info);
            if (skip == SkipYes)
            {
                return Skipped;
            }

            // may_match
            var mayMatch = 2; // maybe
            if ((info.Mask & _mask) == 0)
            {
                mayMatch = 0;
            }
            else if (_kind != KindNone)
            {
                mayMatch = MatchesValue(info.Codepoint, value) ? 1 : 0;
            }

            if (mayMatch == 1 || (mayMatch == 2 && skip == SkipNo))
            {
                return Matched;
            }

            if (skip == SkipNo)
            {
                return NoMatch;
            }

            return Skipped;
        }

        private bool MatchesValue(uint glyph, int value)
        {
            switch (_kind)
            {
                case KindGlyph:
                    return glyph == (uint)value;
                case KindClass:
                    return _classDef.Get(glyph) == value;
                default:
                    return value != 0 && new Coverage(c._d, _coverageBase + value).Get(glyph) >= 0;
            }
        }

        public bool Next(int value = 0)
        {
            var stop = End - 1;
            var info = c._b.Info;
            while (Idx < stop)
            {
                Idx++;
                switch (Match(in info[Idx], value))
                {
                    case Matched:
                        return true;
                    case NoMatch:
                        return false;
                }
            }

            return false;
        }

        public bool Prev(int value = 0)
        {
            var info = c._b.HaveOutput ? c._b.OutInfo : c._b.Info;
            while (Idx > 0)
            {
                Idx--;
                switch (Match(in info[Idx], value))
                {
                    case Matched:
                        return true;
                    case NoMatch:
                        return false;
                }
            }

            return false;
        }
    }
}
