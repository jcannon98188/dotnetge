using System.Numerics;
using DotNetGE.Text.Fonts;

namespace DotNetGE.Text.Shaping;

internal sealed partial class LayoutApplier
{
    private const int RightToLeftFlag = 0x0001;

    private bool ApplyGpos(int type, int s) => type switch
    {
        1 => ApplySinglePos(s),
        2 => ApplyPairPos(s),
        3 => ApplyCursivePos(s),
        4 => ApplyMarkBasePos(s),
        5 => ApplyMarkLigaturePos(s),
        6 => ApplyMarkMarkPos(s),
        7 => ApplyContext(s),
        8 => ApplyChainContext(s),
        _ => false,
    };

    private static int ValueLength(int format) => BitOperations.PopCount((uint)(format & 0xFF));

    /// <summary>Adds a value record (horizontal text) to a glyph position. Device tables are not applied.</summary>
    private void ApplyValue(int valuesPos, int format, ref GlyphPosition position)
    {
        var v = valuesPos;
        if ((format & 0x01) != 0)
        {
            position.XOffset += Be.I16(_d, v);
            v += 2;
        }

        if ((format & 0x02) != 0)
        {
            position.YOffset += Be.I16(_d, v);
            v += 2;
        }

        if ((format & 0x04) != 0)
        {
            position.XAdvance += Be.I16(_d, v);
        }
    }

    private bool ApplySinglePos(int s)
    {
        var b = _b;
        var index = Coverage.Via16(_d, s, s + 2).Get(b.Cur().Codepoint);
        if (index < 0)
        {
            return false;
        }

        var format = Be.U16(_d, s + 4);
        switch (Be.U16(_d, s))
        {
            case 1:
                ApplyValue(s + 6, format, ref b.CurPos());
                break;
            case 2:
                if (index >= Be.U16(_d, s + 6))
                {
                    return false;
                }

                ApplyValue(s + 8 + index * ValueLength(format) * 2, format, ref b.CurPos());
                break;
            default:
                return false;
        }

        b.Idx++;
        return true;
    }

    private bool ApplyPairPos(int s)
    {
        var b = _b;
        var index = Coverage.Via16(_d, s, s + 2).Get(b.Cur().Codepoint);
        if (index < 0)
        {
            return false;
        }

        var it = _input;
        it.ResetFast(b.Idx);
        if (!it.Next())
        {
            return false;
        }

        var format1 = Be.U16(_d, s + 4);
        var format2 = Be.U16(_d, s + 6);
        var len1 = ValueLength(format1);
        var len2 = ValueLength(format2);
        var second = it.Idx;
        switch (Be.U16(_d, s))
        {
            case 1:
            {
                if (index >= Be.U16(_d, s + 8))
                {
                    return false;
                }

                var set = s + Be.U16(_d, s + 10 + index * 2);
                var count = Be.U16(_d, set);
                var stride = 2 + 2 * (len1 + len2);
                var target = b.Info[second].Codepoint;
                int lo = 0, hi = count - 1, found = -1;
                while (lo <= hi)
                {
                    var mid = (lo + hi) >> 1;
                    var g = (uint)Be.U16(_d, set + 2 + mid * stride);
                    if (target < g)
                    {
                        hi = mid - 1;
                    }
                    else if (target > g)
                    {
                        lo = mid + 1;
                    }
                    else
                    {
                        found = mid;
                        break;
                    }
                }

                if (found < 0)
                {
                    return false;
                }

                var record = set + 2 + found * stride;
                if (len1 != 0)
                {
                    ApplyValue(record + 2, format1, ref b.CurPos());
                }

                if (len2 != 0)
                {
                    ApplyValue(record + 2 + len1 * 2, format2, ref b.Pos[second]);
                    second++;
                }

                b.Idx = second;
                return true;
            }

            case 2:
            {
                var classes1 = ClassDef.Via16(_d, s, s + 8);
                var classes2 = ClassDef.Via16(_d, s, s + 10);
                var class1Count = Be.U16(_d, s + 12);
                var class2Count = Be.U16(_d, s + 14);
                var k1 = classes1.Get(b.Cur().Codepoint);
                var k2 = classes2.Get(b.Info[second].Codepoint);
                if (k1 >= class1Count || k2 >= class2Count)
                {
                    return false;
                }

                var record = s + 16 + (len1 + len2) * (k1 * class2Count + k2) * 2;
                if (len1 != 0)
                {
                    ApplyValue(record, format1, ref b.CurPos());
                }

                if (len2 != 0)
                {
                    ApplyValue(record + len1 * 2, format2, ref b.Pos[second]);
                    second++;
                }

                b.Idx = second;
                return true;
            }

            default:
                return false;
        }
    }

