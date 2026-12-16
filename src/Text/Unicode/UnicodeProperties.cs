using System;

namespace DotNetGE.Text.Unicode;

/// <summary>
/// The Unicode properties the shaper reads, answered with the same rules as HarfBuzz's built-in Unicode functions
/// (<c>hb-ucd.cc</c> and <c>hb-unicode.hh</c>): general category, modified combining class, canonical (de)composition,
/// default-ignorable and the space fallback classes.
/// </summary>
internal static class UnicodeProperties
{
    private const uint SBase = 0xAC00;
    private const uint LBase = 0x1100;
    private const uint VBase = 0x1161;
    private const uint TBase = 0x11A7;
    private const uint SCount = 11172;
    private const uint LCount = 19;
    private const uint VCount = 21;
    private const uint TCount = 28;
    private const uint NCount = VCount * TCount;

    /// <summary>The general category of a code point, numbered as <c>GeneralCategory</c> numbers them.</summary>
    public static byte GetGeneralCategory(uint u)
    {
        if (u >= 0x110000)
        {
            return Shaping.GeneralCategory.Unassigned;
        }

        var i = Floor(UnicodeTables.GcStarts, u);
        return UnicodeTables.GcValues[i];
    }

    /// <summary>The canonical combining class (0 to 254).</summary>
    public static byte GetCombiningClass(uint u)
    {
        if (u >= 0x110000)
        {
            return 0;
        }

        var i = Floor(UnicodeTables.CccStarts, u);
        return i < 0 ? (byte)0 : UnicodeTables.CccValues[i];
    }

    /// <summary>The combining class reordered the way the shaper wants it (HarfBuzz's modified combining class).</summary>
    public static int GetModifiedCombiningClass(uint u)
    {
        if (u == 0x1A60)
        {
            return 254;
        }

        if (u == 0x0FC6)
        {
            return 254;
        }

        if (u == 0x0F39)
        {
            return 127;
        }

        return UnicodeTables.ModifiedCombiningClass[GetCombiningClass(u)];
    }

    /// <summary>The Bidi_Mirroring_Glyph of a code point (the character that looks like its mirror image), or the code point itself.</summary>
    public static uint GetMirroring(uint u)
    {
        var i = ((ReadOnlySpan<uint>)UnicodeTables.MirrorKeys).BinarySearch(u);
        return i >= 0 ? UnicodeTables.MirrorValues[i] : u;
    }

    /// <summary>
    /// The joining column of a code point for the Arabic shaper's state machine: 0 non-joining, 1 left, 2 right, 3 dual (and join causing),
    /// 4 and 5 the Syriac Alaph and Dalath/Rish groups, 7 transparent; <see cref="NoJoiningData"/> when the data does not list the character.
    /// </summary>
    public static int GetJoiningType(uint u)
    {
        var i = ((ReadOnlySpan<uint>)UnicodeTables.JoiningKeys).BinarySearch(u);
        return i >= 0 ? UnicodeTables.JoiningValues[i] : NoJoiningData;
    }

    /// <summary>The value <see cref="GetJoiningType"/> returns for a code point the joining data does not list.</summary>
    public const int NoJoiningData = 255;

    public static bool IsVariationSelector(uint u) => (u >= 0xFE00 && u <= 0xFE0F) || (u >= 0xE0100 && u <= 0xE01EF);

    public static bool IsDefaultIgnorable(uint ch)
    {
        var plane = ch >> 16;
        if (plane == 0)
        {
            switch (ch >> 8)
            {
                case 0x00: return ch == 0x00AD;
                case 0x03: return ch == 0x034F;
                case 0x06: return ch == 0x061C;
                case 0x17: return ch >= 0x17B4 && ch <= 0x17B5;
                case 0x18: return ch >= 0x180B && ch <= 0x180F;
                case 0x20: return (ch >= 0x200B && ch <= 0x200F) || (ch >= 0x202A && ch <= 0x202E) || (ch >= 0x2060 && ch <= 0x206F);
                case 0xFE: return (ch >= 0xFE00 && ch <= 0xFE0F) || ch == 0xFEFF;
                case 0xFF: return ch >= 0xFFF0 && ch <= 0xFFF8;
                default: return false;
            }
        }

        return plane switch
        {
            0x01 => ch >= 0x1D173 && ch <= 0x1D17A,
            0x0E => ch >= 0xE0000 && ch <= 0xE0FFF,
            _ => false,
        };
    }

