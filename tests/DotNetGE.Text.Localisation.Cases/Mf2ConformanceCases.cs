using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Text.Localisation.Cases;

/// <summary>
/// The exact-pass gate for MessageFormat 2 (AC3, ADR 0020, ADR 0024): every test of the CLDR 49 MF2 conformance suite that the V1 subset covers must give
/// the output and the error types the suite lists. A test with <c>exp</c> checks the text; a test with <c>expErrors</c> checks the error types in order.
/// </summary>
/// <remarks>
/// The allow-list <see cref="UnsupportedSources"/> names the tests that use date or time functions or bidirectional isolation, which are outside the V1 subset;
/// each is skipped by its message source and the Case fails if a listed source is not in the file or the list stops being exact.
/// </remarks>
public static class Mf2ConformanceCases
{
    private const int MaxFailuresShown = 10;

    /// <summary>Message sources of the suite that need functions outside the V1 subset (none at CLDR 49 for the files embedded here).</summary>
    private static readonly HashSet<string> UnsupportedSources = [];

    [Case]
    public static void Syntax_tests_pass() => Run("syntax.json");

    [Case]
    public static void Syntax_error_tests_pass() => Run("syntax-errors.json");

    [Case]
    public static void Data_model_error_tests_pass() => Run("data-model-errors.json");

    [Case]
    public static void Fallback_tests_pass() => Run("fallback.json");

    [Case]
    public static void Pattern_selection_tests_pass() => Run("pattern-selection.json");

    [Case]
    public static void Number_function_tests_pass() => Run("number.json");

    [Case]
    public static void Integer_function_tests_pass() => Run("integer.json");

    [Case]
    public static void String_function_tests_pass() => Run("string.json");

    private static void Run(string file)
    {
        using var document = JsonDocument.Parse(Corpus.Text(file));
        var root = document.RootElement;
        var defaultLocale = "en-US";
        if (root.TryGetProperty("defaultTestProperties", out var defaults) && defaults.TryGetProperty("locale", out var l))
        {
            defaultLocale = l.GetString()!;
        }

        var failures = new List<string>();
        var checks = 0;
        var skipped = 0;
        foreach (var test in root.GetProperty("tests").EnumerateArray())
        {
            var source = test.GetProperty("src").GetString()!;
            if (UnsupportedSources.Contains(source))
            {
                skipped++;
                continue;
            }

            checks++;
            var locale = test.TryGetProperty("locale", out var tl) ? tl.GetString()! : defaultLocale;
            var expectedErrors = ExpectedErrors(test, root);
            string? problem;
            try
            {
                problem = Check(source, locale, test, expectedErrors);
            }
            catch (Mf2Exception exception)
            {
                problem = expectedErrors is { } e && e.Count == 1 && e[0] == exception.ErrorType ? null : $"threw {exception.ErrorType} ({exception.Message}), expected errors [{string.Join(", ", expectedErrors ?? [])}]";
            }

            if (problem is not null && failures.Count <= MaxFailuresShown)
            {
                failures.Add($"{file}: {source}: {problem}");
            }
        }

        Assert.True(checks > 0, file + " had no tests");
        Assert.Equal(0, skipped, "allow-listed tests in " + file);
        if (failures.Count > 0)
        {
            Assert.Fail($"{file}: failures (first ten shown) out of {checks} tests:\n" + string.Join('\n', failures));
        }
    }

    private static List<string>? ExpectedErrors(JsonElement test, JsonElement root)
    {
        if (!test.TryGetProperty("expErrors", out var errors) && !(root.TryGetProperty("defaultTestProperties", out var defaults) && defaults.TryGetProperty("expErrors", out errors)))
        {
            return null;
        }

        if (errors.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        return errors.EnumerateArray().Select(e => e.GetProperty("type").GetString()!).ToList();
    }

    private static string? Check(string source, string locale, JsonElement test, List<string>? expectedErrors)
    {
        var message = Mf2Message.Parse(source);
        var args = new Dictionary<string, object?>();
        if (test.TryGetProperty("params", out var parameters))
        {
            foreach (var parameter in parameters.EnumerateArray())
            {
                var value = parameter.GetProperty("value");
                args[parameter.GetProperty("name").GetString()!] = value.ValueKind == JsonValueKind.Number
                    ? (DecimalValue.TryParseLiteral(value.GetRawText(), out var number) ? number : double.Parse(value.GetRawText(), CultureInfo.InvariantCulture))
                    : value.ValueKind == JsonValueKind.String ? value.GetString() : value.GetRawText();
            }
        }

        var result = Mf2Formatter.Format(message, locale, args);
        if (test.TryGetProperty("exp", out var exp) && exp.ValueKind == JsonValueKind.String && exp.GetString() != result.Text)
        {
            return $"expected '{exp.GetString()}', got '{result.Text}'";
        }

        // The suite lists the errors a test must report in expErrors; a test without the property does not constrain them.
        if (expectedErrors is { } errors && !errors.SequenceEqual(result.Errors))
        {
            return $"expected errors [{string.Join(", ", errors)}], got [{string.Join(", ", result.Errors)}]";
        }

        return null;
    }
}
