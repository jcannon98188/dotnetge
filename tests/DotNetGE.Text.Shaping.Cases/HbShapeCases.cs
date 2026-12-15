using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using DotNetGE.Testing.Cases;
using DotNetGE.Text.Fonts;

namespace DotNetGE.Text.Shaping.Cases;

/// <summary>
/// The Latin shaping suite: the managed shaper's output for each font, feature set and corpus line, compared with the Recorded Oracle
/// Output of HarfBuzz 15.2.0's hb-shape (zero differences, apart from the lines named in the embedded allowlist.txt).
/// </summary>
public static class HbShapeCases
{
    [Case(Name = "hb-shape-cardo-regular-default")]
    public static void Cardo_regular_default() => Verify("cardo-regular", "default");

    [Case(Name = "hb-shape-cardo-regular-nokern")]
    public static void Cardo_regular_nokern() => Verify("cardo-regular", "nokern");

    [Case(Name = "hb-shape-cardo-regular-extra")]
    public static void Cardo_regular_extra() => Verify("cardo-regular", "extra");

    [Case(Name = "hb-shape-charis-sil-regular-default")]
    public static void Charis_sil_regular_default() => Verify("charis-sil-regular", "default");

    [Case(Name = "hb-shape-charis-sil-regular-nokern")]
    public static void Charis_sil_regular_nokern() => Verify("charis-sil-regular", "nokern");

    [Case(Name = "hb-shape-charis-sil-regular-extra")]
    public static void Charis_sil_regular_extra() => Verify("charis-sil-regular", "extra");

    [Case(Name = "hb-shape-crimson-text-regular-default")]
    public static void Crimson_text_regular_default() => Verify("crimson-text-regular", "default");

    [Case(Name = "hb-shape-crimson-text-regular-nokern")]
    public static void Crimson_text_regular_nokern() => Verify("crimson-text-regular", "nokern");

    [Case(Name = "hb-shape-crimson-text-regular-extra")]
    public static void Crimson_text_regular_extra() => Verify("crimson-text-regular", "extra");

    [Case(Name = "hb-shape-gentium-plus-regular-default")]
    public static void Gentium_plus_regular_default() => Verify("gentium-plus-regular", "default");

    [Case(Name = "hb-shape-gentium-plus-regular-nokern")]
    public static void Gentium_plus_regular_nokern() => Verify("gentium-plus-regular", "nokern");

    [Case(Name = "hb-shape-gentium-plus-regular-extra")]
    public static void Gentium_plus_regular_extra() => Verify("gentium-plus-regular", "extra");

    [Case(Name = "hb-shape-lato-regular-default")]
    public static void Lato_regular_default() => Verify("lato-regular", "default");

    [Case(Name = "hb-shape-lato-regular-nokern")]
    public static void Lato_regular_nokern() => Verify("lato-regular", "nokern");

    [Case(Name = "hb-shape-lato-regular-extra")]
    public static void Lato_regular_extra() => Verify("lato-regular", "extra");

    [Case(Name = "hb-shape-source-sans-3-regular-default")]
    public static void Source_sans_3_regular_default() => Verify("source-sans-3-regular", "default");

    [Case(Name = "hb-shape-source-sans-3-regular-nokern")]
    public static void Source_sans_3_regular_nokern() => Verify("source-sans-3-regular", "nokern");

    [Case(Name = "hb-shape-source-sans-3-regular-extra")]
    public static void Source_sans_3_regular_extra() => Verify("source-sans-3-regular", "extra");

    [Case(Name = "hb-shape-spectral-regular-default")]
    public static void Spectral_regular_default() => Verify("spectral-regular", "default");

    [Case(Name = "hb-shape-spectral-regular-nokern")]
    public static void Spectral_regular_nokern() => Verify("spectral-regular", "nokern");

    [Case(Name = "hb-shape-spectral-regular-extra")]
    public static void Spectral_regular_extra() => Verify("spectral-regular", "extra");

    private static void Verify(string font, string variant)
    {
        var fontData = Resources.TryRead("fonts/" + font);
        if (fontData is null)
        {
            SkipOrFailForMissingFont(font);
            return;
        }

        var corpus = HbShapeFormat.Lines(Resources.ReadText("hb-shape/corpus-latin.txt"));
        var recording = HbShapeFormat.Lines(Resources.ReadText("hb-shape/" + font + "." + variant + ".txt"));
        Assert.Equal(corpus.Count, recording.Count, "The recording has one line per corpus line.");

        var recordingName = font + "." + variant;
        var allowed = Allowlist.For(recordingName);
        var shaper = new Shaper(FontFace.Parse(fontData));
        var features = Shaper.ParseFeatures(HbShapeFormat.FeaturesOf(variant));

        var problems = new StringBuilder();
        var differences = 0;
        for (var i = 0; i < corpus.Count; i++)
        {
            var actual = HbShapeFormat.ShapeLine(shaper, corpus[i], features);
            var same = actual == recording[i];
            var number = i + 1;
            if (allowed.TryGetValue(number, out var reason))
            {
                if (same)
                {
                    problems.Append("Stale allowlist entry: ").Append(recordingName).Append(' ').Append(number).Append(" no longer differs (").Append(reason).Append(").\n");
                }

                continue;
            }

            if (!same)
            {
                differences++;
                if (differences <= 3)
                {
                    problems.Append("Line ").Append(number).Append(": ").Append(corpus[i]).Append('\n')
                        .Append("  expected ").Append(recording[i]).Append('\n')
                        .Append("  actual   ").Append(actual).Append('\n');
                }
            }
        }

        if (differences > 0)
        {
            problems.Append(differences).Append(" of ").Append(corpus.Count).Append(" lines differ from HarfBuzz in ").Append(recordingName).Append(".\n");
        }

        if (problems.Length > 0)
        {
            Assert.Fail(problems.ToString());
        }
    }

    private static void SkipOrFailForMissingFont(string font)
    {
        var message = "The font '" + font + "' was not embedded: fetch it with 'dotnet run --project eng/Build -- oracles fetch' and rebuild.";
        if (OracleCache.IsCi)
        {
            Assert.Fail("A missing Oracle fails CI (ADR 0020). " + message);
        }

        Assert.Skip("SKIPPED, Oracle missing: " + message);
    }
}
