using System;
using System.Collections.Generic;
using DotNetGE.Rhi;

namespace DotNetGE.Graphics;

/// <summary>How an atlas is sampled (ADR 0023): the preset it was packed under.</summary>
[UnstableApi]
public enum SpriteFiltering
{
    /// <summary>Linear filtering with a mip chain, for painted and scaled art.</summary>
    Smooth = 0,

    /// <summary>Nearest filtering and no mips, for pixel art.</summary>
    Pixel = 1,
}

/// <summary>
/// One image of an atlas: where its pixels sit in an atlas page, how much transparent border was trimmed off, the size it was authored at and where its pivot is (ADR 0023). The pixel
/// rectangle is that of the trimmed image; <see cref="TrimX"/> and <see cref="TrimY"/> place it inside the original, whose rows run from the top.
/// </summary>
[UnstableApi]
public readonly struct SpriteFrame
{
    internal SpriteFrame(AtlasFrameData data, int pageWidth, int pageHeight)
    {
        Page = data.Page;
        X = data.X;
        Y = data.Y;
        Width = data.Width;
        Height = data.Height;
        TrimX = data.TrimX;
        TrimY = data.TrimY;
        OriginalWidth = data.OriginalWidth;
        OriginalHeight = data.OriginalHeight;
        PivotX = data.PivotX;
        PivotY = data.PivotY;
        BorderLeft = data.BorderLeft;
        BorderTop = data.BorderTop;
        BorderRight = data.BorderRight;
        BorderBottom = data.BorderBottom;
        U0 = (float)data.X / pageWidth;
        V0 = (float)data.Y / pageHeight;
        U1 = (float)(data.X + data.Width) / pageWidth;
        V1 = (float)(data.Y + data.Height) / pageHeight;
    }

    /// <summary>The atlas page the pixels are on.</summary>
    public int Page { get; }

    /// <summary>The left edge of the trimmed pixels in the page, in pixels.</summary>
    public int X { get; }

    /// <summary>The top edge of the trimmed pixels in the page, in pixels.</summary>
    public int Y { get; }

    /// <summary>The width of the trimmed pixels.</summary>
    public int Width { get; }

    /// <summary>The height of the trimmed pixels.</summary>
    public int Height { get; }

    /// <summary>The columns trimmed off the left of the original image.</summary>
    public int TrimX { get; }

    /// <summary>The rows trimmed off the top of the original image.</summary>
    public int TrimY { get; }

    /// <summary>The width of the image as authored.</summary>
    public int OriginalWidth { get; }

    /// <summary>The height of the image as authored.</summary>
    public int OriginalHeight { get; }

    /// <summary>The pivot's horizontal place as a fraction of the original width from the left: 0.5 is the middle.</summary>
    public float PivotX { get; }

    /// <summary>The pivot's vertical place as a fraction of the original height from the bottom: 0.5 is the middle.</summary>
    public float PivotY { get; }

    /// <summary>The 9-slice border at the left, in original pixels; all four are 0 when the sprite is not sliced.</summary>
    public int BorderLeft { get; }

    /// <summary>The 9-slice border at the top, in original pixels.</summary>
    public int BorderTop { get; }

    /// <summary>The 9-slice border at the right, in original pixels.</summary>
    public int BorderRight { get; }

    /// <summary>The 9-slice border at the bottom, in original pixels.</summary>
    public int BorderBottom { get; }

    /// <summary>The left texture coordinate of the trimmed pixels.</summary>
    public float U0 { get; }

    /// <summary>The top texture coordinate of the trimmed pixels; V grows downward like the page's rows.</summary>
    public float V0 { get; }

    /// <summary>The right texture coordinate of the trimmed pixels.</summary>
    public float U1 { get; }

    /// <summary>The bottom texture coordinate of the trimmed pixels.</summary>
    public float V1 { get; }
}

/// <summary>
/// A loaded atlas (ADR 0023): its frames, and its pages uploaded to the Device as textures with the one sampler its preset calls for. An atlas lives as long as any of its sprites or the atlas
/// itself is loaded; unloading the last of them destroys the pages.
/// </summary>
[UnstableApi]
public sealed class SpriteAtlas : ISampledPages
{
    private readonly Device _device;
    private readonly BakedTextureData[] _pages;
    private readonly Dictionary<string, SpriteFrame> _frames;
    private TextureHandle[] _textures = [];
    private SamplerHandle _sampler;
    private bool _uploaded;

