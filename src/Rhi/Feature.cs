using System;
using System.Collections.Generic;

namespace DotNetGE.Rhi;

/// <summary>
/// A capability above the Baseline a Renderer, Shader or Game can require or ask for (ADR 0022). The enum is closed and append-only: a value is
/// never removed, renamed or reordered, because it is a stable id in generated code. A Feature that exists in WebGPU keeps WebGPU's name
/// (kebab-case in the Boot Manifest and in diagnostics, see <see cref="FeatureNames"/>); the engine adds only features WebGPU lacks.
/// </summary>
public enum Feature
{
    /// <summary><c>depth-clip-control</c>.</summary>
    DepthClipControl = 0,

    /// <summary><c>depth32float-stencil8</c>.</summary>
    Depth32FloatStencil8 = 1,

    /// <summary><c>texture-compression-bc</c>: the BC block-compressed texture formats.</summary>
    TextureCompressionBc = 2,

    /// <summary><c>timestamp-query</c>.</summary>
    TimestampQuery = 3,

    /// <summary><c>indirect-first-instance</c>.</summary>
    IndirectFirstInstance = 4,

    /// <summary><c>float32-filterable</c>.</summary>
    Float32Filterable = 5,

    /// <summary><c>float32-blendable</c>.</summary>
    Float32Blendable = 6,

    /// <summary><c>rg11b10ufloat-renderable</c>.</summary>
    Rg11B10UfloatRenderable = 7,

    /// <summary><c>clip-distances</c>: a shader Feature.</summary>
    ClipDistances = 8,

    /// <summary><c>dual-source-blending</c>: a shader Feature.</summary>
    DualSourceBlending = 9,

    /// <summary><c>persistent-mapped-staging</c>: the one engine-native Feature in V1 (ADR 0008).</summary>
    PersistentMappedStaging = 10,

    /// <summary><c>texture-compression-astc</c>: reserved by ADR 0033. No V1 Backend advertises it; it exists so a Launcher for a platform that bakes ASTC (ADR 0023) can require it.</summary>
    TextureCompressionAstc = 11,

    /// <summary><c>texture-compression-etc2</c>: reserved by ADR 0033, like <see cref="TextureCompressionAstc"/>.</summary>
    TextureCompressionEtc2 = 12,
}

/// <summary>The names of <see cref="Feature"/>s as they appear in the Boot Manifest, in diagnostics and in a Shader's <c>#require</c>.</summary>
public static class FeatureNames
{
    /// <summary>The kebab-case name of <paramref name="feature"/>.</summary>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="feature"/> is not a value of the enum.</exception>
    public static string ToName(this Feature feature) => feature switch
    {
        Feature.DepthClipControl => "depth-clip-control",
        Feature.Depth32FloatStencil8 => "depth32float-stencil8",
        Feature.TextureCompressionBc => "texture-compression-bc",
        Feature.TimestampQuery => "timestamp-query",
        Feature.IndirectFirstInstance => "indirect-first-instance",
        Feature.Float32Filterable => "float32-filterable",
        Feature.Float32Blendable => "float32-blendable",
        Feature.Rg11B10UfloatRenderable => "rg11b10ufloat-renderable",
        Feature.ClipDistances => "clip-distances",
        Feature.DualSourceBlending => "dual-source-blending",
        Feature.PersistentMappedStaging => "persistent-mapped-staging",
        Feature.TextureCompressionAstc => "texture-compression-astc",
        Feature.TextureCompressionEtc2 => "texture-compression-etc2",
        _ => throw new ArgumentOutOfRangeException(nameof(feature), feature, "Not a Feature."),
    };

    /// <summary>Looks a Feature up by its kebab-case name.</summary>
    public static bool TryParse(string name, out Feature feature)
    {
        foreach (var candidate in All)
        {
            if (string.Equals(candidate.ToName(), name, StringComparison.Ordinal))
            {
                feature = candidate;
                return true;
            }
        }

        feature = default;
        return false;
    }

    /// <summary>The eleven Features of ADR 0022's V1 list, in declaration order: every Feature except the ones reserved for mobile (ASTC and ETC2).</summary>
    public static IReadOnlyList<Feature> V1 { get; } =
    [
        Feature.DepthClipControl, Feature.Depth32FloatStencil8, Feature.TextureCompressionBc, Feature.TimestampQuery, Feature.IndirectFirstInstance,
        Feature.Float32Filterable, Feature.Float32Blendable, Feature.Rg11B10UfloatRenderable, Feature.ClipDistances, Feature.DualSourceBlending,
        Feature.PersistentMappedStaging,
    ];

    /// <summary>Every Feature, in declaration order.</summary>
    public static IReadOnlyList<Feature> All { get; } =
    [
        Feature.DepthClipControl, Feature.Depth32FloatStencil8, Feature.TextureCompressionBc, Feature.TimestampQuery, Feature.IndirectFirstInstance,
        Feature.Float32Filterable, Feature.Float32Blendable, Feature.Rg11B10UfloatRenderable, Feature.ClipDistances, Feature.DualSourceBlending,
        Feature.PersistentMappedStaging, Feature.TextureCompressionAstc, Feature.TextureCompressionEtc2,
    ];
}
