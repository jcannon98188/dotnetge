using System;
using System.Collections.Generic;
using DotNetGE.Testing.Cases;
using DotNetGE.Text.Fonts;

namespace DotNetGE.Text.Shaping.Cases;

/// <summary>
/// The gates of the script shaping engines beyond Latin (ticket engine-v1-build/31, ADR 0015): each engine's output for every
/// recorded font and corpus must equal HarfBuzz 15.2.0's, the committed allowlist being the only permitted differences, and an
/// engine is registered in <see cref="ScriptEngines"/> only when its recordings are listed here and pass.
/// </summary>
public static class HbShapeScriptCases
{
    /// <summary>Every recording that gates an engine other than the Latin ones of <see cref="HbShapeCases"/>.</summary>
    internal static readonly HbShapeRecording[] Recordings =
    [
        new("david-libre-regular", "hebrew", "hebrew", "Hebr", "he", true, "hebrew"),
        new("david-libre-regular", "hebrew-ltr", "hebrew", "Hebr", "he", false, "hebrew"),
        new("alef-regular", "hebrew", "hebrew", "Hebr", "he", true, "hebrew"),
        new("noto-serif-hebrew", "hebrew", "hebrew", "Hebr", "he", true, "hebrew"),
        new("gentium-plus-regular", "cyrillic", "cyrillic", "Cyrl", "ru", false, "default"),
        new("gentium-plus-regular", "cyrillic-bg", "cyrillic", "Cyrl", "bg", false, "default"),
        new("gentium-plus-regular", "greek", "greek", "Grek", "el", false, "default"),
        new("charis-sil-regular", "cyrillic", "cyrillic", "Cyrl", "ru", false, "default"),
        new("charis-sil-regular", "greek", "greek", "Grek", "el", false, "default"),
        new("source-sans-3-regular", "cyrillic", "cyrillic", "Cyrl", "ru", false, "default"),
        new("source-sans-3-regular", "greek", "greek", "Grek", "el", false, "default"),
        new("cardo-regular", "greek", "greek", "Grek", "el", false, "default"),
        new("mplus1p-regular", "cjk", "cjk", "Hani", "ja", false, "default"),
        new("noto-sans-armenian", "armenian", "armenian", "Armn", "hy", false, "default"),
        new("noto-sans-georgian", "georgian", "georgian", "Geor", "ka", false, "default"),
        new("amiri-regular", "arabic", "arabic", "Arab", "ar", true, "arabic"),
        new("amiri-regular", "arabic-ltr", "arabic", "Arab", "ar", false, "arabic"),
        new("scheherazade-new-regular", "arabic", "arabic", "Arab", "ar", true, "arabic"),
        new("noto-naskh-arabic", "arabic", "arabic", "Arab", "ar", true, "arabic"),
        new("noto-sans-syriac", "syriac", "syriac", "Syrc", "syr", true, "arabic"),
        new("sarabun-regular", "thai", "thai", "Thai", "th", false, "thai"),
        new("noto-sans-thai", "thai", "thai", "Thai", "th", false, "thai"),
        new("noto-sans-lao", "lao", "lao", "Laoo", "lo", false, "thai"),
    ];

    [Case(Name = "hb-shape-david-libre-regular-hebrew")]
    public static void David_libre_regular_hebrew() => Verify("david-libre-regular", "hebrew");

    [Case(Name = "hb-shape-david-libre-regular-hebrew-ltr")]
    public static void David_libre_regular_hebrew_ltr() => Verify("david-libre-regular", "hebrew-ltr");

    [Case(Name = "hb-shape-alef-regular-hebrew")]
    public static void Alef_regular_hebrew() => Verify("alef-regular", "hebrew");

    [Case(Name = "hb-shape-noto-serif-hebrew-hebrew")]
    public static void Noto_serif_hebrew_hebrew() => Verify("noto-serif-hebrew", "hebrew");

    [Case(Name = "hb-shape-gentium-plus-regular-cyrillic")]
    public static void Gentium_plus_regular_cyrillic() => Verify("gentium-plus-regular", "cyrillic");

    [Case(Name = "hb-shape-gentium-plus-regular-cyrillic-bg")]
    public static void Gentium_plus_regular_cyrillic_bg() => Verify("gentium-plus-regular", "cyrillic-bg");

    [Case(Name = "hb-shape-gentium-plus-regular-greek")]
    public static void Gentium_plus_regular_greek() => Verify("gentium-plus-regular", "greek");