    private void ReadAnchor(int pos, out int x, out int y)
    {
        if (pos <= 0 || Be.U16(_d, pos) is < 1 or > 3)
        {
            x = 0;
            y = 0;
            return;
        }

        x = Be.I16(_d, pos + 2);
        y = Be.I16(_d, pos + 4);
    }

    private bool ApplyCursivePos(int s)
    {
        var b = _b;
        var coverage = Coverage.Via16(_d, s, s + 2);
        var count = Be.U16(_d, s + 4);
        var thisIndex = coverage.Get(b.Cur().Codepoint);
        if (thisIndex < 0 || thisIndex >= count)
        {
            return false;
        }

        var entry = Be.U16(_d, s + 6 + thisIndex * 4);
        if (entry == 0)
        {
            return false;
        }

        var it = _input;
        it.ResetFast(b.Idx);
        if (!it.Prev())
        {
            return false;
        }

        var prevIndex = coverage.Get(b.Info[it.Idx].Codepoint);
        if (prevIndex < 0 || prevIndex >= count)
        {
            return false;
        }

        var exit = Be.U16(_d, s + 6 + prevIndex * 4 + 2);
        if (exit == 0)
        {
            return false;
        }

        return ApplyCursiveAttachment(s + exit, s + entry, it.Idx);
    }

    private bool ApplyCursiveAttachment(int exitAnchor, int entryAnchor, int i)
    {
        var b = _b;
        var j = b.Idx;
        ReadAnchor(exitAnchor, out var exitX, out var exitY);
        ReadAnchor(entryAnchor, out var entryX, out var entryY);
        var pos = b.Pos;

        if (!_b.Backward)
        {
            pos[i].XAdvance = exitX + pos[i].XOffset;
            var d = entryX + pos[j].XOffset;
            pos[j].XAdvance -= d;
            pos[j].XOffset -= d;
        }
        else
        {
            var d = exitX + pos[i].XOffset;
            pos[i].XAdvance -= d;
            pos[i].XOffset -= d;
            pos[j].XAdvance = entryX + pos[j].XOffset;
        }

        var child = i;
        var parent = j;
        var yOffset = entryY - exitY;
        if ((_lookupProps & RightToLeftFlag) == 0)
        {
            (child, parent) = (parent, child);
            yOffset = -yOffset;
        }

        ReverseCursiveMinorOffset(pos, b.Len, child, parent, 0);
        var chain = parent - child;
        if (chain != (short)chain)
        {
            pos[child].AttachChain = 0;
            b.Idx++;
            return true;
        }

        pos[child].AttachChain = (short)chain;
        pos[child].AttachType = AttachTypes.Cursive;
        b.HasGposAttachment = true;
        pos[child].YOffset = yOffset;
        if (pos[parent].AttachChain == -pos[child].AttachChain)
        {
            pos[parent].AttachChain = 0;
            pos[parent].YOffset = 0;
        }

        b.Idx++;
        return true;
    }

    private static void ReverseCursiveMinorOffset(GlyphPosition[] pos, int len, int i, int newParent, int nesting)
    {
        if (nesting > MaxNestingLevel)
        {
            return;
        }

        int chain = pos[i].AttachChain, type = pos[i].AttachType;
        if (chain == 0 || (type & AttachTypes.Cursive) == 0)
        {
            return;
        }

        pos[i].AttachChain = 0;
        var j = i + chain;
        if ((uint)j >= (uint)len || j == newParent)
        {
            return;
        }

        var reversed = (short)-chain;
        if (reversed != -chain)
        {
            return;
        }

        ReverseCursiveMinorOffset(pos, len, j, newParent, nesting + 1);
        pos[j].YOffset = -pos[i].YOffset;
        pos[j].AttachChain = reversed;
        pos[j].AttachType = (byte)type;
    }

    private bool AcceptBase(int idx)
    {
        var info = _b.Info;
        return !GlyphProps.IsMultiplied(info[idx])
            || GlyphProps.GetLigComp(info[idx]) == 0
            || idx == 0
            || GlyphProps.IsMarkGlyph(info[idx - 1])
            || !GlyphProps.IsMultiplied(info[idx - 1])
            || GlyphProps.GetLigId(info[idx]) != GlyphProps.GetLigId(info[idx - 1])
            || GlyphProps.GetLigComp(info[idx]) != GlyphProps.GetLigComp(info[idx - 1]) + 1;
    }

    private bool AcceptLigature(int idx)
    {
        var info = _b.Info;
        return !GlyphProps.IsMultiplied(info[idx]) || GlyphProps.GetLigComp(info[idx]) == 0;
    }

