using DotNetGE.Testing.Cases;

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

    private static void Verify(string font, string variant) =>
        HbShapeVerifier.Verify(new HbShapeRecording(font, variant, "latin", "Latn", "en", false, "default", HbShapeFormat.FeaturesOf(variant)));
}
