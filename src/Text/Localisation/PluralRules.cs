using System;
using System.Collections.Generic;
using System.Globalization;

namespace DotNetGE.Text.Localisation;

/// <summary>The CLDR plural categories.</summary>
internal enum PluralCategory
{
    /// <summary>The catch-all category every locale has.</summary>
    Other = 0,

    /// <summary>The zero category.</summary>
    Zero,

    /// <summary>The one category.</summary>
    One,

    /// <summary>The two category.</summary>
    Two,

    /// <summary>The few category.</summary>
    Few,

    /// <summary>The many category.</summary>
    Many,
}

/// <summary>The CLDR plural operands of a number (UTS 35 part 3): n, i, v, w, f, t and the compact exponent c (also e).</summary>
internal readonly struct PluralOperands
{
    private PluralOperands(decimal n, decimal i, decimal v, decimal w, decimal f, decimal t, decimal c)
    {
        N = n;
        I = i;
        V = v;
        W = w;
        F = f;
        T = t;
        C = c;
    }

    public decimal N { get; }

    public decimal I { get; }

    public decimal V { get; }

    public decimal W { get; }

    public decimal F { get; }

    public decimal T { get; }

    public decimal C { get; }

    /// <summary>The operands of a number, given the compact exponent (0 when the number is not shown in compact form).</summary>
    public static PluralOperands Of(DecimalValue value, int compactExponent)
    {
        var integer = Parse(value.IntegerDigits);
        var fractionText = value.FractionDigits;
        var trimmed = fractionText.TrimEnd('0');
        var n = Parse(value.IntegerDigits + (fractionText.Length > 0 ? "." + fractionText : string.Empty));
        return new PluralOperands(n, integer, fractionText.Length, trimmed.Length, Parse(fractionText), Parse(trimmed), compactExponent);
    }

    private static decimal Parse(string digits) =>
        digits.Length == 0 ? 0m : decimal.TryParse(digits, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var result) ? result : 0m;

    public decimal Get(char operand) => operand switch
    {
        'n' => N,
        'i' => I,
        'v' => V,
        'w' => W,
        'f' => F,
        't' => T,
        _ => C, // 'c' and 'e'
    };
}

/// <summary>
/// The CLDR plural rules (ADR 0024): <see cref="CldrData"/> holds the rule text of every locale and a rule is parsed on its first use, so nothing is
/// built for a locale the game never asks about. There is no reflection and no generated code to trim, so it is the same on CoreCLR, NativeAOT and Mono WASM.
/// </summary>
internal static class PluralRules
{
    private static readonly object Gate = new();
    private static Dictionary<string, string>? _cardinalText;
    private static Dictionary<string, string>? _ordinalText;
    private static readonly Dictionary<string, Rule[]> Parsed = [];

    /// <summary>The category of a number for a locale; <see cref="PluralCategory.Other"/> for a locale with no rules.</summary>
    public static PluralCategory Select(string locale, bool ordinal, in PluralOperands operands)
    {
        foreach (var rule in RulesOf(locale, ordinal))
        {
            if (rule.Matches(operands))
            {
                return rule.Category;
            }
        }

        return PluralCategory.Other;
    }

    /// <summary>The categories a locale defines besides <see cref="PluralCategory.Other"/>, in CLDR order.</summary>
    public static IReadOnlyList<PluralCategory> CategoriesOf(string locale, bool ordinal)
    {
        var rules = RulesOf(locale, ordinal);
        var result = new List<PluralCategory>(rules.Length);
        foreach (var rule in rules)
        {
            result.Add(rule.Category);
        }

        return result;
    }

    /// <summary>The name CLDR gives a category.</summary>
    public static string Name(PluralCategory category) => category switch
    {
        PluralCategory.Zero => "zero",
        PluralCategory.One => "one",
        PluralCategory.Two => "two",
        PluralCategory.Few => "few",
        PluralCategory.Many => "many",
        _ => "other",
    };

    private static Rule[] RulesOf(string locale, bool ordinal)
    {
        lock (Gate)
        {
            var text = ordinal ? (_ordinalText ??= Index(CldrData.OrdinalPlurals)) : (_cardinalText ??= Index(CldrData.CardinalPlurals));
            var tag = locale.Replace('-', '_');
            while (true)
            {
                var key = (ordinal ? "o:" : "c:") + tag;
                if (Parsed.TryGetValue(key, out var cached))
                {
                    return cached;
                }

                if (text.TryGetValue(tag, out var rules))
                {
                    return Parsed[key] = ParseRules(rules);
                }

                var cut = tag.LastIndexOf('_');
                if (cut < 0)
                {
                    return Parsed[(ordinal ? "o:" : "c:") + locale.Replace('-', '_')] = [];
                }

                tag = tag.Substring(0, cut);
            }
        }
    }

