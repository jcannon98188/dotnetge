using System;

namespace DotNetGE.Text.Fonts;

/// <summary>
/// A parsed sfnt font (TrueType or CFF outlines, single font or the first font of a collection) with the tables the shaper
/// needs: cmap, hmtx/hhea/head/maxp, GDEF, GSUB and GPOS. Parsing is lazy and bounds-safe; nothing here throws on malformed data.
/// </summary>
internal sealed class FontFace
{
    private readonly int _hmtx;
    private readonly int _numHMetrics;
    private readonly CmapSubtable? _unicode;
    private readonly CmapSubtable? _variations;

    private FontFace(byte[] data, int fontOffset)
    {
        Data = data;
        var numTables = Be.U16(data, fontOffset + 4);
        int head = 0, maxp = 0, hhea = 0, hmtx = 0, cmap = 0, gdef = 0, gsub = 0, gpos = 0, glyf = 0, loca = 0, cff = 0;
        var glyfLength = 0;
        var legacyKern = false;
        var aat = false;
        var locaLength = 0;
        var cffLength = 0;
        for (var i = 0; i < numTables; i++)
        {
            var r = fontOffset + 12 + i * 16;
            var offset = (int)Be.U32(data, r + 8);
            switch (Be.U32(data, r))
            {
                case 0x68656164: head = offset; break; // head
                case 0x6D617870: maxp = offset; break; // maxp
                case 0x68686561: hhea = offset; break; // hhea
                case 0x686D7478: hmtx = offset; break; // hmtx
                case 0x636D6170: cmap = offset; break; // cmap
                case 0x47444546: gdef = offset; break; // GDEF
                case 0x47535542: gsub = offset; break; // GSUB
                case 0x47504F53: gpos = offset; break; // GPOS
                case 0x676C7966: glyf = offset; glyfLength = (int)Be.U32(data, r + 12); break; // glyf
                case 0x6C6F6361: loca = offset; locaLength = (int)Be.U32(data, r + 12); break; // loca
                case 0x6B65726E: legacyKern = true; break; // kern
                case 0x6D6F7278: aat = true; break; // morx
                case 0x6B657278: aat = true; break; // kerx
                case 0x74726B61: aat = true; break; // trak
                case 0x43464620: cff = offset; cffLength = (int)Be.U32(data, r + 12); break; // 'CFF '
            }
        }

        HasLegacyKern = legacyKern;
        HasAatTables = aat;
        var locaFormat = Be.I16(data, head + 50);
        Ascender = Be.I16(data, hhea + 4);
        Descender = Be.I16(data, hhea + 6);
        LineGap = Be.I16(data, hhea + 8);

        UnitsPerEm = Be.U16(data, head + 18);
        if (UnitsPerEm == 0)
        {
            UnitsPerEm = 1000;
        }

        NumGlyphs = Be.U16(data, maxp + 4);
        _numHMetrics = Be.U16(data, hhea + 34);
        _hmtx = hmtx;
        if (cmap != 0)
        {
            (_unicode, _variations) = CmapSubtable.Select(data, cmap);
        }

        Gdef = new Gdef(data, gdef);
        Gsub = gsub != 0 ? new LayoutTable(data, gsub, true) : null;
        Gpos = gpos != 0 ? new LayoutTable(data, gpos, false) : null;
        Outlines = new GlyphOutlineReader(this, glyf, glyfLength, loca, locaLength, locaFormat, cff, cffLength);
    }

    /// <summary>The outline reader (glyf or CFF), for the rasteriser and the MTSDF generator.</summary>
    public GlyphOutlineReader Outlines { get; }

    /// <summary>The horizontal ascender in font units (hhea).</summary>
    public int Ascender { get; }

    /// <summary>The horizontal descender in font units (hhea), usually negative.</summary>
    public int Descender { get; }

    /// <summary>The recommended line gap in font units (hhea).</summary>
    public int LineGap { get; }

    public byte[] Data { get; }

    public int UnitsPerEm { get; }

    public int NumGlyphs { get; }

    /// <summary>True when the font has an old-style <c>kern</c> table (the shaper does not apply it).</summary>
    public bool HasLegacyKern { get; }

    /// <summary>True when the font has an AAT table (<c>morx</c>, <c>kerx</c> or <c>trak</c>), which the shaper does not apply.</summary>
    public bool HasAatTables { get; }

    public Gdef Gdef { get; }

    public LayoutTable? Gsub { get; }

    public LayoutTable? Gpos { get; }

    /// <summary>Parses the font at <paramref name="index"/> of <paramref name="data"/> (an sfnt file or a TrueType collection).</summary>
    public static FontFace Parse(byte[] data, int index = 0)
    {
        var offset = 0;
        if (Be.U32(data, 0) == 0x74746366)
        {
            // 'ttcf'
            var count = (int)Be.U32(data, 8);
            if ((uint)index >= (uint)count)
            {
                throw new ArgumentOutOfRangeException(nameof(index));
            }

            offset = (int)Be.U32(data, 12 + index * 4);
        }
        else if (index != 0)
        {
            throw new ArgumentOutOfRangeException(nameof(index));
        }

        var version = Be.U32(data, offset);
        if (version != 0x00010000 && version != 0x4F54544F && version != 0x74727565)
        {
            throw new FormatException("Not an sfnt font.");
        }

        return new FontFace(data, offset);
    }