    internal SpriteAtlas(Device device, SpriteFiltering filtering, BakedTextureData[] pages, IReadOnlyList<AtlasFrameData> frames)
    {
        _device = device;
        Filtering = filtering;
        _pages = pages;
        _frames = new Dictionary<string, SpriteFrame>(frames.Count, StringComparer.Ordinal);
        foreach (var frame in frames)
        {
            _frames.Add(frame.Name, new SpriteFrame(frame, pages[frame.Page].Width, pages[frame.Page].Height));
        }
    }

    /// <summary>How the pages are sampled.</summary>
    public SpriteFiltering Filtering { get; }

    /// <summary>How many pages the atlas has.</summary>
    public int PageCount => _pages.Length;

    /// <summary>How many frames, the sprites of the atlas.</summary>
    public int FrameCount => _frames.Count;

    /// <summary>The sampler every page is read with. It exists once the atlas is loaded.</summary>
    public SamplerHandle Sampler => _sampler;

    /// <summary>The width of a page in pixels.</summary>
    public int PageWidth(int page) => _pages[page].Width;

    /// <summary>The height of a page in pixels.</summary>
    public int PageHeight(int page) => _pages[page].Height;

    /// <summary>The texture of a page. It exists once the atlas is loaded.</summary>
    public TextureHandle PageTexture(int page) => _textures[page];

    /// <summary>Finds a frame by its name, which is the image's path in the atlas without the extension.</summary>
    public bool TryGetFrame(string name, out SpriteFrame frame) => _frames.TryGetValue(name, out frame);

    internal void Upload()
    {
        if (_uploaded)
        {
            return;
        }

        var textures = new List<TextureHandle>(_pages.Length);
        try
        {
            foreach (var page in _pages)
            {
                var format = page.IsSrgb ? TextureFormat.Rgba8UnormSrgb : TextureFormat.Rgba8Unorm;
                var texture = _device.CreateTexture(new TextureDescriptor((uint)page.Width, (uint)page.Height, format, TextureUsage.TextureBinding | TextureUsage.CopyDst, 1, (uint)page.Mips.Count, "sprite atlas page"));
                textures.Add(texture);
                for (var level = 0; level < page.Mips.Count; level++)
                {
                    var width = Math.Max(1, page.Width >> level);
                    var height = Math.Max(1, page.Height >> level);
                    _device.Queue.WriteTexture(texture, new TextureWriteRegion((uint)level, 0, 0, (uint)width, (uint)height, (uint)width * 4), page.Mips[level]);
                }
            }

            var filter = Filtering == SpriteFiltering.Pixel ? FilterMode.Nearest : FilterMode.Linear;
            _sampler = _device.CreateSampler(new SamplerDescriptor
            {
                MagFilter = filter,
                MinFilter = filter,
                MipmapFilter = filter,
                AddressModeU = AddressMode.ClampToEdge,
                AddressModeV = AddressMode.ClampToEdge,
                Label = "sprite atlas sampler",
            });
        }
        catch
        {
            foreach (var texture in textures)
            {
                _device.Destroy(texture);
            }

            throw;
        }

        _textures = textures.ToArray();
        _uploaded = true;
    }

    internal void Release()
    {
        if (!_uploaded)
        {
            return;
        }

        foreach (var texture in _textures)
        {
            _device.Destroy(texture);
        }

        _device.Destroy(_sampler);
        _textures = [];
        _sampler = default;
        _uploaded = false;
    }
}

/// <summary>A sprite as an Asset (ADR 0023): one frame of an atlas, loaded as a Sub-asset of the atlas file.</summary>
[UnstableApi]
public sealed class SpriteAsset
{
    internal SpriteAsset(string name, SpriteAtlas atlas, SpriteFrame frame)
    {
        Name = name;
        Atlas = atlas;
        Frame = frame;
    }

    /// <summary>The frame's name in its atlas.</summary>
    public string Name { get; }

    /// <summary>The atlas the sprite is in, kept loaded for as long as the sprite is.</summary>
    public SpriteAtlas Atlas { get; }

    /// <summary>Where the sprite's pixels are.</summary>
    public SpriteFrame Frame { get; }
}
