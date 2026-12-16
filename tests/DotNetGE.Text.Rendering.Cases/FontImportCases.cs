using System;
using System.Collections.Generic;
using System.Linq;
using DotNetGE.Assets;
using DotNetGE.Content.Build;
using DotNetGE.Ecs;
using DotNetGE.Testing.Cases;
using DotNetGE.Text.Fonts;
using DotNetGE.Text.Layout;

namespace DotNetGE.Text.Rendering.Cases;

/// <summary>
/// The font importer and its coverage subsetter (ADR 0024) against the fonts themselves: a font goes through the whole bake and the runtime loader, and what
/// the subset keeps is compared with the original font, which is the oracle. Glyph ids stay as they are in a subset, so every kept character must have the glyph,
/// the advance and the outline of the original, and text of the coverage must lay out exactly as it does in the whole font.
/// </summary>
public static class FontImportCases
{
    private sealed class OneFont(FontFace face) : IFontProvider
    {
        public FontFace? GetFont(ulong font) => font == 1 ? face : null;
    }

    private static byte[] Font(string name)
    {
        var data = RasterCases.FontOrSkip(name);
        if (data is null)
        {
            Assert.Skip("The font '" + name + "' is not embedded.");
        }

        return data!;
    }

    private static FontAsset BakeAndLoad(byte[] source, string path, FontImportSettings? settings, string? fragment = null)
    {
        var request = new BakeRequest { TargetProfile = "test", EngineVersion = "0", TextureCompression = TextureCompression.None };
        request.Importers.Add(new FontImporter(_ => settings ?? FontImportSettings.Whole));
        request.Sources.Add(new ContentSource(path, source, "font", fragment: fragment));
        var baked = ContentBaker.Bake(request);
        var area = new ArrayArea();
        foreach (var file in baked.Files)
        {
            area.Add(file.Key, file.Value);
        }

        var assets = new AssetService(area);
        assets.RegisterLoader(new FontLoader());
        assets.Mount();
        var reference = new AssetRef<FontAsset>(AssetId.FromPath(path, fragment));
        assets.Load(reference);
        for (var pump = 0; pump < 200; pump++)
        {
            assets.Pump();
            if (assets.LoadingCount == 0 && assets.IsMountSettled)
            {
                break;
            }
        }

        Assert.True(assets.TryGet(reference, out var asset), "the font did not load: " + assets.GetStatus(reference));
        return asset!;
    }

    private static FontImportSettings Ranges(string json) => FontImportSettings.Parse("{ \"coverage\": { \"ranges\": " + json + " } }");

    private static void AssertSameOutline(FontFace original, FontFace subset, uint glyph, string what)
    {
        var a = original.Outlines.Load(glyph);
        var b = subset.Outlines.Load(glyph);
        Assert.Equal(a.PointCount, b.PointCount, what + ": points");
        Assert.Equal(a.ContourCount, b.ContourCount, what + ": contours");
        for (var i = 0; i < a.PointCount; i++)
        {
            Assert.Equal(a.X[i], b.X[i], what + ": x " + i);
            Assert.Equal(a.Y[i], b.Y[i], what + ": y " + i);
            Assert.Equal(a.Kind[i], b.Kind[i], what + ": kind " + i);
        }
    }

    [Case(Name = "font-import-whole-is-the-source-byte-for-byte")]
    public static void A_font_with_the_default_coverage_bakes_unchanged()
    {
        var lato = Font("lato-regular");

        var asset = BakeAndLoad(lato, "fonts/Lato-Regular.ttf", null);

        Assert.True(asset.Face.Data.AsSpan().SequenceEqual(lato), "a whole font must bake byte for byte");
        Assert.Equal(FontFace.Parse(lato).NumGlyphs, asset.NumGlyphs);
        Assert.True(asset.HasGlyph('A'));
    }

