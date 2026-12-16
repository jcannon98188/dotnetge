using System;

namespace DotNetGE.Text.Shaping;

/// <summary>One glyph slot of a <see cref="ShapeBuffer"/>: a code point before glyph mapping, a glyph id afterwards, plus the per-glyph shaping state.</summary>
internal struct GlyphInfo
{
    /// <summary>The Unicode code point until the font maps it, the glyph id afterwards.</summary>
    public uint Codepoint;

    /// <summary>The feature mask: the bits of the features that apply to this glyph.</summary>
    public uint Mask;

    /// <summary>The cluster value: the UTF-8 byte offset of the first character of the cluster (Oracle output convention).</summary>
    public uint Cluster;

    /// <summary>General category in bits 0-4, then the Unicode property flags and the modified combining class (see <see cref="GlyphProps"/>).</summary>
    public ushort UnicodeProps;

    /// <summary>GDEF-derived glyph class flags plus the substituted, ligated and multiplied marks.</summary>
    public ushort GlyphProps;

    /// <summary>Ligature id (bits 5-7), the base flag (bit 4) and the component count or index (bits 0-3).</summary>
    public byte LigProps;

    /// <summary>The cached class-def value or syllable; unused by the Latin shaper beyond reset.</summary>
    public byte Syllable;

    /// <summary>The script shaper's category of the character (Indic, Khmer, Myanmar and USE categories; the Arabic joining action is kept in <see cref="Aux"/>).</summary>
    public byte Category;

    /// <summary>The script shaper's second per-character byte (the Indic position, the Arabic action).</summary>
    public byte Aux;

    /// <summary>The glyph the normalizer chose for this code point, until the glyph mapping step copies it into <see cref="Codepoint"/>.</summary>
    public uint NormalizerGlyph;
}

/// <summary>The position of one glyph: advances and offsets in font units, plus the GPOS attachment chain.</summary>
internal struct GlyphPosition
{
    public int XAdvance;
    public int YAdvance;
    public int XOffset;
    public int YOffset;

    /// <summary>The signed distance to the glyph this one is attached to, or 0.</summary>
    public short AttachChain;

    /// <summary>The attachment type, <see cref="AttachTypes"/>.</summary>
    public byte AttachType;
}

/// <summary>GPOS attachment kinds (the <c>ATTACH_TYPE_*</c> values).</summary>
internal static class AttachTypes
{
    public const byte None = 0;
    public const byte Mark = 1;
    public const byte Cursive = 2;
}

/// <summary>The Unicode general categories, numbered as HarfBuzz numbers them.</summary>
internal static class GeneralCategory
{
    public const byte Control = 0;
    public const byte Format = 1;
    public const byte Unassigned = 2;
    public const byte PrivateUse = 3;
    public const byte Surrogate = 4;
    public const byte LowercaseLetter = 5;
    public const byte ModifierLetter = 6;
    public const byte OtherLetter = 7;
    public const byte TitlecaseLetter = 8;
    public const byte UppercaseLetter = 9;
    public const byte SpacingMark = 10;
    public const byte EnclosingMark = 11;
    public const byte NonSpacingMark = 12;
    public const byte DecimalNumber = 13;
    public const byte LetterNumber = 14;
    public const byte OtherNumber = 15;
    public const byte ConnectPunctuation = 16;
    public const byte DashPunctuation = 17;
    public const byte ClosePunctuation = 18;
    public const byte FinalPunctuation = 19;
    public const byte InitialPunctuation = 20;
    public const byte OtherPunctuation = 21;
    public const byte OpenPunctuation = 22;
    public const byte CurrencySymbol = 23;
    public const byte ModifierSymbol = 24;
    public const byte MathSymbol = 25;
    public const byte OtherSymbol = 26;
    public const byte LineSeparator = 27;
    public const byte ParagraphSeparator = 28;
    public const byte SpaceSeparator = 29;

    public static bool IsMark(int category) => category is SpacingMark or EnclosingMark or NonSpacingMark;
}

/// <summary>The flag bits of <see cref="GlyphInfo.GlyphProps"/> and <see cref="GlyphInfo.UnicodeProps"/>.</summary>
internal static class GlyphProps
{
    public const ushort BaseGlyph = 0x02;
    public const ushort Ligature = 0x04;
    public const ushort Mark = 0x08;
    public const ushort Substituted = 0x10;
    public const ushort Ligated = 0x20;
    public const ushort Multiplied = 0x40;
    public const ushort Preserve = Substituted | Ligated | Multiplied;

