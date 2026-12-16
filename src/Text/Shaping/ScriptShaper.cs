using System;
using System.Collections.Generic;
using DotNetGE.Text.Fonts;
using DotNetGE.Text.Unicode;

namespace DotNetGE.Text.Shaping;

/// <summary>How the normalizer treats a script (<c>hb_ot_shape_normalization_mode_t</c>).</summary>
internal enum NormalizationMode
{
    None,
    Decomposed,
    ComposedDiacritics,
    ComposedDiacriticsNoShortCircuit,
    Auto,
}

/// <summary>When a script zeroes the advances of GDEF marks (<c>hb_ot_shape_zero_width_marks_type_t</c>).</summary>
internal enum ZeroWidthMarks
{
    None,
    ByGdefEarly,
    ByGdefLate,
}

/// <summary>The context a shaper's decompose and compose hooks run in.</summary>
internal readonly record struct NormalizeContext(ShapePlan Plan, ShapeBuffer Buffer, FontFace Font);

/// <summary>
/// One script shaper: the set of hooks HarfBuzz's <c>hb_ot_shaper_t</c> offers around the shared OpenType pipeline. A script
/// engine is a subclass, registered in <see cref="ScriptEngines"/>; an engine ships only when its differential gate passes.
/// </summary>
internal abstract class ScriptShaper
{
    /// <summary>The engine's name, as the differential gate and the registry know it.</summary>
    public abstract string Name { get; }

    public virtual NormalizationMode NormalizationPreference => NormalizationMode.Auto;

    public virtual ZeroWidthMarks ZeroWidthMarks => ZeroWidthMarks.ByGdefLate;

    /// <summary>When nonzero, the GPOS script this shaper insists on (<c>gpos_tag</c>); other scripts make the plan skip GPOS.</summary>
    public virtual uint GposTag => 0;

    /// <summary>Whether legacy and fallback kerning and mark positioning apply (<c>fallback_position</c>).</summary>
    public virtual bool FallbackPosition => true;

    /// <summary>True when <see cref="CollectFeatures"/> adds features (the plan is then not "simple").</summary>
    public virtual bool HasCollectFeatures => false;

    public virtual void CollectFeatures(ShapePlan planner)
    {
    }

    public virtual void OverrideFeatures(ShapePlan planner)
    {
    }

    /// <summary>Creates the per-plan data the other hooks use, or null.</summary>
    public virtual object? CreateData(ShapePlan plan) => null;

    public virtual void PreprocessText(ShapePlan plan, ShapeBuffer buffer, FontFace font)
    {
    }

    public virtual void PostprocessGlyphs(ShapePlan plan, ShapeBuffer buffer, FontFace font)
    {
    }

    public virtual void SetupMasks(ShapePlan plan, ShapeBuffer buffer, FontFace font)
    {
    }

    public virtual void ReorderMarks(ShapePlan plan, ShapeBuffer buffer, int start, int end)
    {
    }

    /// <summary>The shaper's override of Unicode decomposition: false means "use the Unicode data".</summary>
    public virtual bool TryDecompose(in NormalizeContext c, uint ab, out uint a, out uint b)
    {
        return UnicodeProperties.Decompose(ab, out a, out b);
    }

    public virtual bool TryCompose(in NormalizeContext c, uint a, uint b, out uint ab)
    {
        return UnicodeProperties.Compose(a, b, out ab);
    }
}

/// <summary>HarfBuzz's default shaper: the shared pipeline with no script-specific hooks. It shapes Latin, Cyrillic, Greek, Han and the other simple scripts.</summary>
internal sealed class DefaultShaper : ScriptShaper
{
    public static readonly DefaultShaper Instance = new();

    private DefaultShaper()
    {
    }

    public override string Name => "default";
}
