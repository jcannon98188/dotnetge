using System;
using System.Text;
using DotNetGE.Assets;
using DotNetGE.Content.Build;
using DotNetGE.Content.Cases;
using DotNetGE.Platform.Headless;

namespace DotNetGE.Graphics.Cases;

/// <summary>
/// Atlases made the way a Game's build makes them, for Cases to look at: PNGs in memory are packed and baked by the Content Build into an in-memory content area, which an Asset Service
/// mounts. The Graphics, Renderer2D and image Cases link this file; each puts the loaders on the Device it wants (the null Backend's or the Vulkan Backend's).
/// </summary>
internal static class BakedSprites
{
    /// <summary>The path of the atlas the Cases bake.</summary>
    public const string AtlasPath = "sprites/hero.atlas";

    /// <summary>The Asset Set that holds the atlas and its sprites.</summary>
    public static AssetSetRef Everything => new(AssetId.FromPath("all.set"));

    /// <summary>The reference to the sprite with that name in the atlas.</summary>
    public static AssetRef<SpriteAsset> Sprite(string name) => new(AssetId.FromPath(AtlasPath, name));

    /// <summary>Packs and bakes <paramref name="files"/> as <paramref name="atlasText"/> says and returns the content area the baked files are in.</summary>
    public static MemoryContentArea Bake(string atlasText, TextureCompression compression, MemoryFiles files)
    {
        var request = new BakeRequest { TargetProfile = "win-x64", EngineVersion = "0.1.0", TextureCompression = compression };
        foreach (var source in AtlasSources.Expand(AtlasPath, Encoding.UTF8.GetBytes(atlasText), files))
        {
            request.Sources.Add(source);
        }

        request.Sets.Add(new AssetSetSource("all.set", AtlasPath + "\n"));
        request.Importers.Add(new AtlasImporter(files));
        request.Importers.Add(new SpriteImporter());
        var baked = ContentBaker.Bake(request);

        var area = new MemoryContentArea(0);
        foreach (var file in baked.Files)
        {
            area.Add(file.Key, file.Value);
        }

        return area;
    }

    /// <summary>Pumps the Asset Service until everything it was asked for is loaded or has failed.</summary>
    public static void Settle(AssetService assets)
    {
        for (var pumps = 0; pumps < 200; pumps++)
        {
            assets.Pump();
            if (assets.LoadingCount == 0 && assets.IsMountSettled)
            {
                return;
            }
        }

        throw new InvalidOperationException("the Asset Service was still loading after 200 pumps");
    }
}
