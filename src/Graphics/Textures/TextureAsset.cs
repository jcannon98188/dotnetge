using System;
using System.IO;
using DotNetGE.Assets;
using DotNetGE.Rhi;

namespace DotNetGE.Graphics;

/// <summary>
/// A texture as an Asset (ADR 0023): a baked image uploaded to the Device with its whole mip chain, in the colour space its material uses it in, and a default sampler
/// (repeating, linearly filtered); a material that names other wrap modes reads it with its own sampler (ADR 0035). It lives as long as it is loaded; the materials that use it keep it loaded.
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

        var format = data.IsSrgb ? TextureFormat.Rgba8UnormSrgb : TextureFormat.Rgba8Unorm;
        var texture = _device.CreateTexture(new TextureDescriptor((uint)data.Width, (uint)data.Height, format, TextureUsage.TextureBinding | TextureUsage.CopyDst, 1, (uint)data.Mips.Count, "texture"));
        try
        {
            for (var level = 0; level < data.Mips.Count; level++)
            {
                var width = Math.Max(1, data.Width >> level);
                var height = Math.Max(1, data.Height >> level);
                _device.Queue.WriteTexture(texture, new TextureWriteRegion((uint)level, 0, 0, (uint)width, (uint)height, (uint)width * 4), data.Mips[level]);
            }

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
/// Loads the <c>texture</c> Asset kind (ADR 0023). The RHI has no block-compressed texture formats yet, so a texture baked for BC fails to load with a message that names the format; bake with
/// texture compression off until it does.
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
        if (data.Format != BakedPixelFormat.Rgba8)
        {
            throw new InvalidDataException($"The texture is baked as {FormatName(data.Format)}, and the RHI has no block-compressed texture formats yet: bake the content with texture compression off.");
        }

        for (var level = 0; level < data.Mips.Count; level++)
        {
            var expected = (long)Math.Max(1, data.Width >> level) * Math.Max(1, data.Height >> level) * 4;
            if (data.Mips[level].Length != expected)
            {
                throw new InvalidDataException($"The texture's mip {level} has {data.Mips[level].Length} bytes where {expected} were expected.");
            }
        }

        return new TextureAsset(device, data);
    }

    /// <inheritdoc />
    public override void Upload(TextureAsset asset) => asset.Upload();

    /// <inheritdoc />
    public override void Release(TextureAsset asset) => asset.Release();

    private static string FormatName(BakedPixelFormat format) => format switch
    {
        BakedPixelFormat.Bc4 => "BC4",
        BakedPixelFormat.Bc5 => "BC5",
        BakedPixelFormat.Bc6HUnsigned => "BC6H",
        BakedPixelFormat.Bc7 => "BC7",
        _ => format.ToString(),
    };
}
