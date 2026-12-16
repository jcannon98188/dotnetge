using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using DotNetGE.Assets;
using DotNetGE.Content.Build;
using DotNetGE.Graphics;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Content.Cases;

/// <summary>A content folder in memory, for the atlas importer's reads.</summary>
internal sealed class MemoryFiles : ISourceFiles
{
    private readonly Dictionary<string, byte[]> _files = new(StringComparer.Ordinal);

    public MemoryFiles Add(string path, byte[] bytes)
    {
        _files[path] = bytes;
        return this;
    }

    public MemoryFiles AddPng(string path, int width, int height, int salt) => Add(path, PngWriter.FromRgba(Pixels(width, height, salt), width, height));

    public static byte[] Pixels(int width, int height, int salt)
    {
        var pixels = new byte[width * height * 4];
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                var i = ((y * width) + x) * 4;
                pixels[i] = (byte)((x * 9) + salt);
                pixels[i + 1] = (byte)((y * 13) + salt);
                pixels[i + 2] = (byte)(salt * 5);
                pixels[i + 3] = 255;
            }
        }

        return pixels;
    }

    public byte[]? Read(string path) => _files.TryGetValue(path, out var bytes) ? bytes : null;

    public IReadOnlyList<string> List(string folder) => _files.Keys.Where(p => p.StartsWith(folder, StringComparison.Ordinal)).OrderBy(p => p, StringComparer.Ordinal).ToArray();
}

/// <summary>Importing an <c>.atlas</c>: its text syntax, the pages and frames it bakes, and the sprite Assets it expands into (ADR 0023).</summary>
public static class AtlasImportCases
{
    private const string Atlas = "ui/hud.atlas";

    private static BakeRequest Request(MemoryFiles files, string atlasText, TextureCompression compression)
    {
        var request = new BakeRequest { TargetProfile = "win-x64", EngineVersion = "0.1.0", TextureCompression = compression };
        foreach (var source in AtlasSources.Expand(Atlas, Encoding.UTF8.GetBytes(atlasText), files))
        {
            request.Sources.Add(source);
        }

        request.Sets.Add(new AssetSetSource("all.set", Atlas + "\n"));
        request.Importers.Add(new AtlasImporter(files));
        request.Importers.Add(new SpriteImporter());
        return request;
    }

    private static AtlasData ReadAtlas(BakeResult baked, out AssetService service)
    {
        var area = Harness.AreaOf(baked);
        service = new AssetService(area);
        service.RegisterLoader(new BlobLoader("atlas"));
        service.RegisterLoader(new BlobLoader("sprite"));
        service.Mount();
        service.Load(Harness.Set("all.set"));
        Harness.Settle(service);
        Assert.True(service.TryGet(Harness.Ref(Atlas), out var blob), "the atlas did not load");
        return AtlasFormat.ReadAtlas(blob!.Data);
    }

    [Case]
    public static void An_atlas_definition_reads_comments_trailing_commas_and_defaults()
    {
        var definition = AtlasDefinition.Parse(
            "// the HUD\n{\n  \"images\": [\"ui/icons/\", \"ui/frame.png\",], /* block */\n  \"sprites\": { \"ui/frame\": { \"pivot\": [0, 1], \"border\": [4, 5, 6, 7], }, },\n}\n");

        Assert.Equal(AtlasPreset.Smooth, definition.Preset);
        Assert.Equal(2048, definition.MaxSize);
        Assert.Null(definition.Padding);
        Assert.SequenceEqual(new[] { "ui/icons/", "ui/frame.png" }, definition.Images);
        var frame = definition.Sprites["ui/frame"];
        Assert.Equal(0f, frame.PivotX);
        Assert.Equal(1f, frame.PivotY);
        Assert.SequenceEqual(new[] { 4, 5, 6, 7 }, new[] { frame.BorderLeft, frame.BorderTop, frame.BorderRight, frame.BorderBottom });

        var pixel = AtlasDefinition.Parse("{ \"preset\": \"pixel\", \"padding\": 1, \"maxSize\": 512, \"images\": [\"a.png\"] }");
        Assert.Equal(AtlasPreset.Pixel, pixel.Preset);
        Assert.Equal(1, pixel.Padding);
        Assert.Equal(512, pixel.MaxSize);
    }

