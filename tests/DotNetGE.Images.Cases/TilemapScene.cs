using System;
using System.Globalization;
using System.Linq;
using System.Numerics;
using System.Text;
using DotNetGE.Assets;
using DotNetGE.Content.Build;
using DotNetGE.Content.Cases;
using DotNetGE.Graphics;
using DotNetGE.Graphics.Cases;
using DotNetGE.Platform.Headless;
using DotNetGE.Renderer2D;
using DotNetGE.Rhi;
using DotNetGE.Testing.Cases;
using TextureUsage = DotNetGE.Rhi.TextureUsage;

namespace DotNetGE.Images.Cases;

/// <summary>
/// The tilemaps' pictures (ADR 0010, ADR 0020): a Tiled map in each projection and its tileset image in memory, baked by the Content Build, loaded by the tilemap loader onto the Vulkan Device and
/// drawn by the <see cref="SpriteRenderer"/> with the sprite shader compiled by our own Shader Compiler.
/// </summary>
/// <remarks>
/// Every tile is a solid colour (or, for the orthogonal map's flip rows, four coloured quadrants), the camera shows 8 pixels to a world unit and a map pixel is 1 pixel on the target, so every tile
/// edge falls on a whole target pixel and the Cases read the colour of a pixel from the map's geometry worked out by hand (see <see cref="TilemapCases"/>), never from the picture.
/// <list type="bullet">
/// <item><description>Orthogonal: 4 by 3 cells of 16 by 16, the map 64 by 48 on a 64 by 64 target, its top-left corner 8 pixels down. Row 0 is four solid tiles, rows 1 and 2 the quadrant tile in each of the eight flip combinations.</description></item>
/// <item><description>Isometric: 3 by 3 cells of 32 by 16, the map 96 by 48 on a 96 by 64 target; cells overlap, later cells on top.</description></item>
/// <item><description>Hexagonal (pointy-top, odd rows shifted): 3 by 3 cells of 32 by 24 with a side of 8, the map 112 by 56 on a 128 by 64 target; each row overlaps the one above by 8 pixels, later rows on top.</description></item>
/// </list>
/// </remarks>
internal sealed class TilemapScene : Scene
{
    private const uint FlipH = 0x80000000;
    private const uint FlipV = 0x40000000;
    private const uint FlipD = 0x20000000;

    public static readonly Rgba White = new(255, 255, 255, 255);
    public static readonly Rgba Red = new(255, 0, 0, 255);
    public static readonly Rgba Green = new(0, 255, 0, 255);
    public static readonly Rgba Blue = new(0, 0, 255, 255);
    public static readonly Rgba Yellow = new(255, 255, 0, 255);
    public static readonly Rgba Black = new(0, 0, 0, 255);

    /// <summary>The colour the camera clears to, which no tile has: magenta.</summary>
    public static readonly Rgba Magenta = new(255, 0, 255, 255);

    private const int PixelsPerUnit = 8;

    private readonly string _mapJson;
    private readonly byte[] _tileset;
    private readonly int _tilesetWidth;
    private readonly int _tilesetHeight;
    private readonly Vector3 _origin;

    private TilemapScene(string name, int width, int height, string mapJson, byte[] tileset, int tilesetWidth, int tilesetHeight, Vector3 origin, int mapPixelsX, int mapPixelsY)
        : base(name, "(the sprite shader)", width, height, Magenta)
    {
        _mapJson = mapJson;
        _tileset = tileset;
        _tilesetWidth = tilesetWidth;
        _tilesetHeight = tilesetHeight;
        _origin = origin;
        OffsetX = (width - mapPixelsX) / 2;
        OffsetY = (height - mapPixelsY) / 2;
    }

    /// <summary>Where the map's top-left pixel falls on the target: the map is centred, so each Case adds this to a map pixel.</summary>
    public int OffsetX { get; }

    /// <summary>See <see cref="OffsetX"/>.</summary>
    public int OffsetY { get; }

