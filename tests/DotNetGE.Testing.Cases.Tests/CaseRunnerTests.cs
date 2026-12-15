using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using DotNetGE.Testing.Cases;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Assert = Microsoft.VisualStudio.TestTools.UnitTesting.Assert;
using CaseAssert = DotNetGE.Testing.Cases.Assert;

namespace DotNetGE.Tests.TestingCases;

[TestClass]
public sealed class CaseRunnerTests
{
    private static readonly string[] None = [];

    private static Case Passing(string name, params string[] capabilities) => new(name, capabilities, () => { });

    private static Case Failing(string name, Action body) => new(name, None, body);

    private static (CaseRunSummary Summary, List<JsonElement> Events) Run(IReadOnlyList<Case> cases, CaseRunOptions? options = null)
    {
        var writer = new StringWriter();
        var summary = CaseRunner.Run(cases, options ?? new CaseRunOptions(), writer);
        var events = writer.ToString()
            .Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(line => JsonDocument.Parse(line).RootElement.Clone())
            .ToList();
        return (summary, events);
    }

    [TestMethod]
    public void A_passing_Case_is_reported_between_run_start_and_run_end()
    {
        var (summary, events) = Run([Passing("one")]);

        Assert.IsTrue(summary.Ok);
        Assert.AreEqual(1, summary.Passed);
        CollectionAssert.AreEqual(new[] { "run-start", "case", "run-end" }, events.Select(e => e.GetProperty("event").GetString()).ToArray());
        Assert.AreEqual("one", events[1].GetProperty("name").GetString());
        Assert.AreEqual("passed", events[1].GetProperty("outcome").GetString());
        Assert.IsTrue(events[2].GetProperty("ok").GetBoolean());
        Assert.AreEqual(1, events[2].GetProperty("total").GetInt32());
    }

    [TestMethod]
    public void An_assertion_failure_is_a_failed_Case_with_its_message_and_fails_the_run()
    {
        var (summary, events) = Run([Failing("bad", () => CaseAssert.Equal(1, 2))]);

        Assert.IsFalse(summary.Ok);
        Assert.AreEqual(1, summary.Failed);
        Assert.AreEqual("failed", events[1].GetProperty("outcome").GetString());
        Assert.AreEqual("Expected <1> but was <2>.", events[1].GetProperty("message").GetString());
        Assert.IsFalse(events[1].TryGetProperty("detail", out _), "assertion failures carry no stack detail");
    }

    [TestMethod]
    public void Any_other_exception_is_a_failed_Case_with_its_type_and_detail()
    {
        var (summary, events) = Run([Failing("boom", () => throw new InvalidOperationException("kaput"))]);

        Assert.AreEqual(1, summary.Failed);
        Assert.IsTrue(events[1].GetProperty("message").GetString()!.Contains("InvalidOperationException", StringComparison.Ordinal));
        Assert.IsTrue(events[1].GetProperty("message").GetString()!.Contains("kaput", StringComparison.Ordinal));
        Assert.IsTrue(events[1].TryGetProperty("detail", out _));
    }

    [TestMethod]
    public void One_failing_Case_does_not_stop_the_rest()
    {
        var (summary, _) = Run([Failing("bad", () => CaseAssert.Fail("no")), Passing("good")]);

        Assert.AreEqual(1, summary.Failed);
        Assert.AreEqual(1, summary.Passed);
    }

    [TestMethod]
    public void A_Case_needing_an_unadvertised_capability_is_skipped_not_failed()
    {
        var cases = new[] { Passing("gated", "feature.a", "feature.b"), Passing("open") };

        var (missing, events) = Run(cases, new CaseRunOptions { Capabilities = ["feature.a"] });
        Assert.AreEqual(1, missing.Skipped);
        Assert.IsTrue(missing.Ok, "a skip is not a failure");
        Assert.AreEqual("skipped", events[1].GetProperty("outcome").GetString());
        Assert.IsTrue(events[1].GetProperty("message").GetString()!.Contains("feature.b", StringComparison.Ordinal));

        var (all, _) = Run(cases, new CaseRunOptions { Capabilities = ["feature.a", "feature.b"] });
        Assert.AreEqual(2, all.Passed);
    }