    /// <summary>Finds the glyph a mark attaches to: the closest preceding non-mark that the coverage accepts.</summary>
    private int FindMarkBase(Coverage baseCoverage, bool ligature)
    {
        var b = _b;
        var it = _input;
        it.SetProps(Lookup.IgnoreMarks);
        if (_lastBaseUntil > b.Idx)
        {
            _lastBaseUntil = 0;
            _lastBase = -1;
        }

        int j;
        for (j = b.Idx; j > _lastBaseUntil; j--)
        {
            var match = it.Match(in b.Info[j - 1]);
            if (match == Matched)
            {
                var accepted = ligature ? AcceptLigature(j - 1) : AcceptBase(j - 1);
                if (!accepted && baseCoverage.Get(b.Info[j - 1].Codepoint) < 0)
                {
                    match = Skipped;
                }
            }

            if (match != Skipped)
            {
                _lastBase = match == Matched ? j - 1 : -1;
                break;
            }
        }

        b.MaxOps -= b.Idx - j;
        if (b.MaxOps < 0)
        {
            b.Successful = false;
            return -1;
        }

        _lastBaseUntil = b.Idx;
        return _lastBase;
    }

    private bool ApplyMarkBasePos(int s)
    {
        var b = _b;
        var markIndex = Coverage.Via16(_d, s, s + 2).Get(b.Cur().Codepoint);
        if (markIndex < 0)
        {
            return false;
        }

        var baseCoverage = Coverage.Via16(_d, s, s + 4);
        var idx = FindMarkBase(baseCoverage, false);
        if (idx < 0)
        {
            return false;
        }

        var baseIndex = baseCoverage.Get(b.Info[idx].Codepoint);
        if (baseIndex < 0)
        {
            return false;
        }

        return ApplyMarkArray(s + Be.U16(_d, s + 8), markIndex, baseIndex, s + Be.U16(_d, s + 10), Be.U16(_d, s + 6), idx);
    }

    private bool ApplyMarkLigaturePos(int s)
    {
        var b = _b;
        var markIndex = Coverage.Via16(_d, s, s + 2).Get(b.Cur().Codepoint);
        if (markIndex < 0)
        {
            return false;
        }

        var ligatureCoverage = Coverage.Via16(_d, s, s + 4);
        var idx = FindMarkBase(ligatureCoverage, true);
        if (idx < 0)
        {
            return false;
        }

        var ligIndex = ligatureCoverage.Get(b.Info[idx].Codepoint);
        if (ligIndex < 0)
        {
            return false;
        }

        var ligatureArray = s + Be.U16(_d, s + 10);
        if (ligIndex >= Be.U16(_d, ligatureArray))
        {
            return false;
        }

        var ligAttach = ligatureArray + Be.U16(_d, ligatureArray + 2 + ligIndex * 2);
        var componentCount = Be.U16(_d, ligAttach);
        if (componentCount == 0)
        {
            return false;
        }

        var ligId = GlyphProps.GetLigId(b.Info[idx]);
        var markId = GlyphProps.GetLigId(b.Cur());
        var markComp = GlyphProps.GetLigComp(b.Cur());
        var componentIndex = ligId != 0 && ligId == markId && markComp > 0
            ? System.Math.Min(componentCount, markComp) - 1
            : componentCount - 1;
        return ApplyMarkArray(s + Be.U16(_d, s + 8), markIndex, componentIndex, ligAttach, Be.U16(_d, s + 6), idx);
    }

    private bool ApplyMarkMarkPos(int s)
    {
        var b = _b;
        var mark1Index = Coverage.Via16(_d, s, s + 2).Get(b.Cur().Codepoint);
        if (mark1Index < 0)
        {
            return false;
        }

        var it = _input;
        it.ResetFast(b.Idx);
        it.SetProps(_lookupProps & ~(uint)Lookup.IgnoreFlags);
        if (!it.Prev())
        {
            return false;
        }

        var j = it.Idx;
        if (!GlyphProps.IsMarkGlyph(b.Info[j]))
        {
            return false;
        }

        int id1 = GlyphProps.GetLigId(b.Cur()), comp1 = GlyphProps.GetLigComp(b.Cur());
        int id2 = GlyphProps.GetLigId(b.Info[j]), comp2 = GlyphProps.GetLigComp(b.Info[j]);
        bool good;
        if (id1 == id2)
        {
            good = id1 == 0 || comp1 == comp2;
        }
        else
        {
            good = (id1 > 0 && comp1 == 0) || (id2 > 0 && comp2 == 0);
        }

        if (!good)
        {
            return false;
        }

        var mark2Index = Coverage.Via16(_d, s, s + 4).Get(b.Info[j].Codepoint);
        if (mark2Index < 0)
        {
            return false;
        }

        return ApplyMarkArray(s + Be.U16(_d, s + 8), mark1Index, mark2Index, s + Be.U16(_d, s + 10), Be.U16(_d, s + 6), j);
    }