    /// <summary>The orthogonal map: see the class remarks. Gids 1 to 4 are solid tiles and gid 5 is the quadrant tile (white top-left, red top-right, blue bottom-left, black bottom-right).</summary>
    public static readonly TilemapScene Orthogonal = new(
        "tilemap-orthogonal", 64, 64,
        Map("orthogonal", 4, 3, 16, 16, string.Empty, Tileset(80, 16, 5, 5), Layer(4, 3, [1, 2, 3, 4, 5, 5 | FlipH, 5 | FlipV, 5 | FlipH | FlipV, 5 | FlipD, 5 | FlipD | FlipH, 5 | FlipD | FlipV, 5 | FlipD | FlipH | FlipV])),
        OrthogonalTileset(), 80, 16, new Vector3(-4, 3, 0), 64, 48);

    /// <summary>The isometric map: gids 1 to 4 are 32 by 16 solid tiles.</summary>
    public static readonly TilemapScene Isometric = new(
        "tilemap-isometric", 96, 64,
        Map("isometric", 3, 3, 32, 16, string.Empty, Tileset(128, 16, 4, 4, 32, 16), Layer(3, 3, [1, 2, 3, 2, 3, 4, 3, 4, 1])),
        Strip(32, 16, Red, Green, Blue, Yellow), 128, 16, new Vector3(-6, 3, 0), 96, 48);

    /// <summary>The hexagonal map: gids 1 to 4 are 32 by 24 solid tiles.</summary>
    public static readonly TilemapScene Hexagonal = new(
        "tilemap-hexagonal", 128, 64,
        Map("hexagonal", 3, 3, 32, 24, "\"hexsidelength\": 8, \"staggeraxis\": \"y\", \"staggerindex\": \"odd\"", Tileset(128, 24, 4, 4, 32, 24), Layer(3, 3, [1, 2, 3, 2, 3, 4, 3, 4, 1])),
        Strip(32, 24, Red, Green, Blue, Yellow), 128, 24, new Vector3(-7, 3.5f, 0), 112, 56);

    /// <inheritdoc />
    public override byte[] Render(ImageContext context)
    {
        var device = context.Device;
        var assets = Load(device);
        var path = TilemapPath;
        if (!assets.TryGet(new AssetRef<TilemapAsset>(AssetId.FromPath(path)), out var map) || map is null)
        {
            throw new CaseAssertionException($"{Name}: the map did not load: {assets.GetStatus(AssetId.FromPath(path)).Message}");
        }

        var shader = new ShaderModuleDescriptor(ShaderFormat.SpirV, Shaders.SpirvOf("sprites", SpriteShader.Wgsl), "sprites");
        using var renderer = new SpriteRenderer(device, shader, TextureFormat.Rgba8UnormSrgb);
        var target = device.CreateTexture(new TextureDescriptor((uint)Width, (uint)Height, TextureFormat.Rgba8UnormSrgb, TextureUsage.RenderAttachment | TextureUsage.CopySrc, Label: Name));

        var camera = Camera.Orthographic(4);
        camera.ClearColor = new Vector4(1, 0, 1, 1);
        var identity = new DotNetGE.Transforms.WorldTransform { Matrix = Matrix4x4.Identity };
        var candidate = new TilemapCandidate(1, Matrix4x4.CreateTranslation(_origin), map, new Vector4(1, 1, 1, 1), 0, 0, PixelsPerUnit);

        var encoder = device.CreateCommandEncoder(Name);
        var stats = renderer.Record(encoder, new SpriteRenderTarget(target, (uint)Width, (uint)Height), [new SpriteCameraInput(camera, identity, 1)], [], [candidate]);
        encoder.Finish();
        device.Queue.Submit(encoder);
        Assert.True(stats.Passes == 1 && stats.Sprites > 0, $"{Name}: the renderer drew {stats} but should have made 1 pass over the map's tiles");
        return ReadBack(device, target);
    }

    private const string TilemapPath = "level.tmj";