    [Case]
    public static void An_atlas_definition_that_is_wrong_says_what_and_where()
    {
        string[][] wrong =
        [
            ["not json at all", "line 1"],
            ["{ \"images\": [\"a.png\"], \"preset\": \"crisp\" }", "preset"],
            ["{ \"images\": [] }", "images"],
            ["{ \"images\": [\"a.png\"], \"maxSize\": 3000 }", "maxSize"],
            ["{ \"images\": [\"a.png\"], \"maxSize\": 16384 }", "maxSize"],
            ["{ \"images\": [\"a.png\"], \"padding\": -1 }", "padding"],
            ["{ \"images\": [\"a.png\"], \"colour\": 1 }", "colour"],
            ["{ \"images\": [\"a.png\"], \"sprites\": { \"a\": { \"pivot\": [1] } } }", "pivot"],
            ["{ \"images\": [\"a.png\"], \"sprites\": { \"a\": { \"border\": [1, 2, 3, -4] } } }", "border"],
            ["{ \"images\": [7] }", "images"],
        ];
        foreach (var (text, mention) in wrong.Select(w => (w[0], w[1])))
        {
            var error = Assert.Throws<AtlasException>(() => AtlasDefinition.Parse(text));
            Assert.True(error.Message.Contains(mention, StringComparison.Ordinal), $"the message for {text} should mention '{mention}': {error.Message}");
        }
    }

    [Case]
    public static void An_atlas_bakes_its_images_and_folders_into_pages_and_named_frames()
    {
        var files = new MemoryFiles()
            .AddPng("ui/icons/heart.png", 10, 12, 1)
            .AddPng("ui/icons/star.png", 14, 9, 2)
            .AddPng("ui/icons/readme.txt", 1, 1, 3)
            .AddPng("ui/frame.png", 20, 20, 4);
        var text = "{ \"images\": [\"ui/icons/\", \"ui/frame.png\"], \"padding\": 2, \"sprites\": { \"ui/frame\": { \"pivot\": [0.25, 0.75], \"border\": [3, 4, 5, 6] } } }";

        var atlas = ReadAtlas(ContentBaker.Bake(Request(files, text, TextureCompression.None)), out _);

        Assert.SequenceEqual(new[] { "ui/frame", "ui/icons/heart", "ui/icons/star" }, atlas.Frames.Select(f => f.Name));
        var frame = atlas.Find("ui/frame")!;
        Assert.Equal(0.25f, frame.PivotX);
        Assert.Equal(0.75f, frame.PivotY);
        Assert.SequenceEqual(new[] { 3, 4, 5, 6 }, new[] { frame.BorderLeft, frame.BorderTop, frame.BorderRight, frame.BorderBottom });
        Assert.Equal(0.5f, atlas.Find("ui/icons/star")!.PivotX);
        Assert.Equal(20, frame.OriginalWidth);

        // Every frame's pixels are on its page, where the frame says, unchanged.
        foreach (var f in atlas.Frames)
        {
            var page = BakedTexture.Parse(atlas.Pages[f.Page]);
            Assert.Equal(BakedTextureFormat.Rgba8, page.Format);
            var source = files.Read(f.Name + ".png")!;
            var expected = PngDecoder.Decode(source);
            for (var y = 0; y < f.Height; y++)
            {
                for (var x = 0; x < f.Width; x++)
                {
                    for (var c = 0; c < 4; c++)
                    {
                        var onPage = page.Mips[0][((((f.Y + y) * page.Width) + f.X + x) * 4) + c];
                        var original = expected.Pixels[((((f.TrimY + y) * expected.Width) + f.TrimX + x) * 4) + c];
                        Assert.Equal(original, onPage, $"{f.Name} ({x}, {y}) channel {c}");
                    }
                }
            }
        }
    }

