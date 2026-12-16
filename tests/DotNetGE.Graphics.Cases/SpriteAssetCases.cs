using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using DotNetGE.Assets;
using DotNetGE.Content.Build;
using DotNetGE.Content.Cases;
using DotNetGE.Platform.Headless;
using DotNetGE.Rhi;
using DotNetGE.Rhi.CommandStream;
using DotNetGE.Rhi.Null;
using DotNetGE.Testing.Cases;
using TextureUsage = DotNetGE.Rhi.TextureUsage;

namespace DotNetGE.Graphics.Cases;

/// <summary>The runtime half of sprites and atlases (ADR 0023): the loaders turn baked bytes into Assets, upload the pages and release them.</summary>
public static class SpriteAssetCases
{
    private const string AtlasPath = "sprites/hero.atlas";

    private sealed class Rig
    {
        public required Device Device { get; init; }

        public required NullBackend Backend { get; init; }

        public required AssetService Assets { get; init; }

        public void Settle()
        {
            for (var pumps = 0; pumps < 200; pumps++)
            {
                Assets.Pump();
                if (Assets.LoadingCount == 0 && Assets.IsMountSettled)
                {
                    return;
                }
            }

            throw new InvalidOperationException("the Asset Service was still loading after 200 pumps");
        }

        public static AssetRef<SpriteAsset> Sprite(string name) => new(AssetId.FromPath(AtlasPath, name));
    }

    private static Rig Load(string atlasText, TextureCompression compression, MemoryFiles files)
    {
        var request = new BakeRequest { TargetProfile = "win-x64", EngineVersion = "0.1.0", TextureCompression = compression };
        foreach (var source in AtlasSources.Expand(AtlasPath, Encoding.UTF8.GetBytes(atlasText), files))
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

        var backend = new NullBackend();
        var device = DeviceFactory.Create(backend);
        var assets = new AssetService(area);
        assets.RegisterLoader(new SpriteAtlasLoader(device));
        assets.RegisterLoader(new SpriteLoader());
        assets.Mount();
        var rig = new Rig { Device = device, Backend = backend, Assets = assets };
        assets.Load(new AssetSetRef(AssetId.FromPath("all.set")));
        rig.Settle();
        return rig;
    }

    private static MemoryFiles TwoImages() => new MemoryFiles().AddPng("sprites/a.png", 20, 12, 1).AddPng("sprites/b.png", 9, 17, 2);

    [Case]
    public static void A_loaded_sprite_knows_its_frame_and_where_it_sits_in_the_page()
    {
        var rig = Load("{ \"images\": [\"sprites/\"], \"padding\": 2, \"sprites\": { \"sprites/b\": { \"pivot\": [0, 1], \"border\": [1, 2, 3, 4] } } }", TextureCompression.None, TwoImages());

        Assert.True(rig.Assets.TryGet(Rig.Sprite("sprites/b"), out var sprite), "the sprite did not load");
        Assert.Equal("sprites/b", sprite!.Name);
        var frame = sprite.Frame;
        Assert.Equal(9, frame.OriginalWidth);
        Assert.Equal(17, frame.OriginalHeight);
        Assert.Equal(0f, frame.PivotX);
        Assert.Equal(1f, frame.PivotY);
        Assert.SequenceEqual(new[] { 1, 2, 3, 4 }, new[] { frame.BorderLeft, frame.BorderTop, frame.BorderRight, frame.BorderBottom });
        var atlas = sprite.Atlas;
        Assert.Equal(2, atlas.FrameCount);
        Assert.Equal(SpriteFiltering.Smooth, atlas.Filtering);

        // The UV rectangle is the frame's pixels over the page, with v growing downward like the page's rows.
        var pageWidth = (float)atlas.PageWidth(frame.Page);
        var pageHeight = (float)atlas.PageHeight(frame.Page);
        Assert.Near(frame.X / pageWidth, frame.U0, 1e-7f);
        Assert.Near(frame.Y / pageHeight, frame.V0, 1e-7f);
        Assert.Near((frame.X + frame.Width) / pageWidth, frame.U1, 1e-7f);
        Assert.Near((frame.Y + frame.Height) / pageHeight, frame.V1, 1e-7f);
        Assert.False(atlas.TryGetFrame("sprites/missing", out _));
        Assert.True(atlas.TryGetFrame("sprites/a", out var other));
        Assert.Equal(20, other.OriginalWidth);
    }

