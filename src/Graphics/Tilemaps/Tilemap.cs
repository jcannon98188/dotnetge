using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;
using DotNetGE.Assets;
using DotNetGE.Ecs;
using DotNetGE.Rhi;

namespace DotNetGE.Graphics;

/// <summary>The projection of a tile grid, as Tiled names it.</summary>
[UnstableApi]
public enum TilemapOrientation : byte
{
    /// <summary>Square cells in rows and columns.</summary>
    Orthogonal = 0,

    /// <summary>Diamond cells: a cell's right neighbour is half a tile to the right and half a tile down.</summary>
    Isometric = 1,

    /// <summary>Hexagonal cells in staggered rows or columns.</summary>
    Hexagonal = 2,
}

/// <summary>The order a layer's cells are drawn in, which decides which of two overlapping tiles is on top.</summary>
[UnstableApi]
public enum TilemapRenderOrder : byte
{
    /// <summary>Left to right along each row, rows from the top down.</summary>
    RightDown = 0,

    /// <summary>Left to right along each row, rows from the bottom up.</summary>
    RightUp = 1,

    /// <summary>Right to left along each row, rows from the top down.</summary>
    LeftDown = 2,

    /// <summary>Right to left along each row, rows from the bottom up.</summary>
    LeftUp = 3,
}

/// <summary>Which axis of a hexagonal grid is staggered.</summary>
[UnstableApi]
public enum TilemapStaggerAxis : byte
{
    /// <summary>Alternate columns are shifted down: flat-topped hexagons.</summary>
    X = 0,

    /// <summary>Alternate rows are shifted right: pointy-topped hexagons.</summary>
    Y = 1,
}

/// <summary>Which rows or columns of a hexagonal grid are shifted.</summary>
[UnstableApi]
public enum TilemapStaggerIndex : byte
{
    /// <summary>The odd rows or columns (counting the first as 0) are shifted.</summary>
    Odd = 0,

    /// <summary>The even rows or columns are shifted.</summary>
    Even = 1,
}

/// <summary>The set of texture pages a batch of quads samples from, one page per bind: an atlas has its pages and a tilemap has one per tileset. The 2D Renderer batches by page.</summary>
[UnstableApi]
public interface ISampledPages
{
    /// <summary>How many pages there are.</summary>
    int PageCount { get; }

    /// <summary>The sampler every page is read with.</summary>
    SamplerHandle Sampler { get; }

    /// <summary>The texture of a page.</summary>
    TextureHandle PageTexture(int page);
}

/// <summary>How a tile's image is turned in its cell, as the Tiled flip flags say. The diagonal flip is applied first, then the horizontal, then the vertical.</summary>
[Flags]
[UnstableApi]
public enum TileFlip : byte
{
    /// <summary>The tile as drawn in its tileset.</summary>
    None = 0,

    /// <summary>Mirrored left to right.</summary>
    Horizontal = 1,

    /// <summary>Mirrored top to bottom.</summary>
    Vertical = 2,

    /// <summary>Mirrored about the diagonal from the top-left to the bottom-right (a transpose); with the other two it makes the quarter turns.</summary>
    Diagonal = 4,
}

/// <summary>A global tile id taken apart: which tileset, which tile of it, and how the tile is flipped.</summary>
/// <param name="Tileset">The index into <see cref="TilemapAsset.Tilesets"/>.</param>
/// <param name="LocalId">The tile's index within the tileset, counting along its rows from the top-left.</param>
/// <param name="Flip">The flip flags.</param>
[UnstableApi]
public readonly record struct TileRef(int Tileset, int LocalId, TileFlip Flip);

/// <summary>One tileset of a <see cref="TilemapAsset"/>: a grid of equally sized tiles cut from one image, which is the texture page the tiles sample.</summary>
[UnstableApi]
public sealed class Tileset
{
    internal Tileset(TilesetData data)
    {
        FirstGid = data.FirstGid;
        TileWidth = data.TileWidth;
        TileHeight = data.TileHeight;
        Columns = data.Columns;
        TileCount = data.TileCount;
        Margin = data.Margin;
        Spacing = data.Spacing;
        OffsetX = data.OffsetX;
        OffsetY = data.OffsetY;
        ImageWidth = data.ImageWidth;
        ImageHeight = data.ImageHeight;
    }

    /// <summary>The global tile id of the first tile.</summary>
    public uint FirstGid { get; }

    /// <summary>The width of a tile in pixels.</summary>
    public int TileWidth { get; }

    /// <summary>The height of a tile in pixels.</summary>
    public int TileHeight { get; }