    public const ushort UGenCat = 0x001F;
    public const ushort UIgnorable = 0x0020;
    public const ushort UHidden = 0x0040;
    public const ushort UContinuation = 0x0080;
    public const ushort UCfZwj = 0x0100;
    public const ushort UCfZwnj = 0x0200;
    public const ushort UCfVs = 0x0400;

    public const byte IsLigBase = 0x10;

    public static int GetGeneralCategory(in GlyphInfo g) => g.UnicodeProps & UGenCat;

    public static void SetGeneralCategory(ref GlyphInfo g, int category) =>
        g.UnicodeProps = (ushort)(category | (g.UnicodeProps & (0xFF & ~UGenCat)));

    public static bool IsUnicodeMark(in GlyphInfo g) => GeneralCategory.IsMark(g.UnicodeProps & UGenCat);

    public static void SetModifiedCombiningClass(ref GlyphInfo g, int modifiedClass)
    {
        if (!IsUnicodeMark(g))
        {
            return;
        }

        g.UnicodeProps = (ushort)((modifiedClass << 8) | (g.UnicodeProps & 0xFF));
    }

    public static int GetModifiedCombiningClass(in GlyphInfo g) => IsUnicodeMark(g) ? g.UnicodeProps >> 8 : 0;

    public static bool IsUnicodeSpace(in GlyphInfo g) => (g.UnicodeProps & UGenCat) == GeneralCategory.SpaceSeparator;

    public static void SetSpaceFallbackType(ref GlyphInfo g, int space)
    {
        if (!IsUnicodeSpace(g))
        {
            return;
        }

        g.UnicodeProps = (ushort)((space << 8) | (g.UnicodeProps & 0xFF));
    }

    public static int GetSpaceFallbackType(in GlyphInfo g) => IsUnicodeSpace(g) ? g.UnicodeProps >> 8 : 0;

    public static bool IsVariationSelector(in GlyphInfo g) =>
        (g.UnicodeProps & UGenCat) == GeneralCategory.Format && (g.UnicodeProps & UCfVs) != 0;

    public static void SetVariationSelector(ref GlyphInfo g, bool customize)
    {
        if (customize)
        {
            SetGeneralCategory(ref g, GeneralCategory.Format);
            g.UnicodeProps |= UCfVs;
        }
        else
        {
            SetGeneralCategory(ref g, GeneralCategory.NonSpacingMark);
        }
    }

    public static bool IsDefaultIgnorable(in GlyphInfo g) => (g.UnicodeProps & UIgnorable) != 0 && (g.GlyphProps & Substituted) == 0;

    public static void SetDefaultIgnorable(ref GlyphInfo g) => g.UnicodeProps |= UIgnorable;

    public static void ClearDefaultIgnorable(ref GlyphInfo g) => g.UnicodeProps = (ushort)(g.UnicodeProps & ~UIgnorable);

    public static bool IsHidden(in GlyphInfo g) => (g.UnicodeProps & UHidden) != 0;

    public static void Unhide(ref GlyphInfo g) => g.UnicodeProps = (ushort)(g.UnicodeProps & ~UHidden);

    public static bool IsContinuation(in GlyphInfo g) => (g.UnicodeProps & UContinuation) != 0;

    public static void SetContinuation(ref GlyphInfo g) => g.UnicodeProps |= UContinuation;

    public static void ClearContinuation(ref GlyphInfo g) => g.UnicodeProps = (ushort)(g.UnicodeProps & ~UContinuation);

    public static bool IsUnicodeFormat(in GlyphInfo g) => (g.UnicodeProps & UGenCat) == GeneralCategory.Format;

    public static bool IsZwnj(in GlyphInfo g) => IsUnicodeFormat(g) && (g.UnicodeProps & UCfZwnj) != 0;

    public static bool IsZwj(in GlyphInfo g) => IsUnicodeFormat(g) && (g.UnicodeProps & UCfZwj) != 0;

    public static void ClearLigProps(ref GlyphInfo g) => g.LigProps = 0;

