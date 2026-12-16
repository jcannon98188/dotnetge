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

    /// <summary>Where the Asset's whole baked entry lives in the Content Area. For a loader with a <see cref="AssetLoader{T}.ReadLimit"/>, <see cref="Data"/> is only the start of it.</summary>
    public AssetContentRange Content { get; private set; }

    /// <summary>The Content Area the Asset was read from, for a loader that reads more of the Asset later (an Audio Stream reads its pack range in chunks as it plays).</summary>
    public IContentArea ContentArea { get; private set; } = null!;

    internal void Begin(AssetId id, byte[] data, IReadOnlyList<AssetId> dependencies, AssetContentRange content, IContentArea area)
    {
        Id = id;
        _data = data;
        Dependencies = dependencies;
        Content = content;
        ContentArea = area;
    }

    internal void End()
    {
        _data = Array.Empty<byte>();
        Dependencies = Array.Empty<AssetId>();
        Content = default;
        ContentArea = null!;
    }
}

/// <summary>Where one Asset's baked bytes are in the Content Area: the Content Pack file, the offset of the entry in it and its length in bytes.</summary>
[UnstableApi]
public readonly struct AssetContentRange
{
    /// <summary>Creates a range.</summary>
    public AssetContentRange(string pack, long offset, int length)
    {
        Pack = pack;
        Offset = offset;
        Length = length;
    }

    /// <summary>The name of the Content Pack file in the Content Area; empty for a default range.</summary>
    public string Pack { get; }

    /// <summary>The offset of the entry's first byte in the pack file.</summary>
    public long Offset { get; }

    /// <summary>The length of the entry in bytes.</summary>
    public int Length { get; }
}

internal interface IAssetLoader
{
    string Kind { get; }

    int ReadLimit { get; }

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

    /// <summary>
    /// How many bytes from the start of the Asset's entry the service reads and gives <see cref="AssetDecodeContext.Data"/>; the default, -1, is the whole entry. A loader
    /// of an Asset that is too long to hold in memory (an Audio Stream) asks for its head only and reads the rest later through <see cref="AssetDecodeContext.ContentArea"/>.
    /// An entry shorter than the limit is read whole.
    /// </summary>
    public virtual int ReadLimit => -1;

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

    int IAssetLoader.ReadLimit => ReadLimit;

    object IAssetLoader.Decode(AssetDecodeContext context) => Decode(context);

    void IAssetLoader.Upload(object asset) => Upload((T)asset);

    void IAssetLoader.Release(object asset) => Release((T)asset);
}
