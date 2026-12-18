using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using DotNetGE.Animation;
using DotNetGE.Assets;
using DotNetGE.Content.Build;
using DotNetGE.Graphics;
using DotNetGE.Platform.Headless;
using DotNetGE.Rhi;

namespace Stress3D.Presentation;

/// <summary>
/// The demo's baked Assets, ready to draw (ADR 0044): <see cref="StressArt"/>'s model and textures written in memory and baked by the Content Build the way a Game's build bakes them (the textures as BC7
/// blocks, which a Device without the BC Feature is given decoded, ADR 0040), and the counter's glyphs packed into a pixel atlas, each mounted by an <see cref="AssetService"/> whose loaders put them on the
/// Device. Nothing here draws; a <see cref="StressPresenter"/> asks for the meshes, the walker's skin and clip and the glyph sprites.
/// </summary>
public sealed class StressContent
{
    private StressContent(AssetService world, AssetService hud, MeshAsset ground, MeshAsset[] props, MeshAsset walker, SkinAsset skin, Skeleton skeleton, AnimationClip walk, SpriteAsset[] glyphs, SpriteAsset solid)
    {
        World = world;
        Hud = hud;
        Ground = ground;
        Props = props;
        Walker = walker;
        Skin = skin;
        Skeleton = skeleton;
        Walk = walk;
        Glyphs = glyphs;
        Solid = solid;
    }

    /// <summary>The Asset Service that holds the model, its textures, the walker's skin, skeleton and clip.</summary>
    public AssetService World { get; }

    /// <summary>The Asset Service that holds the counter's atlas.</summary>
    public AssetService Hud { get; }

    /// <summary>The ground.</summary>
    public MeshAsset Ground { get; }

    /// <summary>The meshes of the props, indexed by <see cref="Prop.Kind"/>.</summary>
    public IReadOnlyList<MeshAsset> Props { get; }

    /// <summary>The skinned figure.</summary>
    public MeshAsset Walker { get; }

    /// <summary>The figure's skin.</summary>
    public SkinAsset Skin { get; }

    /// <summary>The figure's skeleton.</summary>
    public Skeleton Skeleton { get; }

    /// <summary>The walk clip, <see cref="StressArt.ClipSeconds"/> long.</summary>
    public AnimationClip Walk { get; }

    /// <summary>The glyph sprites by character code; a character with no glyph has null.</summary>
    public IReadOnlyList<SpriteAsset> Glyphs { get; }

    /// <summary>A white square sprite.</summary>
    public SpriteAsset Solid { get; }

    /// <summary>The Content Pack the world bakes to: the model, its four textures, the skin, the skeleton and the clip. <paramref name="compression"/> is how the textures are stored.</summary>
    public static BakeResult BakeWorld(TextureCompression compression)
    {
        var files = new ArtFiles()
            .Add("models/ground.png", PngWriter.FromRgba(StressArt.GroundTexture(), StressArt.TextureSize, StressArt.TextureSize))
            .Add("models/crate.png", PngWriter.FromRgba(StressArt.CrateTexture(), StressArt.TextureSize, StressArt.TextureSize))
            .Add("models/stone.png", PngWriter.FromRgba(StressArt.StoneTexture(), StressArt.TextureSize, StressArt.TextureSize))
            .Add("models/leaf.png", PngWriter.FromRgba(StressArt.LeafTexture(), StressArt.TextureSize, StressArt.TextureSize));
        var request = new BakeRequest { TargetProfile = "win-x64", EngineVersion = "0.1.0", TextureCompression = compression };
        foreach (var source in GltfSources.Expand(StressArt.ModelPath, StressArt.World(), files))
        {
            request.Sources.Add(source);
        }

        request.Sets.Add(new AssetSetSource("all.set", StressArt.ModelPath + "\n"));
        request.Importers.Add(new ModelImporter());
        request.Importers.Add(new MeshImporter(files));
        request.Importers.Add(new MaterialImporter());
        request.Importers.Add(new TextureImporter(GltfSources.TextureSettings));
        request.Importers.Add(new SkeletonImporter(files));
        request.Importers.Add(new AnimationClipImporter(files));
        request.Importers.Add(new SkinImporter(files));
        return ContentBaker.Bake(request);
    }

    /// <summary>The Content Pack the counter's font bakes to: a pixel atlas of the glyphs and a white square, stored as RGBA8 (the glyphs are a few pixels each).</summary>
    public static BakeResult BakeHud()
    {
        var files = new ArtFiles().Add(StressArt.SolidSprite + ".png", PngWriter.FromRgba(StressArt.Solid(), 2, 2));
        foreach (var c in StressArt.GlyphCharacters)
        {
            files.Add(StressArt.GlyphSprite(c) + ".png", PngWriter.FromRgba(StressArt.Glyph(c), 3, 5));
        }

        var request = new BakeRequest { TargetProfile = "win-x64", EngineVersion = "0.1.0", TextureCompression = TextureCompression.None };
        foreach (var source in AtlasSources.Expand(StressArt.AtlasPath, Encoding.UTF8.GetBytes(StressArt.AtlasText), files))
        {
            request.Sources.Add(source);
        }

        request.Sets.Add(new AssetSetSource("all.set", StressArt.AtlasPath + "\n"));
        request.Importers.Add(new AtlasImporter(files));
        request.Importers.Add(new SpriteImporter());
        return ContentBaker.Bake(request);
    }

