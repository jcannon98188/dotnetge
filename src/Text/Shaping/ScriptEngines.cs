using System;
using System.Collections.Generic;
using DotNetGE.Text.Fonts;

namespace DotNetGE.Text.Shaping;

/// <summary>What the shaper needs to know about one run's script and language: the ISO 15924 code, the direction and the OpenType tags.</summary>
/// <param name="Script">The ISO 15924 script code (<c>Latn</c>, <c>Hebr</c>, <c>Arab</c>).</param>
/// <param name="Rtl">True when the run is laid out right to left.</param>
/// <param name="ScriptTags">The OpenType script tags to try, newest first.</param>
/// <param name="LanguageTags">The OpenType language system tags to try.</param>
internal sealed record ShapeProperties(string Script, bool Rtl, uint[] ScriptTags, uint[] LanguageTags)
{
    /// <summary>Latin text, left to right, in English: the properties of the original Latin shaper.</summary>
    public static ShapeProperties Latin { get; } = Create("Latn", false, "en");

    /// <summary>Builds the properties for a script and an optional BCP 47 language tag.</summary>
    /// <exception cref="NotSupportedException">The script has no shaping engine that has passed its gate.</exception>
    public static ShapeProperties Create(string script, bool rtl, string? language)
    {
        var info = ScriptEngines.Info(script);
        return new ShapeProperties(script, rtl, info.OtTags, ScriptEngines.LanguageTags(language));
    }
}

/// <summary>The static facts about a script: its OpenType tags and native direction.</summary>
internal sealed record ScriptInfo(uint[] OtTags, bool NativeRtl);

/// <summary>
/// The registry of script shaping engines. A script is shaped only when its engine is registered here, and an engine is
/// registered only when its differential gate (the Cases of <c>DotNetGE.Text.Shaping.Cases</c> against HarfBuzz recordings,
/// with the committed allowlist as the only exceptions) passes; anything else throws <see cref="NotSupportedException"/>
/// instead of silently shaping with the wrong engine.
/// </summary>
internal static class ScriptEngines
{
    private static readonly Dictionary<string, ScriptInfo> Scripts = BuildScripts();

    /// <summary>The engines that are registered (and so shipped), by name.</summary>
    public static IReadOnlyList<ScriptShaper> Registered { get; } =
    [
        DefaultShaper.Instance,
        HebrewShaper.Instance,
        ArabicShaper.Instance,
        ThaiShaper.Instance,
    ];

    /// <summary>The scripts each engine serves, for the gate that every registered engine has recordings.</summary>
    public static IEnumerable<string> ScriptsOf(string engine)
    {
        foreach (var (iso, _) in Scripts)
        {
            if (EngineOf(iso) == engine)
            {
                yield return iso;
            }
        }
    }

    public static ScriptInfo Info(string script)
    {
        if (!Scripts.TryGetValue(script, out var info))
        {
            throw new NotSupportedException("No shaping engine is registered for the script '" + script + "'.");
        }

        return info;
    }

    /// <summary>Picks the shaper for a script, direction and chosen GSUB script tag (<c>hb_ot_shaper_categorize</c>).</summary>
    public static ScriptShaper Categorize(string script, bool rtl, uint gsubScript)
    {
        _ = Info(script);
        return script switch
        {
            "Hebr" => HebrewShaper.Instance,

            // Arabic always uses its own shaper; the other joining scripts do unless the font was designed for the default script.
            "Arab" => ArabicShaper.Instance,
            "Syrc" when gsubScript != DefaultScriptTag => ArabicShaper.Instance,
            "Thai" or "Laoo" => ThaiShaper.Instance,
            _ => DefaultShaper.Instance,
        };
    }

    private static readonly uint DefaultScriptTag = Be.Tag("DFLT");

    /// <summary>The name of the engine that shapes a script (for Syriac, the engine used unless the font was designed for the default script).</summary>
    public static string EngineOf(string script) => script switch
    {
        "Hebr" => "hebrew",
        "Arab" or "Syrc" => "arabic",
        "Thai" or "Laoo" => "thai",
        _ => "default",
    };

    /// <summary>Maps a BCP 47 language to its OpenType language system tags (the languages the shaping corpora use).</summary>
    public static uint[] LanguageTags(string? language)
    {
        if (string.IsNullOrEmpty(language))
        {
            return [];
        }

        var primary = language.Split('-')[0].ToLowerInvariant();
        var tag = primary switch
        {
            "en" => "ENG ",
            "ru" => "RUS ",
            "el" => "ELL ",
            "he" => "IWR ",
            "uk" => "UKR ",
            "bg" => "BGR ",
            "sr" => "SRB ",
            "ar" => "ARA ",
            "fa" => "FAR ",
            "ur" => "URD ",
            "syr" => "SYR ",
            "th" => "THA ",
            "lo" => "LAO ",
            "ko" => "KOR ",
            "ja" => "JAN ",
            "hy" => "HYE ",
            "ka" => "KAT ",
            _ => null,
        };
        return tag is null ? [] : [Be.Tag(tag)];
    }

    private static Dictionary<string, ScriptInfo> BuildScripts()
    {
        var d = new Dictionary<string, ScriptInfo>();
        void Add(string iso, bool rtl, params string[] tags)
        {
            var t = new uint[tags.Length];
            for (var i = 0; i < t.Length; i++)
            {
                t[i] = Be.Tag(tags[i]);
            }

            d[iso] = new ScriptInfo(t, rtl);
        }

        // Scripts shaped by the default shaper.
        Add("Latn", false, "latn");
        Add("Cyrl", false, "cyrl");
        Add("Grek", false, "grek");
        Add("Armn", false, "armn");
        Add("Geor", false, "geor");
        Add("Hani", false, "hani");
        Add("Hira", false, "kana");
        Add("Kana", false, "kana");

        // Dedicated engines.
        Add("Hebr", true, "hebr");
        Add("Arab", true, "arab");
        Add("Syrc", true, "syrc");
        Add("Thai", false, "thai");
        Add("Laoo", false, "lao ");
        return d;
    }
}
