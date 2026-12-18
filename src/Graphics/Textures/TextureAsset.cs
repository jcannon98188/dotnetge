using System;
using System.IO;
using DotNetGE.Assets;
using DotNetGE.Rhi;

namespace DotNetGE.Graphics;

/// <summary>
/// A texture as an Asset (ADR 0023): a baked image uploaded to the Device with its whole mip chain, in the colour space its material uses it in, and a default sampler
/// (repeating, linearly filtered); a material that names other wrap modes reads it with its own sampler (ADR 0036). It lives as long as it is loaded; the materials that use it keep it loaded.
/// </summary>
[UnstableApi]
public sealed class TextureAsset
{
    private readonly Device _device;
    private BakedTextureData? _data;
    private TextureHandle _texture;
    private SamplerHandle _sampler;

    internal TextureAsset(Device device, BakedTextureData data)
    {
        _device = device;
        _data = data;
        Width = data.Width;
        Height = data.Height;
        MipLevels = data.Mips.Count;
        IsSrgb = data.IsSrgb;
    }

    /// <summary>The width of the top level in pixels.</summary>
    public int Width { get; }

    /// <summary>The height of the top level in pixels.</summary>
    public int Height { get; }

    /// <summary>How many levels of the mip chain it has.</summary>
    public int MipLevels { get; }

    /// <summary>True when the texels are colours stored as sRGB, which the sampler converts to linear; false when they are data.</summary>
    public bool IsSrgb { get; }

    /// <summary>The texture on the Device. It exists once the Asset is loaded.</summary>
    public TextureHandle Texture => _texture;

    /// <summary>The sampler to read it with. It exists once the Asset is loaded.</summary>
    public SamplerHandle Sampler => _sampler;

    internal void Upload()
    {
        if (_data is not { } data)
        {
            return;
        }

        var texture = BakedTextureUpload.Create(_device, data, "texture");
        try
        {
            _sampler = _device.CreateSampler(new SamplerDescriptor
            {
                MagFilter = FilterMode.Linear,
                MinFilter = FilterMode.Linear,
                MipmapFilter = FilterMode.Linear,
                AddressModeU = AddressMode.Repeat,
                AddressModeV = AddressMode.Repeat,
                Label = "texture sampler",
            });
        }
        catch
        {
            _device.Destroy(texture);
            throw;
        }

        _texture = texture;
        _data = null;
    }

    internal void Release()
    {
        if (_texture.Value != 0)
        {
            _device.Destroy(_texture);
            _device.Destroy(_sampler);
            _texture = default;
            _sampler = default;
        }

        _data = null;
    }
}

/// <summary>
/// Loads the <c>texture</c> Asset kind (ADR 0023). A texture baked for BC reaches a Device with <c>texture-compression-bc</c> as blocks and any other as the plain format its blocks decode to (ADR 0040);
/// BC6H has no format on the Device yet, so a texture baked as BC6H fails to load with a message that names it.
/// </summary>
[UnstableApi]
public sealed class TextureLoader(Device device) : AssetLoader<TextureAsset>
{
    /// <inheritdoc />
    public override string Kind => "texture";

    /// <inheritdoc />
    public override TextureAsset Decode(AssetDecodeContext context)
    {
        var data = BakedTextureReader.Read(context.Data);
        BakedTextureUpload.Validate(data, "The texture");
        return new TextureAsset(device, data);
    }

    /// <inheritdoc />
    public override void Upload(TextureAsset asset) => asset.Upload();

    /// <inheritdoc />
    public override void Release(TextureAsset asset) => asset.Release();
}