    private static Dictionary<string, string> Index(string data)
    {
        var index = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var line in data.Split('\n'))
        {
            var bar = line.IndexOf('|');
            if (bar < 0)
            {
                continue;
            }

            var rules = line.Substring(bar + 1);
            foreach (var locale in line.Substring(0, bar).Split(' '))
            {
                if (locale.Length > 0)
                {
                    index[locale] = rules;
                }
            }
        }

        return index;
    }

    private static Rule[] ParseRules(string text)
    {
        var rules = new List<Rule>();
        foreach (var part in text.Split(';'))
        {
            if (part.Length == 0)
            {
                continue;
            }

            var colon = part.IndexOf(':');
            var category = part.Substring(0, colon) switch
            {
                "zero" => PluralCategory.Zero,
                "one" => PluralCategory.One,
                "two" => PluralCategory.Two,
                "few" => PluralCategory.Few,
                "many" => PluralCategory.Many,
                _ => throw new FormatException("Unknown plural category in " + part),
            };
            rules.Add(new Rule(category, ParseCondition(part.Substring(colon + 1))));
        }

        return rules.ToArray();
    }

    /// <summary>condition = and_condition ('or' and_condition)*; and_condition = relation ('and' relation)*; relation = operand ('%' mod)? ('=' | '!=') range_list.</summary>
    private static Relation[][] ParseCondition(string text)
    {
        var ors = new List<Relation[]>();
        foreach (var orPart in text.Split(new[] { " or " }, StringSplitOptions.None))
        {
            var ands = new List<Relation>();
            foreach (var andPart in orPart.Split(new[] { " and " }, StringSplitOptions.None))
            {
                ands.Add(ParseRelation(andPart.Trim()));
            }

            ors.Add(ands.ToArray());
        }

        return ors.ToArray();
    }

    private static Relation ParseRelation(string text)
    {
        var negate = text.Contains("!=", StringComparison.Ordinal);
        var split = text.Split(new[] { negate ? "!=" : "=" }, 2, StringSplitOptions.None);
        var left = split[0].Trim();
        var modulus = 0m;
        var percent = left.IndexOf('%');
        if (percent >= 0)
        {
            modulus = decimal.Parse(left.Substring(percent + 1).Trim(), CultureInfo.InvariantCulture);
            left = left.Substring(0, percent).Trim();
        }

        var ranges = new List<(decimal Low, decimal High)>();
        foreach (var item in split[1].Split(','))
        {
            var dots = item.IndexOf("..", StringComparison.Ordinal);
            if (dots < 0)
            {
                var value = decimal.Parse(item.Trim(), CultureInfo.InvariantCulture);
                ranges.Add((value, value));
            }
            else
            {
                ranges.Add((decimal.Parse(item.Substring(0, dots).Trim(), CultureInfo.InvariantCulture), decimal.Parse(item.Substring(dots + 2).Trim(), CultureInfo.InvariantCulture)));
            }
        }

        return new Relation(left[0], modulus, negate, ranges.ToArray());
    }

    private sealed class Rule
    {
        private readonly Relation[][] _condition;

        public Rule(PluralCategory category, Relation[][] condition)
        {
            Category = category;
            _condition = condition;
        }

        public PluralCategory Category { get; }

        public bool Matches(in PluralOperands operands)
        {
            foreach (var and in _condition)
            {
                var all = true;
                foreach (var relation in and)
                {
                    if (!relation.Matches(operands))
                    {
                        all = false;
                        break;
                    }
                }

                if (all)
                {
                    return true;
                }
            }

            return false;
        }
    }

    private sealed class Relation
    {
        private readonly char _operand;
        private readonly decimal _modulus;
        private readonly bool _negate;
        private readonly (decimal Low, decimal High)[] _ranges;

        public Relation(char operand, decimal modulus, bool negate, (decimal Low, decimal High)[] ranges)
        {
            _operand = operand;
            _modulus = modulus;
            _negate = negate;
            _ranges = ranges;
        }

        public bool Matches(in PluralOperands operands)
        {
            var value = operands.Get(_operand);
            if (_modulus != 0)
            {
                value %= _modulus;
            }

            var integral = value == decimal.Truncate(value);
            var inRange = false;
            foreach (var (low, high) in _ranges)
            {
                if (integral && value >= low && value <= high)
                {
                    inRange = true;
                    break;
                }
            }

            return inRange != _negate;
        }
    }
}
