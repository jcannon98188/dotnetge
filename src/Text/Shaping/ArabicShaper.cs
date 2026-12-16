using DotNetGE.Text.Fonts;
using DotNetGE.Text.Unicode;

namespace DotNetGE.Text.Shaping;

/// <summary>
/// The Arabic shaper (<c>hb-ot-shaper-arabic.cc</c>), which HarfBuzz also uses for Syriac and the other cursive scripts: joining
/// analysis, the positional features (isol, fina, fin2, fin3, medi, med2, init) applied per letter, the staged lookup order and the
/// reordering of modifier combining marks.
/// </summary>
/// <remarks>
/// Not ported, so the engine's gate only covers fonts that carry the positional features themselves: the fallback shaping of
/// fonts that lack them (HarfBuzz's Unicode presentation-form substitution) and the <c>stch</c> stretching of Syriac abbreviation marks.
/// </remarks>
internal sealed class ArabicShaper : ScriptShaper
{
    public static readonly ArabicShaper Instance = new();

    // The shaping actions, in the order of the positional features that HarfBuzz keeps in its mask array.
    private const int Isol = 0;
    private const int Fina = 1;
    private const int Fin2 = 2;
    private const int Fin3 = 3;
    private const int Medi = 4;
    private const int Med2 = 5;
    private const int Init = 6;
    private const int None = 7;
    private const int NumFeatures = 7;

    private const int Transparent = 7;

    private static readonly string[] FeatureTags = ["isol", "fina", "fin2", "fin3", "medi", "med2", "init"];

    /// <summary>One transition of the joining state machine: the action for the previous letter, the action for this one and the next state.</summary>
    private readonly record struct Transition(byte Prev, byte Curr, byte Next);

    // Rows are states, columns are the joining types U, L, R, D, Alaph and Dalath/Rish (hb-ot-shaper-arabic-table.hh).
    private static readonly Transition[][] StateTable =
    [
        // State 0: previous was U, not willing to join.
        [new(None, None, 0), new(None, Isol, 2), new(None, Isol, 1), new(None, Isol, 2), new(None, Isol, 1), new(None, Isol, 6)],

        // State 1: previous was R or ISOL/ALAPH, not willing to join.
        [new(None, None, 0), new(None, Isol, 2), new(None, Isol, 1), new(None, Isol, 2), new(None, Fin2, 5), new(None, Isol, 6)],

        // State 2: previous was D/L in ISOL form, willing to join.
        [new(None, None, 0), new(None, Isol, 2), new(Init, Fina, 1), new(Init, Fina, 3), new(Init, Fina, 4), new(Init, Fina, 6)],

        // State 3: previous was D in FINA form, willing to join.
        [new(None, None, 0), new(None, Isol, 2), new(Medi, Fina, 1), new(Medi, Fina, 3), new(Medi, Fina, 4), new(Medi, Fina, 6)],

        // State 4: previous was FINA ALAPH, not willing to join.
        [new(None, None, 0), new(None, Isol, 2), new(Med2, Isol, 1), new(Med2, Isol, 2), new(Med2, Fin2, 5), new(Med2, Isol, 6)],

        // State 5: previous was FIN2/FIN3 ALAPH, not willing to join.
        [new(None, None, 0), new(None, Isol, 2), new(Isol, Isol, 1), new(Isol, Isol, 2), new(Isol, Fin2, 5), new(Isol, Isol, 6)],

        // State 6: previous was DALATH/RISH, not willing to join.
        [new(None, None, 0), new(None, Isol, 2), new(None, Isol, 1), new(None, Isol, 2), new(None, Fin3, 5), new(None, Isol, 6)],
    ];

    private ArabicShaper()
    {
    }

    /// <summary>The per-plan feature masks, one per shaping action.</summary>
    private sealed class PlanData(uint[] maskArray)
    {
        public readonly uint[] MaskArray = maskArray;
    }

    public override string Name => "arabic";

    public override bool FallbackPosition => false;

    public override bool HasCollectFeatures => true;

