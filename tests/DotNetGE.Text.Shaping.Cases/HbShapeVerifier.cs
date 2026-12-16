using System.Collections.Generic;
using System.Text;
using DotNetGE.Testing.Cases;
using DotNetGE.Text.Fonts;

namespace DotNetGE.Text.Shaping.Cases;

/// <summary>
/// One recorded hb-shape run: a font, a corpus, the script, language and direction it was recorded with, the features, and the
/// script engine the run gates. The recording is <c>tests/recordings/hb-shape/&lt;font&gt;.&lt;variant&gt;.txt</c>.
/// </summary>
/// <param name="Font">The font's short name (embedded as <c>fonts/&lt;font&gt;</c>).</param>
/// <param name="Variant">The variant, which also names the recording.</param>
/// <param name="Corpus">The corpus name (<c>corpus-&lt;corpus&gt;.txt</c>).</param>
/// <param name="Script">The ISO 15924 script code the run was shaped as.</param>
/// <param name="Language">The BCP 47 language the run was shaped as.</param>
/// <param name="Rtl">True for a right-to-left run.</param>
/// <param name="Engine">The name of the script engine the recording gates.</param>
/// <param name="Features">The features the run turned on or off (hb-shape syntax), or empty.</param>
internal sealed record HbShapeRecording(string Font, string Variant, string Corpus, string Script, string Language, bool Rtl, string Engine, string Features = "")
{
    /// <summary>The recording's name, as the allowlist names it.</summary>
    public string Name => Font + "." + Variant;
}

/// <summary>Compares the managed shaper with one recording, line by line, the allowlist being the only permitted differences.</summary>
internal static class HbShapeVerifier
{
    public static void Verify(HbShapeRecording recording)
    {
        var fontData = Resources.TryRead("fonts/" + recording.Font);
        if (fontData is null)
        {
            SkipOrFailForMissingFont(recording.Font);
            return;
        }

        var corpus = HbShapeFormat.Lines(Resources.ReadText("hb-shape/corpus-" + recording.Corpus + ".txt"));
        var expected = HbShapeFormat.Lines(Resources.ReadText("hb-shape/" + recording.Name + ".txt"));
        Assert.Equal(corpus.Count, expected.Count, "The recording has one line per corpus line.");

        var allowed = Allowlist.For(recording.Name);
        var shaper = new Shaper(FontFace.Parse(fontData));
        var props = ShapeProperties.Create(recording.Script, recording.Rtl, recording.Language);
        var features = Shaper.ParseFeatures(recording.Features);

        var problems = new StringBuilder();
        var differences = 0;
        for (var i = 0; i < corpus.Count; i++)
        {
            var actual = HbShapeFormat.ShapeLine(shaper, props, corpus[i], features);
            var same = actual == expected[i];
            var number = i + 1;
            if (allowed.TryGetValue(number, out var reason))
            {
                if (same)
                {
                    problems.Append("Stale allowlist entry: ").Append(recording.Name).Append(' ').Append(number).Append(" no longer differs (").Append(reason).Append(").\n");
                }

                continue;
            }

            if (!same)
            {
                differences++;
                if (differences <= 3)
                {
                    problems.Append("Line ").Append(number).Append(": ").Append(corpus[i]).Append('\n')
                        .Append("  expected ").Append(expected[i]).Append('\n')
                        .Append("  actual   ").Append(actual).Append('\n');
                }
            }
        }

        if (differences > 0)
        {
            problems.Append(differences).Append(" of ").Append(corpus.Count).Append(" lines differ from HarfBuzz in ").Append(recording.Name).Append(".\n");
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
