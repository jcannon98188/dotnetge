using System;
using System.Linq;
using DotNetGE.Testing.Cases;
using DotNetGE.Text.Fonts;
using DotNetGE.Text.Layout;
using DotNetGE.Text.Rasterization;

namespace DotNetGE.Images.Cases;

/// <summary>
/// Text drawn from a Glyph Atlas through the RHI (ADR 0015, ADR 0020). Each atlas mode is checked against a model computed on the CPU from the glyph outlines alone,
/// which does not use the atlas, the quads, the upload or the shader, and against a golden the Vulkan reference Backend made.
/// </summary>
public static class TextCases
{
    [Case(ImageCapabilities.Vulkan)]
    public static void Bitmap_text_matches_the_model_drawn_from_the_rasterised_glyphs()
    {
        using var context = ImageContext.Open();
        using var session = Scenes.TextBitmap.Open();
        var pixels = session.Render(context);
        var model = Model.Bitmap(Scenes.TextBitmap, session.Layout, session.Fonts.Face);

        AssertHasInk(Scenes.TextBitmap, model);
        AssertNear(Scenes.TextBitmap, model, pixels, "text-bitmap-model", context);
    }

    [Case(ImageCapabilities.Vulkan)]
    public static void Bitmap_text_matches_its_golden()
    {
        using var context = ImageContext.Open();
        var pixels = Scenes.TextBitmap.Render(context);

        Goldens.AssertMatches(Scenes.TextBitmap, pixels, context, ImageTolerances.Load());
    }

    [Case(ImageCapabilities.Vulkan)]
    public static void Mtsdf_text_matches_the_model_drawn_from_the_distance_fields()
    {
        using var context = ImageContext.Open();
        using var session = Scenes.TextMtsdf.Open();
        var pixels = session.Render(context);
        var model = Model.Mtsdf(Scenes.TextMtsdf, session.Layout, session.Fonts.Face);

        AssertHasInk(Scenes.TextMtsdf, model);
        AssertNear(Scenes.TextMtsdf, model, pixels, "text-mtsdf-model", context);
    }

    [Case(ImageCapabilities.Vulkan)]
    public static void Mtsdf_text_matches_its_golden()
    {
        using var context = ImageContext.Open();
        var pixels = Scenes.TextMtsdf.Render(context);

        Goldens.AssertMatches(Scenes.TextMtsdf, pixels, context, ImageTolerances.Load());
    }

    /// <summary>
    /// A Memory Warning releases the atlas pages the Frame did not use and nothing else: the layout stays cached, and drawing again generates the glyphs once more and gives
    /// the same picture (ADR 0015).
    /// </summary>
    [Case(ImageCapabilities.Vulkan)]
    public static void A_memory_warning_releases_the_atlas_page_and_the_text_draws_the_same_again()
    {
        using var context = ImageContext.Open();
        using var session = Scenes.TextBitmap.Open();
        var before = session.Render(context);
        var resident = session.Atlas.ResidentCount;
        Assert.True(resident > 10, "The scene is meant to hold glyphs.");

        session.Atlas.BeginFrame();
        var released = session.Atlas.NotifyMemoryWarning();
        Assert.Equal(1, released);
        Assert.True(session.Atlas.Entries.Values.All(entry => entry.PageId < 0), "Only glyphs that draw nothing, which need no page, stay stored.");
        Assert.Equal(1, session.Atlas.TakeReleasedPageIds().Count);
        Assert.Equal(1, session.Service.Count);

        var after = session.Render(context);
        Assert.Equal(resident, session.Atlas.ResidentCount);
        Assert.Equal(1, session.Service.Misses);
        Assert.True(session.Service.Hits >= 1, "The layout was served from the cache.");
        Assert.True(before.AsSpan().SequenceEqual(after), "The picture after the atlas page was released and regenerated differs from the first.");
    }