    /// <summary>The space fallback class of a code point (HarfBuzz's <c>space_t</c>); zero when it is not a space.</summary>
    public static int GetSpaceFallbackType(uint u) => u switch
    {
        0x0020 => SpaceTypes.Space,
        0x00A0 => SpaceTypes.Space,
        0x2000 => SpaceTypes.Em2,
        0x2001 => SpaceTypes.Em,
        0x2002 => SpaceTypes.Em2,
        0x2003 => SpaceTypes.Em,
        0x2004 => SpaceTypes.Em3,
        0x2005 => SpaceTypes.Em4,
        0x2006 => SpaceTypes.Em6,
        0x2007 => SpaceTypes.Figure,
        0x2008 => SpaceTypes.Punctuation,
        0x2009 => SpaceTypes.Em5,
        0x200A => SpaceTypes.Em16,
        0x202F => SpaceTypes.Narrow,
        0x205F => SpaceTypes.FourEm18,
        0x3000 => SpaceTypes.Em,
        _ => SpaceTypes.NotSpace,
    };

    /// <summary>The canonical decomposition of <paramref name="ab"/>: a pair, or a singleton with <paramref name="b"/> zero.</summary>
    public static bool Decompose(uint ab, out uint a, out uint b)
    {
        a = ab;
        b = 0;
        var si = ab - SBase;
        if (si < SCount)
        {
            if (si % TCount != 0)
            {
                a = SBase + (si / TCount) * TCount;
                b = TBase + (si % TCount);
            }
            else
            {
                a = LBase + (si / NCount);
                b = VBase + (si % NCount) / TCount;
            }

            return true;
        }

        var keys = UnicodeTables.DecompKeys;
        int lo = 0, hi = keys.Length - 1;
        while (lo <= hi)
        {
            var mid = (lo + hi) >> 1;
            var k = keys[mid];
            if (k < ab)
            {
                lo = mid + 1;
            }
            else if (k > ab)
            {
                hi = mid - 1;
            }
            else
            {
                a = UnicodeTables.DecompA[mid];
                b = UnicodeTables.DecompB[mid];
                return true;
            }
        }

        return false;
    }

    /// <summary>The canonical composition of the pair, when there is one.</summary>
    public static bool Compose(uint a, uint b, out uint ab)
    {
        ab = 0;
        if (a == 0 || b == 0)
        {
            return false;
        }

        if (a >= SBase && a < SBase + SCount && b > TBase && b < TBase + TCount && (a - SBase) % TCount == 0)
        {
            ab = a + (b - TBase);
            return true;
        }

        if (a >= LBase && a < LBase + LCount && b >= VBase && b < VBase + VCount)
        {
            ab = SBase + (a - LBase) * NCount + (b - VBase) * TCount;
            return true;
        }

        var key = ((ulong)a << 21) | b;
        var keys = UnicodeTables.ComposeKeys;
        int lo = 0, hi = keys.Length - 1;
        while (lo <= hi)
        {
            var mid = (lo + hi) >> 1;
            var k = keys[mid];
            if (k < key)
            {
                lo = mid + 1;
            }
            else if (k > key)
            {
                hi = mid - 1;
            }
            else
            {
                var v = UnicodeTables.ComposeValues[mid];
                if (v == 0)
                {
                    return false;
                }

                ab = v;
                return true;
            }
        }

        return false;
    }

    private static int Floor(ReadOnlySpan<uint> starts, uint u)
    {
        int lo = 0, hi = starts.Length - 1, ans = -1;
        while (lo <= hi)
        {
            var mid = (lo + hi) >> 1;
            if (starts[mid] <= u)
            {
                ans = mid;
                lo = mid + 1;
            }
            else
            {
                hi = mid - 1;
            }
        }

        return ans;
    }
}

/// <summary>HarfBuzz's <c>space_t</c> values.</summary>
internal static class SpaceTypes
{
    public const int NotSpace = 0;
    public const int Em = 1;
    public const int Em2 = 2;
    public const int Em3 = 3;
    public const int Em4 = 4;
    public const int Em5 = 5;
    public const int Em6 = 6;
    public const int Em16 = 16;
    public const int FourEm18 = 17;
    public const int Space = 18;
    public const int Figure = 19;
    public const int Punctuation = 20;
    public const int Narrow = 21;
}