    public static void SetLigPropsForLigature(ref GlyphInfo g, int ligId, int numComps) =>
        g.LigProps = (byte)((ligId << 5) | IsLigBase | (numComps & 0x0F));

    public static void SetLigPropsForMark(ref GlyphInfo g, int ligId, int ligComp) =>
        g.LigProps = (byte)((ligId << 5) | (ligComp & 0x0F));

    public static void SetLigPropsForComponent(ref GlyphInfo g, int comp) => SetLigPropsForMark(ref g, 0, comp);

    public static int GetLigId(in GlyphInfo g) => g.LigProps >> 5;

    public static bool LigatedInternal(in GlyphInfo g) => (g.LigProps & IsLigBase) != 0;

    public static int GetLigComp(in GlyphInfo g) => LigatedInternal(g) ? 0 : g.LigProps & 0x0F;

    public static int GetLigNumComps(in GlyphInfo g) =>
        (g.GlyphProps & Ligature) != 0 && LigatedInternal(g) ? g.LigProps & 0x0F : 1;

    public static int GetLigNumCompsInLigation(in GlyphInfo g) =>
        (g.GlyphProps & Multiplied) != 0 && GetLigComp(g) != 0 ? 0 : GetLigNumComps(g);

    public static bool IsMultiplied(in GlyphInfo g) => (g.GlyphProps & Multiplied) != 0;

    public static bool IsBaseGlyph(in GlyphInfo g) => (g.GlyphProps & BaseGlyph) != 0;

    public static bool IsLigature(in GlyphInfo g) => (g.GlyphProps & Ligature) != 0;

    public static bool IsMarkGlyph(in GlyphInfo g) => (g.GlyphProps & Mark) != 0;

    public static bool Substituted_(in GlyphInfo g) => (g.GlyphProps & Substituted) != 0;

    public static bool LigatedAndDidntMultiply(in GlyphInfo g) => (g.GlyphProps & Ligated) != 0 && (g.GlyphProps & Multiplied) == 0;

    public static void ClearLigatedAndMultiplied(ref GlyphInfo g) => g.GlyphProps = (ushort)(g.GlyphProps & ~(Ligated | Multiplied));

    public static void ClearSubstituted(ref GlyphInfo g) => g.GlyphProps = (ushort)(g.GlyphProps & ~Substituted);
}

/// <summary>
/// The shaping buffer, a port of the parts of HarfBuzz's <c>hb_buffer_t</c> the default shaper uses: an input array, an output array
/// that substitutions write into, and the cluster merging rules. Cluster level is always monotone-graphemes (HarfBuzz level 0).
/// </summary>
internal sealed class ShapeBuffer
{
    private const int MaxOpsFactor = 64;
    private const int MaxOpsMin = 16384;

    public GlyphInfo[] Info = new GlyphInfo[16];
    public GlyphInfo[] OutInfo = new GlyphInfo[16];
    public GlyphPosition[] Pos = new GlyphPosition[16];

    public int Len;
    public int Idx;
    public int OutLen;
    public bool HaveOutput;
    public bool HavePositions;
    public bool Successful = true;
    public int MaxOps;
    public byte Serial;

    /// <summary>Set when a default-ignorable code point was seen, so the post-processing only runs when needed.</summary>
    public bool HasDefaultIgnorables;

    public bool HasContinuations;
    public bool HasCgj;
    public bool HasNonASCII;
    public bool HasSpaceFallback;
    public bool HasGposAttachment;

    /// <summary>True when the buffer's direction is right to left (HarfBuzz's backward directions). Horizontal text only.</summary>
    public bool Backward;

    /// <summary>The state of the <c>rand</c> feature's generator (HarfBuzz's minstd_rand).</summary>
    public uint RandomState = 1;

    public int BacktrackLen => HaveOutput ? OutLen : Idx;

    public int LookaheadLen => Len - Idx;

    public ref GlyphInfo Cur(int offset = 0) => ref Info[Idx + offset];

    public ref GlyphPosition CurPos(int offset = 0) => ref Pos[Idx + offset];

    public ref GlyphInfo Prev() => ref OutInfo[OutLen != 0 ? OutLen - 1 : 0];

    public byte NextSerial() => ++Serial != 0 ? Serial : ++Serial;

