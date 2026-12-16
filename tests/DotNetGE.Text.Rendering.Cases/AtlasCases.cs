using System;
using System.Collections.Generic;
using DotNetGE.Testing.Cases;
using DotNetGE.Text.Atlas;
using DotNetGE.Text.Fonts;
using DotNetGE.Text.Rasterization;

namespace DotNetGE.Text.Rendering.Cases;

/// <summary>A small deterministic generator (xorshift), so a Case's workload is the same on every runtime.</summary>
internal sealed class Prng
{
    private ulong _state;

    public Prng(ulong seed) => _state = (seed * 0x9E3779B97F4A7C15UL) | 1;

    public int Next(int bound)
    {
        _state ^= _state << 13;
        _state ^= _state >> 7;
        _state ^= _state << 17;
        return (int)((_state >> 11) % (ulong)bound);
    }
}

/// <summary>A glyph source that makes a distinct, deterministic image for every key, so the Cases can say exactly what the atlas must hold.</summary>
internal sealed class SyntheticSource : IGlyphSource
{
    public int Generated { get; private set; }

    public GlyphImage Generate(GlyphKey key, AtlasMode mode) => Image(key, mode, countGeneration: true);

    public GlyphImage Image(GlyphKey key, AtlasMode mode, bool countGeneration = false)
    {
        if (countGeneration)
        {
            Generated++;
        }

        var h = (uint)((key.Font * 73856093) ^ ((int)key.Glyph * 19349663) ^ BitConverter.SingleToInt32Bits(key.Size));
        h ^= h >> 15;
        h *= 0x2C1B3C6D;
        h ^= h >> 12;
        var bpp = mode == AtlasMode.Bitmap ? 1 : 4;
        if (key.Glyph % 17 == 0)
        {
            return new GlyphImage(0, 0, 0, 0, []);
        }

        var width = 1 + (int)(h % 23);
        var height = 1 + (int)((h >> 8) % 27);
        var pixels = new byte[width * height * bpp];
        for (var i = 0; i < pixels.Length; i++)
        {
            pixels[i] = (byte)(h + (i * 31) + (i / 7));
        }

        return new GlyphImage((int)(h % 5) - 2, 1 + (int)((h >> 4) % 20), width, height, pixels);
    }
}

/// <summary>
/// The Glyph Atlas (ADR 0015): reference-model Cases over random workloads. The model is the glyph source itself, which says exactly which image
/// every key must have, plus brute-force geometry checks over every pair of stored glyphs.
/// </summary>
public static class AtlasCases
{
    [Case(Name = "text-atlas-glyphs-never-overlap-and-stay-in-bounds")]
    public static void Stored_glyphs_never_overlap_and_stay_on_their_page()
    {
        foreach (var mode in new[] { AtlasMode.Bitmap, AtlasMode.Mtsdf })
        {
            var (atlas, _) = Drive(mode, pageSize: 64, padding: 2, budget: 300, frames: 200, seed: 1, memoryWarningEvery: 0);
            VerifyGeometry(atlas, 2);
            Assert.True(atlas.Pages.Count > 1, "The workload is meant to fill more than one page.");
        }
    }

    [Case(Name = "text-atlas-holds-exactly-the-source-pixels")]
    public static void Every_stored_glyph_has_the_pixels_of_its_source_image()
    {
        foreach (var mode in new[] { AtlasMode.Bitmap, AtlasMode.Mtsdf })
        {
            var (atlas, source) = Drive(mode, pageSize: 64, padding: 1, budget: 500, frames: 150, seed: 2, memoryWarningEvery: 37);
            VerifyPixels(atlas, source);
            Assert.True(atlas.ResidentCount > 20, "The workload is meant to leave glyphs resident.");
        }
    }