    private static void AssertHasInk(Scene scene, byte[] picture)
    {
        var background = scene.Background;
        var ink = 0;
        for (var texel = 0; texel < scene.Width * scene.Height; texel++)
        {
            if (picture[texel * 4] != background.R || picture[(texel * 4) + 1] != background.G || picture[(texel * 4) + 2] != background.B)
            {
                ink++;
            }
        }

        Assert.True(ink > 400, scene.Name + ": the model draws only " + ink + " texels of text, so the comparison would prove nothing.");
    }

    private static void AssertNear(Scene scene, byte[] model, byte[] pixels, string toleranceName, ImageContext context)
    {
        var tolerances = ImageTolerances.Load();
        var channel = (int)tolerances[toleranceName + "-channel"];
        var fraction = tolerances[toleranceName + "-fraction"];
        var diff = ImageDiff.Compare(scene.Width, scene.Height, model, pixels, channel);
        if (diff.Fraction > fraction)
        {
            System.IO.Directory.CreateDirectory(ImageRepo.Artifacts);
            System.IO.File.WriteAllBytes(System.IO.Path.Combine(ImageRepo.Artifacts, scene.Name + ".actual.png"), Png.Encode(scene.Width, scene.Height, pixels));
            System.IO.File.WriteAllBytes(System.IO.Path.Combine(ImageRepo.Artifacts, scene.Name + ".model.png"), Png.Encode(scene.Width, scene.Height, model));
            System.IO.File.WriteAllBytes(System.IO.Path.Combine(ImageRepo.Artifacts, scene.Name + ".model-diff.png"), Png.Encode(scene.Width, scene.Height, ImageDiff.Mask(model, pixels, channel)));
            Assert.Fail(
                $"{scene.Name}: {diff.Differing} of {scene.Width * scene.Height} texels ({diff.Fraction:P3}) differ from the model by more than {channel} per channel, above the tolerance " +
                $"'{toleranceName}-fraction' of {fraction:P3}; largest difference {diff.MaxDelta}, first at ({diff.FirstX}, {diff.FirstY}); adapter {context.Adapter.Name}.");
        }
    }

    /// <summary>The pictures the CPU says the scenes must be, from the layout and the glyph outlines alone.</summary>
    private static class Model
    {
        public static byte[] Bitmap(TextScene scene, TextLayout layout, FontFace face)
        {
            var picture = Background(scene);
            foreach (var glyph in layout.Glyphs)
            {
                var bitmap = GlyphRasterizer.Render(face.Outlines.Load(glyph.GlyphId), face.UnitsPerEm, glyph.Size);
                if (bitmap.IsEmpty)
                {
                    continue;
                }

                var x0 = (int)MathF.Round(scene.OriginX + glyph.X) + bitmap.Left;
                var y0 = (int)MathF.Round(scene.OriginY + glyph.Y) - bitmap.Top;
                for (var row = 0; row < bitmap.Height; row++)
                {
                    for (var col = 0; col < bitmap.Width; col++)
                    {
                        Composite(picture, scene, x0 + col, y0 + row, bitmap.Pixels[(row * bitmap.Width) + col] / 255f, glyph.Color);
                    }
                }
            }

            return picture;
        }