    [Case]
    public static void A_smooth_atlas_bakes_a_mip_chain_and_a_pixel_atlas_does_not()
    {
        var files = new MemoryFiles().AddPng("a.png", 20, 20, 1);

        var smooth = ReadAtlas(ContentBaker.Bake(Request(files, "{ \"images\": [\"a.png\"] }", TextureCompression.None)), out _);
        var pixel = ReadAtlas(ContentBaker.Bake(Request(files, "{ \"preset\": \"pixel\", \"images\": [\"a.png\"] }", TextureCompression.None)), out _);

        Assert.Equal(AtlasPresetKind.Smooth, smooth.Preset);
        Assert.Equal(AtlasPresetKind.Pixel, pixel.Preset);
        var smoothPage = BakedTexture.Parse(smooth.Pages[0]);
        Assert.True(smoothPage.Mips.Count > 1, "a smooth atlas page has mips");
        Assert.Equal(1, BakedTexture.Parse(pixel.Pages[0]).Mips.Count);
        Assert.True(smoothPage.IsSrgb, "atlas pages are colour");

        // Smooth art bleeds its edge into the padding, pixel art leaves the padding clear.
        var smoothFrame = smooth.Frames[0];
        var pixelFrame = pixel.Frames[0];
        Assert.NotEqual(0, smoothPage.Mips[0][((((smoothFrame.Y - 1) * smoothPage.Width) + smoothFrame.X) * 4) + 3]);
        var pixelPage = BakedTexture.Parse(pixel.Pages[0]);
        Assert.Equal((byte)0, pixelPage.Mips[0][((((pixelFrame.Y - 1) * pixelPage.Width) + pixelFrame.X) * 4) + 3]);
    }

    [Case]
    public static void Under_BC_the_pages_are_BC7_and_every_frame_slot_is_on_the_block_grid()
    {
        var files = new MemoryFiles();
        for (var i = 0; i < 10; i++)
        {
            files.AddPng("s/" + i + ".png", 5 + i, 7 + i, i);
        }

        var atlas = ReadAtlas(ContentBaker.Bake(Request(files, "{ \"images\": [\"s/\"], \"padding\": 2 }", TextureCompression.BC)), out _);

        foreach (var page in atlas.Pages)
        {
            var texture = BakedTexture.Parse(page);
            Assert.Equal(BakedTextureFormat.Bc7, texture.Format);
            Assert.True(texture.Width % 4 == 0 && texture.Height % 4 == 0, "pages hold whole blocks");
        }

        foreach (var frame in atlas.Frames)
        {
            Assert.Equal(0, (frame.X - 2) % 4, frame.Name + " starts on a block");
            Assert.Equal(0, (frame.Y - 2) % 4, frame.Name + " starts on a block");
        }
    }

    [Case]
    public static void An_atlas_names_the_image_it_cannot_find_and_the_one_it_cannot_read()
    {
        var files = new MemoryFiles().Add("bad.png", new byte[] { 1, 2, 3 });

        var missing = Assert.Throws<AtlasException>(() => AtlasSources.Expand(Atlas, Encoding.UTF8.GetBytes("{ \"images\": [\"nope.png\"] }"), files));
        Assert.True(missing.Message.Contains("nope.png", StringComparison.Ordinal), missing.Message);

        var emptyFolder = Assert.Throws<AtlasException>(() => AtlasSources.Expand(Atlas, Encoding.UTF8.GetBytes("{ \"images\": [\"empty/\"] }"), files));
        Assert.True(emptyFolder.Message.Contains("empty/", StringComparison.Ordinal), emptyFolder.Message);

        var broken = Assert.Throws<BakeException>(() => ContentBaker.Bake(Request(files, "{ \"images\": [\"bad.png\"] }", TextureCompression.None)));
        Assert.True(broken.Message.Contains("bad.png", StringComparison.Ordinal), broken.Message);
    }