    public void Add(uint codepoint, uint cluster)
    {
        EnsureInfo(Len + 1);
        Info[Len] = default;
        Info[Len].Codepoint = codepoint;
        Info[Len].Cluster = cluster;
        Len++;
    }

    public void Enter()
    {
        Serial = 0;
        Successful = true;
        MaxOps = Math.Max(Len * MaxOpsFactor, MaxOpsMin);
    }

    private void EnsureInfo(int size)
    {
        if (size > Info.Length)
        {
            Array.Resize(ref Info, Math.Max(size, Info.Length * 2));
        }
    }

    private void EnsureOut(int size)
    {
        if (size > OutInfo.Length)
        {
            Array.Resize(ref OutInfo, Math.Max(size, OutInfo.Length * 2));
        }
    }

    private void EnsurePos(int size)
    {
        if (size > Pos.Length)
        {
            Array.Resize(ref Pos, Math.Max(size, Pos.Length * 2));
        }
    }

    public void ClearOutput()
    {
        HaveOutput = true;
        HavePositions = false;
        Idx = 0;
        OutLen = 0;
        EnsureOut(Len);
    }

    public void ClearPositions()
    {
        HaveOutput = false;
        HavePositions = true;
        OutLen = 0;
        EnsurePos(Len);
        Array.Clear(Pos, 0, Len);
    }

    /// <summary>Finishes an output pass: copies the rest of the input to the output and makes the output the buffer.</summary>
    public bool Sync()
    {
        var ret = false;
        if (Successful && NextGlyphs(Len - Idx))
        {
            (Info, OutInfo) = (OutInfo, Info);
            Len = OutLen;
            ret = true;
        }

        HaveOutput = false;
        OutLen = 0;
        Idx = 0;
        return ret;
    }

    private void MakeRoomFor(int numOut)
    {
        EnsureOut(OutLen + numOut + 1);
    }

    public bool ReplaceGlyphs(int numIn, int numOut, ReadOnlySpan<uint> glyphs)
    {
        MakeRoomFor(numOut);
        MergeClusters(Idx, Idx + numIn);
        var orig = Idx < Len ? Info[Idx] : Prev();
        for (var i = 0; i < numOut; i++)
        {
            OutInfo[OutLen + i] = orig;
            OutInfo[OutLen + i].Codepoint = glyphs[i];
        }

        Idx += numIn;
        OutLen += numOut;
        return true;
    }

    public bool ReplaceGlyph(uint glyph)
    {
        Span<uint> one = [glyph];
        return ReplaceGlyphs(1, 1, one);
    }

    public bool OutputGlyph(uint glyph)
    {
        Span<uint> one = [glyph];
        return ReplaceGlyphs(0, 1, one);
    }

    public bool OutputInfo(in GlyphInfo info)
    {
        MakeRoomFor(1);
        OutInfo[OutLen] = info;
        OutLen++;
        return true;
    }

    public bool CopyGlyph() => OutputInfo(Info[Idx]);

    public bool NextGlyph()
    {
        if (HaveOutput)
        {
            EnsureOut(OutLen + 1);
            OutInfo[OutLen] = Info[Idx];
            OutLen++;
        }

        Idx++;
        return true;
    }

    public bool NextGlyphs(int n)
    {
        if (HaveOutput)
        {
            EnsureOut(OutLen + n);
            Array.Copy(Info, Idx, OutInfo, OutLen, n);
            OutLen += n;
        }

        Idx += n;
        return true;
    }

    public void SkipGlyph() => Idx++;

    public void AddMasks(uint mask)
    {
        for (var j = 0; j < Len; j++)
        {
            Info[j].Mask |= mask;
        }
    }

    public void SetMasks(uint value, uint mask, uint clusterStart, uint clusterEnd)
    {
        if (mask == 0)
        {
            return;
        }

        var notMask = ~mask;
        value &= mask;
        MaxOps -= Len;
        if (MaxOps < 0)
        {
            Successful = false;
        }

        if (clusterStart == 0 && clusterEnd == uint.MaxValue)
        {
            for (var i = 0; i < Len; i++)
            {
                Info[i].Mask = (Info[i].Mask & notMask) | value;
            }

            return;
        }

        for (var i = 0; i < Len; i++)
        {
            if (clusterStart <= Info[i].Cluster && Info[i].Cluster < clusterEnd)
            {
                Info[i].Mask = (Info[i].Mask & notMask) | value;
            }
        }
    }

