using System;
using System.Collections.Generic;
using DotNetGE.Text.Fonts;

namespace DotNetGE.Text.Shaping;

/// <summary>A feature the caller asks for: a tag and a value (1 turns it on, 0 turns it off).</summary>
internal readonly record struct UserFeature(uint Tag, uint Value);

/// <summary>The flags a feature is added to the map with (<c>hb_ot_map_feature_flags_t</c>).</summary>
[Flags]
internal enum FeatureFlags
{
    None = 0,
    Global = 1,
    HasFallback = 2,
    ManualZwnj = 4,
    ManualZwj = 8,
    GlobalSearch = 16,
    Random = 32,
    PerSyllable = 64,
    ManualJoiners = ManualZwnj | ManualZwj,
    GlobalManualJoiners = Global | ManualJoiners,
    GlobalHasFallback = Global | HasFallback,
}

/// <summary>One lookup scheduled by the map: which lookup, which glyphs it applies to (by feature mask), and the joiner, random and syllable handling.</summary>
internal readonly record struct LookupMap(int Index, uint Mask, bool AutoZwnj, bool AutoZwj, bool Random, bool PerSyllable);

/// <summary>A hook that runs between two stages of a table's lookups (<c>hb_ot_pause_func_t</c>).</summary>
internal delegate void PauseFunc(ShapePlan plan, FontFace font, ShapeBuffer buffer);

/// <summary>
/// The shaping plan for a font, script, language and feature set: the GSUB and GPOS lookups to run, in order, with the
/// feature masks that select the glyphs each lookup applies to. A port of HarfBuzz's <c>hb_ot_shape_planner_t</c> and
/// <c>hb_ot_map_builder_t</c>; the script shaper's hooks add features and pauses through the builder methods before
/// <see cref="Create"/> compiles the plan.
/// </summary>
internal sealed class ShapePlan
{
    private const uint GlobalBitMask = 1u << 31;
    private const int GlobalBitShift = 31;
    private const int MaxBits = 8;
    private static readonly uint DfltScript = Be.Tag("DFLT");

    private readonly record struct FeatureInfo(uint Tag, int Seq, uint MaxValue, FeatureFlags Flags, uint DefaultValue, int Stage0, int Stage1);

    private readonly record struct StageInfo(int Index, PauseFunc? Pause);

    private sealed class FeatureMap(uint tag, int index0, int index1, int stage0, int stage1, uint mask, int shift, FeatureFlags flags)
    {
        public readonly uint Tag = tag;
        public readonly int[] Index = [index0, index1];
        public readonly int[] Stage = [stage0, stage1];
        public readonly uint Mask = mask;
        public readonly int Shift = shift;
        public readonly bool AutoZwnj = (flags & FeatureFlags.ManualZwnj) == 0;
        public readonly bool AutoZwj = (flags & FeatureFlags.ManualZwj) == 0;
        public readonly bool Random = (flags & FeatureFlags.Random) != 0;
        public readonly bool PerSyllable = (flags & FeatureFlags.PerSyllable) != 0;
    }

    private readonly List<FeatureInfo> _infos = [];
    private readonly int[] _currentStage = new int[2];
    private readonly List<StageInfo>[] _stages = [[], []];
    private readonly Dictionary<uint, FeatureMap> _featureMaps = new();
    private readonly List<LookupMap>[] _lookups = [[], []];
    private readonly List<int>[] _stageEnds = [[], []];
    private readonly List<PauseFunc?>[] _stagePauses = [[], []];
    private readonly int[] _scriptIndex = [-1, -1];
    private readonly int[] _languageIndex = [-1, -1];

    private ShapePlan(FontFace font, ShapeProperties props)
    {
        Font = font;
        Props = props;
    }

    public FontFace Font { get; }

    public ShapeProperties Props { get; }

    /// <summary>The script shaper that serves the plan's script.</summary>
    public ScriptShaper Shaper { get; private set; } = DefaultShaper.Instance;

    /// <summary>The per-plan data the shaper's <see cref="ScriptShaper.CreateData"/> made.</summary>
    public object? Data { get; private set; }

    /// <summary>The script tag chosen in GSUB (index 0) and GPOS (index 1): the matched tag, <c>DFLT</c>, <c>dflt</c>, <c>latn</c>, or 0 when the table has none.</summary>
    public uint[] ChosenScript { get; } = new uint[2];

    /// <summary>True when the run is right to left.</summary>
    public bool Backward => Props.Rtl;

    public uint GlobalMask { get; private set; }

    public uint FracMask { get; private set; }

