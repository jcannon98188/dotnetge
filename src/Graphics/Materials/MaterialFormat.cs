using System;
using System.IO;
using System.Text;

namespace DotNetGE.Graphics;

// The byte format of the baked <c>material</c> Asset kind (ADR 0023). The baker (tools/Content.Build) writes it and the runtime loader reads it, from this one file: Content.Build
// links it into its own assembly as internal types, so it uses nothing newer than netstandard2.0. Little-endian throughout.

/// <summary>How a material's alpha is used.</summary>
internal enum MaterialAlphaKind : byte
{
    /// <summary>The alpha is ignored: the surface is opaque.</summary>
    Opaque = 0,

    /// <summary>A fragment whose alpha is below the cutoff is dropped, and the rest are opaque.</summary>
    Mask = 1,

    /// <summary>The alpha blends the surface over what is behind it.</summary>
    Blend = 2,
}

/// <summary>Which of a material's textures a slot is: the slots are fixed, so the baked bytes need no names.</summary>
internal static class MaterialSlots
{
    /// <summary>The base colour, as sRGB with alpha.</summary>
    public const int BaseColor = 0;

    /// <summary>Roughness in green and metalness in blue, as linear data.</summary>
    public const int MetallicRoughness = 1;

    /// <summary>The tangent-space normal, as linear data.</summary>
    public const int Normal = 2;

    /// <summary>The emitted colour, as sRGB.</summary>
    public const int Emissive = 3;

    /// <summary>Ambient occlusion in the red channel, as linear data (glTF's occlusion texture, often the same image as <see cref="MetallicRoughness"/>).</summary>
    public const int Occlusion = 4;

    /// <summary>How many slots there are.</summary>
    public const int Count = 5;
}

/// <summary>How a texture is read outside the range 0 to 1 along one axis (glTF's sampler <c>wrapS</c> and <c>wrapT</c>).</summary>
internal enum MaterialWrapKind : byte
{
    /// <summary>The picture repeats (glTF 10497, and the default).</summary>
    Repeat = 0,

    /// <summary>The edge texel is held (glTF 33071).</summary>
    ClampToEdge = 1,

    /// <summary>The picture repeats, every other copy mirrored (glTF 33648).</summary>
    MirroredRepeat = 2,
}

/// <summary>The contents of a baked <c>material</c> Asset.</summary>
internal sealed class MaterialData
{
    public MaterialData(
        MaterialAlphaKind alphaMode,
        bool doubleSided,
        float alphaCutoff,
        float[] baseColor,
        float metallic,
        float roughness,
        float[] emissive,
        float normalScale,
        ulong[] textures,
        float occlusionStrength = 1f,
        MaterialWrapKind[]? wraps = null)
    {
        AlphaMode = alphaMode;
        DoubleSided = doubleSided;
        AlphaCutoff = alphaCutoff;
        BaseColor = baseColor;
        Metallic = metallic;
        Roughness = roughness;
        Emissive = emissive;
        NormalScale = normalScale;
        Textures = textures;
        OcclusionStrength = occlusionStrength;
        Wraps = wraps ?? new MaterialWrapKind[MaterialSlots.Count * 2];
    }

    public MaterialAlphaKind AlphaMode { get; }

    public bool DoubleSided { get; }

    public float AlphaCutoff { get; }

    /// <summary>Linear red, green, blue and alpha factors.</summary>
    public float[] BaseColor { get; }

    public float Metallic { get; }

    public float Roughness { get; }

    /// <summary>Linear red, green and blue.</summary>
    public float[] Emissive { get; }

    public float NormalScale { get; }

    /// <summary>The Asset Id of the texture in each of the <see cref="MaterialSlots"/>, or 0 for none.</summary>
    public ulong[] Textures { get; }

    /// <summary>How much the occlusion texture darkens the ambient light: 0 ignores it, 1 applies it fully.</summary>
    public float OcclusionStrength { get; }

    /// <summary>The wrap modes of each slot's texture, the one across (U) and the one down (V) in turn: slot <c>s</c> is at <c>2 * s</c> and <c>2 * s + 1</c>.</summary>
    public MaterialWrapKind[] Wraps { get; }

    /// <summary>How the texture of <paramref name="slot"/> is read across the picture.</summary>
    public MaterialWrapKind WrapU(int slot) => Wraps[slot * 2];

    /// <summary>How the texture of <paramref name="slot"/> is read down the picture.</summary>
    public MaterialWrapKind WrapV(int slot) => Wraps[(slot * 2) + 1];
}

