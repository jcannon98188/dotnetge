using System;
using DotNetGE.Assets;

namespace DotNetGE.Graphics.Assets;

/// <summary>
/// The Asset Service's loader of baked Shaders (ADR 0009, ADR 0017): it decodes the pack entry into a <see cref="ShaderAsset"/> and hands it to the renderer to turn into Shader Modules.
/// Because the dev launcher reloads a Shader by decoding and uploading a new instance beside the old one and releasing the old one afterwards, <c>upload</c> is called once for every
/// instance that is going to be used and <c>release</c> once for every instance that stops being used, in that order.
/// </summary>
[UnstableApi]
public sealed class ShaderAssetLoader : AssetLoader<ShaderAsset>
{
    private readonly Action<ShaderAsset>? _upload;
    private readonly Action<ShaderAsset>? _release;

    /// <summary>Creates the loader. Both callbacks are optional: a headless Game needs neither.</summary>
    /// <param name="upload">Creates the Shader Modules of a new instance; it may throw, which fails the load (or, in a reload, keeps the previous instance).</param>
    /// <param name="release">Destroys what <paramref name="upload"/> created.</param>
    public ShaderAssetLoader(Action<ShaderAsset>? upload = null, Action<ShaderAsset>? release = null)
    {
        _upload = upload;
        _release = release;
    }

    /// <inheritdoc />
    public override string Kind => ShaderAssetFormat.Kind;

    /// <inheritdoc />
    public override ShaderAsset Decode(AssetDecodeContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        return ShaderAssetFormat.Parse(context.Data);
    }

    /// <inheritdoc />
    public override void Upload(ShaderAsset asset) => _upload?.Invoke(asset);

    /// <inheritdoc />
    public override void Release(ShaderAsset asset) => _release?.Invoke(asset);
}