    [Case(Name = "font-import-subset-keeps-covered-glyphs-identical-to-the-original")]
    public static void A_subset_keeps_the_glyph_the_advance_and_the_outline_of_every_covered_character_and_drops_the_rest()
    {
        var lato = Font("lato-regular");
        var original = FontFace.Parse(lato);

        var subset = BakeAndLoad(lato, "fonts/Lato-Regular.ttf", Ranges("[\"U+0020-007E\"]")).Face;

        Assert.Equal(original.NumGlyphs, subset.NumGlyphs);
        Assert.True(subset.Data.Length < original.Data.Length / 2, "the subset must be much smaller: " + subset.Data.Length + " of " + original.Data.Length);
        for (uint c = 0x20; c <= 0x7E; c++)
        {
            Assert.True(original.TryGetNominalGlyph(c, out var expected), "Lato has U+" + c.ToString("X4"));
            Assert.True(subset.TryGetNominalGlyph(c, out var glyph), "the subset must keep U+" + c.ToString("X4"));
            Assert.Equal(expected, glyph);
            Assert.Equal(original.GetHorizontalAdvance(expected), subset.GetHorizontalAdvance(glyph));
            AssertSameOutline(original, subset, expected, "U+" + c.ToString("X4"));
        }

        Assert.True(original.TryGetNominalGlyph(0xE9, out _), "Lato has e-acute");
        Assert.False(subset.TryGetNominalGlyph(0xE9, out var dropped) && dropped != 0, "e-acute is outside the coverage");
        Assert.False(subset.TryGetNominalGlyph(0x20AC, out var euro) && euro != 0, "the euro sign is outside the coverage");
        Assert.True(subset.Data.AsSpan(0, 4).SequenceEqual(original.Data.AsSpan(0, 4)), "the font keeps its sfnt version");
    }

    [Case(Name = "font-import-subset-lays-out-covered-text-as-the-whole-font")]
    public static void Text_of_the_coverage_lays_out_exactly_as_in_the_whole_font()
    {
        var lato = Font("lato-regular");
        var original = FontFace.Parse(lato);
        var subset = BakeAndLoad(lato, "fonts/Lato-Regular.ttf", Ranges("[\"U+0020-007E\"]")).Face;
        using var world = new World();
        var style = TextStyle.Plain(1, 40f);
        var whole = new TextLayoutService(world.Text, new OneFont(original));
        var small = new TextLayoutService(world.Text, new OneFont(subset));

        foreach (var text in new[] { "Hello, World!", "The quick brown fox (jumps) over 12 lazy dogs: AV To fi", "a b\nc" })
        {
            var expected = whole.Layout(world.Text.Create(text), style, 400f);
            var actual = small.Layout(world.Text.Create(text), style, 400f);

            Assert.Equal(expected.Glyphs.Count, actual.Glyphs.Count, text);
            Assert.Equal(expected.Lines.Count, actual.Lines.Count, text);
            Assert.Near(expected.Width, actual.Width, 1e-4f);
            for (var i = 0; i < expected.Glyphs.Count; i++)
            {
                Assert.Equal(expected.Glyphs[i].GlyphId, actual.Glyphs[i].GlyphId, text + " glyph " + i);
                Assert.Near(expected.Glyphs[i].X, actual.Glyphs[i].X, 1e-4f);
                Assert.Near(expected.Glyphs[i].Y, actual.Glyphs[i].Y, 1e-4f);
            }
        }
    }