    public void MergeClusters(int start, int end)
    {
        if (end - start < 2)
        {
            return;
        }

        MergeClustersImpl(start, end);
    }

    public void MergeOutClusters(int start, int end)
    {
        if (end - start < 2)
        {
            return;
        }

        MergeOutClustersImpl(start, end);
    }

    private void MergeClustersImpl(int start, int end)
    {
        if (!Successful)
        {
            return;
        }

        var cluster = Info[start].Cluster;
        for (var i = start + 1; i < end; i++)
        {
            cluster = Math.Min(cluster, Info[i].Cluster);
        }

        if (cluster != Info[end - 1].Cluster)
        {
            while (end < Len && Info[end - 1].Cluster == Info[end].Cluster)
            {
                end++;
            }
        }

        if (cluster != Info[start].Cluster)
        {
            while (Idx < start && Info[start - 1].Cluster == Info[start].Cluster)
            {
                start--;
            }
        }

        var j = OutLen;
        if (Idx == start && Info[start].Cluster != cluster)
        {
            for (; j != 0 && OutInfo[j - 1].Cluster == Info[start].Cluster; j--)
            {
                OutInfo[j - 1].Cluster = cluster;
            }
        }

        MaxOps -= (end - start) + (OutLen - j);
        if (MaxOps < 0)
        {
            Successful = false;
        }

        for (var i = start; i < end; i++)
        {
            Info[i].Cluster = cluster;
        }
    }

    private void MergeOutClustersImpl(int start, int end)
    {
        if (!Successful)
        {
            return;
        }

        var cluster = OutInfo[start].Cluster;
        for (var i = start + 1; i < end; i++)
        {
            cluster = Math.Min(cluster, OutInfo[i].Cluster);
        }

        if (cluster != OutInfo[start].Cluster)
        {
            while (start != 0 && OutInfo[start - 1].Cluster == OutInfo[start].Cluster)
            {
                start--;
            }
        }

        if (cluster != OutInfo[end - 1].Cluster)
        {
            while (end < OutLen && OutInfo[end - 1].Cluster == OutInfo[end].Cluster)
            {
                end++;
            }
        }

        var j = Idx;
        if (end == OutLen)
        {
            for (; j < Len && Info[j].Cluster == OutInfo[end - 1].Cluster; j++)
            {
                Info[j].Cluster = cluster;
            }
        }

        MaxOps -= (end - start) + (j - Idx);
        if (MaxOps < 0)
        {
            Successful = false;
        }

        for (var i = start; i < end; i++)
        {
            OutInfo[i].Cluster = cluster;
        }
    }

    public void DeleteGlyph()
    {
        var cluster = Info[Idx].Cluster;
        if ((Idx + 1 < Len && cluster == Info[Idx + 1].Cluster) || (OutLen != 0 && cluster == OutInfo[OutLen - 1].Cluster))
        {
            SkipGlyph();
            return;
        }

        if (OutLen != 0)
        {
            if (cluster < OutInfo[OutLen - 1].Cluster && Successful)
            {
                var oldCluster = OutInfo[OutLen - 1].Cluster;
                int i;
                for (i = OutLen; i != 0 && OutInfo[i - 1].Cluster == oldCluster; i--)
                {
                    OutInfo[i - 1].Cluster = cluster;
                }

                MaxOps -= OutLen - i;
                if (MaxOps < 0)
                {
                    Successful = false;
                }
            }

            SkipGlyph();
            return;
        }

        if (Idx + 1 < Len)
        {
            MergeClusters(Idx, Idx + 2);
        }

        SkipGlyph();
    }

    private bool ShiftForward(int count)
    {
        EnsureInfo(Len + count);
        MaxOps -= Len - Idx;
        if (MaxOps < 0)
        {
            Successful = false;
            return false;
        }

        Array.Copy(Info, Idx, Info, Idx + count, Len - Idx);
        if (Idx + count > Len)
        {
            Array.Clear(Info, Len, Idx + count - Len);
        }

        Len += count;
        Idx += count;
        return true;
    }