    [Case(Name = "text-atlas-generation-is-budgeted-per-frame")]
    public static void Each_frame_generates_the_prefix_of_the_queue_that_the_budget_pays_for()
    {
        const int budget = 200;
        var source = new SyntheticSource();
        var atlas = new GlyphAtlas(AtlasMode.Bitmap, source, 128, 1, budget);
        var random = new Prng(3);
        var queue = new List<GlyphKey>();
        var resident = new HashSet<GlyphKey>();
        for (var frame = 0; frame < 100; frame++)
        {
            atlas.BeginFrame();
            for (var i = 0; i < 5; i++)
            {
                var key = new GlyphKey(1, (uint)(1 + random.Next(300)), 16);
                if (!atlas.TryGet(key, out _) && !queue.Contains(key) && !resident.Contains(key))
                {
                    queue.Add(key);
                }
            }

            // The model: the queue is first in, first out, and the frame stops once the texels it has produced reach the budget (after at least one glyph).
            var expected = 0;
            var spent = 0;
            while (expected < queue.Count && (expected == 0 || spent < budget))
            {
                var image = source.Image(queue[expected], AtlasMode.Bitmap);
                spent += Math.Max(1, image.Width * image.Height);
                expected++;
            }

            var generated = atlas.Generate();
            Assert.Equal(expected, generated, "frame " + frame + ": glyphs generated");
            for (var i = 0; i < expected; i++)
            {
                resident.Add(queue[i]);
            }

            queue.RemoveRange(0, expected);
            Assert.Equal(queue.Count, atlas.PendingCount, "frame " + frame + ": glyphs still pending");
            Assert.Equal(resident.Count, atlas.ResidentCount, "frame " + frame + ": glyphs resident");
        }
    }

    [Case(Name = "text-atlas-grows-by-adding-pages-and-never-moves-a-glyph")]
    public static void Growth_adds_pages_and_leaves_stored_glyphs_where_they_are()
    {
        var source = new SyntheticSource();
        var atlas = new GlyphAtlas(AtlasMode.Bitmap, source, 64, 1, 100_000);
        var seen = new Dictionary<GlyphKey, AtlasEntry>();
        var pages = 0;
        for (var batch = 0; batch < 20; batch++)
        {
            atlas.BeginFrame();
            for (var i = 0; i < 12; i++)
            {
                atlas.Request(new GlyphKey(2, (uint)((batch * 12) + i + 1), 20));
            }

            atlas.Generate();
            Assert.True(atlas.Pages.Count >= pages, "Pages are only ever added.");
            pages = atlas.Pages.Count;
            foreach (var page in atlas.Pages)
            {
                Assert.Equal(64, page.Size, "A page never changes size.");
            }

            foreach (var (key, entry) in atlas.Entries)
            {
                if (seen.TryGetValue(key, out var before))
                {
                    Assert.Equal(before, entry, "A stored glyph never moves.");
                }
                else
                {
                    seen[key] = entry;
                }
            }
        }

        Assert.True(pages >= 4, "The workload is meant to need several pages.");
        VerifyGeometry(atlas, 1);
        VerifyPixels(atlas, source);
    }

    [Case(Name = "text-atlas-memory-warning-releases-only-pages-unused-this-frame")]
    public static void A_memory_warning_releases_unused_pages_and_nothing_else()
    {
        var source = new SyntheticSource();
        var atlas = new GlyphAtlas(AtlasMode.Bitmap, source, 64, 1, 1_000_000);
        atlas.BeginFrame();
        for (var i = 1; i <= 150; i++)
        {
            atlas.Request(new GlyphKey(3, (uint)i, 18));
        }

        atlas.Generate();
        Assert.True(atlas.Pages.Count >= 4, "The workload is meant to need several pages.");
        atlas.TakeUploads();

        // The next Frame draws only the glyphs of the first page.
        atlas.BeginFrame();
        var before = new Dictionary<GlyphKey, AtlasEntry>(atlas.Entries);
        var firstPage = atlas.Pages[0].Id;
        var kept = new List<GlyphKey>();
        foreach (var (key, entry) in before)
        {
            if (entry.PageId == firstPage && atlas.TryGet(key, out _))
            {
                kept.Add(key);
            }
        }

        var pageCount = atlas.Pages.Count;
        var expectedGone = 0;
        foreach (var (key, entry) in before)
        {
            if (entry.PageId != firstPage && entry.PageId >= 0)
            {
                expectedGone++;
            }
        }

        var released = atlas.NotifyMemoryWarning();
        Assert.Equal(pageCount - 1, released, "Every page the Frame did not use is released.");
        Assert.Equal(1, atlas.Pages.Count, "Only the used page remains.");
        Assert.Equal(before.Count - expectedGone, atlas.ResidentCount, "Only the glyphs of released pages are forgotten.");
        foreach (var key in kept)
        {
            Assert.Equal(before[key], atlas.Entries[key], "A glyph on a used page is untouched.");
        }

        Assert.Equal(released, atlas.TakeReleasedPageIds().Count, "The renderer is told which textures to destroy.");
        VerifyPixels(atlas, source);

        // Glyphs of the released pages come back, identical, when they are asked for again.
        atlas.BeginFrame();
        foreach (var key in before.Keys)
        {
            atlas.TryGet(key, out _);
        }

        while (atlas.PendingCount > 0)
        {
            atlas.Generate();
        }

        Assert.Equal(before.Count, atlas.ResidentCount, "Everything asked for is stored again.");
        VerifyPixels(atlas, source);
        VerifyGeometry(atlas, 1);
    }