    [Case(Name = "font-import-subset-keeps-composite-components-and-ligatures")]
    public static void A_composite_glyph_and_a_ligature_of_covered_characters_still_draw()
    {
        var lato = Font("lato-regular");
        var original = FontFace.Parse(lato);
        var composite = BakeAndLoad(lato, "fonts/Lato-Regular.ttf", Ranges("[\"U+00E9\"]")).Face;
        Assert.True(original.TryGetNominalGlyph(0xE9, out var eAcute));
        Assert.True(composite.TryGetNominalGlyph(0xE9, out var kept));
        Assert.Equal(eAcute, kept);
        AssertSameOutline(original, composite, eAcute, "e-acute");
        Assert.True(composite.Outlines.Load(eAcute).PointCount > 20, "e-acute must still have its outline");

        var gentium = Font("gentium-plus-regular");
        var wholeGentium = FontFace.Parse(gentium);
        var ligatures = BakeAndLoad(gentium, "fonts/Gentium.ttf", Ranges("[\"U+0066\", \"U+0069\", \"U+006C\"]")).Face;
        using var world = new World();
        var style = TextStyle.Plain(1, 40f);
        var whole = new TextLayoutService(world.Text, new OneFont(wholeGentium));
        var small = new TextLayoutService(world.Text, new OneFont(ligatures));
        var substituted = 0;
        foreach (var text in new[] { "fi", "fl", "ffi", "ffl", "if", "fill" })
        {
            var expected = whole.Layout(world.Text.Create(text), style, float.PositiveInfinity);
            var actual = small.Layout(world.Text.Create(text), style, float.PositiveInfinity);
            Assert.Equal(expected.Glyphs.Count, actual.Glyphs.Count, text);
            for (var i = 0; i < expected.Glyphs.Count; i++)
            {
                Assert.Equal(expected.Glyphs[i].GlyphId, actual.Glyphs[i].GlyphId, text + " glyph " + i);
                AssertSameOutline(wholeGentium, ligatures, expected.Glyphs[i].GlyphId, text + " glyph " + i);
            }

            if (expected.Glyphs.Count < text.Length)
            {
                substituted++;
            }
        }

        Assert.True(substituted > 0, "Gentium must substitute at least one of the ligature candidates, or this Case proves nothing");
    }

    [Case(Name = "font-import-cff-bakes-whole-under-a-declared-coverage")]
    public static void A_font_with_CFF_outlines_is_not_subset()
    {
        var sans = Font("source-sans-3-regular");

        var asset = BakeAndLoad(sans, "fonts/SourceSans3.otf", Ranges("[\"U+0041\"]"));

        Assert.True(asset.Face.Data.AsSpan().SequenceEqual(sans), "CFF fonts bake whole");
        Assert.True(asset.HasGlyph('z'));
    }

    [Case(Name = "font-import-refuses-woff-and-garbage")]
    public static void A_WOFF_font_or_a_file_that_is_no_font_fails_the_bake_with_a_reason()
    {
        var woff = new byte[64];
        woff[0] = (byte)'w';
        woff[1] = (byte)'O';
        woff[2] = (byte)'F';
        woff[3] = (byte)'F';
        var request = new BakeRequest { TargetProfile = "test", EngineVersion = "0", TextureCompression = TextureCompression.None };
        request.Importers.Add(new FontImporter());
        request.Sources.Add(new ContentSource("fonts/a.woff", woff, "font"));
        var error = Assert.Throws<BakeException>(() => ContentBaker.Bake(request));
        Assert.True(error.Diagnostics[0].Message.Contains("WOFF", StringComparison.Ordinal), error.Diagnostics[0].Message);

        var garbage = new BakeRequest { TargetProfile = "test", EngineVersion = "0", TextureCompression = TextureCompression.None };
        garbage.Importers.Add(new FontImporter());
        garbage.Sources.Add(new ContentSource("fonts/b.ttf", new byte[200], "font"));
        var second = Assert.Throws<BakeException>(() => ContentBaker.Bake(garbage));
        Assert.True(second.Diagnostics[0].Message.Contains("not a TrueType or OpenType font", StringComparison.Ordinal), second.Diagnostics[0].Message);
    }

