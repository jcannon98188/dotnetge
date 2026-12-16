using System;
using System.IO;
using DotNetGE.Assets;
using DotNetGE.Rhi;

namespace DotNetGE.Graphics;

/// <summary>
/// Loads the <c>atlas</c> Asset kind (ADR 0023): decodes the pages and frames on the load path and uploads the pages to the Device as textures. The RHI has no block-compressed texture formats
/// yet, so an atlas baked for BC fails to load with a message that names the format; bake with texture compression off until it does.
/// </summary>
[UnstableApi]
public sealed class SpriteAtlasLoader(Device device) : AssetLoader<SpriteAtlas>
{
    /// <inheritdoc />
    public override string Kind => "atlas";

    /// <inheritdoc />
    public override SpriteAtlas Decode(AssetDecodeContext context)
    {
        var data = AtlasFormat.ReadAtlas(context.Data.ToArray());
        var pages = new BakedTextureData[data.Pages.Count];
        for (var i = 0; i < pages.Length; i++)
        {
            var page = BakedTextureReader.Read(data.Pages[i]);
            if (page.Format != BakedPixelFormat.Rgba8)
            {
                throw new InvalidDataException($"Atlas page {i} is baked as {FormatName(page.Format)}, and the RHI has no block-compressed texture formats yet: bake the atlas with texture compression off.");
            }

            for (var level = 0; level < page.Mips.Count; level++)
            {
                var expected = (long)Math.Max(1, page.Width >> level) * Math.Max(1, page.Height >> level) * 4;
                if (page.Mips[level].Length != expected)
                {
                    throw new InvalidDataException($"Atlas page {i} mip {level} has {page.Mips[level].Length} bytes where {expected} were expected.");
                }
            }

            pages[i] = page;
        }

        foreach (var frame in data.Frames)
        {
            if ((uint)frame.Page >= (uint)pages.Length)
            {
                throw new InvalidDataException($"Frame '{frame.Name}' is on page {frame.Page}, and the atlas has {pages.Length}.");
            }
        }

        var filtering = data.Preset == AtlasPresetKind.Pixel ? SpriteFiltering.Pixel : SpriteFiltering.Smooth;
        return new SpriteAtlas(device, filtering, pages, data.Frames);
    }

    /// <inheritdoc />
    public override void Upload(SpriteAtlas asset) => asset.Upload();

    /// <inheritdoc />
    public override void Release(SpriteAtlas asset) => asset.Release();

    private static string FormatName(BakedPixelFormat format) => format switch
    {
        BakedPixelFormat.Bc4 => "BC4",
        BakedPixelFormat.Bc5 => "BC5",
        BakedPixelFormat.Bc6HUnsigned => "BC6H",
        BakedPixelFormat.Bc7 => "BC7",
        _ => format.ToString(),
    };
}

/// <summary>Loads the <c>sprite</c> Asset kind (ADR 0023): a name, and the atlas it is a frame of as a dependency.</summary>
[UnstableApi]
public sealed class SpriteLoader : AssetLoader<SpriteAsset>
{
    /// <inheritdoc />
    public override string Kind => "sprite";

    /// <inheritdoc />
    public override SpriteAsset Decode(AssetDecodeContext context)
    {
        var name = AtlasFormat.ReadSprite(context.Data.ToArray());
        if (context.Dependencies.Count != 1)
        {
            throw new InvalidDataException($"The sprite '{name}' should depend on exactly one atlas and depends on {context.Dependencies.Count} Assets.");
        }

        var atlas = context.GetDependency<SpriteAtlas>(context.Dependencies[0]);
        if (!atlas.TryGetFrame(name, out var frame))
        {
            throw new InvalidDataException($"The atlas has no frame named '{name}'.");
        }

        return new SpriteAsset(name, atlas, frame);
    }
}
