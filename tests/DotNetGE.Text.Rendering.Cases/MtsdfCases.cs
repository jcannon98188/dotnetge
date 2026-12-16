using System;
using System.Text;
using DotNetGE.Testing.Cases;
using DotNetGE.Text.Fonts;
using DotNetGE.Text.Rasterization;

namespace DotNetGE.Text.Rendering.Cases;

/// <summary>
/// The MTSDF generator (ADR 0015's scalable text mode). The median of the three colour channels, read as a coverage at the pixel size the field was
/// generated for, is compared with FreeType's rasters (the Recorded Oracle Output of ADR 0020); the alpha channel, the true signed distance, is
/// compared with a brute-force distance search over a finely flattened outline; and worked examples with known answers pin the corner behaviour.
/// </summary>
public static class MtsdfCases
{
    [Case(Name = "text-mtsdf-freetype-gentium-plus-regular")]
    public static void Gentium_plus_regular_median_matches_freetype_coverage() => VerifyCoverage("gentium-plus-regular");

    [Case(Name = "text-mtsdf-freetype-lato-regular")]
    public static void Lato_regular_median_matches_freetype_coverage() => VerifyCoverage("lato-regular");

    [Case(Name = "text-mtsdf-freetype-source-sans-3-regular")]
    public static void Source_sans_3_regular_median_matches_freetype_coverage() => VerifyCoverage("source-sans-3-regular");

    [Case(Name = "text-mtsdf-freetype-spectral-regular")]
    public static void Spectral_regular_median_matches_freetype_coverage() => VerifyCoverage("spectral-regular");

    [Case(Name = "text-mtsdf-square-alpha-is-the-exact-signed-distance")]
    public static void The_alpha_of_a_square_is_the_distance_to_its_nearest_edge()
    {
        var field = MtsdfGenerator.Generate(RasterCases.Square(4, 4, 12, 12), 16, 16, 8);
        // The centre pixel (7, 7) is 3.5 pixels from the left and bottom edges; (13, 13) is 1.5 pixels beyond both edges of the corner (12, 12).
        AssertClose(3.5, Decode(field, 7, 7, 3), "inside at (7, 7)");
        AssertClose(-2.1213203, Decode(field, 13, 13, 3), "outside the corner at (13, 13)");
        AssertClose(-0.5, Decode(field, 12, 7, 3), "just outside the right edge at (12, 7)");
        AssertClose(0.5, Decode(field, 11, 7, 3), "just inside the right edge at (11, 7)");
    }

    [Case(Name = "text-mtsdf-square-median-keeps-the-corner-sharp")]
    public static void The_median_of_a_square_corner_is_the_distance_to_the_extended_edge()
    {
        var field = MtsdfGenerator.Generate(RasterCases.Square(4, 4, 12, 12), 16, 16, 8);
        // Outside the corner a single distance is rounded (2.12 away); the median of the colour channels is the distance to the extended
        // edge line (1.5), which is what keeps the reconstructed corner sharp.
        AssertClose(-1.5, DecodeMedian(field, 13, 13), "median outside the corner at (13, 13)");
        AssertClose(-2.1213203, Decode(field, 13, 13, 3), "alpha outside the corner at (13, 13)");
        AssertClose(-3.5, DecodeMedian(field, 15, 8), "median far outside the right edge at (15, 8)");
        AssertClose(3.5, DecodeMedian(field, 7, 7), "median at the centre");
    }

    [Case(Name = "text-mtsdf-alpha-matches-reference-model")]
    public static void The_alpha_of_real_glyphs_is_the_distance_to_a_fine_flattening_of_the_outline()
    {
        var problems = new StringBuilder();
        var worst = 0;
        var tolerance = RenderingTolerances.Get("mtsdf-alpha-level-error");
        foreach (var (font, character) in new[] { ("lato-regular", 'g'), ("source-sans-3-regular", 'g'), ("gentium-plus-regular", '&') })
        {
            var data = RasterCases.FontOrSkip(font);
            if (data is null)
            {
                return;
            }

            var face = FontFace.Parse(data);
            var glyph = face.TryGetNominalGlyph(character, out var g) ? g : 0;
            var outline = face.Outlines.Load(glyph);
            const float size = 16;
            var field = MtsdfGenerator.Generate(outline, face.UnitsPerEm, size);
            var scale = size / (double)face.UnitsPerEm;
            var scaled = new GlyphOutline();
            scaled.Append(outline, scale, 0, 0, scale, 0, 0);
            var contours = ReferenceModel.Flatten(scaled, 120);
            for (var row = 0; row < field.Height; row++)
            {
                for (var col = 0; col < field.Width; col++)
                {
                    var px = field.Left + col + 0.5;
                    var py = field.Top - row - 0.5;
                    var distance = ReferenceModel.DistanceToEdges(contours, px, py) * (ReferenceModel.Contains(contours, px, py) ? 1 : -1);
                    var expected = Math.Clamp((int)Math.Round((0.5 + (distance / field.Range)) * 255), 0, 255);
                    var actual = field.Pixels[((row * field.Width) + col) * 4 + 3];
                    var difference = Math.Abs(expected - actual);
                    worst = Math.Max(worst, difference);
                    if (difference > tolerance)
                    {
                        problems.Append(font).Append(' ').Append(character).Append(" pixel ").Append(col).Append(',').Append(row).Append(": alpha ").Append(actual).Append(" but the reference model gives ").Append(expected).Append('\n');
                        break;
                    }
                }
            }
        }

        if (problems.Length > 0)
        {
            Assert.Fail(problems.ToString() + "Worst difference " + worst + " levels (tolerance " + RenderingTolerances.F(tolerance) + ").");
        }
    }

