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
    ];

    [Case(Name = "hb-shape-david-libre-regular-hebrew")]
    public static void David_libre_regular_hebrew() => Verify("david-libre-regular", "hebrew");

    [Case(Name = "hb-shape-david-libre-regular-hebrew-ltr")]
    public static void David_libre_regular_hebrew_ltr() => Verify("david-libre-regular", "hebrew-ltr");

    [Case(Name = "hb-shape-alef-regular-hebrew")]
    public static void Alef_regular_hebrew() => Verify("alef-regular", "hebrew");

    [Case(Name = "hb-shape-noto-serif-hebrew-hebrew")]
    public static void Noto_serif_hebrew_hebrew() => Verify("noto-serif-hebrew", "hebrew");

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