    /// <summary>How many tiles are in a row of the image.</summary>
    public int Columns { get; }

    /// <summary>How many tiles there are.</summary>
    public int TileCount { get; }

    /// <summary>Pixels between the image's edge and the first tile.</summary>
    public int Margin { get; }

    /// <summary>Pixels between two tiles.</summary>
    public int Spacing { get; }

    /// <summary>Pixels the tile is drawn to the right of where its cell's bottom-left corner puts it.</summary>
    public int OffsetX { get; }

    /// <summary>Pixels the tile is drawn below where its cell's bottom-left corner puts it (Y grows downward in the map's pixels).</summary>
    public int OffsetY { get; }

    /// <summary>The width of the tileset's image.</summary>
    public int ImageWidth { get; }

    /// <summary>The height of the tileset's image.</summary>
    public int ImageHeight { get; }

    /// <summary>The texture rectangle of a tile: left U, top V, right U and bottom V (V grows downward like the image's rows).</summary>
    public Vector4 TileUv(int localId)
    {
        var column = localId % Columns;
        var row = localId / Columns;
        var left = Margin + (column * (TileWidth + Spacing));
        var top = Margin + (row * (TileHeight + Spacing));
        return new Vector4((float)left / ImageWidth, (float)top / ImageHeight, (float)(left + TileWidth) / ImageWidth, (float)(top + TileHeight) / ImageHeight);
    }
}

/// <summary>One tile layer of a <see cref="TilemapAsset"/>: a grid of global tile ids and how the layer is shown.</summary>
[UnstableApi]
public sealed class TileLayer
{
    private readonly uint[] _gids;
    private readonly int _width;

    internal TileLayer(TileLayerData data, int width)
    {
        _width = width;
        Name = data.Name;
        Visible = data.Visible;
        Opacity = data.Opacity;
        OffsetX = data.OffsetX;
        OffsetY = data.OffsetY;
        Tint = TilemapColor.ToLinear(data.Tint);
        _gids = data.Gids;
    }

    /// <summary>The layer's name in the map.</summary>
    public string Name { get; }

    /// <summary>False when the layer, or a group it is in, is hidden: it is not drawn.</summary>
    public bool Visible { get; }

    /// <summary>How opaque the layer is, 0 to 1; it multiplies the alpha of the tint.</summary>
    public float Opacity { get; }

    /// <summary>Pixels the layer is shifted to the right.</summary>
    public float OffsetX { get; }

    /// <summary>Pixels the layer is shifted down.</summary>
    public float OffsetY { get; }

    /// <summary>The layer's tint colour as linear red, green, blue and alpha; white leaves the tiles as they are.</summary>
    public Vector4 Tint { get; }

    /// <summary>The global tile id of a cell: 0 is empty and the top bits are flip flags.</summary>
    public uint GidAt(int column, int row) => _gids[(row * _width) + column];

    /// <summary>Every cell's global tile id, row by row from the top-left.</summary>
    public ReadOnlySpan<uint> Gids => _gids;
}

/// <summary>Converts the 0xAARRGGBB colours Tiled writes (sRGB) into the linear colours the renderer multiplies.</summary>
internal static class TilemapColor
{
    public static Vector4 ToLinear(uint argb)
    {
        var a = ((argb >> 24) & 0xFF) / 255f;
        return new Vector4(ChannelToLinear((argb >> 16) & 0xFF), ChannelToLinear((argb >> 8) & 0xFF), ChannelToLinear(argb & 0xFF), a);
    }

    private static float ChannelToLinear(uint value)
    {
        var s = value / 255f;
        return s <= 0.04045f ? s / 12.92f : MathF.Pow((s + 0.055f) / 1.055f, 2.4f);
    }
}

/// <summary>
/// A loaded tilemap (ADR 0023): tile layers over tilesets in an orthogonal, isometric or hexagonal grid, with the occluder polygons the map's author drew. Tiles are not Entities and the map is
/// not edited at run time. Each tileset's image is a texture page on the Device, sampled without filtering.
/// </summary>
[UnstableApi]
public sealed class TilemapAsset : ISampledPages
{
    private readonly Device _device;
    private readonly BakedTextureData[] _pages;
    private readonly Tileset[] _tilesets;
    private readonly TileLayer[] _layers;
    private readonly Vector2[][] _occluders;
    private TextureHandle[] _textures = [];
    private SamplerHandle _sampler;
    private bool _uploaded;

