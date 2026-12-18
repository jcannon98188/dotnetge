using System;
using DotNetGE.Assets;
using DotNetGE.Content.Build;
using DotNetGE.Content.Cases;
using DotNetGE.Rhi;
using DotNetGE.Rhi.Null;

namespace DotNetGE.Graphics.Cases;

/// <summary>
/// A real atlas through the real pipeline for a Case to look at: PNGs in memory are packed and baked by the Content Build, mounted in an Asset Service and loaded by the sprite loaders onto
/// a Device on the null Backend. The Renderer2D Cases use it too (the file is linked into them).
/// </summary>
internal sealed class SpriteRig
{
    public const string AtlasPath = BakedSprites.AtlasPath;

    public required Device Device { get; init; }

    public required NullBackend Backend { get; init; }

    public required AssetService Assets { get; init; }

    public static AssetRef<SpriteAsset> Sprite(string name) => BakedSprites.Sprite(name);

    public static SpriteRig Load(string atlasText, TextureCompression compression, MemoryFiles files, NullBackendOptions? options = null)
    {
        var area = BakedSprites.Bake(atlasText, compression, files);
        var backend = new NullBackend(options);
        var device = DeviceFactory.Create(backend);
        var assets = new AssetService(area);
        assets.RegisterLoader(new SpriteAtlasLoader(device));
        assets.RegisterLoader(new SpriteLoader());
        assets.Mount();
        var rig = new SpriteRig { Device = device, Backend = backend, Assets = assets };
        assets.Load(BakedSprites.Everything);
        rig.Settle();
        return rig;
    }

    /// <summary>Pumps the Asset Service until everything it was asked for is loaded or has failed.</summary>
    public void Settle() => BakedSprites.Settle(Assets);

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
