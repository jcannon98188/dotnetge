using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Text.Editing.Cases;

/// <summary>
/// Caret movement, selection, Backspace, Delete and typing against headless Chromium (ADR 0026, ADR 0020): the same Lato Regular text, laid out in the same
/// width, edited by the same operation sequence in a <c>contenteditable</c> element, with the DOM Selection and text read back after every operation. The
/// recording is <c>tests/recordings/text-edit/text-edit.out.html</c> and the sequences are the hand-written and seeded random ones of
/// <c>eng/oracles/text-edit/make-page.mjs</c>. The deviations are the short justified allowlist in <c>allowlist.json</c>: every entry names why the engine
/// differs, and a Case fails when an entry no longer matches anything, so the list cannot go stale.
/// </summary>
public static class ChromiumDifferentialCases
{
    private sealed record Rule(string Id, string Reason);

    private static readonly Rule[] Rules = LoadRules();

    private static Rule[] LoadRules()
    {
        using var doc = JsonDocument.Parse(Resources.ReadText("allowlist.json"));
        return [.. doc.RootElement.GetProperty("rules").EnumerateArray().Select(e => new Rule(e.GetProperty("id").GetString()!, e.GetProperty("reason").GetString()!))];
    }

    /// <summary>True when the Chromium step is a documented deviation of the rule: <paramref name="before"/> is the state before it and <paramref name="expected"/> what Chromium reached.</summary>
    private static bool Matches(string rule, string op, (int Anchor, int Focus, string Text) before, (int Anchor, int Focus, string Text) expected)
    {
        switch (rule)
        {
            case "backspace-removes-one-code-point":
            {
                // Chromium removed exactly the one code point before a caret.
                if (op != "BS" || before.Anchor != before.Focus || before.Focus == 0)
                {
                    return false;
                }

                var length = before.Focus >= 2 && char.IsLowSurrogate(before.Text[before.Focus - 1]) ? 2 : 1;
                return expected.Text == before.Text.Remove(before.Focus - length, length) && expected.Anchor == before.Focus - length && expected.Focus == before.Focus - length;
            }

            case "vertical-move-from-a-range":
                return op is "U" or "D" && before.Anchor != before.Focus;
            default:
                throw new InvalidOperationException("Unknown allowlist rule '" + rule + "'.");
        }
    }

    /// <summary>Replays a scenario. Returns the first undocumented deviation, and counts how often each allowlist rule was needed.</summary>
    private static string? Evaluate(Scenario scenario, Dictionary<string, int>? hits)
    {
        var replay = new Replayer(scenario.Text, scenario.Width);
        for (var i = 0; i < scenario.Ops.Length; i++)
        {
            var before = scenario.Trace[i];
            var expected = scenario.Trace[i + 1];
            replay.Apply(scenario.Ops[i]);
            var actual = (replay.Selection.Anchor, replay.Selection.Focus, replay.Text);
            if (actual == expected)
            {
                continue;
            }

            var rule = Rules.FirstOrDefault(r => Matches(r.Id, scenario.Ops[i], before, expected));
            if (rule is null)
            {
                return $"after '{scenario.Ops[i]}' (ops {string.Join(' ', scenario.Ops.Take(i + 1))}): expected {expected.Anchor}-{expected.Focus} {Show(expected.Text)}, got {actual.Anchor}-{actual.Focus} {Show(actual.Text)}";
            }

            if (hits is not null)
            {
                hits[rule.Id] = hits.GetValueOrDefault(rule.Id) + 1;
            }

            replay.Resync(expected.Text, expected.Anchor, expected.Focus);
        }

        return null;
    }

    private static string Show(string text)
    {
        var s = new StringBuilder("\"");
        foreach (var c in text)
        {
            s.Append(c < 0x20 || c > 0x7e ? "\\u" + ((int)c).ToString("x4", System.Globalization.CultureInfo.InvariantCulture) : c.ToString());
        }

        return s.Append('"').ToString();
    }

    private static void Check(Func<Scenario, bool> select)
    {
        var failures = new List<string>();
        var count = 0;
        foreach (var scenario in ChromiumRecording.Scenarios.Where(select))
        {
            count++;
            if (Evaluate(scenario, null) is { } mismatch)
            {
                failures.Add(scenario.Id + " " + mismatch);
            }
        }

        Assert.True(count > 0, "no scenario selected");
        Assert.True(failures.Count == 0, failures.Count + " of " + count + " scenarios deviate:\n" + string.Join("\n", failures));
    }

    [Case(Name = "text-edit-chromium-hand-written-sequences")]
    public static void Hand_written_sequences_match_chromium() => Check(s => !s.Id.Contains("/random-", StringComparison.Ordinal));

    [Case(Name = "text-edit-chromium-random-prose")]
    public static void Random_sequences_over_wrapped_prose_match_chromium() => Check(s => s.Id.StartsWith("prose/random-", StringComparison.Ordinal));

    [Case(Name = "text-edit-chromium-random-short")]
    public static void Random_sequences_over_a_short_line_match_chromium() => Check(s => s.Id.StartsWith("short/random-", StringComparison.Ordinal));

    [Case(Name = "text-edit-chromium-random-accents")]
    public static void Random_sequences_over_combining_marks_match_chromium() => Check(s => s.Id.StartsWith("accents/random-", StringComparison.Ordinal));

    [Case(Name = "text-edit-chromium-random-hard-breaks")]
    public static void Random_sequences_over_hard_line_breaks_match_chromium() => Check(s => s.Id.StartsWith("hard-breaks/random-", StringComparison.Ordinal));

    [Case(Name = "text-edit-chromium-random-emoji")]
    public static void Random_sequences_over_emoji_sequences_match_chromium() => Check(s => s.Id.StartsWith("emoji/random-", StringComparison.Ordinal));

    [Case(Name = "text-edit-chromium-random-scripts")]
    public static void Random_sequences_over_hangul_and_devanagari_match_chromium() => Check(s => s.Id.StartsWith("scripts/random-", StringComparison.Ordinal));

    [Case(Name = "text-edit-chromium-allowlist-is-live")]
    public static void Every_allowlist_entry_is_needed_and_justified()
    {
        var hits = new Dictionary<string, int>();
        foreach (var scenario in ChromiumRecording.Scenarios)
        {
            Evaluate(scenario, hits);
        }

        foreach (var rule in Rules)
        {
            Assert.True(rule.Reason.Length > 40, "the allowlist rule '" + rule.Id + "' needs a reason");
            Assert.True(hits.GetValueOrDefault(rule.Id) > 0, "the allowlist rule '" + rule.Id + "' matches no deviation any more: remove it");
        }
    }
}
