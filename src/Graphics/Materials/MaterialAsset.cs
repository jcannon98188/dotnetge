using System.IO;
using System.Numerics;
using DotNetGE.Assets;
using DotNetGE.Rhi;

namespace DotNetGE.Graphics;

/// <summary>How a material's alpha is used (glTF's <c>alphaMode</c>).</summary>
[UnstableApi]
public enum MaterialAlphaMode : byte
{
    /// <summary>The alpha is ignored: the surface is opaque.</summary>
    Opaque = 0,

    /// <summary>A fragment whose alpha is below <see cref="MaterialAsset.AlphaCutoff"/> is dropped, and the rest are opaque.</summary>
    Mask = 1,

    /// <summary>The alpha blends the surface over what is behind it.</summary>
    Blend = 2,
}

/// <summary>How a material reads one of its textures outside the range 0 to 1: the address mode across (<see cref="U"/>) and down (<see cref="V"/>) the picture (glTF's sampler <c>wrapS</c> and <c>wrapT</c>).</summary>
/// <param name="U">The address mode across the picture.</param>
/// <param name="V">The address mode down the picture.</param>
[UnstableApi]
public readonly record struct TextureWrap(AddressMode U, AddressMode V)
{
    /// <summary>The picture repeats both ways: glTF's default.</summary>
    public static TextureWrap Repeat => new(AddressMode.Repeat, AddressMode.Repeat);
}

/// <summary>
/// A material as an Asset (ADR 0023): the metallic-roughness PBR surface of glTF 2.0. The colour factors are linear; each texture, when there is one, is multiplied by its factor (the normal map
/// is scaled by <see cref="NormalScale"/>, and the occlusion texture's red channel darkens the ambient light by <see cref="OcclusionStrength"/>). Each texture is read with the wrap modes of the
/// glTF sampler it was named with, so the sampler belongs to the material and not to the texture (ADR 0036). The textures stay loaded as long as the material is.
/// </summary>
[UnstableApi]
public sealed class MaterialAsset
{
    /// <summary>The material a mesh uses where its model names none: white, fully metallic and fully rough, as glTF defines it.</summary>
    public static readonly MaterialAsset Default = new(MaterialAlphaMode.Opaque, false, 0.5f, Vector4.One, 1f, 1f, Vector3.Zero, 1f, null, null, null, null);

    internal MaterialAsset(
        MaterialAlphaMode alphaMode,
        bool doubleSided,
        float alphaCutoff,
        Vector4 baseColor,
        float metallic,
        float roughness,
        Vector3 emissive,
        float normalScale,
        TextureAsset? baseColorTexture,
        TextureAsset? metallicRoughnessTexture,
        TextureAsset? normalTexture,
        TextureAsset? emissiveTexture,
        TextureAsset? occlusionTexture = null,
        float occlusionStrength = 1f,
        TextureWrap[]? wraps = null)
    {
        AlphaMode = alphaMode;
        DoubleSided = doubleSided;
        AlphaCutoff = alphaCutoff;
        BaseColor = baseColor;
        Metallic = metallic;
        Roughness = roughness;
        Emissive = emissive;
        NormalScale = normalScale;
        BaseColorTexture = baseColorTexture;
        MetallicRoughnessTexture = metallicRoughnessTexture;
        NormalTexture = normalTexture;
        EmissiveTexture = emissiveTexture;
        OcclusionTexture = occlusionTexture;
        OcclusionStrength = occlusionStrength;
        _wraps = wraps ?? new[] { TextureWrap.Repeat, TextureWrap.Repeat, TextureWrap.Repeat, TextureWrap.Repeat, TextureWrap.Repeat };
    }

    private readonly TextureWrap[] _wraps;

    /// <summary>How the alpha is used.</summary>
    public MaterialAlphaMode AlphaMode { get; }

    /// <summary>True when both faces of a triangle are drawn and lit; false when only the face whose vertices run counter-clockwise is.</summary>
    public bool DoubleSided { get; }

    /// <summary>For <see cref="MaterialAlphaMode.Mask"/>: the alpha below which a fragment is dropped.</summary>
    public float AlphaCutoff { get; }

    /// <summary>The linear colour and alpha multiplied into the base colour texture.</summary>
    public Vector4 BaseColor { get; }

    /// <summary>How metallic the surface is, 0 to 1, multiplied into the metallic-roughness texture's blue channel.</summary>
    public float Metallic { get; }