    [Case]
    public static void Each_frame_becomes_a_sprite_Asset_that_depends_on_its_atlas_and_names_its_frame()
    {
        var files = new MemoryFiles().AddPng("ui/a.png", 8, 8, 1).AddPng("ui/b.png", 6, 9, 2);
        var baked = ContentBaker.Bake(Request(files, "{ \"images\": [\"ui/\"] }", TextureCompression.None));

        var area = Harness.AreaOf(baked);
        var service = new AssetService(area);
        service.RegisterLoader(new BlobLoader("atlas"));
        service.RegisterLoader(new BlobLoader("sprite"));
        service.Mount();
        service.Load(Harness.Set("all.set"));
        Harness.Settle(service);

        var atlasId = AssetId.FromPath(Atlas);
        foreach (var name in new[] { "ui/a", "ui/b" })
        {
            var id = AssetId.FromPath(Atlas, name);
            Assert.True(service.TryGet(new AssetRef<Blob>(id), out var sprite), name + " did not load");
            Assert.Equal("sprite", sprite!.Kind);
            Assert.SequenceEqual(new[] { atlasId }, sprite.Dependencies);
            Assert.Equal(name, AtlasFormat.ReadSprite(sprite.Data));
        }
    }

    [Case]
    public static void Baking_an_atlas_twice_is_byte_identical_and_a_changed_image_changes_the_build()
    {
        var files = new MemoryFiles().AddPng("a.png", 12, 12, 1).AddPng("b.png", 7, 15, 2);
        var text = "{ \"images\": [\"a.png\", \"b.png\"] }";

        var first = ContentBaker.Bake(Request(files, text, TextureCompression.None));
        var second = ContentBaker.Bake(Request(files, text, TextureCompression.None));
        Assert.Equal(first.BuildId, second.BuildId);
        foreach (var (name, bytes) in first.Files)
        {
            Assert.True(bytes.AsSpan().SequenceEqual(second.Files[name]), name + " differs between two bakes of the same atlas");
        }

        files.AddPng("b.png", 7, 15, 3);
        var changed = ContentBaker.Bake(Request(files, text, TextureCompression.None));
        Assert.NotEqual(first.BuildId, changed.BuildId);
    }

    [Case]
    public static void The_baked_atlas_and_sprite_bytes_round_trip_through_the_shared_format()
    {
        var frames = new[]
        {
            new AtlasFrameData("héro/idle", 1, 4, 6, 10, 12, 1, 2, 14, 16, 0.5f, 0.25f, 1, 2, 3, 4),
            new AtlasFrameData("b", 0, 0, 0, 1, 1, 0, 0, 1, 1, 0f, 1f, 0, 0, 0, 0),
        };
        var atlas = new AtlasData(AtlasPresetKind.Pixel, [[1, 2, 3], [9]], frames);

        var read = AtlasFormat.ReadAtlas(AtlasFormat.WriteAtlas(atlas));

        Assert.Equal(AtlasPresetKind.Pixel, read.Preset);
        Assert.Equal(2, read.Pages.Count);
        Assert.SequenceEqual(new byte[] { 1, 2, 3 }, read.Pages[0]);
        var hero = read.Find("héro/idle")!;
        Assert.Equal(1, hero.Page);
        Assert.SequenceEqual(new[] { 4, 6, 10, 12, 1, 2, 14, 16, 1, 2, 3, 4 }, new[] { hero.X, hero.Y, hero.Width, hero.Height, hero.TrimX, hero.TrimY, hero.OriginalWidth, hero.OriginalHeight, hero.BorderLeft, hero.BorderTop, hero.BorderRight, hero.BorderBottom });
        Assert.Equal(0.25f, hero.PivotY);
        Assert.Equal("héro/idle", AtlasFormat.ReadSprite(AtlasFormat.WriteSprite("héro/idle")));

        var bytes = AtlasFormat.WriteAtlas(atlas);
        Assert.Throws<System.IO.InvalidDataException>(() => AtlasFormat.ReadAtlas(bytes.Take(bytes.Length - 3).ToArray()));
        Assert.Throws<System.IO.InvalidDataException>(() => AtlasFormat.ReadAtlas([1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12]));
        Assert.Throws<System.IO.InvalidDataException>(() => AtlasFormat.ReadSprite([68, 78, 83, 80, 9, 0, 0, 0]));
    }
}
