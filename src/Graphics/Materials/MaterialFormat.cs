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

    /// <summary>How many slots there are.</summary>
    public const int Count = 4;
}

/// <summary>The contents of a baked <c>material</c> Asset.</summary>
internal sealed class MaterialData
{
    public MaterialData(
        MaterialAlphaKind alphaMode, bool doubleSided, float alphaCutoff, float[] baseColor, float metallic, float roughness, float[] emissive, float normalScale, ulong[] textures)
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
}

/// <summary>
/// The bytes of a <c>material</c> Asset: <c>DNMT</c>, a u16 version (1), a u8 alpha mode, a u8 flags (bit 0: double sided), the f32 alpha cutoff, the base colour as four f32, the f32 metallic
/// and roughness factors, the emissive colour as three f32, the f32 normal scale, then the u64 Asset Id of the texture in each of the four slots (0 for none).
/// </summary>
internal static class MaterialFormat
{
    public const int Version = 1;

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
        foreach (var texture in material.Textures)
        {
            writer.Write(texture);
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
            var textures = new ulong[MaterialSlots.Count];
            for (var i = 0; i < textures.Length; i++)
            {
                textures[i] = reader.ReadUInt64();
            }

            return new MaterialData(mode, doubleSided, cutoff, baseColor, metallic, roughness, emissive, normalScale, textures);
        }
        catch (EndOfStreamException)
        {
            throw new InvalidDataException("The material bytes are cut short.");
        }
    }
}