/// <summary>
/// The bytes of a <c>material</c> Asset: <c>DNMT</c>, a u16 version (2), a u8 alpha mode, a u8 flags (bit 0: double sided), the f32 alpha cutoff, the base colour as four f32, the f32 metallic
/// and roughness factors, the emissive colour as three f32, the f32 normal scale, the f32 occlusion strength, the u64 Asset Id of the texture in each of the five slots (0 for none), then for each
/// slot a u8 wrap byte: the <see cref="MaterialWrapKind"/> across in bits 0 to 1 and down in bits 2 to 3. Version 1 had four slots and no occlusion or wrap; content is baked again to read it.
/// </summary>
internal static class MaterialFormat
{
    public const int Version = 2;

    public static byte[] Write(MaterialData material)
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream, new UTF8Encoding(false));
        writer.Write((byte)'D');
        writer.Write((byte)'N');
        writer.Write((byte)'M');
        writer.Write((byte)'T');
        writer.Write((ushort)Version);
        writer.Write((byte)material.AlphaMode);
        writer.Write((byte)(material.DoubleSided ? 1 : 0));
        writer.Write(material.AlphaCutoff);
        foreach (var value in material.BaseColor)
        {
            writer.Write(value);
        }

        writer.Write(material.Metallic);
        writer.Write(material.Roughness);
        foreach (var value in material.Emissive)
        {
            writer.Write(value);
        }

        writer.Write(material.NormalScale);
        writer.Write(material.OcclusionStrength);
        foreach (var texture in material.Textures)
        {
            writer.Write(texture);
        }

        for (var slot = 0; slot < MaterialSlots.Count; slot++)
        {
            writer.Write((byte)((int)material.WrapU(slot) | ((int)material.WrapV(slot) << 2)));
        }

        writer.Flush();
        return stream.ToArray();
    }

    public static MaterialData Read(byte[] bytes)
    {
        try
        {
            using var stream = new MemoryStream(bytes, false);
            using var reader = new BinaryReader(stream, new UTF8Encoding(false));
            if (reader.ReadByte() != 'D' || reader.ReadByte() != 'N' || reader.ReadByte() != 'M' || reader.ReadByte() != 'T')
            {
                throw new InvalidDataException("The bytes are not a baked material: the DNMT header is missing.");
            }

            var version = reader.ReadUInt16();
            if (version != Version)
            {
                throw new InvalidDataException("The material is version " + version + "; this reader reads version " + Version + ".");
            }

            var mode = (MaterialAlphaKind)reader.ReadByte();
            if (mode != MaterialAlphaKind.Opaque && mode != MaterialAlphaKind.Mask && mode != MaterialAlphaKind.Blend)
            {
                throw new InvalidDataException("The material names alpha mode " + (int)mode + ", which is not defined.");
            }

            var doubleSided = (reader.ReadByte() & 1) != 0;
            var cutoff = reader.ReadSingle();
            var baseColor = new[] { reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle() };
            var metallic = reader.ReadSingle();
            var roughness = reader.ReadSingle();
            var emissive = new[] { reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle() };
            var normalScale = reader.ReadSingle();
            var occlusionStrength = reader.ReadSingle();
            var textures = new ulong[MaterialSlots.Count];
            for (var i = 0; i < textures.Length; i++)
            {
                textures[i] = reader.ReadUInt64();
            }

            var wraps = new MaterialWrapKind[MaterialSlots.Count * 2];
            for (var slot = 0; slot < MaterialSlots.Count; slot++)
            {
                var packed = reader.ReadByte();
                var across = packed & 3;
                var down = (packed >> 2) & 3;
                if (across > (int)MaterialWrapKind.MirroredRepeat || down > (int)MaterialWrapKind.MirroredRepeat || (packed >> 4) != 0)
                {
                    throw new InvalidDataException("The material names wrap modes " + packed + " for texture slot " + slot + ", which are not defined.");
                }

                wraps[slot * 2] = (MaterialWrapKind)across;
                wraps[(slot * 2) + 1] = (MaterialWrapKind)down;
            }

            return new MaterialData(mode, doubleSided, cutoff, baseColor, metallic, roughness, emissive, normalScale, textures, occlusionStrength, wraps);
        }
        catch (EndOfStreamException)
        {
            throw new InvalidDataException("The material bytes are cut short.");
        }
    }
}