    [Case(Name = "hb-shape-charis-sil-regular-cyrillic")]
    public static void Charis_sil_regular_cyrillic() => Verify("charis-sil-regular", "cyrillic");

    [Case(Name = "hb-shape-charis-sil-regular-greek")]
    public static void Charis_sil_regular_greek() => Verify("charis-sil-regular", "greek");

    [Case(Name = "hb-shape-source-sans-3-regular-cyrillic")]
    public static void Source_sans_3_regular_cyrillic() => Verify("source-sans-3-regular", "cyrillic");

    [Case(Name = "hb-shape-source-sans-3-regular-greek")]
    public static void Source_sans_3_regular_greek() => Verify("source-sans-3-regular", "greek");

    [Case(Name = "hb-shape-cardo-regular-greek")]
    public static void Cardo_regular_greek() => Verify("cardo-regular", "greek");

    [Case(Name = "hb-shape-mplus1p-regular-cjk")]
    public static void Mplus1p_regular_cjk() => Verify("mplus1p-regular", "cjk");

    [Case(Name = "hb-shape-noto-sans-armenian-armenian")]
    public static void Noto_sans_armenian_armenian() => Verify("noto-sans-armenian", "armenian");

    [Case(Name = "hb-shape-noto-sans-georgian-georgian")]
    public static void Noto_sans_georgian_georgian() => Verify("noto-sans-georgian", "georgian");

    [Case(Name = "hb-shape-amiri-regular-arabic")]
    public static void Amiri_regular_arabic() => Verify("amiri-regular", "arabic");

    [Case(Name = "hb-shape-amiri-regular-arabic-ltr")]
    public static void Amiri_regular_arabic_ltr() => Verify("amiri-regular", "arabic-ltr");

    [Case(Name = "hb-shape-scheherazade-new-regular-arabic")]
    public static void Scheherazade_new_regular_arabic() => Verify("scheherazade-new-regular", "arabic");

    [Case(Name = "hb-shape-noto-naskh-arabic-arabic")]
    public static void Noto_naskh_arabic_arabic() => Verify("noto-naskh-arabic", "arabic");

    [Case(Name = "hb-shape-noto-sans-syriac-syriac")]
    public static void Noto_sans_syriac_syriac() => Verify("noto-sans-syriac", "syriac");

    [Case(Name = "hb-shape-sarabun-regular-thai")]
    public static void Sarabun_regular_thai() => Verify("sarabun-regular", "thai");

    [Case(Name = "hb-shape-noto-sans-thai-thai")]
    public static void Noto_sans_thai_thai() => Verify("noto-sans-thai", "thai");

    [Case(Name = "hb-shape-noto-sans-lao-lao")]
    public static void Noto_sans_lao_lao() => Verify("noto-sans-lao", "lao");

    /// <summary>Every registered engine is gated by at least one recording (the Latin recordings gate the default engine), and each recording gates the engine its script uses.</summary>
    [Case(Name = "script-engines-are-gated")]
    public static void Registered_engines_have_recordings()
    {
        var gated = new HashSet<string> { "default" };
        foreach (var recording in Recordings)
        {
            Assert.Equal(ScriptEngines.EngineOf(recording.Script), recording.Engine, "The recording " + recording.Name + " names the engine its script uses.");
            gated.Add(recording.Engine);
        }

        foreach (var engine in ScriptEngines.Registered)
        {
            Assert.True(gated.Contains(engine.Name), "The engine '" + engine.Name + "' is registered but no recording gates it.");
        }
    }

    /// <summary>A script without a registered engine is refused, never shaped with the wrong one.</summary>
    [Case(Name = "unregistered-script-is-refused")]
    public static void Unregistered_script_is_refused()
    {
        var threw = false;
        try
        {
            _ = ShapeProperties.Create("Zzzz", false, null);
        }
        catch (NotSupportedException)
        {
            threw = true;
        }

        Assert.True(threw, "Shaping a script with no registered engine throws NotSupportedException.");
    }

    private static void Verify(string font, string variant)
    {
        foreach (var recording in Recordings)
        {
            if (recording.Font == font && recording.Variant == variant)
            {
                HbShapeVerifier.Verify(recording);
                return;
            }
        }

        throw new InvalidOperationException("No recording " + font + "." + variant + " is listed in HbShapeScriptCases.Recordings.");
    }
}