    [TestMethod]
    public void The_expected_Case_count_is_checked_against_what_is_registered()
    {
        var cases = new[] { Passing("a"), Passing("b") };

        var (right, _) = Run(cases, new CaseRunOptions { ExpectedCount = 2 });
        Assert.IsTrue(right.Ok);

        var (wrong, events) = Run(cases, new CaseRunOptions { ExpectedCount = 3 });
        Assert.IsFalse(wrong.Ok, "a silently missed Case must fail the run");
        Assert.IsTrue(wrong.CountMismatch);
        Assert.AreEqual(2, wrong.Passed, "the registered Cases still run so the report is complete");
        var error = events.Single(e => e.GetProperty("event").GetString() == "error");
        Assert.AreEqual("expected 3 Cases but 2 are registered", error.GetProperty("message").GetString());
    }

    [TestMethod]
    public void A_filter_runs_only_the_named_Case_and_does_not_trip_the_count_check()
    {
        var (summary, events) = Run([Passing("a"), Passing("b")], new CaseRunOptions { Filter = "b", ExpectedCount = 2 });

        Assert.IsTrue(summary.Ok);
        Assert.AreEqual(1, summary.Total);
        Assert.AreEqual("b", events.Single(e => e.GetProperty("event").GetString() == "case").GetProperty("name").GetString());
    }

    [TestMethod]
    public void A_filter_that_matches_nothing_fails_the_run()
    {
        var (summary, events) = Run([Passing("a")], new CaseRunOptions { Filter = "zzz" });

        Assert.IsFalse(summary.Ok);
        Assert.IsTrue(events.Any(e => e.GetProperty("event").GetString() == "error"));
    }

    [TestMethod]
    public void Duplicate_Case_names_fail_the_run()
    {
        var (summary, events) = Run([Passing("same"), Passing("same")]);

        Assert.IsFalse(summary.Ok);
        Assert.IsTrue(events.Single(e => e.GetProperty("event").GetString() == "error").GetProperty("message").GetString()!.Contains("same", StringComparison.Ordinal));
    }

    [TestMethod]
    public void Names_and_messages_with_quotes_newlines_and_control_characters_round_trip_through_NDJSON()
    {
        const string nasty = "q\"uote \\ back\nline\ttab\u0001ctl Ã© ðŸ˜€";
        var (_, events) = Run([Failing(nasty, () => CaseAssert.Fail(nasty))]);

        Assert.AreEqual(nasty, events[1].GetProperty("name").GetString());
        Assert.AreEqual(nasty, events[1].GetProperty("message").GetString());
    }

    [TestMethod]
    public void Every_line_of_output_is_exactly_one_JSON_object()
    {
        var writer = new StringWriter();
        CaseRunner.Run([Passing("a"), Failing("b", () => CaseAssert.Fail("multi\nline"))], new CaseRunOptions(), writer);

        var text = writer.ToString();
        Assert.IsTrue(text.EndsWith('\n'));
        foreach (var line in text.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            Assert.AreEqual(JsonValueKind.Object, JsonDocument.Parse(line).RootElement.ValueKind);
        }
    }

    [TestMethod]
    public void Execute_runs_one_Case_without_a_writer()
    {
        var result = CaseRunner.Execute(Passing("x", "needs"), new HashSet<string>());
        Assert.AreEqual(CaseOutcome.Skipped, result.Outcome);

        result = CaseRunner.Execute(Failing("y", () => CaseAssert.Fail("nope")), new HashSet<string>());
        Assert.AreEqual(CaseOutcome.Failed, result.Outcome);
        Assert.AreEqual("nope", result.Message);
    }
}
