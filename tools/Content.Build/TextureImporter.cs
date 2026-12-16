using System;
using System.Collections.Generic;

namespace DotNetGE.Content.Build;

/// <summary>What a texture is for, which picks its block format under <see cref="TextureCompression.BC"/>.</summary>
public enum TextureUsage
{
    /// <summary>Colour with or without alpha: BC7, sRGB by default.</summary>
    Color = 0,

    /// <summary>A tangent-space normal map in the red and green channels: BC5, linear.</summary>
    Normal = 1,

    /// <summary>One channel (the red channel of the source) such as a mask or a height map: BC4, linear.</summary>
    SingleChannel = 2,

    /// <summary>
    /// High-dynamic-range colour: BC6H, linear. The PNG source is 8-bit, so its values are read as linear light in [0, 1]; true HDR sources arrive with their
    /// own importers.
    /// </summary>
    Hdr = 3,
}

/// <summary>How one texture is imported. A project supplies it per Asset (the Content Importers read it from the texture's <c>.import</c> file).</summary>
public sealed class TextureImportSettings
{
    /// <summary>What the texture is for. <see cref="TextureUsage.Color"/> by default.</summary>
    public TextureUsage Usage { get; set; } = TextureUsage.Color;

    /// <summary>Whether to bake the mip chain below the top level. True by default.</summary>
    public bool GenerateMips { get; set; } = true;

    /// <summary>Whether the colour channels are sRGB-encoded; null (the default) means they are for <see cref="TextureUsage.Color"/> and are not otherwise.</summary>
    public bool? Srgb { get; set; }
}

/// <summary>
/// The importer of <c>texture</c> Assets (ADR 0023): reads a PNG, builds the mip chain and writes a <see cref="BakedTexture"/> in the one block format the
/// Target Profile's <see cref="TextureCompression"/> names. There is never a second format for the same Asset (no dual bake). Under
/// <see cref="TextureCompression.BC"/> the texture's <see cref="TextureUsage"/> picks BC7, BC5, BC4 or BC6H; under <see cref="TextureCompression.None"/> the
/// levels stay RGBA8. ASTC and ETC2 have no encoder, and the bake refuses a profile that selects them before any importer runs.
/// </summary>
public sealed class TextureImporter : IAssetImporter
{
    private readonly Func<ImportContext, TextureImportSettings>? _settings;

    /// <summary>Creates the importer. <paramref name="settings"/> gives each texture's import settings; without it every texture is a mipmapped colour texture.</summary>
    public TextureImporter(Func<ImportContext, TextureImportSettings>? settings = null)
    {
        _settings = settings;
    }

    /// <inheritdoc />
    public string Kind => "texture";

    /// <inheritdoc />
    /// <remarks>Raise this whenever the encoders or the baked texture layout change in a way that changes bytes, so every pack is rebuilt.</remarks>
    public int Version => 1;

    /// <inheritdoc />
    public byte[] Import(ImportContext context)
    {
        if (context is null)
        {
            throw new ArgumentNullException(nameof(context));
        }

        var settings = _settings?.Invoke(context) ?? new TextureImportSettings();
        return Bake(PngDecoder.Decode(context.Source), settings, context.TextureCompression);
    }

    /// <summary>Bakes <paramref name="image"/> into the bytes of a <see cref="BakedTexture"/>. The atlas importer bakes its pages through this too, so a page is a texture like any other.</summary>
    internal static byte[] Bake(RgbaImage image, TextureImportSettings settings, TextureCompression compression)
    {
        var levels = settings.GenerateMips ? MipChain.Generate(image) : new[] { image };
        var srgb = settings.Srgb ?? (settings.Usage == TextureUsage.Color);

        BakedTextureFormat format;
        var mips = new List<byte[]>();
        if (compression.Equals(TextureCompression.None))
        {
            format = BakedTextureFormat.Rgba8;
            foreach (var level in levels)
            {
                mips.Add(level.Pixels);
            }
        }
        else if (compression.Equals(TextureCompression.BC))
        {
            format = FormatOf(settings.Usage);
            foreach (var level in levels)
            {
                mips.Add(EncodeLevel(format, level));
            }
        }
        else
        {
            throw new InvalidOperationException("TextureCompression " + compression.Name + " has no texture encoder.");
        }

        return new BakedTexture(format, srgb, image.Width, image.Height, mips).ToBytes();
    }

    private static BakedTextureFormat FormatOf(TextureUsage usage)
    {
        switch (usage)
        {
            case TextureUsage.Color:
                return BakedTextureFormat.Bc7;
            case TextureUsage.Normal:
                return BakedTextureFormat.Bc5;
            case TextureUsage.SingleChannel:
                return BakedTextureFormat.Bc4;
            case TextureUsage.Hdr:
                return BakedTextureFormat.Bc6HUnsigned;
            default:
                throw new InvalidOperationException("The texture usage " + usage + " is not defined.");
        }
    }

    private static byte[] EncodeLevel(BakedTextureFormat format, RgbaImage level)
    {
        switch (format)
        {
            case BakedTextureFormat.Bc7:
                return BcEncoder.EncodeBc7(level.Pixels, level.Width, level.Height);
            case BakedTextureFormat.Bc5:
                return BcEncoder.EncodeBc5(level.Pixels, level.Width, level.Height);
            case BakedTextureFormat.Bc4:
                return BcEncoder.EncodeBc4(level.Pixels, level.Width, level.Height);
            default:
                return BcEncoder.EncodeBc6H(ToLinearHalves(level), level.Width, level.Height);
        }
    }

    /// <summary>Reads the 8-bit RGB values as linear light in [0, 1] and returns them as half-float bits.</summary>
    private static ushort[] ToLinearHalves(RgbaImage level)
    {
        var table = new ushort[256];
        for (var i = 0; i < 256; i++)
        {
            table[i] = HalfFloat.FromSingle(i / 255f);
        }

        var halves = new ushort[level.Width * level.Height * 3];
        for (var p = 0; p < level.Width * level.Height; p++)
        {
            for (var c = 0; c < 3; c++)
            {
                halves[(p * 3) + c] = table[level.Pixels[(p * 4) + c]];
            }
        }

        return halves;
    }
}