    [Case]
    public static void A_smooth_atlas_page_is_uploaded_as_sRGB_with_every_mip_and_a_linear_sampler()
    {
        var rig = Load("{ \"images\": [\"sprites/\"] }", TextureCompression.None, TwoImages());
        Assert.True(rig.Assets.TryGet(Rig.Sprite("sprites/a"), out var sprite), "the sprite did not load");
        var atlas = sprite!.Atlas;

        rig.Device.EndFrame();
        var frame = rig.Backend.LastFrame;

        var textures = frame.Of(Opcode.CreateTexture);
        Assert.Equal(atlas.PageCount, textures.Count);
        var created = textures[0];
        Assert.Equal((uint)TextureFormat.Rgba8UnormSrgb, created.U32("format"));
        Assert.Equal((uint)atlas.PageWidth(0), created.U32("width"));
        Assert.Equal((uint)atlas.PageHeight(0), created.U32("height"));
        var mips = created.U32("mipLevels");
        Assert.True(mips > 1, "a smooth page has a mip chain");
        Assert.True(((TextureUsage)created.U32("usage")).HasFlag(TextureUsage.TextureBinding | TextureUsage.CopyDst), "the page is sampled and written");

        var writes = frame.Of(Opcode.WriteTexture);
        Assert.Equal((int)mips, writes.Count);
        for (var level = 0; level < writes.Count; level++)
        {
            var width = Math.Max(1u, (uint)atlas.PageWidth(0) >> level);
            Assert.Equal((uint)level, writes[level].U32("mipLevel"));
            Assert.Equal(width, writes[level].U32("width"));
            Assert.Equal(width * 4, writes[level].U32("bytesPerRow"));
        }

        var samplers = frame.Of(Opcode.CreateSampler);
        Assert.Equal(1, samplers.Count);
        Assert.Equal((uint)FilterMode.Linear, samplers[0].U32("magFilter"));
        Assert.Equal((uint)FilterMode.Linear, samplers[0].U32("minFilter"));
        Assert.Equal((uint)AddressMode.ClampToEdge, samplers[0].U32("addressModeU"));
    }

    [Case]
    public static void A_pixel_atlas_is_sampled_with_nearest_filtering_and_has_no_mips()
    {
        var rig = Load("{ \"preset\": \"pixel\", \"images\": [\"sprites/\"] }", TextureCompression.None, TwoImages());
        Assert.True(rig.Assets.TryGet(Rig.Sprite("sprites/a"), out var sprite), "the sprite did not load");

        rig.Device.EndFrame();
        var frame = rig.Backend.LastFrame;

        Assert.Equal(SpriteFiltering.Pixel, sprite!.Atlas.Filtering);
        Assert.Equal(1u, frame.Of(Opcode.CreateTexture)[0].U32("mipLevels"));
        Assert.Equal(1, frame.Of(Opcode.WriteTexture).Count);
        Assert.Equal((uint)FilterMode.Nearest, frame.Of(Opcode.CreateSampler)[0].U32("magFilter"));
        Assert.Equal((uint)FilterMode.Nearest, frame.Of(Opcode.CreateSampler)[0].U32("minFilter"));
    }

    [Case]
    public static void Unloading_every_sprite_releases_the_atlas_and_destroys_its_pages_and_sampler()
    {
        var rig = Load("{ \"images\": [\"sprites/\"] }", TextureCompression.None, TwoImages());
        Assert.True(rig.Assets.TryGet(Rig.Sprite("sprites/a"), out _), "the sprite did not load");
        rig.Device.EndFrame();

        rig.Assets.Unload(new AssetSetRef(AssetId.FromPath("all.set")));
        rig.Settle();
        for (var i = 0; i < rig.Device.FramesInFlight + 2; i++)
        {
            rig.Device.EndFrame();
        }

        Assert.Equal(1, rig.Backend.Frames.SelectMany(f => f.Of(Opcode.DestroyTexture)).Count());
        Assert.Equal(1, rig.Backend.Frames.SelectMany(f => f.Of(Opcode.DestroySampler)).Count());
    }

    [Case]
    public static void An_atlas_baked_for_block_compression_fails_to_load_and_says_the_RHI_cannot_take_it()
    {
        var files = TwoImages();
        var rig = Load("{ \"images\": [\"sprites/\"] }", TextureCompression.BC, files);

        var status = rig.Assets.GetStatus(AssetId.FromPath(AtlasPath));

        Assert.Equal(AssetState.Failed, status.State);
        Assert.True(status.Message.Contains("BC7", StringComparison.Ordinal), status.Message);
    }

    [Case]
    public static void The_baked_texture_reader_reads_what_the_bakers_writer_writes()
    {
        var rng = new SeededRandom(CaseSeed.Use());
        for (var trial = 0; trial < 20; trial++)
        {
            var width = 1 + rng.NextInt(40);
            var height = 1 + rng.NextInt(40);
            var mips = new List<byte[]>();
            for (int w = width, h = height; ; w = Math.Max(1, w / 2), h = Math.Max(1, h / 2))
            {
                var level = new byte[w * h * 4];
                for (var i = 0; i < level.Length; i++)
                {
                    level[i] = (byte)rng.NextInt(256);
                }

                mips.Add(level);
                if (w == 1 && h == 1)
                {
                    break;
                }
            }

            var srgb = rng.NextInt(2) == 0;
            var bytes = new BakedTexture(BakedTextureFormat.Rgba8, srgb, width, height, mips).ToBytes();

            var read = BakedTextureReader.Read(bytes);

            Assert.Equal(width, read.Width);
            Assert.Equal(height, read.Height);
            Assert.Equal(srgb, read.IsSrgb);
            Assert.Equal(mips.Count, read.Mips.Count);
            for (var level = 0; level < mips.Count; level++)
            {
                Assert.True(mips[level].AsSpan().SequenceEqual(read.Mips[level]), $"mip {level} differs (trial {trial})");
            }
        }

        Assert.Throws<System.IO.InvalidDataException>(() => BakedTextureReader.Read([1, 2, 3, 4]));
    }
}