    /// <summary>How rough the surface is, 0 to 1, multiplied into the metallic-roughness texture's green channel.</summary>
    public float Roughness { get; }

    /// <summary>The linear colour the surface gives off, multiplied into the emissive texture.</summary>
    public Vector3 Emissive { get; }

    /// <summary>How strongly the normal texture bends the surface normal: its X and Y are scaled by it.</summary>
    public float NormalScale { get; }

    /// <summary>The base colour texture (sRGB), or <c>null</c>.</summary>
    public TextureAsset? BaseColorTexture { get; }

    /// <summary>The texture with roughness in green and metalness in blue (linear), or <c>null</c>.</summary>
    public TextureAsset? MetallicRoughnessTexture { get; }

    /// <summary>The tangent-space normal texture (linear), or <c>null</c>.</summary>
    public TextureAsset? NormalTexture { get; }

    /// <summary>The emissive texture (sRGB), or <c>null</c>.</summary>
    public TextureAsset? EmissiveTexture { get; }

    /// <summary>The ambient occlusion texture (linear, red channel), or <c>null</c>.</summary>
    public TextureAsset? OcclusionTexture { get; }

    /// <summary>How much the occlusion texture darkens the ambient light: 0 ignores it, 1 applies it fully.</summary>
    public float OcclusionStrength { get; }

    /// <summary>How the base colour texture is read outside the range 0 to 1.</summary>
    public TextureWrap BaseColorWrap => _wraps[0];

    /// <summary>How the metallic-roughness texture is read outside the range 0 to 1.</summary>
    public TextureWrap MetallicRoughnessWrap => _wraps[1];

    /// <summary>How the normal texture is read outside the range 0 to 1.</summary>
    public TextureWrap NormalWrap => _wraps[2];

    /// <summary>How the emissive texture is read outside the range 0 to 1.</summary>
    public TextureWrap EmissiveWrap => _wraps[3];

    /// <summary>How the occlusion texture is read outside the range 0 to 1.</summary>
    public TextureWrap OcclusionWrap => _wraps[4];
}

/// <summary>Loads the <c>material</c> Asset kind (ADR 0023): the factors, and the textures it names as dependencies.</summary>
[UnstableApi]
public sealed class MaterialLoader : AssetLoader<MaterialAsset>
{
    /// <inheritdoc />
    public override string Kind => "material";

    /// <inheritdoc />
    public override MaterialAsset Decode(AssetDecodeContext context)
    {
        var data = MaterialFormat.Read(context.Data.ToArray());
        TextureAsset? Texture(int slot) => data.Textures[slot] == 0 ? null : GetTexture(context, data.Textures[slot]);
        var wraps = new TextureWrap[MaterialSlots.Count];
        for (var slot = 0; slot < wraps.Length; slot++)
        {
            wraps[slot] = new TextureWrap(Address(data.WrapU(slot)), Address(data.WrapV(slot)));
        }

        return new MaterialAsset(
            (MaterialAlphaMode)data.AlphaMode,
            data.DoubleSided,
            data.AlphaCutoff,
            new Vector4(data.BaseColor[0], data.BaseColor[1], data.BaseColor[2], data.BaseColor[3]),
            data.Metallic,
            data.Roughness,
            new Vector3(data.Emissive[0], data.Emissive[1], data.Emissive[2]),
            data.NormalScale,
            Texture(MaterialSlots.BaseColor),
            Texture(MaterialSlots.MetallicRoughness),
            Texture(MaterialSlots.Normal),
            Texture(MaterialSlots.Emissive),
            Texture(MaterialSlots.Occlusion),
            data.OcclusionStrength,
            wraps);
    }

    private static AddressMode Address(MaterialWrapKind wrap) => wrap switch
    {
        MaterialWrapKind.ClampToEdge => AddressMode.ClampToEdge,
        MaterialWrapKind.MirroredRepeat => AddressMode.MirrorRepeat,
        _ => AddressMode.Repeat,
    };

    private static TextureAsset GetTexture(AssetDecodeContext context, ulong id)
    {
        var texture = new AssetId(id);
        foreach (var dependency in context.Dependencies)
        {
            if (dependency == texture)
            {
                return context.GetDependency<TextureAsset>(texture);
            }
        }

        throw new InvalidDataException($"The material uses the texture {texture}, which it does not list as a dependency.");
    }
}