        /// <summary>The shader's arithmetic in single precision: bilinear taps of the field kept inside the glyph's texels, the median, then a one pixel ramp.</summary>
        public static byte[] Mtsdf(TextScene scene, TextLayout layout, FontFace face)
        {
            var picture = Background(scene);
            var range = (float)TextScene.FieldRange;
            foreach (var glyph in layout.Glyphs)
            {
                var field = MtsdfGenerator.Generate(face.Outlines.Load(glyph.GlyphId), face.UnitsPerEm, TextQuads.DefaultFieldSize, TextScene.FieldRange);
                if (field.IsEmpty)
                {
                    continue;
                }

                var scale = glyph.Size / TextQuads.DefaultFieldSize;
                var left = scene.OriginX + glyph.X + (field.Left * scale);
                var top = scene.OriginY + glyph.Y - (field.Top * scale);
                var right = left + (field.Width * scale);
                var bottom = top + (field.Height * scale);
                for (var y = (int)MathF.Floor(top); y <= (int)MathF.Ceiling(bottom); y++)
                {
                    for (var x = (int)MathF.Floor(left); x <= (int)MathF.Ceiling(right); x++)
                    {
                        var px = x + 0.5f;
                        var py = y + 0.5f;
                        if (!(px >= left && px < right && py >= top && py < bottom))
                        {
                            continue;
                        }

                        var u = ((px - left) / (right - left) * field.Width) - 0.5f;
                        var v = ((py - top) / (bottom - top) * field.Height) - 0.5f;
                        var baseU = MathF.Floor(u);
                        var baseV = MathF.Floor(v);
                        var fu = u - baseU;
                        var fv = v - baseV;
                        var median = Median(field, (int)baseU, (int)baseV, fu, fv);
                        var distance = (median - 0.5f) * range * ((right - left) / field.Width);
                        Composite(picture, scene, x, y, Math.Clamp(distance + 0.5f, 0f, 1f), glyph.Color);
                    }
                }
            }

            return picture;
        }

        private static float Median(MtsdfBitmap field, int u, int v, float fu, float fv)
        {
            Span<float> r = stackalloc float[4];
            Span<float> g = stackalloc float[4];
            Span<float> b = stackalloc float[4];
            for (var i = 0; i < 4; i++)
            {
                var tu = Math.Clamp(u + (i & 1), 0, field.Width - 1);
                var tv = Math.Clamp(v + (i >> 1), 0, field.Height - 1);
                var at = ((tv * field.Width) + tu) * 4;
                r[i] = field.Pixels[at] / 255f;
                g[i] = field.Pixels[at + 1] / 255f;
                b[i] = field.Pixels[at + 2] / 255f;
            }

            static float Mix(float a, float c, float t) => (a * (1 - t)) + (c * t);
            static float Filter(Span<float> t, float fu, float fv) => Mix(Mix(t[0], t[1], fu), Mix(t[2], t[3], fu), fv);
            var fr = Filter(r, fu, fv);
            var fg = Filter(g, fu, fv);
            var fb = Filter(b, fu, fv);
            return Math.Max(Math.Min(fr, fg), Math.Min(Math.Max(fr, fg), fb));
        }

        private static byte[] Background(Scene scene)
        {
            var picture = new byte[scene.Width * scene.Height * 4];
            for (var texel = 0; texel < scene.Width * scene.Height; texel++)
            {
                picture[texel * 4] = scene.Background.R;
                picture[(texel * 4) + 1] = scene.Background.G;
                picture[(texel * 4) + 2] = scene.Background.B;
                picture[(texel * 4) + 3] = 255;
            }

            return picture;
        }

        /// <summary>Mixes a glyph colour into a texel by coverage, in the order the shader does: each glyph over what the earlier ones left. The model rounds to 8 bits after each glyph and the shader once at the end, which differs only where glyphs overlap.</summary>
        private static void Composite(byte[] picture, Scene scene, int x, int y, float coverage, uint color)
        {
            if (x < 0 || y < 0 || x >= scene.Width || y >= scene.Height)
            {
                return;
            }

            var alpha = coverage * ((color & 255) / 255f);
            var at = ((y * scene.Width) + x) * 4;
            picture[at] = Mix(picture[at], (color >> 24) & 255, alpha);
            picture[at + 1] = Mix(picture[at + 1], (color >> 16) & 255, alpha);
            picture[at + 2] = Mix(picture[at + 2], (color >> 8) & 255, alpha);
        }

        private static byte Mix(byte below, uint above, float alpha) => (byte)Math.Clamp((int)MathF.Round(((below / 255f * (1 - alpha)) + (above / 255f * alpha)) * 255f), 0, 255);
    }
}
