using System;
using System.Collections.Generic;
using System.Globalization;

namespace DotNetGE.Content.Build;

/// <summary>
/// How one font is imported (ADR 0024): which characters of the font stay in the baked file. A font's <c>.import</c> sidecar holds the option; read it with
/// <see cref="Parse"/> and hand the result to <see cref="FontImporter"/>. The sidecar is JSON that allows comments and trailing commas:
/// <c>{ "coverage": "whole" }</c> (the default), <c>{ "coverage": "from-strings" }</c>, or
/// <c>{ "coverage": { "ranges": ["U+0020-007E", "U+00E9"], "scripts": ["latin", "cyrillic"], "fromStrings": true } }</c>. A declared coverage is the union of its
/// ranges, its scripts and, with <c>fromStrings</c>, the characters of the game's String Tables (<see cref="WithCharactersOf"/>). Subsetting is opt-in because
/// dynamic text such as player names cannot be enumerated: a character outside the coverage has no glyph, so it falls to the next font of the stack.
/// </summary>
public sealed class FontImportSettings
{
    private static readonly Dictionary<string, int[]> Scripts = new(StringComparer.OrdinalIgnoreCase)
    {
        ["common"] = new[] { 0x0020, 0x00BF, 0x2000, 0x206F, 0x20A0, 0x20CF, 0x2100, 0x214F, 0x2190, 0x21FF, 0x2200, 0x22FF },
        ["latin"] = new[] { 0x0020, 0x007E, 0x00A0, 0x024F, 0x1E00, 0x1EFF, 0x2000, 0x206F, 0x20A0, 0x20CF },
        ["greek"] = new[] { 0x0370, 0x03FF, 0x1F00, 0x1FFF },
        ["cyrillic"] = new[] { 0x0400, 0x052F, 0x2DE0, 0x2DFF, 0xA640, 0xA69F },
        ["hebrew"] = new[] { 0x0590, 0x05FF },
        ["arabic"] = new[] { 0x0600, 0x06FF, 0x0750, 0x077F, 0x08A0, 0x08FF, 0xFB50, 0xFDFF, 0xFE70, 0xFEFF },
        ["devanagari"] = new[] { 0x0900, 0x097F },
        ["thai"] = new[] { 0x0E00, 0x0E7F },
        ["hangul"] = new[] { 0x1100, 0x11FF, 0x3130, 0x318F, 0xAC00, 0xD7AF },
        ["hiragana"] = new[] { 0x3040, 0x309F },
        ["katakana"] = new[] { 0x30A0, 0x30FF, 0x31F0, 0x31FF, 0xFF66, 0xFF9F },
        ["han"] = new[] { 0x2E80, 0x2FDF, 0x3000, 0x303F, 0x3400, 0x4DBF, 0x4E00, 0x9FFF, 0xF900, 0xFAFF, 0xFF00, 0xFFEF, 0x20000, 0x2A6DF },
    };

    private readonly SortedSet<int> _characters;

    private FontImportSettings(bool whole, bool fromStrings, SortedSet<int> characters)
    {
        IsWhole = whole;
        FromStrings = fromStrings;
        _characters = characters;
    }

    /// <summary>The whole font: nothing is removed. The default.</summary>
    public static FontImportSettings Whole { get; } = new(true, false, new SortedSet<int>());

    /// <summary>True when the whole font is kept.</summary>
    public bool IsWhole { get; }

    /// <summary>True when the sidecar asks for the characters of the String Tables; the project adds them with <see cref="WithCharactersOf"/>.</summary>
    public bool FromStrings { get; }

    /// <summary>The names of the scripts a sidecar may list.</summary>
    public static IReadOnlyCollection<string> ScriptNames => Scripts.Keys;

    /// <summary>Whether <paramref name="codePoint"/> is in the declared coverage. Always true for <see cref="IsWhole"/>.</summary>
    public bool Covers(int codePoint) => IsWhole || _characters.Contains(codePoint);

    /// <summary>A declared coverage of exactly the given characters.</summary>
    public static FontImportSettings OfCharacters(IEnumerable<int> codePoints)
    {
        if (codePoints is null)
        {
            throw new ArgumentNullException(nameof(codePoints));
        }

        return new FontImportSettings(false, false, new SortedSet<int>(codePoints));
    }

