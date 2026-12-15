using System;
using System.Collections.Generic;

namespace DotNetGE.Assets;

/// <summary>What a loader is given to decode one Asset.</summary>
[UnstableApi]
public sealed class AssetDecodeContext
{
    private readonly AssetService _service;
    private byte[] _data = Array.Empty<byte>();

    internal AssetDecodeContext(AssetService service)
    {
        _service = service;
        Dependencies = Array.Empty<AssetId>();
    }

    /// <summary>The Asset being decoded.</summary>
    public AssetId Id { get; private set; }

    /// <summary>The Asset's baked bytes. They are valid only during the call.</summary>
    public ReadOnlySpan<byte> Data => _data;

    /// <summary>The Assets this one's data depends on. Each is Ready before the Asset is decoded.</summary>
    public IReadOnlyList<AssetId> Dependencies { get; private set; }

    /// <summary>The loaded instance of one of <see cref="Dependencies"/>.</summary>
    /// <exception cref="InvalidOperationException">The Asset is not one of this one's dependencies, or is not a <typeparamref name="TDependency"/>.</exception>
    public TDependency GetDependency<TDependency>(AssetId dependency)
        where TDependency : class => _service.GetDependencyInstance<TDependency>(Id, Dependencies, dependency);

    internal void Begin(AssetId id, byte[] data, IReadOnlyList<AssetId> dependencies)
    {
        Id = id;
        _data = data;
        Dependencies = dependencies;
    }

    internal void End()
    {
        _data = Array.Empty<byte>();
        Dependencies = Array.Empty<AssetId>();
    }
}

internal interface IAssetLoader
{
    string Kind { get; }

    object Decode(AssetDecodeContext context);

    void Upload(object asset);

    void Release(object asset);
}

/// <summary>
/// The runtime half of an Asset kind (ADR 0017): it turns the baked bytes of an Asset into an instance of <typeparamref name="T"/>. A loader uses no
/// reflection and nothing the AOT toolchain would trim, because importers did the flexible work at build time. The Asset Service calls it on the Game
/// thread, inside a pump, within the pump's budget.
/// </summary>
/// <typeparam name="T">The type of the loaded Asset.</typeparam>
[UnstableApi]
public abstract class AssetLoader<T> : IAssetLoader
    where T : class
{
    /// <summary>The kind of Asset this loader handles, the one its importer baked it under.</summary>
    public abstract string Kind { get; }

    /// <summary>Decodes an Asset from its baked bytes. Throwing fails the Asset with <see cref="AssetFailure.DecodeFailed"/> and the exception's message.</summary>
    public abstract T Decode(AssetDecodeContext context);

    /// <summary>Makes a decoded Asset usable, such as by uploading it to the GPU. The default does nothing. Throwing fails the Asset with <see cref="AssetFailure.UploadFailed"/>.</summary>
    public virtual void Upload(T asset)
    {
    }

    /// <summary>Releases an Asset nobody holds any more. The default disposes an <see cref="IDisposable"/> Asset.</summary>
    public virtual void Release(T asset)
    {
        if (asset is IDisposable disposable)
        {
            disposable.Dispose();
        }
    }

    object IAssetLoader.Decode(AssetDecodeContext context) => Decode(context);

    void IAssetLoader.Upload(object asset) => Upload((T)asset);

    void IAssetLoader.Release(object asset) => Release((T)asset);
}