    [Case(Name = "font-import-collection-faces-are-sub-assets-by-name")]
    public static void A_face_of_a_collection_bakes_as_a_standalone_font_named_by_its_PostScript_name()
    {
        var lato = Font("lato-regular");
        var gentium = Font("gentium-plus-regular");
        var collection = Collection(lato, gentium);

        var request = new BakeRequest { TargetProfile = "test", EngineVersion = "0", TextureCompression = TextureCompression.None };
        request.Importers.Add(new FontImporter());
        request.Sources.Add(new ContentSource("fonts/both.ttc", collection, "font"));
        var error = Assert.Throws<BakeException>(() => ContentBaker.Bake(request));
        var message = error.Diagnostics[0].Message;
        Assert.True(message.Contains("name the face with #", StringComparison.Ordinal), message);
        var names = message.Substring(message.LastIndexOf(": ", StringComparison.Ordinal) + 2).TrimEnd('.').Split([", "], StringSplitOptions.None);
        Assert.Equal(2, names.Length, message);

        var first = BakeAndLoad(collection, "fonts/both.ttc", null, names[0]);
        var second = BakeAndLoad(collection, "fonts/both.ttc", null, names[1]);

        Assert.Equal(FontFace.Parse(lato).NumGlyphs, first.NumGlyphs);
        Assert.Equal(FontFace.Parse(gentium).NumGlyphs, second.NumGlyphs);
        Assert.True(first.Face.TryGetNominalGlyph('H', out var latoH));
        Assert.Equal(FontFace.Parse(lato).GetHorizontalAdvance(latoH), first.Face.GetHorizontalAdvance(latoH));
        Assert.True(second.Face.TryGetNominalGlyph('H', out var gentiumH));
        Assert.Equal(FontFace.Parse(gentium).GetHorizontalAdvance(gentiumH), second.Face.GetHorizontalAdvance(gentiumH));

        var missing = new BakeRequest { TargetProfile = "test", EngineVersion = "0", TextureCompression = TextureCompression.None };
        missing.Importers.Add(new FontImporter());
        missing.Sources.Add(new ContentSource("fonts/both.ttc", collection, "font", fragment: "NoSuchFace"));
        var absent = Assert.Throws<BakeException>(() => ContentBaker.Bake(missing));
        Assert.True(absent.Diagnostics[0].Message.Contains("has no face 'NoSuchFace'", StringComparison.Ordinal), absent.Diagnostics[0].Message);
    }

    /// <summary>A TrueType collection of the given fonts, each placed whole with its table offsets moved to where it now sits.</summary>
    private static byte[] Collection(params byte[][] fonts)
    {
        var bytes = new List<byte>();
        void Put32(uint value)
        {
            bytes.Add((byte)(value >> 24));
            bytes.Add((byte)(value >> 16));
            bytes.Add((byte)(value >> 8));
            bytes.Add((byte)value);
        }

        Put32(0x74746366);
        Put32(0x00010000);
        Put32((uint)fonts.Length);
        var starts = new int[fonts.Length];
        var position = 12 + 4 * fonts.Length;
        for (var i = 0; i < fonts.Length; i++)
        {
            position = (position + 3) & ~3;
            starts[i] = position;
            Put32((uint)position);
            position += fonts[i].Length;
        }

        for (var i = 0; i < fonts.Length; i++)
        {
            while (bytes.Count < starts[i])
            {
                bytes.Add(0);
            }

            var font = (byte[])fonts[i].Clone();
            var tables = (font[4] << 8) | font[5];
            for (var t = 0; t < tables; t++)
            {
                var at = 12 + t * 16 + 8;
                var offset = ((uint)font[at] << 24) | ((uint)font[at + 1] << 16) | ((uint)font[at + 2] << 8) | font[at + 3];
                offset += (uint)starts[i];
                font[at] = (byte)(offset >> 24);
                font[at + 1] = (byte)(offset >> 16);
                font[at + 2] = (byte)(offset >> 8);
                font[at + 3] = (byte)offset;
            }

            bytes.AddRange(font);
        }

        return bytes.ToArray();
    }
}