    [Case(Name = "text-atlas-uses-only-baseline-formats")]
    public static void The_two_modes_use_r8unorm_and_rgba8unorm_pages()
    {
        var source = new SyntheticSource();
        var bitmap = new GlyphAtlas(AtlasMode.Bitmap, source, 32);
        var field = new GlyphAtlas(AtlasMode.Mtsdf, source, 32);
        Assert.Equal(1, bitmap.BytesPerPixel, "r8unorm is one byte per texel.");
        Assert.Equal(4, field.BytesPerPixel, "rgba8unorm is four bytes per texel.");
        bitmap.Request(new GlyphKey(1, 1, 12));
        field.Request(new GlyphKey(1, 1, 12));
        bitmap.Generate();
        field.Generate();
        Assert.Equal(32 * 32, bitmap.Pages[0].Pixels!.Length, "A bitmap page is size squared bytes.");
        Assert.Equal(32 * 32 * 4, field.Pages[0].Pixels!.Length, "An MTSDF page is four bytes per texel.");
    }

    [Case(Name = "text-atlas-oversize-glyph-is-rejected-once")]
    public static void A_glyph_larger_than_a_page_is_dropped_and_not_retried()
    {
        var source = new SyntheticSource();
        var atlas = new GlyphAtlas(AtlasMode.Bitmap, source, 16, 4);
        // Find a key whose image plus gutters cannot fit a 16 texel page.
        GlyphKey? big = null;
        for (uint g = 1; g < 400 && big is null; g++)
        {
            var key = new GlyphKey(9, g, 30);
            var image = source.Image(key, AtlasMode.Bitmap);
            if (image.Width + 8 > 16 || image.Height + 8 > 16)
            {
                big = key;
            }
        }

        Assert.True(big is not null, "The synthetic source makes some glyphs larger than a 16 texel page.");
        atlas.Request(big!.Value);
        atlas.Generate();
        Assert.Equal(1, atlas.RejectedCount, "The glyph is rejected.");
        Assert.Equal(0, atlas.ResidentCount, "Nothing is stored for it.");
        var generated = source.Generated;
        atlas.Request(big.Value);
        atlas.Generate();
        Assert.Equal(generated, source.Generated, "A rejected glyph is not generated again.");
    }

    [Case(Name = "text-atlas-outline-source-matches-rasteriser-and-generator")]
    public static void The_product_source_stores_what_the_rasteriser_and_the_generator_make()
    {
        var data = RasterCases.FontOrSkip("lato-regular");
        if (data is null)
        {
            return;
        }

        var face = FontFace.Parse(data);
        var source = new OutlineGlyphSource(_ => face);
        face.TryGetNominalGlyph('g', out var glyph);
        var outline = face.Outlines.Load(glyph);

        var bitmapAtlas = new GlyphAtlas(AtlasMode.Bitmap, source, 128, 1);
        var field = new GlyphAtlas(AtlasMode.Mtsdf, source, 128, 2);
        var key = new GlyphKey(0, glyph, 24);
        bitmapAtlas.Request(key);
        field.Request(key);
        bitmapAtlas.Generate();
        field.Generate();
        Assert.True(bitmapAtlas.TryGet(key, out var coverageEntry), "The coverage glyph is stored.");
        Assert.True(field.TryGet(key, out var fieldEntry), "The distance field is stored.");

        var raster = GlyphRasterizer.Render(outline, face.UnitsPerEm, 24);
        Assert.Equal(raster.Width, coverageEntry.Width, "coverage width");
        Assert.Equal(raster.Height, coverageEntry.Height, "coverage height");
        Assert.Equal(raster.Left, coverageEntry.Left, "coverage left");
        Assert.Equal(raster.Top, coverageEntry.Top, "coverage top");
        var expectedField = MtsdfGenerator.Generate(outline, face.UnitsPerEm, 24);
        Assert.Equal(expectedField.Width, fieldEntry.Width, "field width");
        Assert.Equal(expectedField.Height, fieldEntry.Height, "field height");
        CompareRegion(bitmapAtlas.Pages[0], coverageEntry, raster.Pixels, 1);
        CompareRegion(field.Pages[0], fieldEntry, expectedField.Pixels, 4);
    }