    public uint NumrMask { get; private set; }

    public uint DnomMask { get; private set; }

    public uint RtlmMask { get; private set; }

    public bool HasFrac { get; private set; }

    public bool ApplyGpos { get; private set; }

    /// <summary>True when the font has a legacy <c>kern</c> table and positioning falls to it (not supported: such a plan throws when used).</summary>
    public bool ApplyKern { get; private set; }

    /// <summary>True when the plan has a <c>mark</c> feature in GPOS (selects the normalization mode and Hebrew's presentation-form fallbacks).</summary>
    public bool HasGposMark { get; private set; }

    /// <summary>True when mark advances are zeroed by the shaper.</summary>
    public bool ZeroMarks { get; private set; }

    /// <summary>True when zeroing a mark's advance also moves the mark by it (no GPOS to position it).</summary>
    public bool AdjustMarkPositioningWhenZeroing { get; private set; }

    /// <summary>True when the font has no glyph classes, so the shaper synthesizes them from Unicode.</summary>
    public bool FallbackGlyphClasses { get; private set; }

    public int StageCount(int table) => _stageEnds[table].Count;

    public int StageEnd(int table, int stage) => _stageEnds[table][stage];

    /// <summary>The pause hook at the end of a stage, or null.</summary>
    public PauseFunc? StagePause(int table, int stage) => _stagePauses[table][stage];

    public IReadOnlyList<LookupMap> Lookups(int table) => _lookups[table];

    public uint GetMask(uint tag) => _featureMaps.TryGetValue(tag, out var m) ? m.Mask : 0;

    /// <summary>The mask of a feature and its shift (<c>hb_ot_map_t::get_mask</c>).</summary>
    public uint GetMask(uint tag, out int shift)
    {
        if (_featureMaps.TryGetValue(tag, out var m))
        {
            shift = m.Shift;
            return m.Mask;
        }

        shift = 0;
        return 0;
    }

    /// <summary>The mask of a one-bit feature (<c>get_1_mask</c>): the feature's bit, shifted into place.</summary>
    public uint Get1Mask(uint tag) => _featureMaps.TryGetValue(tag, out var m) ? (1u << m.Shift) & m.Mask : 0;

    /// <summary>Whether the feature exists in the map for the given table (0 GSUB, 1 GPOS) in the font.</summary>
    public bool HasFeature(int table, uint tag) => _featureMaps.TryGetValue(tag, out var m) && m.Index[table] != LayoutTable.NoFeature;

    /// <summary>
    /// Whether the font lists the feature for the run's script and language in GSUB or GPOS, usable while the plan is being collected
    /// (<c>hb_ot_map_builder_t::has_feature</c>).
    /// </summary>
    public bool FontHasFeature(string tag)
    {
        var wanted = Be.Tag(tag);
        for (var t = 0; t < 2; t++)
        {
            var table = Table(t);
            var langSys = _languageIndex[t];
            if (table is null || _scriptIndex[t] < 0 || langSys < 0)
            {
                continue;
            }

            for (var i = 0; i < table.LangSysFeatureCount(langSys); i++)
            {
                if (table.FeatureTag(table.LangSysFeature(langSys, i)) == wanted)
                {
                    return true;
                }
            }
        }

        return false;
    }

    // The builder, used by the shaper hooks while the plan is being collected.

    /// <summary>Adds a feature to the map at the current stage (<c>add_feature</c>).</summary>
    public void AddFeature(uint tag, FeatureFlags flags = FeatureFlags.None, uint value = 1)
    {
        if (tag == 0)
        {
            return;
        }

        _infos.Add(new FeatureInfo(tag, _infos.Count + 1, value, flags, (flags & FeatureFlags.Global) != 0 ? value : 0, _currentStage[0], _currentStage[1]));
    }

    /// <summary>Adds a feature that is on for the whole run (<c>enable_feature</c>).</summary>
    public void EnableFeature(uint tag, FeatureFlags flags = FeatureFlags.None, uint value = 1) =>
        AddFeature(tag, flags | FeatureFlags.Global, value);

    public void EnableFeature(string tag, FeatureFlags flags = FeatureFlags.None, uint value = 1) =>
        EnableFeature(Be.Tag(tag), flags, value);

    public void AddFeature(string tag, FeatureFlags flags = FeatureFlags.None, uint value = 1) =>
        AddFeature(Be.Tag(tag), flags, value);

    /// <summary>Ends the current GSUB stage with an optional hook (<c>add_gsub_pause</c>).</summary>
    public void AddGsubPause(PauseFunc? pause) => AddPause(0, pause);