    /// <summary>The glyph the cmap assigns to a code point; false when the font has none.</summary>
    public bool TryGetNominalGlyph(uint codepoint, out uint glyph)
    {
        glyph = 0;
        return _unicode is not null && _unicode.TryGet(Data, codepoint, out glyph);
    }

    /// <summary>The glyph for a variation sequence (cmap format 14), falling back to the nominal glyph for default sequences.</summary>
    public bool TryGetVariationGlyph(uint codepoint, uint selector, out uint glyph)
    {
        glyph = 0;
        if (_variations is null)
        {
            return false;
        }

        switch (_variations.GetVariant(Data, codepoint, selector, out glyph))
        {
            case 1:
                return true;
            case 2:
                return TryGetNominalGlyph(codepoint, out glyph);
            default:
                return false;
        }
    }

    public int GetHorizontalAdvance(uint glyph)
    {
        if (_numHMetrics == 0)
        {
            return 0;
        }

        var i = glyph < _numHMetrics ? (int)glyph : _numHMetrics - 1;
        return Be.U16(Data, _hmtx + i * 4);
    }
}

/// <summary>The glyph definition table: glyph classes, mark attachment classes and mark glyph sets.</summary>
internal sealed class Gdef
{
    private readonly byte[] _d;
    private readonly int _o;
    private readonly ClassDef _glyphClasses;
    private readonly ClassDef _markAttachClasses;
    private readonly int _markSets;

    public Gdef(byte[] data, int offset)
    {
        _d = data;
        _o = offset;
        if (offset == 0)
        {
            return;
        }

        _glyphClasses = ClassDef.Via16(data, offset, offset + 4);
        _markAttachClasses = ClassDef.Via16(data, offset, offset + 10);
        if (Be.U16(data, offset + 2) >= 2)
        {
            var sets = Be.U16(data, offset + 12);
            _markSets = sets == 0 ? 0 : offset + sets;
        }

        HasGlyphClasses = Be.U16(data, offset + 4) != 0;
    }

    public bool HasGlyphClasses { get; }

    public int MarkSetCount => _markSets == 0 ? 0 : Be.U16(_d, _markSets + 2);

    public bool MarkSetCovers(int set, uint glyph)
    {
        if (_markSets == 0 || (uint)set >= (uint)MarkSetCount)
        {
            return false;
        }

        return Coverage.Via32(_d, _markSets, _markSets + 4 + set * 4).Get(glyph) >= 0;
    }

    /// <summary>The shaper's glyph props for a glyph: base, ligature, or mark with its attachment class in bits 8 to 15.</summary>
    public ushort GetGlyphProps(uint glyph)
    {
        if (_o == 0)
        {
            return 0;
        }

        switch (_glyphClasses.Get(glyph))
        {
            case 1:
                return Shaping.GlyphProps.BaseGlyph;
            case 2:
                return Shaping.GlyphProps.Ligature;
            case 3:
                return (ushort)(Shaping.GlyphProps.Mark | (_markAttachClasses.Get(glyph) << 8));
            default:
                return 0;
        }
    }
}

/// <summary>One cmap subtable; formats 0, 4, 6, 12, 13 map code points, format 14 maps variation sequences.</summary>
internal sealed class CmapSubtable
{
    private readonly int _o;
    private readonly int _format;

    private CmapSubtable(byte[] d, int offset)
    {
        _o = offset;
        _format = Be.U16(d, offset);
    }

    /// <summary>Picks the Unicode subtable and the variation subtable the way HarfBuzz ranks cmap encodings.</summary>
    public static (CmapSubtable? Unicode, CmapSubtable? Variations) Select(byte[] d, int cmap)
    {
        var count = Be.U16(d, cmap + 2);
        ReadOnlySpan<(int Platform, int Encoding)> ranking =
        [
            (3, 10), (0, 6), (0, 4), (3, 1), (0, 3), (0, 2), (0, 1), (0, 0), (3, 0),
        ];

        CmapSubtable? unicode = null;
        foreach (var (platform, encoding) in ranking)
        {
            for (var i = 0; i < count && unicode is null; i++)
            {
                var r = cmap + 4 + i * 8;
                if (Be.U16(d, r) == platform && Be.U16(d, r + 2) == encoding)
                {
                    var candidate = new CmapSubtable(d, cmap + (int)Be.U32(d, r + 4));
                    if (candidate._format is 0 or 4 or 6 or 12 or 13)
                    {
                        unicode = candidate;
                    }
                }
            }

            if (unicode is not null)
            {
                break;
            }
        }

        CmapSubtable? variations = null;
        for (var i = 0; i < count; i++)
        {
            var r = cmap + 4 + i * 8;
            if (Be.U16(d, r) == 0 && Be.U16(d, r + 2) == 5)
            {
                var candidate = new CmapSubtable(d, cmap + (int)Be.U32(d, r + 4));
                if (candidate._format == 14)
                {
                    variations = candidate;
                }
            }
        }

        return (unicode, variations);
    }

