using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using DotNetGE.Assets;
using DotNetGE.Content.Build;
using DotNetGE.Graphics;
using DotNetGE.Platform.Headless;
using DotNetGE.Rhi;

namespace Stress2D.Presentation;

/// <summary>
/// The stress demo's baked Assets, ready to draw: the art of <see cref="StressArt"/> written as PNGs, packed into a pixel-art atlas and baked into a Content Pack by the Content Build (the same bake a Game's build runs, only in
/// memory and at start, so a Launcher carries no content folder), mounted by an <see cref="AssetService"/> whose loaders put the atlas on the Device. Everything is in one atlas, so the whole picture is one texture to the batcher.
/// </summary>
public sealed class StressContent
{
    /// <summary>The path of the atlas in the Content Pack.</summary>
    public const string AtlasPath = "sprites/stress2d.atlas";

    /// <summary>The atlas definition: every image under <c>sprites/</c>, packed as pixel art (nearest sampling, no smoothing).</summary>
    public const string AtlasText = "{ \"preset\": \"pixel\", \"images\": [\"sprites/\"] }";

    private StressContent(SpriteAsset[] swarm, SpriteAsset ball, SpriteAsset panel, SpriteAsset?[] glyphs)
    {
        Swarm = swarm;
        Ball = ball;
        Panel = panel;
        Glyphs = glyphs;
    }

    /// <summary>The frames of the swarm's flipbook, <see cref="StressRules.FlipbookFrames"/> of them.</summary>
    public IReadOnlyList<SpriteAsset> Swarm { get; }

    /// <summary>The ball, white, to be tinted.</summary>
    public SpriteAsset Ball { get; }

    /// <summary>A solid white square to be tinted and stretched: the counter's backing.</summary>
    public SpriteAsset Panel { get; }

    /// <summary>The glyphs of <see cref="StressFont"/>, by index into <see cref="StressFont.Characters"/>; null where the glyph has no ink (the space).</summary>
    public IReadOnlyList<SpriteAsset?> Glyphs { get; }

    /// <summary>The Content Pack the art bakes to, for a Case that looks at the bake itself.</summary>
    /// <param name="preEncode">True for a target that does not encode the linear values the shaders write (<see cref="StressColors"/>): the texels are baked as their sRGB encoding, which the sampler decodes back to the art's colours.</param>
    public static MemoryContentArea Bake(bool preEncode = false)
    {
        var files = new ArtFiles();
        foreach (var image in StressArt.Images())
        {
            files.Add(image.Path, Png.FromRgba(Texels(image.Rgba, preEncode), image.Width, image.Height));
        }

        var request = new BakeRequest { TargetProfile = "win-x64", EngineVersion = "0.1.0", TextureCompression = TextureCompression.None };
        foreach (var source in AtlasSources.Expand(AtlasPath, Encoding.UTF8.GetBytes(AtlasText), files))
        {
            request.Sources.Add(source);
        }

        request.Sets.Add(new AssetSetSource("all.set", AtlasPath + "\n"));
        request.Importers.Add(new AtlasImporter(files));
        request.Importers.Add(new SpriteImporter());
        var baked = ContentBaker.Bake(request);
        var area = new MemoryContentArea(0);
        foreach (var file in baked.Files)
        {
            area.Add(file.Key, file.Value);
        }

        return area;
    }

    /// <summary>Bakes the art, mounts it and loads the atlas and its sprites onto <paramref name="device"/>.</summary>
    /// <exception cref="InvalidOperationException">An Asset did not load.</exception>
    /// <param name="device">The Device the atlas goes on.</param>
    /// <param name="preEncode">True when the target does not encode (<see cref="StressColors.Encodes"/> is false for its format); see <see cref="Bake"/>.</param>
    public static StressContent Load(Device device, bool preEncode = false)
    {
        ArgumentNullException.ThrowIfNull(device);
        var assets = new AssetService(Bake(preEncode));
        assets.RegisterLoader(new SpriteAtlasLoader(device));
        assets.RegisterLoader(new SpriteLoader());
        assets.Mount();
        assets.Load(new AssetSetRef(AssetId.FromPath("all.set")));
        for (var pumps = 0; pumps < 200 && (assets.LoadingCount > 0 || !assets.IsMountSettled); pumps++)
        {
            assets.Pump();
        }

        SpriteAsset Sprite(string name) =>
            assets.TryGet(new AssetRef<SpriteAsset>(AssetId.FromPath(AtlasPath, name)), out var asset) && asset is not null
                ? asset
                : throw new InvalidOperationException($"The sprite '{name}' of the stress demo did not load: {assets.GetStatus(AssetId.FromPath(AtlasPath, name)).Message}");
        var swarm = new SpriteAsset[StressRules.FlipbookFrames];
        for (var i = 0; i < swarm.Length; i++)
        {
            swarm[i] = Sprite(StressArt.SwarmName(i));
        }

        var glyphs = new SpriteAsset?[StressFont.Characters.Length];
        for (var i = 0; i < glyphs.Length; i++)
        {
            glyphs[i] = StressFont.HasInk(i) ? Sprite(StressArt.GlyphName(i)) : null;
        }

        return new StressContent(swarm, Sprite(StressArt.BallName), Sprite(StressArt.PanelName), glyphs);
    }