    /// <summary>Ends the current GPOS stage with an optional hook (<c>add_gpos_pause</c>).</summary>
    public void AddGposPause(PauseFunc? pause) => AddPause(1, pause);

    private void AddPause(int table, PauseFunc? pause)
    {
        _stages[table].Add(new StageInfo(_currentStage[table], pause));
        _currentStage[table]++;
    }

    /// <summary>Builds the plan for a font and a run's properties.</summary>
    /// <param name="font">The font.</param>
    /// <param name="props">The script, direction and language of the run.</param>
    /// <param name="user">The features the caller turns on or off.</param>
    /// <exception cref="NotSupportedException">The font needs a shaping path the engines do not implement.</exception>
    public static ShapePlan Create(FontFace font, ShapeProperties props, ReadOnlySpan<UserFeature> user)
    {
        var plan = new ShapePlan(font, props);
        plan.SelectScripts();
        plan.Shaper = ScriptEngines.Categorize(props.Script, props.Rtl, plan.ChosenScript[0]);
        plan.CollectFeatures(user);
        plan.Compile();
        plan.Data = plan.Shaper.CreateData(plan);
        return plan;
    }

    private LayoutTable? Table(int t) => t == 0 ? Font.Gsub : Font.Gpos;

    private void SelectScripts()
    {
        for (var t = 0; t < 2; t++)
        {
            var table = Table(t);
            if (table is null)
            {
                continue;
            }

            var script = -1;
            uint chosen = 0;
            foreach (var tag in Props.ScriptTags)
            {
                script = table.FindScript(tag);
                if (script >= 0)
                {
                    chosen = tag;
                    break;
                }
            }

            if (script < 0)
            {
                foreach (var tag in new[] { DfltScript, Be.Tag("dflt"), Be.Tag("latn") })
                {
                    script = table.FindScript(tag);
                    if (script >= 0)
                    {
                        chosen = tag;
                        break;
                    }
                }
            }

            ChosenScript[t] = chosen;
            _scriptIndex[t] = script;
            if (script < 0)
            {
                continue;
            }

            var langSys = -1;
            foreach (var tag in Props.LanguageTags)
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

            _languageIndex[t] = langSys;
        }
    }

    /// <summary>Adds the features in the order of <c>hb_ot_shape_collect_features</c>.</summary>
    private void CollectFeatures(ReadOnlySpan<UserFeature> user)
    {
        EnableFeature("rvrn");
        AddGsubPause(null);

        if (Props.Rtl)
        {
            EnableFeature("rtla", FeatureFlags.ManualZwj);
            AddFeature("rtlm", FeatureFlags.HasFallback);
        }
        else
        {
            EnableFeature("ltra");
            EnableFeature("ltrm");
        }

        // Automatic fractions.
        AddFeature("frac");
        AddFeature("numr");
        AddFeature("dnom");

        // Random.
        EnableFeature("rand", FeatureFlags.Random, 255);

        EnableFeature("Harf");
        EnableFeature("HARF");

        Shaper.CollectFeatures(this);

        EnableFeature("Buzz");
        EnableFeature("BUZZ");

        EnableFeature("abvm");
        EnableFeature("blwm");
        EnableFeature("ccmp");
        EnableFeature("locl");
        AddFeature("mark", FeatureFlags.GlobalManualJoiners);
        AddFeature("mkmk", FeatureFlags.GlobalManualJoiners);
        EnableFeature("rlig");

        EnableFeature("calt");
        EnableFeature("clig");
        EnableFeature("curs");
        EnableFeature("dist");
        AddFeature("kern", FeatureFlags.GlobalHasFallback);
        EnableFeature("liga");
        EnableFeature("rclt");

        Shaper.OverrideFeatures(this);

        foreach (var f in user)
        {
            AddFeature(f.Tag, FeatureFlags.Global, f.Value);
        }

        // The last stage of each table has no pause.
        _currentStage[0]++;
        _currentStage[1]++;
    }

