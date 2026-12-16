using DotNetGE.Text.Fonts;
using DotNetGE.Text.Unicode;

namespace DotNetGE.Text.Shaping;

/// <summary>The Hebrew shaper (<c>hb-ot-shaper-hebrew.cc</c>): presentation-form composition for old fonts and the mark reordering Hebrew needs.</summary>
internal sealed class HebrewShaper : ScriptShaper
{
    public static readonly HebrewShaper Instance = new();

    // Hebrew presentation forms with dagesh for U+05D0..U+05EA (0 where none is encoded).
    private static readonly ushort[] DageshForms =
    [
        0xFB30, 0xFB31, 0xFB32, 0xFB33, 0xFB34, 0xFB35, 0xFB36, 0x0000, 0xFB38, 0xFB39, 0xFB3A, 0xFB3B, 0xFB3C, 0x0000,
        0xFB3E, 0x0000, 0xFB40, 0xFB41, 0x0000, 0xFB43, 0xFB44, 0x0000, 0xFB46, 0xFB47, 0xFB48, 0xFB49, 0xFB4A,
    ];

    private HebrewShaper()
    {
    }

    public override string Name => "hebrew";

    public override uint GposTag => 0x68656272; // 'hebr'

    public override bool TryCompose(in NormalizeContext c, uint a, uint b, out uint ab)
    {
        var found = UnicodeProperties.Compose(a, b, out ab);
        if (found || c.Plan.HasGposMark)
        {
            return found;
        }

        // Presentation forms that standard normalization excludes, wanted by old fonts.
        switch (b)
        {
            case 0x05B4 when a == 0x05D9:
                ab = 0xFB1D;
                return true;
            case 0x05B7 when a == 0x05F2:
                ab = 0xFB1F;
                return true;
            case 0x05B7 when a == 0x05D0:
                ab = 0xFB2E;
                return true;
            case 0x05B8 when a == 0x05D0:
                ab = 0xFB2F;
                return true;
            case 0x05B9 when a == 0x05D5:
                ab = 0xFB4B;
                return true;
            case 0x05BC:
                if (a is >= 0x05D0 and <= 0x05EA)
                {
                    ab = DageshForms[a - 0x05D0];
                    return ab != 0;
                }

                if (a == 0xFB2A)
                {
                    ab = 0xFB2C;
                    return true;
                }

                if (a == 0xFB2B)
                {
                    ab = 0xFB2D;
                    return true;
                }

                break;
            case 0x05BF:
                switch (a)
                {
                    case 0x05D1:
                        ab = 0xFB4C;
                        return true;
                    case 0x05DB:
                        ab = 0xFB4D;
                        return true;
                    case 0x05E4:
                        ab = 0xFB4E;
                        return true;
                }

                break;
            case 0x05C1:
                if (a == 0x05E9)
                {
                    ab = 0xFB2A;
                    return true;
                }

                if (a == 0xFB49)
                {
                    ab = 0xFB2C;
                    return true;
                }

                break;
            case 0x05C2:
                if (a == 0x05E9)
                {
                    ab = 0xFB2B;
                    return true;
                }

                if (a == 0xFB49)
                {
                    ab = 0xFB2D;
                    return true;
                }

                break;
        }

        return false;
    }

    public override void ReorderMarks(ShapePlan plan, ShapeBuffer buffer, int start, int end)
    {
        var info = buffer.Info;
        for (var i = start + 2; i < end; i++)
        {
            var c0 = GlyphProps.GetModifiedCombiningClass(info[i - 2]);
            var c1 = GlyphProps.GetModifiedCombiningClass(info[i - 1]);
            var c2 = GlyphProps.GetModifiedCombiningClass(info[i]);

            // patah or qamats, then sheva or hiriq, then meteg or a below mark.
            if ((c0 == 20 || c0 == 21) && (c1 == 22 || c1 == 23) && (c2 == 25 || c2 == 220))
            {
                buffer.MergeClusters(i - 1, i + 1);
                (info[i - 1], info[i]) = (info[i], info[i - 1]);
                break;
            }
        }
    }
}
