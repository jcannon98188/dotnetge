using System;
using System.Collections.Generic;
using System.Text;

namespace DotNetGE.Text.Localisation;

/// <summary>
/// Locale number formatting from the generated CLDR number data (ADR 0024): the locale's digits, decimal and group separators, minus and percent
/// signs, minimum grouping digits and the standard decimal and percent patterns (a prefix, a suffix, a primary and a secondary group size). Rounding is
/// half-even, the ICU default the CLDR decimal test data follows. Scientific and compact notations are not part of the V1 subset.
/// </summary>
internal static class NumberFormatter
{
    private static readonly object Gate = new();
    private static Dictionary<string, NumberSymbols>? _byLocale;

    /// <summary>The CLDR default maximum fraction digits of the standard decimal pattern.</summary>
    public const int DefaultMaxFraction = 3;

    /// <summary>Formats <paramref name="value"/> for <paramref name="locale"/>.</summary>
    /// <param name="locale">A BCP 47 tag; the data is found by truncating it (<c>fr-CA</c>, then <c>fr</c>) and falls back to English symbols.</param>
    /// <param name="value">The number.</param>
    /// <param name="minInteger">At least this many integer digits (zero padded).</param>
    /// <param name="minFraction">At least this many fraction digits (zero padded).</param>
    /// <param name="maxFraction">At most this many fraction digits (rounded half-even).</param>
    /// <param name="percent">True to format as a percentage: the value is multiplied by 100 and the locale's percent pattern is used.</param>
    /// <param name="useGrouping">True to insert the locale's group separators.</param>
    public static string Format(string locale, DecimalValue value, int minInteger = 1, int minFraction = 0, int maxFraction = DefaultMaxFraction, bool percent = false, bool useGrouping = true)
    {
        var symbols = SymbolsOf(locale);
        var number = percent ? value.ScaleByPowerOfTen(2) : value;
        number = number.RoundHalfEven(maxFraction).TrimFraction(minFraction).PadFraction(minFraction);
        var pattern = percent ? symbols.PercentPattern : symbols.DecimalPattern;

        var integer = number.IntegerDigits;
        if (integer.Length < minInteger)
        {
            integer = new string('0', minInteger - integer.Length) + integer;
        }

        var text = new StringBuilder();
        if (number.Negative)
        {
            text.Append(symbols.Minus);
        }

        text.Append(pattern.Prefix.Replace("%", symbols.Percent, StringComparison.Ordinal));
        var grouped = useGrouping && integer.Length >= pattern.Primary + symbols.MinimumGroupingDigits && pattern.Primary > 0;
        for (var i = 0; i < integer.Length; i++)
        {
            text.Append(symbols.Digits[integer[i] - '0']);
            var remaining = integer.Length - 1 - i;
            if (grouped && remaining > 0 && (remaining == pattern.Primary || (remaining > pattern.Primary && (remaining - pattern.Primary) % pattern.Secondary == 0)))
            {
                text.Append(symbols.Group);
            }
        }

        var fraction = number.FractionDigits;
        if (fraction.Length > 0)
        {
            text.Append(symbols.Decimal);
            foreach (var digit in fraction)
            {
                text.Append(symbols.Digits[digit - '0']);
            }
        }

        text.Append(pattern.Suffix.Replace("%", symbols.Percent, StringComparison.Ordinal));
        return text.ToString();
    }

    /// <summary>True when the data holds the locale's own number symbols (not only a language fallback to the English defaults).</summary>
    public static bool HasData(string locale) => Find(locale) is not null;

    private static NumberSymbols SymbolsOf(string locale) => Find(locale) ?? NumberSymbols.English;

    private static NumberSymbols? Find(string locale)
    {
        lock (Gate)
        {
            _byLocale ??= Load();
            var tag = locale;
            while (true)
            {
                if (_byLocale.TryGetValue(tag, out var symbols))
                {
                    return symbols;
                }

                var cut = tag.LastIndexOf('-');
                if (cut < 0)
                {
                    return null;
                }

                tag = tag.Substring(0, cut);
            }
        }
    }

    private static Dictionary<string, NumberSymbols> Load()
    {
        var result = new Dictionary<string, NumberSymbols>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in CldrData.Numbers.Split('\n'))
        {
            var f = line.Split('\t');
            if (f.Length < 9)
            {
                continue;
            }

            var digits = new List<string>();
            foreach (var rune in f[1].EnumerateRunes())
            {
                digits.Add(rune.ToString());
            }

            result[f[0]] = new NumberSymbols(digits.ToArray(), f[2], f[3], f[4], f[5], int.Parse(f[6], System.Globalization.CultureInfo.InvariantCulture), Pattern.Parse(f[7]), Pattern.Parse(f[8]));
        }

        return result;
    }

    private sealed class NumberSymbols
    {
        public NumberSymbols(string[] digits, string @decimal, string group, string minus, string percent, int minimumGroupingDigits, Pattern decimalPattern, Pattern percentPattern)
        {
            Digits = digits;
            Decimal = @decimal;
            Group = group;
            Minus = minus;
            Percent = percent;
            MinimumGroupingDigits = minimumGroupingDigits;
            DecimalPattern = decimalPattern;
            PercentPattern = percentPattern;
        }

        public static NumberSymbols English { get; } = new(
            ["0", "1", "2", "3", "4", "5", "6", "7", "8", "9"], ".", ",", "-", "%", 1, Pattern.Parse("#,##0.###"), Pattern.Parse("#,##0%"));

        public string[] Digits { get; }

        public string Decimal { get; }

        public string Group { get; }

        public string Minus { get; }

        public string Percent { get; }

        public int MinimumGroupingDigits { get; }

        public Pattern DecimalPattern { get; }

        public Pattern PercentPattern { get; }
    }

    /// <summary>The parts of a CLDR number pattern the formatter uses: the literal text around the digits and the group sizes.</summary>
    private sealed class Pattern
    {
        private Pattern(string prefix, string suffix, int primary, int secondary)
        {
            Prefix = prefix;
            Suffix = suffix;
            Primary = primary;
            Secondary = secondary;
        }

        public string Prefix { get; }

        public string Suffix { get; }

        public int Primary { get; }

        public int Secondary { get; }

        public static Pattern Parse(string text)
        {
            var semicolon = text.IndexOf(';');
            if (semicolon >= 0)
            {
                text = text.Substring(0, semicolon);
            }

            var start = text.IndexOfAny(['#', '0', ',', '.']);
            var end = start;
            while (end < text.Length && "#0,.".IndexOf(text[end]) >= 0)
            {
                end++;
            }

            var integer = text.Substring(start, end - start);
            var point = integer.IndexOf('.');
            if (point >= 0)
            {
                integer = integer.Substring(0, point);
            }

            var last = integer.LastIndexOf(',');
            var primary = last < 0 ? 0 : integer.Length - last - 1;
            var previous = last <= 0 ? -1 : integer.LastIndexOf(',', last - 1);
            var secondary = previous < 0 ? primary : last - previous - 1;
            return new Pattern(text.Substring(0, start), text.Substring(end), primary, secondary);
        }
    }
}