    private static void VerifyCoverage(string name)
    {
        var data = RasterCases.FontOrSkip(name);
        if (data is null)
        {
            return;
        }

        var face = FontFace.Parse(data);
        var maxLevel = RenderingTolerances.Get("mtsdf-coverage-max-level-difference");
        var meanLevel = RenderingTolerances.Get("mtsdf-coverage-mean-level-difference");
        var problems = new StringBuilder();
        var worstMax = 0;
        var worstMean = 0.0;
        var worstMismatch = 0.0;
        var mismatchLimit = RenderingTolerances.Get("mtsdf-inside-outside-disagreement");
        foreach (var expected in RasterCases.Recording.Value.Glyphs)
        {
            if (expected.Font != name)
            {
                continue;
            }

            var glyph = face.TryGetNominalGlyph((uint)expected.CodePoint, out var g) ? g : 0;
            var field = MtsdfGenerator.Generate(face.Outlines.Load(glyph), face.UnitsPerEm, expected.PixelSize);
            var diff = RasterComparison.Compare(Coverage(field), expected);
            worstMax = Math.Max(worstMax, diff.MaxDifference);
            worstMean = Math.Max(worstMean, diff.MeanDifference);
            var mismatch = diff.InkPixels == 0 ? 0 : (double)diff.ThresholdMismatches / diff.InkPixels;
            worstMismatch = Math.Max(worstMismatch, mismatch);
            if (diff.MaxDifference > maxLevel || diff.MeanDifference > meanLevel || mismatch > mismatchLimit)
            {
                problems.Append(name).Append(" U+").Append(expected.CodePoint.ToString("X4", System.Globalization.CultureInfo.InvariantCulture)).Append(" at ").Append(expected.PixelSize).Append("px: max difference ")
                    .Append(diff.MaxDifference).Append(" (tolerance ").Append(RenderingTolerances.F(maxLevel)).Append("), mean ").Append(RenderingTolerances.F(diff.MeanDifference)).Append(" (tolerance ").Append(RenderingTolerances.F(meanLevel))
                    .Append("), inside/outside disagreement ").Append(RenderingTolerances.F(mismatch)).Append(" of the ink pixels (tolerance ").Append(RenderingTolerances.F(mismatchLimit)).Append(")\n");
            }
        }

        if (problems.Length > 0)
        {
            Assert.Fail(problems.ToString() + "Worst max difference " + worstMax + ", worst mean " + RenderingTolerances.F(worstMean) + ", worst disagreement " + RenderingTolerances.F(worstMismatch) + ".");
        }
    }

    /// <summary>What a fragment shader sees at the field's own size: the median of the colour channels as a distance, then a one pixel ramp as coverage.</summary>
    private static GlyphBitmap Coverage(MtsdfBitmap field)
    {
        var pixels = new byte[field.Width * field.Height];
        for (var i = 0; i < pixels.Length; i++)
        {
            var d = MedianDistance(field, i);
            pixels[i] = (byte)Math.Clamp((int)Math.Round((d + 0.5) * 255), 0, 255);
        }

        return new GlyphBitmap(field.Left, field.Top, field.Width, field.Height, pixels);
    }

    private static double MedianDistance(MtsdfBitmap field, int pixel)
    {
        var r = field.Pixels[pixel * 4];
        var g = field.Pixels[(pixel * 4) + 1];
        var b = field.Pixels[(pixel * 4) + 2];
        var median = Math.Max(Math.Min(r, g), Math.Min(Math.Max(r, g), b));
        return ((median / 255.0) - 0.5) * field.Range;
    }

    private static double DecodeMedian(MtsdfBitmap field, int x, int y) => MedianDistance(field, ((field.Top - y - 1) * field.Width) + (x - field.Left));

    private static double Decode(MtsdfBitmap field, int x, int y, int channel) =>
        ((field.Pixels[((((field.Top - y - 1) * field.Width) + (x - field.Left)) * 4) + channel] / 255.0) - 0.5) * field.Range;

    private static void AssertClose(double expected, double actual, string what)
    {
        var tolerance = RenderingTolerances.Get("mtsdf-distance-error-pixels");
        Assert.True(Math.Abs(expected - actual) <= tolerance, what + ": expected " + RenderingTolerances.F(expected) + " pixels, got " + RenderingTolerances.F(actual) + " (tolerance " + RenderingTolerances.F(tolerance) + ").");
    }
}