    /// <summary>Bakes the art, mounts it and loads it onto <paramref name="device"/>.</summary>
    /// <exception cref="InvalidOperationException">An Asset did not load.</exception>
    /// <param name="device">The Device the meshes, textures and atlas go on.</param>
    /// <param name="compression">How the textures are stored; BC7 blocks by default, which a Device without the BC Feature is given decoded.</param>
    public static StressContent Load(Device device, TextureCompression? compression = null)
    {
        ArgumentNullException.ThrowIfNull(device);
        var world = new AssetService(Area(BakeWorld(compression ?? TextureCompression.BC)));
        world.RegisterLoader(new TextureLoader(device));
        world.RegisterLoader(new MaterialLoader());
        world.RegisterLoader(new MeshLoader(device));
        world.RegisterLoader(new ModelLoader());
        world.RegisterLoader(new SkinLoader());
        world.RegisterLoader(new SkeletonLoader());
        world.RegisterLoader(new AnimationClipLoader());
        world.Mount();
        world.Load(new AssetSetRef(AssetId.FromPath("all.set")));
        var skinId = AssetId.FromPath(StressArt.ModelPath, "skins/" + StressArt.WalkerMesh);
        var skeletonId = AssetId.FromPath(StressArt.ModelPath, "skeletons/" + StressArt.SkeletonName);
        var clipId = AssetId.FromPath(StressArt.ModelPath, "clips/" + StressArt.ClipName);
        world.Load(new AssetRef<SkinAsset>(skinId));
        world.Load(new AssetRef<Skeleton>(skeletonId));
        world.Load(new AssetRef<AnimationClip>(clipId));
        Settle(world);

        var hud = new AssetService(Area(BakeHud()));
        hud.RegisterLoader(new SpriteAtlasLoader(device));
        hud.RegisterLoader(new SpriteLoader());
        hud.Mount();
        hud.Load(new AssetSetRef(AssetId.FromPath("all.set")));
        Settle(hud);

        T Get<T>(AssetService assets, AssetId id)
            where T : class => assets.TryGet(new AssetRef<T>(id), out var asset) && asset is not null
                ? asset
                : throw new InvalidOperationException($"The asset '{id}' of the stress demo did not load: {assets.GetStatus(id).Message}");
        MeshAsset Mesh(string name) => Get<MeshAsset>(world, AssetId.FromPath(StressArt.ModelPath, "meshes/" + name));
        SpriteAsset Sprite(string name) => Get<SpriteAsset>(hud, AssetId.FromPath(StressArt.AtlasPath, name));

        var glyphs = new SpriteAsset[128];
        foreach (var c in StressArt.GlyphCharacters)
        {
            glyphs[c] = Sprite(StressArt.GlyphSprite(c));
        }

        return new StressContent(
            world,
            hud,
            Mesh(StressArt.GroundMesh),
            [.. StressArt.PropMeshes.Select(Mesh)],
            Mesh(StressArt.WalkerMesh),
            Get<SkinAsset>(world, skinId),
            Get<Skeleton>(world, skeletonId),
            Get<AnimationClip>(world, clipId),
            glyphs,
            Sprite(StressArt.SolidSprite));
    }

    private static MemoryContentArea Area(BakeResult baked)
    {
        var area = new MemoryContentArea(0);
        foreach (var file in baked.Files)
        {
            area.Add(file.Key, file.Value);
        }

        return area;
    }

    private static void Settle(AssetService assets)
    {
        for (var pumps = 0; pumps < 400; pumps++)
        {
            assets.Pump();
            if (assets.LoadingCount == 0 && assets.IsMountSettled)
            {
                return;
            }
        }

        throw new InvalidOperationException("the Asset Service was still loading after 400 pumps");
    }

    /// <summary>A content folder in memory, which is all the importers read.</summary>
    private sealed class ArtFiles : ISourceFiles
    {
        private readonly Dictionary<string, byte[]> _files = new(StringComparer.Ordinal);

        public ArtFiles Add(string path, byte[] bytes)
        {
            _files[path] = bytes;
            return this;
        }

        public byte[]? Read(string path) => _files.TryGetValue(path, out var bytes) ? bytes : null;

        public IReadOnlyList<string> List(string folder) => _files.Keys.Where(p => p.StartsWith(folder, StringComparison.Ordinal)).OrderBy(p => p, StringComparer.Ordinal).ToArray();
    }
}
