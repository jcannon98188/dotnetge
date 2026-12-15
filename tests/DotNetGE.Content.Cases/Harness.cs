using System;
using System.Collections.Generic;
using DotNetGE.Assets;
using DotNetGE.Content.Build;
using DotNetGE.Platform.Headless;

namespace DotNetGE.Content.Cases;

/// <summary>What a test loader makes from baked bytes: it keeps the kind and the bytes so a round trip can compare them.</summary>
internal sealed class Blob
{
    public Blob(string kind, byte[] data, IReadOnlyList<AssetId> dependencies)
    {
        Kind = kind;
        Data = data;
        Dependencies = dependencies;
    }

    public string Kind { get; }

    public byte[] Data { get; }

    public IReadOnlyList<AssetId> Dependencies { get; }

    public bool Released { get; set; }
}

/// <summary>A runtime loader for one kind that counts what it decodes and releases, and can be told to fail.</summary>
internal sealed class BlobLoader : AssetLoader<Blob>
{
    private readonly string _kind;

    public BlobLoader(string kind)
    {
        _kind = kind;
    }

    public override string Kind => _kind;

    public int Decoded { get; private set; }

    public int Uploaded { get; private set; }

    public int Released { get; private set; }

    public Func<byte[], bool>? FailDecodeWhen { get; set; }

    public override Blob Decode(AssetDecodeContext context)
    {
        var data = context.Data.ToArray();
        if (FailDecodeWhen?.Invoke(data) == true)
        {
            throw new InvalidOperationException("the " + _kind + " bytes are corrupt");
        }

        // Reading a dependency proves it is Ready by the time its dependent decodes.
        foreach (var dependency in context.Dependencies)
        {
            context.GetDependency<Blob>(dependency);
        }

        Decoded++;
        return new Blob(_kind, data, context.Dependencies);
    }

    public override void Upload(Blob asset) => Uploaded++;

    public override void Release(Blob asset)
    {
        asset.Released = true;
        Released++;
    }
}

internal sealed class Loaders
{
    public BlobLoader Texture { get; } = new("texture");

    public BlobLoader Material { get; } = new("material");

    public BlobLoader Scene { get; } = new("scene");

    public BlobLoader Sound { get; } = new("sound");

    /// <summary>The loader of the generated content of the model Cases, which has the single kind "blob".</summary>
    public BlobLoader Blob { get; } = new("blob");

    public void RegisterAll(AssetService service)
    {
        service.RegisterLoader(Texture);
        service.RegisterLoader(Material);
        service.RegisterLoader(Scene);
        service.RegisterLoader(Sound);
        service.RegisterLoader(Blob);
    }

    public int Decoded => Texture.Decoded + Material.Decoded + Scene.Decoded + Sound.Decoded + Blob.Decoded;

    public int Released => Texture.Released + Material.Released + Scene.Released + Sound.Released + Blob.Released;
}

internal static class Harness
{
    public const int MaxPumps = 200;

    public static MemoryContentArea AreaOf(BakeResult baked, int latencyPolls = 0)
    {
        var area = new MemoryContentArea(latencyPolls);
        foreach (var file in baked.Files)
        {
            area.Add(file.Key, file.Value);
        }

        return area;
    }

    /// <summary>A mounted service over the baked files of the shared fixture, with its loaders registered.</summary>
    public static AssetService Mounted(BakeResult baked, out Loaders loaders, AssetBudget? budget = null, int latencyPolls = 0, ulong? expectedBuildId = null)
    {
        var area = AreaOf(baked, latencyPolls);
        return Mounted(area, out loaders, budget, expectedBuildId);
    }

    public static AssetService Mounted(IContentArea area, out Loaders loaders, AssetBudget? budget = null, ulong? expectedBuildId = null)
    {
        var service = new AssetService(area, budget, expectedBuildId);
        loaders = new Loaders();
        loaders.RegisterAll(service);
        service.Mount();
        return service;
    }

    /// <summary>Pumps until nothing is loading, so a test observes the settled state; it fails if loading never finishes.</summary>
    public static int Settle(AssetService service)
    {
        for (var pumps = 1; pumps <= MaxPumps; pumps++)
        {
            service.Pump();
            if (service.LoadingCount == 0 && service.IsMountSettled)
            {
                return pumps;
            }
        }

        throw new InvalidOperationException("the Asset Service was still loading after " + MaxPumps + " pumps");
    }

    public static AssetRef<Blob> Ref(string path) => new(AssetId.FromPath(path));

    public static AssetSetRef Set(string name) => new(AssetId.FromPath(name));
}
