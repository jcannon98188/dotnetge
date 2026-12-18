using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using DotNetGE.Ecs;
using DotNetGE.Testing.Cases;
using DotNetGE.Text.Fonts;
using DotNetGE.Text.Layout;
using DotNetGE.Text.Shaping;

namespace DotNetGE.Benchmarks;

/// <summary>
/// The text layout scenes (showcase-demos/09, ADR 0027): <c>TextLayoutBuilder.Build</c> on a short text, a paragraph and a long text, each at a fixed font size and width, with the Lato Regular
/// of the Oracle cache. Layout today is left-to-right only: <see cref="TextLayoutBuilder"/> mirrors the alignment of a right-to-left style but does not reorder glyphs, so the scenes are plain English
/// text and say nothing about right-to-left, bidirectional or non-Latin text. The builder itself is timed, not the cached layout Service,
/// so every layout in a run is a real one; a run does a fixed number of layouts so the median is per many layouts, and the runner reports time and allocation for one.
/// </summary>
internal static class TextScenes
{
    /// <summary>Why the scenes are what they are, written into the runner's JSON beside every text layout result.</summary>
    private const string Description =
        "TextLayoutBuilder.Build of fixed ASCII English text in Lato Regular, uncached, with the shaper's tables warm. Layout is left-to-right only (a right-to-left style mirrors alignment but does not reorder glyphs yet) and the text is Latin, so no bidirectional layout and no other script's shaping is measured or claimed.";

    private const ulong LatoId = 1;

    private static readonly string[] Sentences =
    [
        "The crate slid across the warehouse floor and stopped against the far wall.",
        "Every lamp along the corridor flickered once, then settled into a steady amber glow.",
        "Nobody remembered who had stacked the shelves so high, but the ladder still worked.",
        "She counted forty-two boxes, wrote the number down, and counted them again to be sure.",
        "Rain drummed on the skylight while the forklift idled, patient and slightly out of tune.",
        "A map of the old district hung by the door, its corners curled and its streets half erased.",
        "The night shift brought coffee, a radio playing something quiet, and a list of late orders.",
        "By morning the floor was clear, the doors were open, and the first truck was already backing in.",
    ];

    public static IReadOnlyList<Scene> All { get; } =
    [
        new("text-layout-short", () => Prepare(ShortText(), 24f, 320f, 2000, minimumLines: 1, maximumLines: 1), Operations: 2000, Description: Description, Unavailable: Unavailable),
        new("text-layout-paragraph", () => Prepare(ParagraphText(), 16f, 480f, 100, minimumLines: 4, maximumLines: 40), Operations: 100, Description: Description, Unavailable: Unavailable),
        new("text-layout-long", () => Prepare(LongText(), 14f, 640f, 5, minimumLines: 100, maximumLines: 1000), Operations: 5, Description: Description, Unavailable: Unavailable),
    ];

    /// <summary>The text of a button or a label: twenty characters on one line.</summary>
    public static string ShortText() => "Press Start to begin";

    /// <summary>One paragraph of 604 characters that wraps over several lines at 480 pixels and 16 pixels.</summary>
    public static string ParagraphText()
    {
        var text = new StringBuilder();
        for (var i = 0; i < 7; i++)
        {
            text.Append(Sentences[i]).Append(' ');
        }

        return text.ToString().TrimEnd();
    }

    /// <summary>Forty paragraphs separated by hard line breaks, about fourteen thousand characters: a dialogue log or a credits roll.</summary>
    public static string LongText()
    {
        var text = new StringBuilder();
        for (var paragraph = 0; paragraph < 40; paragraph++)
        {
            if (paragraph > 0)
            {
                text.Append('\n');
            }

            for (var i = 0; i < 4; i++)
            {
                text.Append(Sentences[(paragraph + (i * 3)) % Sentences.Length]).Append(' ');
            }
        }

        return text.ToString().TrimEnd();
    }

    private static string? Unavailable() =>
        OracleCache.Find("font-lato-regular") is null ? $"the font 'font-lato-regular' is not in the Oracle cache; run `{OracleCache.FetchCommand} font-lato-regular`" : null;

    private static TimedWork Prepare(string text, float size, float width, int layouts, int minimumLines, int maximumLines)
    {
        var directory = OracleCache.Find("font-lato-regular") ?? throw new InvalidOperationException("The font is not in the Oracle cache.");
        var fonts = new LatoOnly(FontFace.Parse(File.ReadAllBytes(Path.Combine(directory, "Lato-Regular.ttf"))));
        var shapers = new Dictionary<FontFace, Shaper>();
        var value = new TextValue(text);
        var style = TextStyle.Plain(LatoId, size);

        // One layout before the timed ones, so the shaper's tables are built and the type's static state is ready: a game lays text out for the whole of its life with a warm Service.
        var reference = TextLayoutBuilder.Build(value, style, width, fonts, shapers);
        if (reference.Lines.Count < minimumLines || reference.Lines.Count > maximumLines || reference.Glyphs.Count == 0)
        {
            throw new InvalidOperationException($"The {size} px text laid out to {reference.Lines.Count} lines and {reference.Glyphs.Count} glyphs, outside the {minimumLines} to {maximumLines} lines the scene expects: the scene no longer measures what it says.");
        }

        return new TimedWork(() =>
        {
            var lines = 0;
            for (var i = 0; i < layouts; i++)
            {
                lines += TextLayoutBuilder.Build(value, style, width, fonts, shapers).Lines.Count;
            }

            // The layouts are identical, so the lines are too; this also keeps every layout live until it was counted.
            if (lines != reference.Lines.Count * layouts)
            {
                throw new InvalidOperationException("A layout of the same text, style and width came out different from the first.");
            }
        });
    }

    /// <summary>The one font the scenes use.</summary>
    private sealed class LatoOnly : IFontProvider
    {
        private readonly FontFace _face;

        public LatoOnly(FontFace face) => _face = face;

        public FontFace? GetFont(ulong font) => font == LatoId ? _face : null;
    }
}
