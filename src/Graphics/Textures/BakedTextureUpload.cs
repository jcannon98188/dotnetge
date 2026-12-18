using System;
using System.IO;
using System.Linq;
using DotNetGE.Rhi;

namespace DotNetGE.Graphics;

/// <summary>
/// Puts a baked texture on the Device in the one form the Device can sample (ADR 0040). The baker writes one format per Asset and never a second (ADR 0023), so a texture baked for BC reaches a Device that
/// has <c>texture-compression-bc</c> as blocks, untouched, and a Device that has not (the browser on a GPU without BC, and the null Backend by default) as the plain format the blocks decode to: BC7 to RGBA8,
/// BC5 to RG8 and BC4 to R8, which sample to the same channels. A BC texture must be whole blocks at its top level, so one that is not decodes even where the Feature is there.
/// </summary>
internal static class BakedTextureUpload
{
    private static readonly string BcFeature = FeatureNames.ToName(Feature.TextureCompressionBc);

    /// <summary>Checks the bytes of every level are what the format takes at that level's size, and that the engine can put the format on a Device at all. <paramref name="subject"/> starts the message.</summary>
    public static void Validate(BakedTextureData data, string subject)
    {
        if (data.Format == BakedPixelFormat.Bc6HUnsigned)
        {
            throw new InvalidDataException($"{subject} is baked as BC6H, and the engine has no BC6H texture format yet: bake high-dynamic-range colour with texture compression off.");
        }

        if (data.Format is not (BakedPixelFormat.Rgba8 or BakedPixelFormat.Bc4 or BakedPixelFormat.Bc5 or BakedPixelFormat.Bc7))
        {
            throw new InvalidDataException($"{subject} is baked in format {(int)data.Format}, which this engine does not know.");
        }

        for (var level = 0; level < data.Mips.Count; level++)
        {
            var width = Math.Max(1, data.Width >> level);
            var height = Math.Max(1, data.Height >> level);
            var expected = data.Format == BakedPixelFormat.Rgba8 ? (long)width * height * 4 : BlockDecoder.BlockBytes(width, height, BlockBytes(data.Format));
            if (data.Mips[level].Length != expected)
            {
                throw new InvalidDataException($"{subject}'s mip {level} has {data.Mips[level].Length} bytes where {expected} were expected.");
            }
        }
    }

    /// <summary>True when the texture goes to the Device as the blocks it was baked as.</summary>
    public static bool UsesBlocks(Device device, BakedTextureData data) =>
        data.Format != BakedPixelFormat.Rgba8 && data.Width % 4 == 0 && data.Height % 4 == 0 && device.Features.Contains(BcFeature);

    /// <summary>Creates the texture, writes every level and returns it; a failure destroys what was made and rethrows.</summary>
    public static TextureHandle Create(Device device, BakedTextureData data, string label)
    {
        var blocks = UsesBlocks(device, data);
        var format = FormatOf(data, blocks);
        var texture = device.CreateTexture(new TextureDescriptor((uint)data.Width, (uint)data.Height, format, TextureUsage.TextureBinding | TextureUsage.CopyDst, 1, (uint)data.Mips.Count, label));
        try
        {
            for (var level = 0; level < data.Mips.Count; level++)
            {
                var width = Math.Max(1, data.Width >> level);
                var height = Math.Max(1, data.Height >> level);
                var bytes = data.Mips[level];
                if (!blocks && data.Format != BakedPixelFormat.Rgba8)
                {
                    bytes = data.Format switch
                    {
                        BakedPixelFormat.Bc4 => BlockDecoder.DecodeBc4(bytes, width, height),
                        BakedPixelFormat.Bc5 => BlockDecoder.DecodeBc5(bytes, width, height),
                        _ => BlockDecoder.DecodeBc7(bytes, width, height),
                    };
                }

                device.Queue.WriteTexture(texture, new TextureWriteRegion((uint)level, 0, 0, (uint)width, (uint)height, (uint)TextureFormats.RowBytes(format, (uint)width)), bytes);
            }
        }
        catch
        {
            device.Destroy(texture);
            throw;
        }

        return texture;
    }

    private static int BlockBytes(BakedPixelFormat format) => format == BakedPixelFormat.Bc4 ? 8 : 16;

    private static TextureFormat FormatOf(BakedTextureData data, bool blocks) => data.Format switch
    {
        BakedPixelFormat.Bc4 => blocks ? TextureFormat.Bc4RUnorm : TextureFormat.R8Unorm,
        BakedPixelFormat.Bc5 => blocks ? TextureFormat.Bc5RgUnorm : TextureFormat.Rg8Unorm,
        BakedPixelFormat.Bc7 => blocks
            ? (data.IsSrgb ? TextureFormat.Bc7RgbaUnormSrgb : TextureFormat.Bc7RgbaUnorm)
            : (data.IsSrgb ? TextureFormat.Rgba8UnormSrgb : TextureFormat.Rgba8Unorm),
        _ => data.IsSrgb ? TextureFormat.Rgba8UnormSrgb : TextureFormat.Rgba8Unorm,
    };
}
