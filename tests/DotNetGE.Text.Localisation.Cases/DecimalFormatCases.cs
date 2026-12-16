using System;
using System.Collections.Generic;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Text.Localisation.Cases;

/// <summary>
/// The exact-pass gate for number formatting (AC3, ADR 0020, ADR 0024): every decimal and percent row of the CLDR 49 decimal format test data
/// (<c>decimals.tsv</c> for a few locales, <c>decimals_modern_locales.tsv</c> for every modern-coverage locale) must format exactly as CLDR lists it.
/// </summary>
/// <remarks>
/// The allow-list: scientific notation and the compact short and long decimal formats are not part of the V1 subset (ADR 0024 names plural and format results,
/// and the compact patterns would add per-locale, per-magnitude plural tables that no V1 game text needs). Their rows are skipped by name and counted, so the
/// list can neither grow silently nor hide a row that is in the supported subset: the Case fails when the number of allowed rows changes.
/// </remarks>
public static class DecimalFormatCases
{
    private const int MaxFailuresShown = 10;

    /// <summary>The allow-listed rows: 3 unsupported formats of 45 inputs (<c>decimals.tsv</c>) and of 480 inputs (<c>decimals_modern_locales.tsv</c>), counted by format.</summary>
    private static readonly Dictionary<string, int> FormatAllowList = new()
    {
        ["scientific"] = 45 + 480,
        ["decimal/short"] = 45 + 480,
        ["decimal/long"] = 45 + 480,
    };

    [Case]
    public static void Decimal_formats_match_the_CLDR_decimal_test_data()
    {
        var failures = new List<string>();
        var allowed = new Dictionary<string, int>();
        var checks = 0;
        foreach (var file in new[] { "decimals.tsv", "decimals_modern_locales.tsv" })
        {
            var number = 0;
            foreach (var line in Corpus.Text(file).Split('\n'))
            {
                number++;
                var row = line.TrimEnd('\r');
                if (number == 1 || row.Length == 0)
                {
                    continue;
                }

                var fields = row.Split('\t');
                var format = fields[1] + (fields[2].Length > 0 ? "/" + fields[2] : string.Empty);
                if (format != "decimal" && format != "percent")
                {
                    allowed[format] = allowed.GetValueOrDefault(format) + 1;
                    continue;
                }

                checks++;
                Assert.True(DecimalValue.TryParseSample(fields[3], out var value, out _), $"{file} line {number}: unreadable input {fields[3]}");
                var actual = NumberFormatter.Format(fields[0].Replace('_', '-'), value, maxFraction: 6, percent: format == "percent");
                if (actual != fields[4] && failures.Count <= MaxFailuresShown)
                {
                    failures.Add($"{file} line {number}: {fields[0]} {format} {fields[3]}: expected '{fields[4]}', got '{actual}'");
                }
            }
        }

        Assert.True(checks > 1000, $"only {checks} decimal and percent rows were checked");
        Assert.Equal(FormatAllowList.Count, allowed.Count);
        foreach (var (format, count) in FormatAllowList)
        {
            Assert.Equal(count, allowed.GetValueOrDefault(format), "allow-listed rows of " + format);
        }

        if (failures.Count > 0)
        {
            Assert.Fail($"failures (first ten shown) out of {checks} rows:\n" + string.Join('\n', failures));
        }
    }

    [Case]
    public static void Rounding_is_half_even_and_trailing_zeros_follow_the_options()
    {
        Assert.Equal("2", NumberFormatter.Format("en", Parse("2.5"), maxFraction: 0));
        Assert.Equal("4", NumberFormatter.Format("en", Parse("3.5"), maxFraction: 0));
        Assert.Equal("0.125", NumberFormatter.Format("en", Parse("0.125"), maxFraction: 3));
        Assert.Equal("0.12", NumberFormatter.Format("en", Parse("0.125"), maxFraction: 2));
        Assert.Equal("4.20", NumberFormatter.Format("en", Parse("4.2"), minFraction: 2));
        Assert.Equal("1,234.5", NumberFormatter.Format("en", Parse("1234.5")));
        Assert.Equal("1.234,5", NumberFormatter.Format("de", Parse("1234.5")));
        Assert.Equal("1234", NumberFormatter.Format("es", Parse("1234")), "Spanish groups from five digits (minimum grouping digits 2)");
    }

    private static DecimalValue Parse(string text)
    {
        Assert.True(DecimalValue.TryParseLiteral(text, out var value));
        return value;
    }
}