    /// <summary>These settings with the characters of <paramref name="texts"/> (the messages of String Tables, the literals of Scenes) added to a declared coverage.</summary>
    public FontImportSettings WithCharactersOf(IEnumerable<string> texts)
    {
        if (texts is null)
        {
            throw new ArgumentNullException(nameof(texts));
        }

        if (IsWhole)
        {
            return this;
        }

        var characters = new SortedSet<int>(_characters);
        foreach (var text in texts)
        {
            for (var i = 0; i < text.Length; i++)
            {
                int codePoint = text[i];
                if (char.IsHighSurrogate(text[i]) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]))
                {
                    codePoint = char.ConvertToUtf32(text[i], text[i + 1]);
                    i++;
                }

                characters.Add(codePoint);
            }
        }

        return new FontImportSettings(false, FromStrings, characters);
    }

    /// <summary>Reads a font's <c>.import</c> sidecar.</summary>
    /// <exception cref="FormatException">The text is not a valid sidecar; the message names the problem.</exception>
    public static FontImportSettings Parse(string text)
    {
        var root = FontJson.Root(text, "A font's .import");
        foreach (var key in root.Keys)
        {
            if (key == "prebake")
            {
                throw new FormatException("A font's .import asks for \"prebake\", which this build does not do yet; glyphs are generated on demand (ADR 0015).");
            }

            if (key != "coverage")
            {
                throw new FormatException("A font's .import has a key '" + key + "' that is not coverage.");
            }
        }

        if (!root.TryGetValue("coverage", out var coverage))
        {
            return Whole;
        }

        if (coverage is string word)
        {
            if (word == "whole")
            {
                return Whole;
            }

            if (word == "from-strings")
            {
                return new FontImportSettings(false, true, new SortedSet<int>());
            }

            throw new FormatException("The coverage \"" + word + "\" is not whole or from-strings.");
        }

        if (coverage is not Dictionary<string, object?> map)
        {
            throw new FormatException("The coverage is \"whole\", \"from-strings\" or an object with ranges, scripts and fromStrings.");
        }

        FontJson.OnlyKeys(map, "The coverage", "ranges", "scripts", "fromStrings");
        var characters = new SortedSet<int>();
        if (map.TryGetValue("ranges", out var rangesValue))
        {
            if (rangesValue is not List<object?> ranges)
            {
                throw new FormatException("The coverage's \"ranges\" is a list such as [\"U+0020-007E\", \"U+00E9\"].");
            }

            foreach (var range in ranges)
            {
                ReadRange(range as string, characters);
            }
        }

        if (map.TryGetValue("scripts", out var scriptsValue))
        {
            if (scriptsValue is not List<object?> scripts)
            {
                throw new FormatException("The coverage's \"scripts\" is a list of script names.");
            }

            foreach (var script in scripts)
            {
                if (script is not string name || !Scripts.TryGetValue(name, out var pairs))
                {
                    throw new FormatException("The script " + (script as string ?? "(not a string)") + " is not one of " + string.Join(", ", Scripts.Keys) + ".");
                }

                for (var i = 0; i < pairs.Length; i += 2)
                {
                    for (var c = pairs[i]; c <= pairs[i + 1]; c++)
                    {
                        characters.Add(c);
                    }
                }
            }
        }

        var fromStrings = false;
        if (map.TryGetValue("fromStrings", out var fromValue))
        {
            fromStrings = fromValue as bool? ?? throw new FormatException("The coverage's \"fromStrings\" is true or false.");
        }

        if (characters.Count == 0 && !fromStrings)
        {
            throw new FormatException("The coverage names no ranges, no scripts and no strings, so it would keep no characters; use \"whole\" to keep the whole font.");
        }

        return new FontImportSettings(false, fromStrings, characters);
    }

    private static void ReadRange(string? text, SortedSet<int> characters)
    {
        if (text is null || !text.StartsWith("U+", StringComparison.OrdinalIgnoreCase))
        {
            throw new FormatException("A range is written U+0041 or U+0041-005A.");
        }

        var dash = text.IndexOf('-');
        var first = dash < 0 ? text.Substring(2) : text.Substring(2, dash - 2);
        var last = dash < 0 ? first : text.Substring(dash + 1);
        if (!int.TryParse(first, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var low)
            || !int.TryParse(last, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var high)
            || low > high
            || high > 0x10FFFF)
        {
            throw new FormatException("The range '" + text + "' is not written U+0041 or U+0041-005A with the first code point not after the last.");
        }

        for (var c = low; c <= high; c++)
        {
            characters.Add(c);
        }
    }
}