    public bool TryGet(byte[] d, uint c, out uint glyph)
    {
        glyph = 0;
        switch (_format)
        {
            case 0:
                glyph = c < 256 ? (uint)Be.U8(d, _o + 6 + (int)c) : 0;
                break;
            case 4:
                glyph = GetFormat4(d, c);
                break;
            case 6:
            {
                var first = (uint)Be.U16(d, _o + 6);
                var count = (uint)Be.U16(d, _o + 8);
                glyph = c >= first && c - first < count ? (uint)Be.U16(d, _o + 10 + (int)(c - first) * 2) : 0;
                break;
            }

            case 12:
            case 13:
            {
                int lo = 0, hi = (int)Be.U32(d, _o + 12) - 1;
                while (lo <= hi)
                {
                    var mid = (lo + hi) >> 1;
                    var g = _o + 16 + mid * 12;
                    var start = Be.U32(d, g);
                    var end = Be.U32(d, g + 4);
                    if (c < start)
                    {
                        hi = mid - 1;
                    }
                    else if (c > end)
                    {
                        lo = mid + 1;
                    }
                    else
                    {
                        var first = Be.U32(d, g + 8);
                        glyph = _format == 12 ? first + (c - start) : first;
                        break;
                    }
                }

                break;
            }
        }

        return glyph != 0;
    }

    private uint GetFormat4(byte[] d, uint c)
    {
        if (c > 0xFFFF)
        {
            return 0;
        }

        var segCount = Be.U16(d, _o + 6) / 2;
        var ends = _o + 14;
        var starts = ends + segCount * 2 + 2;
        var deltas = starts + segCount * 2;
        var ranges = deltas + segCount * 2;
        int lo = 0, hi = segCount - 1;
        while (lo < hi)
        {
            var mid = (lo + hi) >> 1;
            if (Be.U16(d, ends + mid * 2) < c)
            {
                lo = mid + 1;
            }
            else
            {
                hi = mid;
            }
        }

        if (segCount == 0 || Be.U16(d, ends + lo * 2) < c || Be.U16(d, starts + lo * 2) > c)
        {
            return 0;
        }

        var delta = Be.U16(d, deltas + lo * 2);
        var rangeOffset = Be.U16(d, ranges + lo * 2);
        if (rangeOffset == 0)
        {
            return (uint)((c + delta) & 0xFFFF);
        }

        var g = (uint)Be.U16(d, ranges + lo * 2 + rangeOffset + 2 * (int)(c - (uint)Be.U16(d, starts + lo * 2)));
        return g == 0 ? 0 : (g + (uint)delta) & 0xFFFF;
    }

    /// <summary>Format 14 lookup: 1 = a non-default mapping (glyph set), 2 = use the default glyph, 0 = no such sequence.</summary>
    public int GetVariant(byte[] d, uint c, uint selector, out uint glyph)
    {
        glyph = 0;
        int lo = 0, hi = (int)Be.U32(d, _o + 6) - 1;
        while (lo <= hi)
        {
            var mid = (lo + hi) >> 1;
            var r = _o + 10 + mid * 11;
            var vs = (uint)Be.U24(d, r);
            if (selector < vs)
            {
                hi = mid - 1;
            }
            else if (selector > vs)
            {
                lo = mid + 1;
            }
            else
            {
                var nonDefault = Be.U32(d, r + 7);
                if (nonDefault != 0)
                {
                    var t = _o + (int)nonDefault;
                    int l2 = 0, h2 = (int)Be.U32(d, t) - 1;
                    while (l2 <= h2)
                    {
                        var m2 = (l2 + h2) >> 1;
                        var e = t + 4 + m2 * 5;
                        var u = (uint)Be.U24(d, e);
                        if (c < u)
                        {
                            h2 = m2 - 1;
                        }
                        else if (c > u)
                        {
                            l2 = m2 + 1;
                        }
                        else
                        {
                            glyph = (uint)Be.U16(d, e + 3);
                            return 1;
                        }
                    }
                }

                var def = Be.U32(d, r + 3);
                if (def != 0)
                {
                    var t = _o + (int)def;
                    int l2 = 0, h2 = (int)Be.U32(d, t) - 1;
                    while (l2 <= h2)
                    {
                        var m2 = (l2 + h2) >> 1;
                        var e = t + 4 + m2 * 4;
                        var start = (uint)Be.U24(d, e);
                        var end = start + (uint)Be.U8(d, e + 3);
                        if (c < start)
                        {
                            h2 = m2 - 1;
                        }
                        else if (c > end)
                        {
                            l2 = m2 + 1;
                        }
                        else
                        {
                            return 2;
                        }
                    }
                }

                return 0;
            }
        }

        return 0;
    }
}