    private static byte[] Texels(byte[] rgba, bool preEncode)
    {
        if (!preEncode)
        {
            return rgba;
        }

        var encoded = new byte[rgba.Length];
        for (var i = 0; i < rgba.Length; i += 4)
        {
            encoded[i] = StressColors.PreEncode(rgba[i]);
            encoded[i + 1] = StressColors.PreEncode(rgba[i + 1]);
            encoded[i + 2] = StressColors.PreEncode(rgba[i + 2]);
            encoded[i + 3] = rgba[i + 3];
        }

        return encoded;
    }

    /// <summary>A content folder in memory, which is all the atlas importer reads.</summary>
    private sealed class ArtFiles : ISourceFiles
    {
        private readonly Dictionary<string, byte[]> _files = new(StringComparer.Ordinal);

        public ArtFiles Add(string path, byte[] bytes)
        {
            _files[path] = bytes;
            return this;
        }

        public byte[]? Read(string path) => _files.TryGetValue(path, out var bytes) ? bytes : null;

        public IReadOnlyList<string> List(string folder) => _files.Keys.Where(p => p.StartsWith(folder, StringComparison.Ordinal)).OrderBy(p => p, StringComparer.Ordinal).ToArray();
    }

    /// <summary>A PNG writer for RGBA8 images: unfiltered rows in one zlib stream, which is all the baker's decoder needs and the art is a few hundred bytes.</summary>
    private static class Png
    {
        private static readonly uint[] Table = MakeTable();

        public static byte[] FromRgba(byte[] rgba, int width, int height)
        {
            var raw = new byte[height * ((width * 4) + 1)];
            for (var y = 0; y < height; y++)
            {
                Array.Copy(rgba, y * width * 4, raw, (y * ((width * 4) + 1)) + 1, width * 4);
            }

            using var compressed = new MemoryStream();
            using (var zlib = new ZLibStream(compressed, CompressionLevel.Optimal, leaveOpen: true))
            {
                zlib.Write(raw, 0, raw.Length);
            }

            using var file = new MemoryStream();
            file.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
            var header = new byte[13];
            WriteInt(header, 0, width);
            WriteInt(header, 4, height);
            header[8] = 8;
            header[9] = 6;
            Chunk(file, "IHDR", header);
            Chunk(file, "IDAT", compressed.ToArray());
            Chunk(file, "IEND", []);
            return file.ToArray();
        }

        private static void Chunk(MemoryStream file, string type, byte[] data)
        {
            var length = new byte[4];
            WriteInt(length, 0, data.Length);
            file.Write(length);
            var body = new byte[4 + data.Length];
            Encoding.ASCII.GetBytes(type, 0, 4, body, 0);
            Array.Copy(data, 0, body, 4, data.Length);
            file.Write(body);
            var crc = new byte[4];
            WriteInt(crc, 0, (int)Crc(body));
            file.Write(crc);
        }

        private static void WriteInt(byte[] bytes, int offset, int value)
        {
            bytes[offset] = (byte)(value >> 24);
            bytes[offset + 1] = (byte)(value >> 16);
            bytes[offset + 2] = (byte)(value >> 8);
            bytes[offset + 3] = (byte)value;
        }

        private static uint Crc(byte[] bytes)
        {
            var crc = 0xFFFFFFFFu;
            foreach (var b in bytes)
            {
                crc = Table[(crc ^ b) & 0xFF] ^ (crc >> 8);
            }

            return crc ^ 0xFFFFFFFFu;
        }

        private static uint[] MakeTable()
        {
            var table = new uint[256];
            for (uint n = 0; n < 256; n++)
            {
                var c = n;
                for (var k = 0; k < 8; k++)
                {
                    c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
                }

                table[n] = c;
            }

            return table;
        }
    }
}
