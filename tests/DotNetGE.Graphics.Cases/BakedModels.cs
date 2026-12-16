using System;
using DotNetGE.Assets;
using DotNetGE.Content.Build;
using DotNetGE.Content.Cases;
using DotNetGE.Platform.Headless;
using DotNetGE.Rhi;
using DotNetGE.Rhi.Null;

namespace DotNetGE.Graphics.Cases;

/// <summary>
/// glTF models made the way a Game's build makes them, for Cases to look at: a model written by <see cref="GltfBuilder"/> is imported and baked by the Content Build into an in-memory content area,
/// which an Asset Service mounts with the Graphics loaders on a Device. The Graphics, Renderer3D and image Cases link this file.
/// </summary>
internal sealed class BakedModels
{
    /// <summary>The Asset Set that holds the model and, through it, everything the model uses.</summary>
    public static AssetSetRef Everything => new(AssetId.FromPath("all.set"));

    public required Device Device { get; init; }

    /// <summary>The Backend the Device is on when it is the null one; <c>null</c> on a real Backend.</summary>
    public NullBackend? Backend { get; init; }

    public required AssetService Assets { get; init; }

    public required string Path { get; init; }

    /// <summary>Imports and bakes <paramref name="model"/> as the file <paramref name="path"/> with the files it names next to it.</summary>
    public static MemoryContentArea Bake(string path, byte[] model, MemoryFiles files, TextureCompression? compression = null)
    {
        var request = new BakeRequest { TargetProfile = "win-x64", EngineVersion = "0.1.0", TextureCompression = compression ?? TextureCompression.None };
        foreach (var source in GltfSources.Expand(path, model, files))
        {
            request.Sources.Add(source);
        }

        request.Sets.Add(new AssetSetSource("all.set", path + "\n"));
        request.Importers.Add(new ModelImporter());
        request.Importers.Add(new MeshImporter(files));
        request.Importers.Add(new MaterialImporter());
        request.Importers.Add(new TextureImporter(GltfSources.TextureSettings));
        var baked = ContentBaker.Bake(request);

        var area = new MemoryContentArea(0);
        foreach (var file in baked.Files)
        {
            area.Add(file.Key, file.Value);
        }

        return area;
    }

    /// <summary>Bakes the model and loads all of it onto a Device on the null Backend.</summary>
    public static BakedModels Load(string path, byte[] model, MemoryFiles files, TextureCompression? compression = null)
    {
        var backend = new NullBackend();
        return Load(DeviceFactory.Create(backend), backend, path, model, files, compression);
    }

    /// <summary>Bakes the model and loads all of it onto <paramref name="device"/>.</summary>
    public static BakedModels Load(Device device, NullBackend? backend, string path, byte[] model, MemoryFiles files, TextureCompression? compression = null)
    {
        var assets = new AssetService(Bake(path, model, files, compression));
        assets.RegisterLoader(new TextureLoader(device));
        assets.RegisterLoader(new MaterialLoader());
        assets.RegisterLoader(new MeshLoader(device));
        assets.RegisterLoader(new ModelLoader());
        assets.Mount();
        var loaded = new BakedModels { Device = device, Backend = backend, Assets = assets, Path = path };
        assets.Load(Everything);
        loaded.Settle();
        return loaded;
    }

    /// <summary>The reference to the model.</summary>
    public AssetRef<ModelAsset> Model => new(AssetId.FromPath(Path));

    /// <summary>The reference to the mesh the model's file names.</summary>
    public AssetRef<MeshAsset> Mesh(string name) => new(AssetId.FromPath(Path, "meshes/" + name));

    /// <summary>The reference to the material the model's file names.</summary>
    public AssetRef<MaterialAsset> Material(string name) => new(AssetId.FromPath(Path, "materials/" + name));

    /// <summary>Pumps the Asset Service until everything it was asked for is loaded or has failed.</summary>
    public void Settle() => BakedSprites.Settle(Assets);

    /// <summary>The loaded mesh; fails if it did not load.</summary>
    public MeshAsset GetMesh(string name) => Assets.TryGet(Mesh(name), out var mesh) && mesh is not null
        ? mesh
        : throw new InvalidOperationException($"the mesh '{name}' did not load: {Assets.GetStatus(Mesh(name).Id).Message}");

    /// <summary>The loaded material; fails if it did not load.</summary>
    public MaterialAsset GetMaterial(string name) => Assets.TryGet(Material(name), out var material) && material is not null
        ? material
        : throw new InvalidOperationException($"the material '{name}' did not load: {Assets.GetStatus(Material(name).Id).Message}");

    /// <summary>The loaded model; fails if it did not load.</summary>
    public ModelAsset GetModel() => Assets.TryGet(Model, out var model) && model is not null
        ? model
        : throw new InvalidOperationException($"the model did not load: {Assets.GetStatus(Model.Id).Message}");
}
