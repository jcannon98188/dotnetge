using System;
using System.Collections.Generic;
using DotNetGE.Text.Fonts;

namespace DotNetGE.Text.Shaping;

/// <summary>A feature the caller asks for: a tag and a value (1 turns it on, 0 turns it off).</summary>
internal readonly record struct UserFeature(uint Tag, uint Value);

/// <summary>One lookup scheduled by the map: which lookup, which glyphs it applies to (by feature mask), and the joiner handling.</summary>
internal readonly record struct LookupMap(int Index, uint Mask, bool AutoZwnj, bool AutoZwj);

/// <summary>
/// The shaping plan for a font, script, language and feature set: the GSUB and GPOS lookups to run, in order, with the
/// feature masks that select the glyphs each lookup applies to. A port of HarfBuzz's <c>hb_ot_map_builder_t</c> for the
/// default (Latin) shaper in horizontal left-to-right text.
/// </summary>
internal sealed class ShapePlan
{
    private const uint GlobalBitMask = 1u << 31;
    private const int GlobalBitShift = 31;

    // Feature flags, as the builder uses them.
    private const int FGlobal = 1;
    private const int FHasFallback = 2;
    private const int FManualZwnj = 4;
    private const int FManualZwj = 8;
    private const int FRandom = 32;

    private const int FGlobalHasFallback = FGlobal | FHasFallback;
    private const int FGlobalManualJoiners = FGlobal | FManualZwnj | FManualZwj;

    private readonly Dictionary<uint, uint> _masks = new();
    private readonly List<LookupMap>[] _lookups = [[], []];
    private readonly List<int>[] _stageEnds = [[], []];

    private ShapePlan(FontFace font)
    {
        Font = font;
    }

    public FontFace Font { get; }

    public uint GlobalMask { get; private set; }

    public uint FracMask { get; private set; }

    public uint NumrMask { get; private set; }

    public uint DnomMask { get; private set; }

    public bool HasFrac { get; private set; }

    public bool ApplyGpos { get; private set; }

    /// <summary>True when the font has no glyph classes, so the shaper synthesizes them from Unicode.</summary>
    public bool FallbackGlyphClasses { get; private set; }

    public int StageCount(int table) => _stageEnds[table].Count;

    public int StageEnd(int table, int stage) => _stageEnds[table][stage];

    public IReadOnlyList<LookupMap> Lookups(int table) => _lookups[table];

    public uint GetMask(uint tag) => _masks.TryGetValue(tag, out var m) ? m : 0;

    private readonly struct FeatureInfo(uint tag, int seq, uint maxValue, int flags, uint defaultValue, int stage0, int stage1)
    {
        public readonly uint Tag = tag;
        public readonly int Seq = seq;
        public readonly uint MaxValue = maxValue;
        public readonly int Flags = flags;
        public readonly uint DefaultValue = defaultValue;
        public readonly int Stage0 = stage0;
        public readonly int Stage1 = stage1;

        public FeatureInfo With(int flags, uint maxValue, uint defaultValue, int stage0, int stage1) =>
            new(Tag, Seq, maxValue, flags, defaultValue, stage0, stage1);
    }

    private sealed class FeatureMap(uint tag, int index0, int index1, int stage0, int stage1, uint mask, bool autoZwnj, bool autoZwj)
    {
        public readonly uint Tag = tag;
        public readonly int[] Index = [index0, index1];
        public readonly int[] Stage = [stage0, stage1];
        public readonly uint Mask = mask;
        public readonly bool AutoZwnj = autoZwnj;
        public readonly bool AutoZwj = autoZwj;
    }

    /// <summary>Builds the plan for horizontal left-to-right text.</summary>
    /// <param name="font">The font.</param>
    /// <param name="scriptTags">The OpenType script tags to try, in order (Latin is <c>latn</c>).</param>
    /// <param name="languageTags">The OpenType language system tags to try, in order (English is <c>ENG </c>).</param>
    /// <param name="user">The features the caller turns on or off.</param>
    public static ShapePlan Create(FontFace font, ReadOnlySpan<uint> scriptTags, ReadOnlySpan<uint> languageTags, ReadOnlySpan<UserFeature> user)
    {
        var plan = new ShapePlan(font);
        plan.Build(scriptTags, languageTags, user);
        return plan;
    }