    private void Compile()
    {
        var required = new[] { LayoutTable.NoFeature, LayoutTable.NoFeature };
        var requiredTag = new uint[2];
        var requiredStage = new int[2];
        var featureIndices = new Dictionary<uint, int>[] { new(), new() };
        for (var t = 0; t < 2; t++)
        {
            var table = Table(t);
            if (table is null || _scriptIndex[t] < 0)
            {
                continue;
            }

            var langSys = _languageIndex[t];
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
        _infos.Sort(static (a, b) => a.Tag != b.Tag ? a.Tag.CompareTo(b.Tag) : a.Seq.CompareTo(b.Seq));
        var merged = new List<FeatureInfo>();
        foreach (var info in _infos)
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
            if ((info.Flags & FeatureFlags.Global) != 0)
            {
                flags |= FeatureFlags.Global;
                max = info.MaxValue;
                def = info.DefaultValue;
            }
            else
            {
                flags &= ~FeatureFlags.Global;
                max = Math.Max(max, info.MaxValue);
            }

            flags |= info.Flags & FeatureFlags.HasFallback;
            merged[^1] = j with
            {
                Flags = flags,
                MaxValue = max,
                DefaultValue = def,
                Stage0 = Math.Min(j.Stage0, info.Stage0),
                Stage1 = Math.Min(j.Stage1, info.Stage1),
            };
        }

        // Assign mask bits.
        GlobalMask = GlobalBitMask;
        var maps = new List<FeatureMap>();
        var nextBit = 4;
        foreach (var info in merged)
        {
            var bitsNeeded = (info.Flags & FeatureFlags.Global) != 0 && info.MaxValue == 1
                ? 0
                : Math.Min(MaxBits, 32 - System.Numerics.BitOperations.LeadingZeroCount(info.MaxValue));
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

            if (!found && (info.Flags & FeatureFlags.HasFallback) == 0)
            {
                continue;
            }

            uint mask;
            int shift;
            if ((info.Flags & FeatureFlags.Global) != 0 && info.MaxValue == 1)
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

            var map = new FeatureMap(info.Tag, index[0], index[1], info.Stage0, info.Stage1, mask, shift, info.Flags);
            maps.Add(map);
            _featureMaps[info.Tag] = map;
        }

        // Build the per-stage lookup lists.
        for (var t = 0; t < 2; t++)
        {
            var lookups = _lookups[t];
            var table = Table(t);
            var lookupCount = table?.LookupCount ?? 0;
            var lastCount = 0;
            var stageIndex = 0;
            for (var stage = 0; stage < _currentStage[t]; stage++)
            {
                if (table is not null && required[t] != LayoutTable.NoFeature && requiredStage[t] == stage)
                {
                    AddLookups(lookups, table, lookupCount, required[t], GlobalBitMask, true, true, false, false);
                }

                foreach (var f in maps)
                {
                    if (f.Stage[t] == stage && table is not null)
                    {
                        AddLookups(lookups, table, lookupCount, f.Index[t], f.Mask, f.AutoZwnj, f.AutoZwj, f.Random, f.PerSyllable);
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
                            lookups[^1] = p with { Mask = p.Mask | l.Mask, AutoZwnj = p.AutoZwnj && l.AutoZwnj, AutoZwj = p.AutoZwj && l.AutoZwj };
                        }
                        else
                        {
                            lookups.Add(l);
                        }
                    }
                }

                lastCount = lookups.Count;
                _stageEnds[t].Add(lastCount);
                if (stageIndex < _stages[t].Count && _stages[t][stageIndex].Index == stage)
                {
                    _stagePauses[t].Add(_stages[t][stageIndex].Pause);
                    stageIndex++;
                }
                else
                {
                    _stagePauses[t].Add(null);
                }
            }
        }

        FracMask = GetMask(Be.Tag("frac"));
        NumrMask = GetMask(Be.Tag("numr"));
        DnomMask = GetMask(Be.Tag("dnom"));
        RtlmMask = GetMask(Be.Tag("rtlm"));
        HasFrac = FracMask != 0 || (NumrMask != 0 && DnomMask != 0);
        HasGposMark = Get1Mask(Be.Tag("mark")) != 0;
        FallbackGlyphClasses = !Font.Gdef.HasGlyphClasses;

        // Who positions: GPOS, unless the shaper insists on a GPOS script the font lacks; otherwise the legacy kern table.
        var disableGpos = Shaper.GposTag != 0 && Shaper.GposTag != ChosenScript[1];
        ApplyGpos = Font.Gpos is not null && !disableGpos;
        ApplyKern = !ApplyGpos && Font.HasLegacyKern;
        ZeroMarks = Shaper.ZeroWidthMarks != ZeroWidthMarks.None && !ApplyKern;
        AdjustMarkPositioningWhenZeroing = !ApplyGpos && !ApplyKern;
    }

    private static void AddLookups(List<LookupMap> lookups, LayoutTable table, int lookupCount, int feature, uint mask, bool autoZwnj, bool autoZwj, bool random, bool perSyllable)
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

            lookups.Add(new LookupMap(index, mask, autoZwnj, autoZwj, random, perSyllable));
        }
    }
}
