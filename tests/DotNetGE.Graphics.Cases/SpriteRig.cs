using System;
using System.Text;
using DotNetGE.Assets;
using DotNetGE.Content.Build;
using DotNetGE.Content.Cases;
using DotNetGE.Platform.Headless;
using DotNetGE.Rhi;
using DotNetGE.Rhi.Null;

namespace DotNetGE.Graphics.Cases;

/// <summary>
/// A real atlas through the real pipeline for a Case to look at: PNGs in memory are packed and baked by the Content Build, mounted in an Asset Service and loaded by the sprite loaders onto
/// a Device on the null Backend. The Renderer2D Cases use it too (the file is linked into them).
/// </summary>
internal sealed class SpriteRig
{
    public const string AtlasPath = "sprites/hero.atlas";

    public required Device Device { get; init; }

    public required NullBackend Backend { get; init; }

    public required AssetService Assets { get; init; }

    public static AssetRef<SpriteAsset> Sprite(string name) => new(AssetId.FromPath(AtlasPath, name));

    public static SpriteRig Load(string atlasText, TextureCompression compression, MemoryFiles files)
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

        var backend = new NullBackend();
        var device = DeviceFactory.Create(backend);
        var assets = new AssetService(area);
        assets.RegisterLoader(new SpriteAtlasLoader(device));
        assets.RegisterLoader(new SpriteLoader());
        assets.Mount();
        var rig = new SpriteRig { Device = device, Backend = backend, Assets = assets };
        assets.Load(new AssetSetRef(AssetId.FromPath("all.set")));
        rig.Settle();
        return rig;
    }

    /// <summary>Pumps the Asset Service until everything it was asked for is loaded or has failed.</summary>
    public void Settle()
    {
        for (var pumps = 0; pumps < 200; pumps++)
        {
            Assets.Pump();
            if (Assets.LoadingCount == 0 && Assets.IsMountSettled)
            {
                return;
            }
        }

        throw new InvalidOperationException("the Asset Service was still loading after 200 pumps");
    }

    /// <summary>The loaded sprite of that name; fails if it did not load.</summary>
    public SpriteAsset Get(string name)
    {
        if (!Assets.TryGet(Sprite(name), out var sprite) || sprite is null)
        {
            throw new InvalidOperationException($"the sprite '{name}' did not load: {Assets.GetStatus(AssetId.FromPath(AtlasPath, name)).Message}");
        }

        return sprite;
    }
}