    private static (GlyphAtlas Atlas, SyntheticSource Source) Drive(AtlasMode mode, int pageSize, int padding, int budget, int frames, ulong seed, int memoryWarningEvery)
    {
        var source = new SyntheticSource();
        var atlas = new GlyphAtlas(mode, source, pageSize, padding, budget);
        var random = new Prng(seed);
        for (var frame = 1; frame <= frames; frame++)
        {
            atlas.BeginFrame();
            for (var i = 0; i < 8; i++)
            {
                atlas.TryGet(new GlyphKey(1 + random.Next(3), (uint)(1 + random.Next(150)), 12 + (random.Next(3) * 8)), out _);
            }

            atlas.Generate();
            if (memoryWarningEvery > 0 && frame % memoryWarningEvery == 0)
            {
                atlas.NotifyMemoryWarning();
            }
        }

        return (atlas, source);
    }

    private static void VerifyGeometry(GlyphAtlas atlas, int padding)
    {
        var cells = new List<(GlyphKey Key, AtlasEntry Entry)>();
        foreach (var (key, entry) in atlas.Entries)
        {
            if (entry.PageId < 0)
            {
                Assert.Equal(0, entry.Width * entry.Height, "A glyph without a page draws nothing.");
                continue;
            }

            Assert.True(entry.X - padding >= 0 && entry.Y - padding >= 0 && entry.X + entry.Width + padding <= atlas.PageSize && entry.Y + entry.Height + padding <= atlas.PageSize, "The glyph and its gutter lie on the page: " + entry);
            cells.Add((key, entry));
        }

        for (var i = 0; i < cells.Count; i++)
        {
            for (var j = i + 1; j < cells.Count; j++)
            {
                var a = cells[i].Entry;
                var b = cells[j].Entry;
                if (a.PageId != b.PageId)
                {
                    continue;
                }

                var apart = a.X + a.Width + padding <= b.X - padding || b.X + b.Width + padding <= a.X - padding || a.Y + a.Height + padding <= b.Y - padding || b.Y + b.Height + padding <= a.Y - padding;
                Assert.True(apart, "Two glyphs overlap or have lost their gutter: " + a + " and " + b);
            }
        }
    }

    private static void VerifyPixels(GlyphAtlas atlas, SyntheticSource source)
    {
        foreach (var (key, entry) in atlas.Entries)
        {
            var image = source.Image(key, atlas.Mode);
            Assert.Equal(image.Width, entry.Width, "width of " + key);
            Assert.Equal(image.Height, entry.Height, "height of " + key);
            Assert.Equal(image.Left, entry.Left, "left of " + key);
            Assert.Equal(image.Top, entry.Top, "top of " + key);
            if (entry.PageId < 0)
            {
                continue;
            }

            AtlasPage? page = null;
            foreach (var candidate in atlas.Pages)
            {
                if (candidate.Id == entry.PageId)
                {
                    page = candidate;
                }
            }

            Assert.True(page is not null, "The page of " + key + " is live.");
            CompareRegion(page!, entry, image.Pixels, atlas.BytesPerPixel);
        }
    }

    private static void CompareRegion(AtlasPage page, AtlasEntry entry, byte[] expected, int bytesPerPixel)
    {
        var pixels = page.Pixels!;
        var stride = entry.Width * bytesPerPixel;
        for (var row = 0; row < entry.Height; row++)
        {
            for (var i = 0; i < stride; i++)
            {
                var actual = pixels[((((entry.Y + row) * page.Size) + entry.X) * bytesPerPixel) + i];
                if (actual != expected[(row * stride) + i])
                {
                    Assert.Fail("Texel " + i + " of row " + row + " of the glyph at " + entry + " holds " + actual + " but the source image has " + expected[(row * stride) + i] + ".");
                }
            }
        }
    }
}