    internal TilemapAsset(Device device, TilemapData data, BakedTextureData[] pages)
    {
        _device = device;
        _pages = pages;
        Orientation = (TilemapOrientation)data.Orientation;
        RenderOrder = (TilemapRenderOrder)data.RenderOrder;
        StaggerAxis = (TilemapStaggerAxis)data.StaggerAxis;
        StaggerIndex = (TilemapStaggerIndex)data.StaggerIndex;
        Width = data.Width;
        Height = data.Height;
        TileWidth = data.TileWidth;
        TileHeight = data.TileHeight;
        HexSideLength = data.HexSideLength;
        _tilesets = new Tileset[data.Tilesets.Count];
        for (var i = 0; i < _tilesets.Length; i++)
        {
            _tilesets[i] = new Tileset(data.Tilesets[i]);
        }

        _layers = new TileLayer[data.Layers.Count];
        for (var i = 0; i < _layers.Length; i++)
        {
            _layers[i] = new TileLayer(data.Layers[i], data.Width);
        }

        _occluders = new Vector2[data.Occluders.Count][];
        for (var i = 0; i < _occluders.Length; i++)
        {
            var flat = data.Occluders[i];
            var polygon = new Vector2[flat.Length / 2];
            for (var p = 0; p < polygon.Length; p++)
            {
                polygon[p] = new Vector2(flat[p * 2], flat[(p * 2) + 1]);
            }

            _occluders[i] = polygon;
        }
    }

    /// <summary>The grid's projection.</summary>
    public TilemapOrientation Orientation { get; }

    /// <summary>The order each layer's cells are drawn in.</summary>
    public TilemapRenderOrder RenderOrder { get; }

    /// <summary>For a hexagonal map, which axis is staggered.</summary>
    public TilemapStaggerAxis StaggerAxis { get; }

    /// <summary>For a hexagonal map, whether the odd or the even rows or columns are shifted.</summary>
    public TilemapStaggerIndex StaggerIndex { get; }

    /// <summary>The map's width in cells.</summary>
    public int Width { get; }

    /// <summary>The map's height in cells.</summary>
    public int Height { get; }

    /// <summary>The grid's cell width in pixels.</summary>
    public int TileWidth { get; }

    /// <summary>The grid's cell height in pixels.</summary>
    public int TileHeight { get; }

    /// <summary>For a hexagonal map, the length in pixels of a hexagon's side along the staggered axis.</summary>
    public int HexSideLength { get; }

    /// <summary>The tilesets, in increasing order of first tile id.</summary>
    public IReadOnlyList<Tileset> Tilesets => _tilesets;

    /// <summary>The tile layers, in the order they are drawn (bottom first).</summary>
    public IReadOnlyList<TileLayer> Layers => _layers;

    /// <summary>The occluder polygons, each a list of corners in the map's pixels (origin top-left, Y down).</summary>
    public IReadOnlyList<IReadOnlyList<Vector2>> Occluders => _occluders;

    /// <inheritdoc />
    public int PageCount => _pages.Length;

    /// <inheritdoc />
    public SamplerHandle Sampler => _sampler;

    /// <inheritdoc />
    public TextureHandle PageTexture(int page) => _textures[page];

    /// <summary>Takes a global tile id apart; false for an empty cell (0) or an id no tileset holds.</summary>
    public bool TryResolve(uint gid, out TileRef tile)
    {
        var id = gid & TilemapGid.IdMask;
        if (id != 0)
        {
            for (var i = _tilesets.Length - 1; i >= 0; i--)
            {
                if (id >= _tilesets[i].FirstGid)
                {
                    var local = id - _tilesets[i].FirstGid;
                    if (local < (uint)_tilesets[i].TileCount)
                    {
                        tile = new TileRef(i, (int)local, FlipOf(gid));
                        return true;
                    }

                    break;
                }
            }
        }

        tile = default;
        return false;
    }

