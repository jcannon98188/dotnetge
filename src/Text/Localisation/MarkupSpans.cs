using System;
using System.Collections.Generic;
using System.Globalization;
using DotNetGE.Assets;
using DotNetGE.Ecs;

namespace DotNetGE.Text.Localisation;

/// <summary>
/// Turns the markup of a formatted message into Text Spans (ADR 0024). The markup names are the closed attribute set of a span: <c>{#color value=|#RRGGBB|}</c>,
/// <c>{#size value=1.5}</c> (a multiplier), <c>{#font stack=|fonts/ui.fontstack|}</c>, <c>{#weight value=700}</c> (a number or a name such as <c>bold</c>),
/// <c>{#italic}</c>, <c>{#underline}</c>, <c>{#strikethrough}</c>, <c>{#lang value=ja}</c>, <c>{#image src=|icons/coin.png|}</c> and <c>{#link tag=shop}</c>, each closed
/// by <c>{/name}</c> (a standalone <c>{#image .../}</c> makes an empty span). Option values follow MessageFormat 2, so a value with a character a name cannot
/// hold (<c>#</c>, <c>/</c>) is quoted with bars. A markup name or option outside that set is not an error of the message: it is
/// left out of the spans and reported in the warnings, because a translator's typo must not stop the text from showing.
/// </summary>
internal static class MarkupSpans
{
    /// <summary>Maps <paramref name="markup"/> to spans, one per markup element, in the order the elements open.</summary>
    internal static TextSpan[] Map(IReadOnlyList<Mf2MarkupSpan> markup, List<string> warnings)
    {
        var spans = new List<TextSpan>(markup.Count);
        foreach (var element in markup)
        {
            var start = element.Start;
            var length = Math.Max(0, element.End - element.Start);
            var options = element.Options;
            var color = 0u;
            var size = 0f;
            ushort weight = 0;
            ulong font = 0;
            var style = TextSpanStyle.None;
            ulong language = 0;
            ulong image = 0;
            ulong link = 0;
            switch (element.Name)
            {
                case "color":
                    if (!TryColor(Option(options, "value"), out color))
                    {
                        warnings.Add("{#color} needs value=#RRGGBB (or #RGB, #RRGGBBAA)");
                        continue;
                    }

                    break;
                case "size":
                    if (!float.TryParse(Option(options, "value"), NumberStyles.Float, CultureInfo.InvariantCulture, out size) || !(size > 0f) || float.IsInfinity(size))
                    {
                        warnings.Add("{#size} needs value=<a positive multiplier>");
                        continue;
                    }

                    break;
                case "font":
                    if (Option(options, "stack") is not { Length: > 0 } stack)
                    {
                        warnings.Add("{#font} needs stack=<path of a .fontstack>");
                        continue;
                    }

                    font = AssetId.FromPath(stack).Value;
                    break;
                case "weight":
                    if (!TryWeight(Option(options, "value"), out weight))
                    {
                        warnings.Add("{#weight} needs value=<1 to 1000, or a name such as bold>");
                        continue;
                    }

                    break;
                case "italic":
                    style = TextSpanStyle.Italic;
                    break;
                case "underline":
                    style = TextSpanStyle.Underline;
                    break;
                case "strikethrough":
                    style = TextSpanStyle.Strikethrough;
                    break;
                case "lang":
                    if (Option(options, "value") is not { Length: > 0 } tag)
                    {
                        warnings.Add("{#lang} needs value=<a BCP 47 tag>");
                        continue;
                    }

                    language = TextSpan.TagId(tag);
                    break;
                case "image":
                    if (Option(options, "src") is not { Length: > 0 } src)
                    {
                        warnings.Add("{#image} needs src=<path of an image Asset>");
                        continue;
                    }

                    image = AssetId.FromPath(src).Value;
                    break;
                case "link":
                    if (Option(options, "tag") is not { Length: > 0 } linkTag)
                    {
                        warnings.Add("{#link} needs tag=<a name the game understands>");
                        continue;
                    }

                    link = TextSpan.TagId(linkTag);
                    break;
                default:
                    warnings.Add("the markup '" + element.Name + "' is not a span attribute (color, size, font, weight, italic, underline, strikethrough, lang, image, link)");
                    continue;
            }

            // A span with nothing to cover carries no style; only an inline image is meaningful at a point.
            if (length == 0 && image == 0)
            {
                continue;
            }

            spans.Add(new TextSpan(start, length, color, 0f, weight, font, style, size, language, image, link));
        }

        return spans.ToArray();
    }

    private static string? Option(Dictionary<string, string> options, string name) => options.TryGetValue(name, out var value) ? value : null;

    private static bool TryColor(string? text, out uint color)
    {
        color = 0;
        if (text is null)
        {
            return false;
        }

        // A MessageFormat 2 option value that is not a name or a number is a quoted literal: the colour is written |#ff0000| or, unquoted, ff0000.
        var hex = text.Length > 0 && text[0] == '#' ? text.Substring(1) : text;
        if (hex.Length == 0)
        {
            return false;
        }

        if (!uint.TryParse(hex, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var value))
        {
            return false;
        }

        switch (hex.Length)
        {
            case 3:
            case 4:
                var r = (value >> (hex.Length == 4 ? 12 : 8)) & 0xF;
                var g = (value >> (hex.Length == 4 ? 8 : 4)) & 0xF;
                var b = (value >> (hex.Length == 4 ? 4 : 0)) & 0xF;
                var a = hex.Length == 4 ? value & 0xF : 0xF;
                color = ((r * 17) << 24) | ((g * 17) << 16) | ((b * 17) << 8) | (a * 17);
                return true;
            case 6:
                color = (value << 8) | 0xFF;
                return true;
            case 8:
                color = value;
                return true;
            default:
                return false;
        }
    }

    private static bool TryWeight(string? text, out ushort weight)
    {
        weight = text switch
        {
            "thin" => 100,
            "light" => 300,
            "normal" or "regular" => 400,
            "medium" => 500,
            "semibold" => 600,
            "bold" => 700,
            "heavy" or "black" => 900,
            _ => 0,
        };
        if (weight != 0)
        {
            return true;
        }

        return ushort.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out weight) && weight is >= 1 and <= 1000;
    }
}
