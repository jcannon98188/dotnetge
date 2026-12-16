using System;
using System.Globalization;
using System.Linq;
using System.Text;
using DotNetGE.Assets;
using DotNetGE.Content.Build;
using DotNetGE.Content.Cases;
using DotNetGE.Platform.Headless;
using DotNetGE.Rhi;
using DotNetGE.Rhi.Null;

namespace DotNetGE.Graphics.Cases;

/// <summary>
/// A real tilemap through the real pipeline for a Case to look at: a Tiled map and its tileset images in memory are baked by the Content Build, mounted in an Asset Service and loaded by the
/// tilemap loader onto a Device on the null Backend. The Renderer2D and image Cases link this file too. The map is always <c>level.tmj</c> at the root of the content folder.
/// </summary>
internal sealed class TilemapRig
{
    /// <summary>The path of the map the Cases bake.</summary>
    public const string MapPath = "level.tmj";

    /// <summary>The image of the first tileset: 48 by 32 pixels, six tiles of 16 by 16 in three columns and two rows.</summary>
    public const string TilesImage = "tiles.png";

    /// <summary>The image of the second tileset, for maps that use more than one: 32 by 16 pixels, two tiles of 16 by 16.</summary>
    public const string MoreTilesImage = "more.png";

    public required Device Device { get; init; }

    public required NullBackend Backend { get; init; }

    public required AssetService Assets { get; init; }

    public required TilemapAsset Map { get; init; }

    public static AssetRef<TilemapAsset> Ref => new(AssetId.FromPath(MapPath));

    /// <summary>The content folder with both tileset images in it.</summary>
    public static MemoryFiles Files() => new MemoryFiles().AddPng(TilesImage, 48, 32, 7).AddPng(MoreTilesImage, 32, 16, 11);

    /// <summary>Bakes <paramref name="mapText"/> (the text of a <c>.tmj</c> file) with <paramref name="files"/> as its tileset images and loads it.</summary>
    public static TilemapRig Load(string mapText, MemoryFiles files)
    {
        var request = new BakeRequest { TargetProfile = "win-x64", EngineVersion = "0.1.0" };
        foreach (var source in TiledMapSources.Expand(MapPath, Encoding.UTF8.GetBytes(mapText), files))
        {
            request.Sources.Add(source);
        }

        request.Sets.Add(new AssetSetSource("all.set", MapPath + "\n"));
        request.Importers.Add(new TiledMapImporter(files));
        var baked = ContentBaker.Bake(request);
        var area = new MemoryContentArea(0);
        foreach (var file in baked.Files)
        {
            area.Add(file.Key, file.Value);
        }

        var backend = new NullBackend();
        var device = DeviceFactory.Create(backend);
        var assets = new AssetService(area);
        assets.RegisterLoader(new TilemapLoader(device));
        assets.Mount();
        assets.Load(new AssetSetRef(AssetId.FromPath("all.set")));
        BakedSprites.Settle(assets);
        if (!assets.TryGet(Ref, out var map) || map is null)
        {
            throw new InvalidOperationException("the tilemap did not load: " + assets.GetStatus(AssetId.FromPath(MapPath)).Message);
        }

        return new TilemapRig { Device = device, Backend = backend, Assets = assets, Map = map };
    }

    /// <summary>The text of a map: the projection (<c>orthogonal</c>, <c>isometric</c> or <c>hexagonal</c>), its size in cells and pixels, the tilesets and the layers, each made with the helpers below.</summary>
    public static string MapJson(string orientation, int width, int height, int tileWidth, int tileHeight, string tilesets, string layers, string extra = "") =>
        "{ \"type\": \"map\", \"version\": \"1.10\", \"infinite\": false, \"orientation\": \"" + orientation + "\", \"renderorder\": \"right-down\","
        + " \"width\": " + Num(width) + ", \"height\": " + Num(height) + ", \"tilewidth\": " + Num(tileWidth) + ", \"tileheight\": " + Num(tileHeight) + (extra.Length > 0 ? ", " + extra : string.Empty)
        + ", \"tilesets\": [" + tilesets + "], \"layers\": [" + layers + "] }";

    /// <summary>The first tileset: <see cref="TilesImage"/> cut into 16 by 16 tiles, with the global ids from <paramref name="firstGid"/>.</summary>
    public static string TilesTileset(int firstGid = 1, string extra = "") => TilesetJson(firstGid, TilesImage, 48, 32, 3, 6, extra);

    /// <summary>The second tileset: <see cref="MoreTilesImage"/> cut into 16 by 16 tiles, with the global ids from <paramref name="firstGid"/>.</summary>
    public static string MoreTileset(int firstGid, string extra = "") => TilesetJson(firstGid, MoreTilesImage, 32, 16, 2, 2, extra);

    private static string TilesetJson(int firstGid, string image, int imageWidth, int imageHeight, int columns, int count, string extra) =>
        "{ \"firstgid\": " + Num(firstGid) + ", \"name\": \"" + image + "\", \"tilewidth\": 16, \"tileheight\": 16, \"tilecount\": " + Num(count) + ", \"columns\": " + Num(columns)
        + ", \"margin\": 0, \"spacing\": 0, \"image\": \"" + image + "\", \"imagewidth\": " + Num(imageWidth) + ", \"imageheight\": " + Num(imageHeight) + (extra.Length > 0 ? ", " + extra : string.Empty) + " }";

    /// <summary>A tile layer of <paramref name="gids"/>, row by row from the top-left; the opacity, offset in pixels and tint (<c>#AARRGGBB</c>, or empty for none) are written the way Tiled writes them.</summary>
    public static string Layer(string name, int width, int height, uint[] gids, double opacity = 1, bool visible = true, int offsetX = 0, int offsetY = 0, string tint = "") =>
        "{ \"type\": \"tilelayer\", \"name\": \"" + name + "\", \"width\": " + Num(width) + ", \"height\": " + Num(height) + ", \"visible\": " + (visible ? "true" : "false")
        + ", \"opacity\": " + opacity.ToString("R", CultureInfo.InvariantCulture) + ", \"offsetx\": " + Num(offsetX) + ", \"offsety\": " + Num(offsetY)
        + (tint.Length > 0 ? ", \"tintcolor\": \"" + tint + "\"" : string.Empty) + ", \"data\": [" + string.Join(", ", gids.Select(g => g.ToString(CultureInfo.InvariantCulture))) + "] }";
    private static string Num(int value) => value.ToString(CultureInfo.InvariantCulture);
}