    public bool MoveTo(int i)
    {
        if (!HaveOutput)
        {
            Idx = i;
            return true;
        }

        if (!Successful)
        {
            return false;
        }

        if (OutLen < i)
        {
            var count = i - OutLen;
            MakeRoomFor(count);
            MaxOps -= count;
            if (MaxOps < 0)
            {
                Successful = false;
            }

            Array.Copy(Info, Idx, OutInfo, OutLen, count);
            Idx += count;
            OutLen += count;
        }
        else if (OutLen > i)
        {
            var count = OutLen - i;
            if (Idx < count && !ShiftForward(count - Idx))
            {
                return false;
            }

            MaxOps -= count;
            if (MaxOps < 0)
            {
                Successful = false;
            }

            Idx -= count;
            OutLen -= count;
            Array.Copy(OutInfo, OutLen, Info, Idx, count);
        }

        return true;
    }

    public void ReverseRange(int start, int end)
    {
        if (end - start < 2)
        {
            return;
        }

        Array.Reverse(Info, start, end - start);
        if (HavePositions)
        {
            Array.Reverse(Pos, start, end - start);
        }
    }

    public void Reverse() => ReverseRange(0, Len);

    /// <summary>
    /// Reverses each group of consecutive glyphs <paramref name="isGroup"/> joins (given the previous and the current glyph), then the
    /// whole buffer, so the groups' internal order is kept (<c>hb_buffer_t::reverse_groups</c>).
    /// </summary>
    public void ReverseGroups(GroupFunc isGroup)
    {
        if (Len == 0)
        {
            return;
        }

        var start = 0;
        int i;
        for (i = 1; i < Len; i++)
        {
            if (!isGroup(in Info[i - 1], in Info[i]))
            {
                ReverseRange(start, i);
                start = i;
            }
        }

        ReverseRange(start, i);
        Reverse();
    }

    /// <summary>The group test of <see cref="ReverseGroups"/>.</summary>
    public delegate bool GroupFunc(in GlyphInfo previous, in GlyphInfo current);

    /// <summary>The next value of the <c>rand</c> generator (a minimal standard generator, as HarfBuzz uses).</summary>
    public uint NextRandom()
    {
        RandomState = (uint)((ulong)RandomState * 48271 % 2147483647);
        return RandomState;
    }

    /// <summary>A stable insertion sort of <c>[start, end)</c> that merges the clusters of whatever it moves (<c>hb_buffer_t::sort</c>).</summary>
    public void Sort(int start, int end, System.Comparison<GlyphInfo> compare)
    {
        for (var i = start + 1; i < end; i++)
        {
            var j = i;
            while (j > start && compare(Info[j - 1], Info[i]) > 0)
            {
                j--;
            }

            if (i == j)
            {
                continue;
            }

            MergeClusters(j, i + 1);
            var t = Info[i];
            Array.Copy(Info, j, Info, j + 1, i - j);
            Info[j] = t;
        }
    }

    /// <summary>Removes the glyphs the filter selects, merging their clusters into the neighbours (the shaper's default-ignorable deletion).</summary>
    public void DeleteGlyphsInplace(Func<GlyphInfo, bool> filter)
    {
        var j = 0;
        var count = Len;
        for (var i = 0; i < count; i++)
        {
            if (filter(Info[i]))
            {
                var cluster = Info[i].Cluster;
                if (i + 1 < count && cluster == Info[i + 1].Cluster)
                {
                    continue;
                }

                if (j != 0)
                {
                    if (cluster < Info[j - 1].Cluster && Successful)
                    {
                        var oldCluster = Info[j - 1].Cluster;
                        int k;
                        for (k = j; k != 0 && Info[k - 1].Cluster == oldCluster; k--)
                        {
                            Info[k - 1].Cluster = cluster;
                        }

                        MaxOps -= j - k;
                        if (MaxOps < 0)
                        {
                            Successful = false;
                        }
                    }

                    continue;
                }

                if (i + 1 < count)
                {
                    MergeClusters(i, i + 2);
                }

                continue;
            }

            if (j != i)
            {
                Info[j] = Info[i];
                Pos[j] = Pos[i];
            }

            j++;
        }

        Len = j;
    }

    /// <summary>Sizes the position array for the current glyph count and zeroes it.</summary>
    public void ResetPositions()
    {
        EnsurePos(Len);
        Array.Clear(Pos, 0, Len);
        HavePositions = true;
    }
}
