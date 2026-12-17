using System;
using System.Collections.Generic;
using DotNetGE.Assets;
using DotNetGE.Content.Build;
using DotNetGE.Content.Cases;
using DotNetGE.Graphics;
using DotNetGE.Platform.Headless;

namespace DotNetGE.Animation.Cases;

/// <summary>
/// A glTF model baked the way a Game's build bakes it (the content baker with the glTF importers) into an in-memory content area, and the skeleton, clips and skin of it loaded by an Asset Service with the
/// runtime loaders, so a Case looks at exactly what a Game would load.
/// </summary>
internal sealed class GltfRig
{
    private GltfRig(string path, AssetService assets, IReadOnlyDictionary<string, byte[]> baked)
    {
        Path = path;
        Assets = assets;
        Baked = baked;
    }

    public string Path { get; }

    public AssetService Assets { get; }

    /// <summary>Every baked file by its name, for Cases that compare two bakes.</summary>
    public IReadOnlyDictionary<string, byte[]> Baked { get; }

    public static AssetRef<Skeleton> SkeletonRef(string path, string name) => new(AssetId.FromPath(path, "skeletons/" + name));

    public static AssetRef<AnimationClip> ClipRef(string path, string name) => new(AssetId.FromPath(path, "clips/" + name));

    public static AssetRef<SkinAsset> SkinRef(string path, string mesh) => new(AssetId.FromPath(path, "skins/" + mesh));

    public AssetRef<Skeleton> SkeletonRef(string name) => SkeletonRef(Path, name);

    public AssetRef<AnimationClip> ClipRef(string name) => ClipRef(Path, name);

    public AssetRef<SkinAsset> SkinRef(string mesh) => SkinRef(Path, mesh);

    /// <summary>Imports and bakes <paramref name="model"/> as the file <paramref name="path"/>; the baker throws what the importers refuse with.</summary>
    public static IReadOnlyDictionary<string, byte[]> Bake(string path, byte[] model, MemoryFiles files, Action<BakeRequest>? configure = null, GltfImportSettings? settings = null)
    {
        var request = new BakeRequest { TargetProfile = "win-x64", EngineVersion = "0.1.0" };
        foreach (var source in GltfSources.Expand(path, model, files, settings ?? new GltfImportSettings()))
        {
            request.Sources.Add(source);
        }

        request.Importers.Add(new ModelImporter());
        request.Importers.Add(new MeshImporter(files));
        request.Importers.Add(new MaterialImporter());
        request.Importers.Add(new TextureImporter(GltfSources.TextureSettings));
        request.Importers.Add(new SkeletonImporter(files));
        request.Importers.Add(new AnimationClipImporter(files));
        request.Importers.Add(new SkinImporter(files));
        configure?.Invoke(request);
        var result = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        foreach (var file in ContentBaker.Bake(request).Files)
        {
            result[file.Key] = file.Value;
        }

        return result;
    }

    /// <summary>Bakes <paramref name="model"/> and mounts the result with the skeleton, clip and skin loaders.</summary>
    public static GltfRig Load(string path, byte[] model, MemoryFiles? files = null, Action<BakeRequest>? configure = null, GltfImportSettings? settings = null)
    {
        var baked = Bake(path, model, files ?? new MemoryFiles(), configure, settings);
        var area = new MemoryContentArea();
        foreach (var file in baked)
        {
            area.Add(file.Key, file.Value);
        }

        var assets = new AssetService(area);
        assets.RegisterLoader(new SkeletonLoader());
        assets.RegisterLoader(new AnimationClipLoader());
        assets.RegisterLoader(new SkinLoader());
        assets.Mount();
        return new GltfRig(path, assets, baked);
    }

    /// <summary>Loads an asset and returns it; fails with the loader's message when it did not load.</summary>
    public T Get<T>(AssetRef<T> reference)
        where T : class
    {
        Assets.Load(reference);
        for (var pumps = 0; pumps < 200; pumps++)
        {
            Assets.Pump();
            if (Assets.LoadingCount == 0 && Assets.IsMountSettled)
            {
                break;
            }
        }

        return Assets.TryGet(reference, out var value) && value is not null
            ? value
            : throw new InvalidOperationException($"the asset did not load: {Assets.GetStatus(reference.Id).Message}");
    }

    public Skeleton GetSkeleton(string name) => Get(SkeletonRef(name));

    public AnimationClip GetClip(string name) => Get(ClipRef(name));

    public SkinAsset GetSkin(string mesh) => Get(SkinRef(mesh));

    /// <summary>The joint track of the joint called <paramref name="joint"/> in <paramref name="clip"/>, or null when it has none.</summary>
    public static JointTrack? TrackOf(AnimationClip clip, string joint)
    {
        var hash = NameHash.Of(joint);
        foreach (var track in clip.JointTracks)
        {
            if (track.Joint == hash)
            {
                return track;
            }
        }

        return null;
    }
}