    private void Build(ReadOnlySpan<uint> scriptTags, ReadOnlySpan<uint> languageTags, ReadOnlySpan<UserFeature> user)
    {
        // Collect the features in the order HarfBuzz's default shaper adds them.
        var infos = new List<FeatureInfo>();
        var currentStage = new int[2];
        void Add(string tag, int flags, uint value)
        {
            infos.Add(new FeatureInfo(Be.Tag(tag), infos.Count + 1, value, flags, (flags & FGlobal) != 0 ? value : 0, currentStage[0], currentStage[1]));
        }

        Add("rvrn", FGlobal, 1);
        currentStage[0]++;
        Add("ltra", FGlobal, 1);
        Add("ltrm", FGlobal, 1);
        Add("frac", 0, 1);
        Add("numr", 0, 1);
        Add("dnom", 0, 1);
        Add("rand", FGlobal | FRandom, 255);
        Add("Harf", FGlobal, 1);
        Add("HARF", FGlobal, 1);
        Add("Buzz", FGlobal, 1);
        Add("BUZZ", FGlobal, 1);
        Add("abvm", FGlobal, 1);
        Add("blwm", FGlobal, 1);
        Add("ccmp", FGlobal, 1);
        Add("locl", FGlobal, 1);
        Add("mark", FGlobalManualJoiners, 1);
        Add("mkmk", FGlobalManualJoiners, 1);
        Add("rlig", FGlobal, 1);
        Add("calt", FGlobal, 1);
        Add("clig", FGlobal, 1);
        Add("curs", FGlobal, 1);
        Add("dist", FGlobal, 1);
        Add("kern", FGlobalHasFallback, 1);
        Add("liga", FGlobal, 1);
        Add("rclt", FGlobal, 1);
        foreach (var f in user)
        {
            infos.Add(new FeatureInfo(f.Tag, infos.Count + 1, f.Value, FGlobal, f.Value, currentStage[0], currentStage[1]));
        }

        currentStage[0]++;
        currentStage[1]++;

        // Per table: choose the script and language system, then the required feature and the feature index map.
        var tables = new[] { Font.Gsub, Font.Gpos };
        var required = new[] { LayoutTable.NoFeature, LayoutTable.NoFeature };
        var requiredTag = new uint[2];
        var featureIndices = new Dictionary<uint, int>[] { new(), new() };
        for (var t = 0; t < 2; t++)
        {
            var table = tables[t];
            if (table is null)
            {
                continue;
            }

            var script = -1;
            foreach (var tag in scriptTags)
            {
                script = table.FindScript(tag);
                if (script >= 0)
                {
                    break;
                }
            }

            if (script < 0)
            {
                script = table.FindScript(Be.Tag("DFLT"));
            }

            if (script < 0)
            {
                script = table.FindScript(Be.Tag("dflt"));
            }

            if (script < 0)
            {
                script = table.FindScript(Be.Tag("latn"));
            }

            if (script < 0)
            {
                continue;
            }

            var langSys = -1;
            foreach (var tag in languageTags)
            {
                langSys = table.FindLangSys(script, tag);
                if (langSys >= 0)
                {
                    break;
                }
            }

            if (langSys < 0)
            {
                langSys = table.FindLangSys(script, Be.Tag("dflt"));
            }

            if (langSys < 0)
            {
                langSys = table.DefaultLangSys(script);
            }

            required[t] = table.RequiredFeature(langSys);
            if (required[t] != LayoutTable.NoFeature)
            {
                requiredTag[t] = table.FeatureTag(required[t]);
            }

            // Earlier entries win, so walk the list backwards.
            for (var i = table.LangSysFeatureCount(langSys) - 1; i >= 0; i--)
            {
                var index = table.LangSysFeature(langSys, i);
                featureIndices[t][table.FeatureTag(index)] = index;
            }
        }

        // Sort by tag then sequence, and merge duplicates.
        infos.Sort(static (a, b) => a.Tag != b.Tag ? a.Tag.CompareTo(b.Tag) : a.Seq.CompareTo(b.Seq));
        var merged = new List<FeatureInfo>();
        foreach (var info in infos)
        {
            if (merged.Count == 0 || merged[^1].Tag != info.Tag)
            {
                merged.Add(info);
                continue;
            }

            var j = merged[^1];
            var flags = j.Flags;
            var max = j.MaxValue;
            var def = j.DefaultValue;
            if ((info.Flags & FGlobal) != 0)
            {
                flags |= FGlobal;
                max = info.MaxValue;
                def = info.DefaultValue;
            }
            else
            {
                flags &= ~FGlobal;
                max = Math.Max(max, info.MaxValue);
            }

            flags |= info.Flags & FHasFallback;
            merged[^1] = j.With(flags, max, def, Math.Min(j.Stage0, info.Stage0), Math.Min(j.Stage1, info.Stage1));
        }

        // Assign mask bits.
        GlobalMask = GlobalBitMask;
        var requiredStage = new int[2];
        var maps = new List<FeatureMap>();
        var nextBit = 4;
        foreach (var info in merged)
        {
            var bitsNeeded = (info.Flags & FGlobal) != 0 && info.MaxValue == 1
                ? 0
                : Math.Min(8, 32 - System.Numerics.BitOperations.LeadingZeroCount(info.MaxValue));
            if (info.MaxValue == 0 || nextBit + bitsNeeded > GlobalBitShift)
            {
                continue;
            }

            var found = false;
            var index = new[] { LayoutTable.NoFeature, LayoutTable.NoFeature };
            for (var t = 0; t < 2; t++)
            {
                if (requiredTag[t] == info.Tag)
                {
                    requiredStage[t] = t == 0 ? info.Stage0 : info.Stage1;
                }

                if (featureIndices[t].TryGetValue(info.Tag, out var fi))
                {
                    index[t] = fi;
                    found = true;
                }
            }

            if (!found && (info.Flags & FHasFallback) == 0)
            {
                continue;
            }

            uint mask;
            int shift;
            if ((info.Flags & FGlobal) != 0 && info.MaxValue == 1)
            {
                shift = GlobalBitShift;
                mask = GlobalBitMask;
            }
            else
            {
                shift = nextBit;
                mask = (uint)((1L << (nextBit + bitsNeeded)) - (1L << nextBit));
                nextBit += bitsNeeded;
                GlobalMask |= (info.DefaultValue << shift) & mask;
            }

            maps.Add(new FeatureMap(info.Tag, index[0], index[1], info.Stage0, info.Stage1, mask, (info.Flags & FManualZwnj) == 0, (info.Flags & FManualZwj) == 0));
            _masks[info.Tag] = mask;
        }

        // Build the per-stage lookup lists.
        for (var t = 0; t < 2; t++)
        {
            var lookups = _lookups[t];
            var table = tables[t];
            var lookupCount = table?.LookupCount ?? 0;
            var lastCount = 0;
            for (var stage = 0; stage < currentStage[t]; stage++)
            {
                if (table is not null && required[t] != LayoutTable.NoFeature && requiredStage[t] == stage)
                {
                    AddLookups(lookups, table, lookupCount, required[t], GlobalBitMask, true, true);
                }

                foreach (var f in maps)
                {
                    if (f.Stage[t] == stage && table is not null)
                    {
                        AddLookups(lookups, table, lookupCount, f.Index[t], f.Mask, f.AutoZwnj, f.AutoZwj);
                    }
                }

                if (lastCount + 1 < lookups.Count)
                {
                    var range = lookups.GetRange(lastCount, lookups.Count - lastCount);
                    range.Sort(static (a, b) => a.Index.CompareTo(b.Index));
                    lookups.RemoveRange(lastCount, lookups.Count - lastCount);
                    foreach (var l in range)
                    {
                        if (lookups.Count > lastCount && lookups[^1].Index == l.Index)
                        {
                            var p = lookups[^1];
                            lookups[^1] = new LookupMap(p.Index, p.Mask | l.Mask, p.AutoZwnj && l.AutoZwnj, p.AutoZwj && l.AutoZwj);
                        }
                        else
                        {
                            lookups.Add(l);
                        }
                    }
                }

                lastCount = lookups.Count;
                _stageEnds[t].Add(lastCount);
            }
        }

        FracMask = GetMask(Be.Tag("frac"));
        NumrMask = GetMask(Be.Tag("numr"));
        DnomMask = GetMask(Be.Tag("dnom"));
        HasFrac = FracMask != 0 || (NumrMask != 0 && DnomMask != 0);
        ApplyGpos = Font.Gpos is not null;
        FallbackGlyphClasses = !Font.Gdef.HasGlyphClasses;
    }

    private static void AddLookups(List<LookupMap> lookups, LayoutTable table, int lookupCount, int feature, uint mask, bool autoZwnj, bool autoZwj)
    {
        if (feature == LayoutTable.NoFeature)
        {
            return;
        }

        var n = table.FeatureLookupCount(feature);
        for (var i = 0; i < n; i++)
        {
            var index = table.FeatureLookup(feature, i);
            if (index >= lookupCount)
            {
                continue;
            }

            lookups.Add(new LookupMap(index, mask, autoZwnj, autoZwj));
        }
    }
}