    /// <summary>Looks up the mark's class and the glyph's anchor for that class, then attaches the mark.</summary>
    private bool ApplyMarkArray(int markArray, int markIndex, int row, int matrix, int classCount, int glyphPos)
    {
        var klass = 0;
        var markAnchor = 0;
        if (markIndex < Be.U16(_d, markArray))
        {
            klass = Be.U16(_d, markArray + 2 + markIndex * 4);
            var off = Be.U16(_d, markArray + 4 + markIndex * 4);
            markAnchor = off == 0 ? 0 : markArray + off;
        }

        if (row >= Be.U16(_d, matrix) || klass >= classCount)
        {
            return false;
        }

        var anchorOffset = Be.U16(_d, matrix + 2 + (row * classCount + klass) * 2);
        if (anchorOffset == 0)
        {
            return false;
        }

        return ApplyMarkAttachment(markAnchor, matrix + anchorOffset, glyphPos);
    }

    private bool ApplyMarkAttachment(int markAnchor, int glyphAnchor, int glyphPos)
    {
        var b = _b;
        ReadAnchor(markAnchor, out var markX, out var markY);
        ReadAnchor(glyphAnchor, out var baseX, out var baseY);
        var pos = b.Pos;

        var baseOffset = pos[glyphPos].YOffset;
        var p = glyphPos;
        for (var count = 1; count < b.Len && (pos[p].AttachType & AttachTypes.Cursive) != 0; count++)
        {
            int chain = pos[p].AttachChain;
            if (chain == 0)
            {
                break;
            }

            var parent = p + chain;
            if ((uint)parent >= (uint)b.Len)
            {
                break;
            }

            p = parent;
            baseOffset += pos[p].YOffset;
        }

        ref var mark = ref b.CurPos();
        var attach = glyphPos - b.Idx;
        if (attach != (short)attach)
        {
            mark.AttachChain = 0;
            b.Idx++;
            return true;
        }

        mark.AttachChain = (short)attach;
        mark.AttachType = AttachTypes.Mark;
        mark.XOffset = baseX - markX;
        mark.YOffset = baseY - markY + baseOffset;
        b.HasGposAttachment = true;
        b.Idx++;
        return true;
    }

    /// <summary>Resolves the attachment chains into plain offsets (<c>propagate_attachment_offsets</c>).</summary>
    public void PropagateAttachmentOffsets()
    {
        var b = _b;
        for (var i = 0; i < b.Len && b.Successful; i++)
        {
            if (b.Pos[i].AttachChain != 0)
            {
                PropagateAttachmentOffsets(i, 64);
            }
        }
    }

    private void PropagateAttachmentOffsets(int i, int nesting)
    {
        var b = _b;
        var pos = b.Pos;
        int chain = pos[i].AttachChain, type = pos[i].AttachType;
        if (chain == 0)
        {
            return;
        }

        pos[i].AttachChain = 0;
        var j = i + chain;
        if ((uint)j >= (uint)b.Len || nesting == 0)
        {
            return;
        }

        if (pos[j].AttachChain != 0)
        {
            PropagateAttachmentOffsets(j, nesting - 1);
        }

        if ((type & AttachTypes.Cursive) != 0)
        {
            pos[i].YOffset += pos[j].YOffset;
            return;
        }

        pos[i].XOffset += pos[j].XOffset;
        b.MaxOps -= System.Math.Abs(i - j);
        if (b.MaxOps < 0)
        {
            b.Successful = false;
            return;
        }

        var forward = !b.Backward;
        if (j < i)
        {
            if (forward)
            {
                for (var k = j; k < i; k++)
                {
                    pos[i].XOffset -= pos[k].XAdvance;
                    pos[i].YOffset -= pos[k].YAdvance;
                }
            }
            else
            {
                for (var k = j + 1; k < i + 1; k++)
                {
                    pos[i].XOffset += pos[k].XAdvance;
                    pos[i].YOffset += pos[k].YAdvance;
                }
            }
        }
        else if (forward)
        {
            for (var k = i; k < j; k++)
            {
                pos[i].XOffset += pos[k].XAdvance;
                pos[i].YOffset += pos[k].YAdvance;
            }
        }
        else
        {
            for (var k = i + 1; k < j + 1; k++)
            {
                pos[i].XOffset -= pos[k].XAdvance;
                pos[i].YOffset -= pos[k].YAdvance;
            }
        }
    }
}
