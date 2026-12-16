using System;
using System.Collections.Generic;

namespace DotNetGE.Graphics.Assets;

/// <summary>One Variant of a baked Shader (ADR 0009): its name, the Features it needs and its SPIR-V module.</summary>
[UnstableApi]
public sealed class ShaderVariantModule
{
    private readonly byte[] _spirv;

    /// <summary>Creates a Variant. <paramref name="spirv"/> is copied.</summary>
    public ShaderVariantModule(string name, IReadOnlyList<string> features, ReadOnlySpan<byte> spirv)
    {
        ArgumentException.ThrowIfNullOrEmpty(name);
        ArgumentNullException.ThrowIfNull(features);
        Name = name;
        Features = [.. features];
        _spirv = spirv.ToArray();
    }

    /// <summary>The Variant's name, such as <c>Default</c>.</summary>
    public string Name { get; }

    /// <summary>Every Feature the Variant needs, in the Shader's declaration order.</summary>
    public IReadOnlyList<string> Features { get; }

    /// <summary>The SPIR-V module of the Variant.</summary>
    public ReadOnlySpan<byte> Spirv => _spirv;
}

/// <summary>
/// A Shader as the Asset Service loads it (ADR 0009, ADR 0017): the compiled Variants of one Shader source, most capable first. It is an Asset like any other, so a game holds an
/// <see cref="DotNetGE.Assets.AssetRef{T}"/> to it and the dev launcher can replace the instance behind that reference when the source changes.
/// </summary>
[UnstableApi]
public sealed class ShaderAsset
{
    /// <summary>Creates a Shader from its Variants.</summary>
    public ShaderAsset(IReadOnlyList<ShaderVariantModule> variants)
    {
        ArgumentNullException.ThrowIfNull(variants);
        Variants = [.. variants];
    }

    /// <summary>The Variants, most capable first.</summary>
    public IReadOnlyList<ShaderVariantModule> Variants { get; }

    /// <summary>The first Variant whose Features are all in <paramref name="available"/>, or null when none fits.</summary>
    public ShaderVariantModule? Select(IReadOnlySet<string> available)
    {
        ArgumentNullException.ThrowIfNull(available);
        foreach (var variant in Variants)
        {
            var fits = true;
            foreach (var feature in variant.Features)
            {
                if (!available.Contains(feature))
                {
                    fits = false;
                    break;
                }
            }

            if (fits)
            {
                return variant;
            }
        }

        return null;
    }
}