    private AssetService Load(Device device)
    {
        var files = new MemoryFiles().AddRgba("tiles.png", _tilesetWidth, _tilesetHeight, _tileset);
        var request = new BakeRequest { TargetProfile = "win-x64", EngineVersion = "0.1.0" };
        foreach (var source in TiledMapSources.Expand(TilemapPath, Encoding.UTF8.GetBytes(_mapJson), files))
        {
            request.Sources.Add(source);
        }

        request.Sets.Add(new AssetSetSource("all.set", TilemapPath + "\n"));
        request.Importers.Add(new TiledMapImporter(files));
        var baked = ContentBaker.Bake(request);
        var area = new MemoryContentArea(0);
        foreach (var file in baked.Files)
        {
            area.Add(file.Key, file.Value);
        }

        var assets = new AssetService(area);
        assets.RegisterLoader(new TilemapLoader(device));
        assets.Mount();
        assets.Load(new AssetSetRef(AssetId.FromPath("all.set")));
        BakedSprites.Settle(assets);
        return assets;
    }

    private static string Num(int value) => value.ToString(CultureInfo.InvariantCulture);

    private static string Map(string orientation, int width, int height, int tileWidth, int tileHeight, string extra, string tileset, string layer) =>
        "{ \"type\": \"map\", \"version\": \"1.10\", \"infinite\": false, \"orientation\": \"" + orientation + "\", \"renderorder\": \"right-down\", \"width\": " + Num(width) + ", \"height\": " + Num(height)
        + ", \"tilewidth\": " + Num(tileWidth) + ", \"tileheight\": " + Num(tileHeight) + (extra.Length > 0 ? ", " + extra : string.Empty) + ", \"tilesets\": [" + tileset + "], \"layers\": [" + layer + "] }";

    private static string Tileset(int imageWidth, int imageHeight, int columns, int count, int tileWidth = 16, int tileHeight = 16) =>
        "{ \"firstgid\": 1, \"name\": \"tiles\", \"tilewidth\": " + Num(tileWidth) + ", \"tileheight\": " + Num(tileHeight) + ", \"tilecount\": " + Num(count) + ", \"columns\": " + Num(columns)
        + ", \"margin\": 0, \"spacing\": 0, \"image\": \"tiles.png\", \"imagewidth\": " + Num(imageWidth) + ", \"imageheight\": " + Num(imageHeight) + " }";

    private static string Layer(int width, int height, uint[] gids) =>
        "{ \"type\": \"tilelayer\", \"name\": \"ground\", \"width\": " + Num(width) + ", \"height\": " + Num(height) + ", \"visible\": true, \"opacity\": 1, \"offsetx\": 0, \"offsety\": 0, \"data\": ["
        + string.Join(", ", gids.Select(g => g.ToString(CultureInfo.InvariantCulture))) + "] }";

    /// <summary>A strip of solid tiles of the given colours, side by side.</summary>
    private static byte[] Strip(int tileWidth, int tileHeight, params Rgba[] colors)
    {
        var width = tileWidth * colors.Length;
        var pixels = new byte[width * tileHeight * 4];
        for (var y = 0; y < tileHeight; y++)
        {
            for (var x = 0; x < width; x++)
            {
                Put(pixels, ((y * width) + x) * 4, colors[x / tileWidth]);
            }
        }

        return pixels;
    }

    /// <summary>Four solid 16 by 16 tiles (red, green, blue, yellow) and a fifth made of 8 by 8 quadrants: white top-left, red top-right, blue bottom-left, black bottom-right.</summary>
    private static byte[] OrthogonalTileset()
    {
        var pixels = Strip(16, 16, Red, Green, Blue, Yellow, White);
        const int width = 80;
        for (var y = 0; y < 16; y++)
        {
            for (var x = 64; x < 80; x++)
            {
                var right = x - 64 >= 8;
                var bottom = y >= 8;
                Put(pixels, ((y * width) + x) * 4, bottom ? (right ? Black : Blue) : (right ? Red : White));
            }
        }

        return pixels;
    }

    private static void Put(byte[] pixels, int at, Rgba color)
    {
        pixels[at] = color.R;
        pixels[at + 1] = color.G;
        pixels[at + 2] = color.B;
        pixels[at + 3] = color.A;
    }
}
