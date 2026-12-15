namespace DotNetGE.Text.Fonts;

/// <summary>
/// Bounds-safe big-endian reads over a font's bytes. A read outside the data yields zero, so a malformed font produces
/// "not found" answers instead of exceptions or out-of-range access.
/// </summary>
internal static class Be
{
    public static int U8(byte[] d, int p) => (uint)p < (uint)d.Length ? d[p] : 0;

    public static int U16(byte[] d, int p) => p >= 0 && p + 1 < d.Length ? (d[p] << 8) | d[p + 1] : 0;

    public static int I16(byte[] d, int p) => (short)U16(d, p);

    public static int U24(byte[] d, int p) => p >= 0 && p + 2 < d.Length ? (d[p] << 16) | (d[p + 1] << 8) | d[p + 2] : 0;

    public static uint U32(byte[] d, int p) =>
        p >= 0 && p + 3 < d.Length ? ((uint)d[p] << 24) | ((uint)d[p + 1] << 16) | ((uint)d[p + 2] << 8) | d[p + 3] : 0;

    public static uint Tag(string s) => ((uint)s[0] << 24) | ((uint)s[1] << 16) | ((uint)s[2] << 8) | s[3];

    public static string TagToString(uint tag) =>
        new([(char)(tag >> 24), (char)((tag >> 16) & 0xFF), (char)((tag >> 8) & 0xFF), (char)(tag & 0xFF)]);
}

/// <summary>An OpenType Coverage table: maps a glyph to its coverage index, or -1 when the glyph is not covered.</summary>
internal readonly struct Coverage
{
    private readonly byte[]? _d;
    private readonly int _o;

    public Coverage(byte[] data, int offset)
    {
        _d = data;
        _o = offset;
    }

    /// <summary>The empty coverage a null offset stands for.</summary>
    public static Coverage Empty => default;

    /// <summary>The coverage at <paramref name="baseOffset"/> + the 16-bit offset stored at <paramref name="offsetPos"/>; empty when that offset is zero.</summary>
    public static Coverage Via16(byte[] d, int baseOffset, int offsetPos)
    {
        var off = Be.U16(d, offsetPos);
        return off == 0 ? default : new Coverage(d, baseOffset + off);
    }

    public static Coverage Via32(byte[] d, int baseOffset, int offsetPos)
    {
        var off = Be.U32(d, offsetPos);
        return off == 0 ? default : new Coverage(d, baseOffset + (int)off);
    }

    public int Get(uint glyph)
    {
        if (_d is null)
        {
            return -1;
        }

        var d = _d;
        switch (Be.U16(d, _o))
        {
            case 1:
            {
                int lo = 0, hi = Be.U16(d, _o + 2) - 1;
                while (lo <= hi)
                {
                    var mid = (lo + hi) >> 1;
                    var g = (uint)Be.U16(d, _o + 4 + mid * 2);
                    if (glyph < g)
                    {
                        hi = mid - 1;
                    }
                    else if (glyph > g)
                    {
                        lo = mid + 1;
                    }
                    else
                    {
                        return mid;
                    }
                }

                return -1;
            }

            case 2:
            {
                int lo = 0, hi = Be.U16(d, _o + 2) - 1;
                while (lo <= hi)
                {
                    var mid = (lo + hi) >> 1;
                    var r = _o + 4 + mid * 6;
                    var start = (uint)Be.U16(d, r);
                    var end = (uint)Be.U16(d, r + 2);
                    if (glyph < start)
                    {
                        hi = mid - 1;
                    }
                    else if (glyph > end)
                    {
                        lo = mid + 1;
                    }
                    else
                    {
                        return Be.U16(d, r + 4) + (int)(glyph - start);
                    }
                }

                return -1;
            }

            default:
                return -1;
        }
    }
}

/// <summary>An OpenType ClassDef table: maps a glyph to its class, zero for glyphs it does not list.</summary>
internal readonly struct ClassDef
{
    private readonly byte[]? _d;
    private readonly int _o;

    public ClassDef(byte[] data, int offset)
    {
        _d = data;
        _o = offset;
    }

    public static ClassDef Via16(byte[] d, int baseOffset, int offsetPos)
    {
        var off = Be.U16(d, offsetPos);
        return off == 0 ? default : new ClassDef(d, baseOffset + off);
    }

    public int Get(uint glyph)
    {
        if (_d is null)
        {
            return 0;
        }

        var d = _d;
        switch (Be.U16(d, _o))
        {
            case 1:
            {
                var start = (uint)Be.U16(d, _o + 2);
                var count = (uint)Be.U16(d, _o + 4);
                var i = glyph - start;
                return glyph >= start && i < count ? Be.U16(d, _o + 6 + (int)i * 2) : 0;
            }

            case 2:
            {
                int lo = 0, hi = Be.U16(d, _o + 2) - 1;
                while (lo <= hi)
                {
                    var mid = (lo + hi) >> 1;
                    var r = _o + 4 + mid * 6;
                    var start = (uint)Be.U16(d, r);
                    var end = (uint)Be.U16(d, r + 2);
                    if (glyph < start)
                    {
                        hi = mid - 1;
                    }
                    else if (glyph > end)
                    {
                        lo = mid + 1;
                    }
                    else
                    {
                        return Be.U16(d, r + 4);
                    }
                }

                return 0;
            }

            default:
                return 0;
        }
    }
}