    private static TileFlip FlipOf(uint gid)
    {
        var flip = TileFlip.None;
        if ((gid & TilemapGid.FlipHorizontal) != 0)
        {
            flip |= TileFlip.Horizontal;
        }

        if ((gid & TilemapGid.FlipVertical) != 0)
        {
            flip |= TileFlip.Vertical;
        }

        if ((gid & TilemapGid.FlipDiagonal) != 0)
        {
            flip |= TileFlip.Diagonal;
        }

        return flip;
    }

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
                var texture = _device.CreateTexture(new TextureDescriptor((uint)page.Width, (uint)page.Height, TextureFormat.Rgba8UnormSrgb, TextureUsage.TextureBinding | TextureUsage.CopyDst, 1, 1, "tileset page"));
                textures.Add(texture);
                _device.Queue.WriteTexture(texture, new TextureWriteRegion(0, 0, 0, (uint)page.Width, (uint)page.Height, (uint)page.Width * 4), page.Mips[0]);
            }

            _sampler = _device.CreateSampler(new SamplerDescriptor
            {
                MagFilter = FilterMode.Nearest,
                MinFilter = FilterMode.Nearest,
                MipmapFilter = FilterMode.Nearest,
                AddressModeU = AddressMode.ClampToEdge,
                AddressModeV = AddressMode.ClampToEdge,
                Label = "tileset sampler",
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

/// <summary>Loads the <c>tilemap</c> Asset kind (ADR 0023): decodes the grid, layers and tileset pages on the load path and uploads the pages to the Device. Tileset pages are baked uncompressed.</summary>
[UnstableApi]
public sealed class TilemapLoader(Device device) : AssetLoader<TilemapAsset>
{
    /// <inheritdoc />
    public override string Kind => "tilemap";

    /// <inheritdoc />
    public override TilemapAsset Decode(AssetDecodeContext context)
    {
        var data = TilemapFormat.Read(context.Data.ToArray());
        var pages = new BakedTextureData[data.Tilesets.Count];
        for (var i = 0; i < pages.Length; i++)
        {
            var tileset = data.Tilesets[i];
            var page = BakedTextureReader.Read(tileset.Page);
            if (page.Format != BakedPixelFormat.Rgba8)
            {
                throw new InvalidDataException($"Tileset {i} is baked as {page.Format}; tileset pages are baked uncompressed.");
            }

            if (page.Width != tileset.ImageWidth || page.Height != tileset.ImageHeight || page.Mips.Count < 1 || page.Mips[0].Length != (long)page.Width * page.Height * 4)
            {
                throw new InvalidDataException($"Tileset {i}'s texture does not match its image size of {tileset.ImageWidth}x{tileset.ImageHeight}.");
            }

            if (tileset.Columns <= 0 || tileset.TileCount <= 0 || (i > 0 && tileset.FirstGid <= data.Tilesets[i - 1].FirstGid))
            {
                throw new InvalidDataException($"Tileset {i} has no tiles or does not follow the tileset before it.");
            }

            pages[i] = page;
        }

        var asset = new TilemapAsset(device, data, pages);
        foreach (var layer in asset.Layers)
        {
            foreach (var gid in layer.Gids)
            {
                if ((gid & TilemapGid.IdMask) != 0 && !asset.TryResolve(gid, out _))
                {
                    throw new InvalidDataException($"The layer '{layer.Name}' uses the tile id {gid & TilemapGid.IdMask}, which no tileset holds.");
                }
            }
        }

        return asset;
    }

    /// <inheritdoc />
    public override void Upload(TilemapAsset asset) => asset.Upload();

    /// <inheritdoc />
    public override void Release(TilemapAsset asset) => asset.Release();
}

/// <summary>
/// A Tilemap is a Component on an Entity that also has a <see cref="DotNetGE.Transforms.WorldTransform"/>: it draws a tilemap Asset with its top-left corner at the Entity's origin, the map
/// hanging down and to the right in the Entity's XY plane (ADR 0010; the foundation owns it like <see cref="Sprite"/>). A Tilemap whose asset has not loaded is not drawn.
/// </summary>
[Component]
[UnstableApi]
public partial struct Tilemap
{
    /// <summary>The tilemap to draw.</summary>
    public AssetRef<TilemapAsset> Map;

    /// <summary>A colour multiplied into every tile, as linear red, green, blue and alpha.</summary>
    public Vector4 Tint;

    /// <summary>Like <see cref="Sprite.SortLayer"/>: the layers of the map draw among the sprites by this, then by depth.</summary>
    public int SortLayer;

    /// <summary>The render layer, 0 to 31, that a <see cref="Camera"/>'s <see cref="Camera.LayerMask"/> selects on.</summary>
    public byte RenderLayer;

    /// <summary>How many tile pixels make up one world unit; at 0 or less the tilemap uses <see cref="Sprite.DefaultPixelsPerUnit"/>.</summary>
    public float PixelsPerUnit;

    /// <summary>An opaque tilemap on layer 0 that shows <paramref name="map"/> at <see cref="Sprite.DefaultPixelsPerUnit"/>.</summary>
    public static Tilemap Create(AssetRef<TilemapAsset> map) => new()
    {
        Map = map,
        Tint = Vector4.One,
        PixelsPerUnit = Sprite.DefaultPixelsPerUnit,
    };
}