    public override void CollectFeatures(ShapePlan plan)
    {
        // Features are applied in the order of the Arabic shaping spec with pauses between most of them. The pause between the
        // positional features and rlig is required; the ones between the positional features themselves are not, as only one of
        // them applies to any letter, but HarfBuzz keeps them and so does the plan.
        plan.EnableFeature("stch");
        plan.AddGsubPause(null);

        // Unicode says a ZWNJ means "do not ligate"; in Arabic script a ZWJ means so too, so the joining and ligating features are manual-joiner.
        plan.EnableFeature("ccmp", FeatureFlags.ManualZwj);
        plan.EnableFeature("locl", FeatureFlags.ManualZwj);
        plan.AddGsubPause(null);

        var arabic = plan.Props.Script == "Arab";
        foreach (var tag in FeatureTags)
        {
            var hasFallback = arabic && !IsSyriacFeature(tag);
            plan.AddFeature(tag, FeatureFlags.ManualZwj | (hasFallback ? FeatureFlags.HasFallback : FeatureFlags.None));
            plan.AddGsubPause(null);
        }

        plan.EnableFeature("rlig", FeatureFlags.ManualZwj | FeatureFlags.HasFallback);
        if (arabic)
        {
            plan.AddGsubPause(null); // HarfBuzz runs its fallback shaping here.
        }

        plan.EnableFeature("calt", FeatureFlags.ManualZwj);

        // No pause when the font has rclt, which then runs in the same stage as calt (harfbuzz issue 1573).
        if (!plan.FontHasFeature("rclt"))
        {
            plan.AddGsubPause(null);
        }

        plan.EnableFeature("liga", FeatureFlags.ManualZwj);
        plan.EnableFeature("clig", FeatureFlags.ManualZwj);
        plan.EnableFeature("mset", FeatureFlags.ManualZwj);
    }

    /// <summary>The Syriac-only positional features (<c>fin2</c>, <c>fin3</c> and <c>med2</c>), which have no fallback.</summary>
    private static bool IsSyriacFeature(string tag) => tag[3] is '2' or '3';

    public override object? CreateData(ShapePlan plan)
    {
        var masks = new uint[NumFeatures + 1];
        for (var i = 0; i < NumFeatures; i++)
        {
            masks[i] = plan.Get1Mask(Be.Tag(FeatureTags[i]));
        }

        return new PlanData(masks);
    }

    public override void SetupMasks(ShapePlan plan, ShapeBuffer buffer, FontFace font)
    {
        var data = (PlanData)plan.Data!;
        Join(buffer);
        for (var i = 0; i < buffer.Len; i++)
        {
            buffer.Info[i].Mask |= data.MaskArray[buffer.Info[i].Aux];
        }
    }

    /// <summary>Assigns every letter its shaping action by running the joining state machine over the buffer (<c>arabic_joining</c>).</summary>
    private static void Join(ShapeBuffer buffer)
    {
        var prev = -1;
        var state = 0;
        for (var i = 0; i < buffer.Len; i++)
        {
            ref var info = ref buffer.Info[i];
            var type = GetJoiningType(info);
            if (type == Transparent)
            {
                info.Aux = None;
                continue;
            }

            var entry = StateTable[state][type];
            if (entry.Prev != None && prev != -1)
            {
                buffer.Info[prev].Aux = entry.Prev;
            }

            info.Aux = entry.Curr;
            prev = i;
            state = entry.Next;
        }
    }

    private static int GetJoiningType(in GlyphInfo info)
    {
        var type = UnicodeProperties.GetJoiningType(info.Codepoint);
        if (type != UnicodeProperties.NoJoiningData)
        {
            return type;
        }

        var category = GlyphProps.GetGeneralCategory(info);
        return category is GeneralCategory.NonSpacingMark or GeneralCategory.EnclosingMark or GeneralCategory.Format ? Transparent : 0;
    }

    private static bool IsModifierCombiningMark(uint u) => u is 0x0654 or 0x0655 or 0x0658 or 0x06DC or 0x06E3 or 0x06E7 or 0x06E8
        or 0x08CA or 0x08CB or 0x08CD or 0x08CE or 0x08CF or 0x08D3 or 0x08F3;

    /// <summary>
    /// Moves the modifier combining marks (hamza above or below, small high marks) in front of the other marks of the same class, so
    /// that they sit next to the base the way the shaping spec wants them (<c>reorder_marks_arabic</c>).
    /// </summary>
    public override void ReorderMarks(ShapePlan plan, ShapeBuffer buffer, int start, int end)
    {
        var info = buffer.Info;
        var i = start;
        for (var cc = 220; cc <= 230; cc += 10)
        {
            while (i < end && GlyphProps.GetModifiedCombiningClass(info[i]) < cc)
            {
                i++;
            }

            if (i == end)
            {
                break;
            }

            if (GlyphProps.GetModifiedCombiningClass(info[i]) > cc)
            {
                continue;
            }

            var j = i;
            while (j < end && GlyphProps.GetModifiedCombiningClass(info[j]) == cc && IsModifierCombiningMark(info[j].Codepoint))
            {
                j++;
            }

            if (i == j)
            {
                continue;
            }

            buffer.MergeClusters(start, j);
            var temp = new GlyphInfo[j - i];
            System.Array.Copy(info, i, temp, 0, j - i);
            System.Array.Copy(info, start, info, start + j - i, i - start);
            System.Array.Copy(temp, 0, info, start, j - i);

            // Renumber the classes so the reordered sequence is still sorted.
            var newStart = start + j - i;
            var newClass = cc == 220 ? 22 : 26;
            while (start < newStart)
            {
                GlyphProps.SetModifiedCombiningClass(ref info[start], newClass);
                start++;
            }

            i = j;
        }
    }
}
