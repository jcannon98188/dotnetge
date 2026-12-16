using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Text.Localisation.Cases;

/// <summary>
/// The exact-pass gate for plural rules (AC3, ADR 0020, ADR 0024): every <c>@integer</c> and <c>@decimal</c> sample that CLDR 49 lists for a plural rule must
/// select that rule's category, for every locale that uses the rule, for cardinal (<c>plurals.xml</c>) and ordinal (<c>ordinals.xml</c>) rules. The samples are
/// CLDR's own data, independent of the rule text the engine interprets.
/// </summary>
public static class PluralSampleCases
{
    private const int MaxFailuresShown = 10;

    [Case]
    public static void Cardinal_plural_rules_select_every_sample_of_CLDR() => Check("plurals.xml", ordinal: false);

    [Case]
    public static void Ordinal_plural_rules_select_every_sample_of_CLDR() => Check("ordinals.xml", ordinal: true);

    [Case]
    public static void Plural_operands_follow_the_CLDR_definitions()
    {
        // The worked examples of UTS 35 part 3 (Plural Operand Meanings), here for 1.20 (v = 2, w = 1, f = 20, t = 2) and a compact 1.5c3.
        Assert.True(DecimalValue.TryParseLiteral("1.20", out var value));
        var operands = PluralOperands.Of(value, 0);
        Assert.Equal(1.2m, operands.N);
        Assert.Equal(1m, operands.I);
        Assert.Equal(2m, operands.V);
        Assert.Equal(1m, operands.W);
        Assert.Equal(20m, operands.F);
        Assert.Equal(2m, operands.T);

        Assert.True(DecimalValue.TryParseSample("1.5c3", out var compact, out var exponent));
        var compactOperands = PluralOperands.Of(compact, exponent);
        Assert.Equal(1500m, compactOperands.I);
        Assert.Equal(0m, compactOperands.V);
        Assert.Equal(3m, compactOperands.C);
    }

    private static void Check(string file, bool ordinal)
    {
        var xml = Corpus.Text(file);
        var failures = new List<string>();
        var checks = 0;
        foreach (Match group in Regex.Matches(xml, "<pluralRules locales=\"([^\"]+)\">(.*?)</pluralRules>", RegexOptions.Singleline))
        {
            var locales = group.Groups[1].Value.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            foreach (Match rule in Regex.Matches(group.Groups[2].Value, "<pluralRule count=\"([a-z]+)\">([^<]*)</pluralRule>"))
            {
                var category = rule.Groups[1].Value;
                foreach (var sample in Samples(rule.Groups[2].Value))
                {
                    var operands = PluralOperands.Of(sample.Value, sample.Exponent);
                    foreach (var locale in locales)
                    {
                        checks++;
                        var actual = PluralRules.Name(PluralRules.Select(locale.Replace('_', '-'), ordinal, operands));
                        if (actual != category && failures.Count <= MaxFailuresShown)
                        {
                            failures.Add($"{file} {locale} {sample.Text}: expected {category}, got {actual}");
                        }
                    }
                }
            }
        }

        Assert.True(checks > 1000, $"{file} gave only {checks} checks");
        if (failures.Count > 0)
        {
            Assert.Fail($"{file}: failures (first ten shown) out of {checks} checks:\n" + string.Join('\n', failures));
        }
    }

    private readonly record struct Sample(string Text, DecimalValue Value, int Exponent);

    /// <summary>Expands the <c>@integer</c> and <c>@decimal</c> lists of a rule: items are values or <c>a~b</c> ranges stepping by the last digit; <c>…</c> ends a list.</summary>
    private static IEnumerable<Sample> Samples(string ruleText)
    {
        var at = ruleText.IndexOf('@', StringComparison.Ordinal);
        if (at < 0)
        {
            yield break;
        }

        foreach (var list in ruleText[at..].Split('@', StringSplitOptions.RemoveEmptyEntries))
        {
            var space = list.IndexOf(' ', StringComparison.Ordinal);
            foreach (var raw in list[(space + 1)..].Split(", ", StringSplitOptions.RemoveEmptyEntries))
            {
                var item = raw.Trim();
                if (item == "…" || item.Length == 0)
                {
                    continue;
                }

                var tilde = item.IndexOf('~', StringComparison.Ordinal);
                if (tilde < 0)
                {
                    yield return Parse(item);
                    continue;
                }

                var low = Parse(item[..tilde]);
                var high = Parse(item[(tilde + 1)..]);
                var scale = low.Value.Scale;
                var from = long.Parse(low.Value.ScaleByPowerOfTen(scale).Digits, System.Globalization.CultureInfo.InvariantCulture);
                var to = long.Parse(high.Value.ScaleByPowerOfTen(scale).Digits, System.Globalization.CultureInfo.InvariantCulture);
                for (var n = from; n <= to; n++)
                {
                    var digits = n.ToString(System.Globalization.CultureInfo.InvariantCulture).PadLeft(scale + 1, '0');
                    yield return Parse(scale == 0 ? digits : digits.Insert(digits.Length - scale, "."));
                }
            }
        }
    }

    private static Sample Parse(string text)
    {
        Assert.True(DecimalValue.TryParseSample(text, out var value, out var exponent), "unreadable plural sample " + text);
        return new Sample(text, value, exponent);
    }
}
