using System;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace DotNetGE.Build.Tests;

/// <summary>
/// The dev-only converters from the Case runner's NDJSON to TRX and JUnit XML (ADR 0020). The fixture is a run with a pass,
/// an assertion failure carrying characters XML cannot hold, an exception with a stack, a skip and a count mismatch.
/// </summary>
[TestClass]
public sealed class CaseReportTests
{
    private const string TrxNamespace = "http://microsoft.com/schemas/VisualStudio/TeamTest/2010";

    private static readonly DateTimeOffset Start = new(2026, 12, 15, 10, 0, 0, TimeSpan.Zero);

    private static readonly string Ndjson = string.Join(
        '\n',
        """{"event":"run-start","registered":4,"expected":5}""",
        """{"event":"error","message":"expected 5 Cases but 4 are registered"}""",
        """{"event":"case","name":"Suite.Passes","capabilities":[],"outcome":"passed","durationMs":1.500}""",
        """{"event":"case","name":"Suite.Fails","capabilities":[],"outcome":"failed","durationMs":2.000,"message":"Expected <1> but was <2>.\u0001 <&>"}""",
        """{"event":"case","name":"Suite.Throws","capabilities":[],"outcome":"failed","durationMs":0.250,"message":"System.InvalidOperationException: kaput","detail":"System.InvalidOperationException: kaput\r\n   at Suite.Throws()"}""",
        """{"event":"case","name":"Suite.Skipped","capabilities":["gpu"],"outcome":"skipped","durationMs":0.000,"message":"requires capability: gpu"}""",
        """{"event":"run-end","total":4,"passed":1,"failed":2,"skipped":1,"ok":false}""") + "\n";

    [TestMethod]
    public void Parse_reads_every_event()
    {
        var report = CaseReports.Parse(Ndjson);

        Assert.AreEqual(4, report.Registered);
        Assert.AreEqual(5, report.Expected);
        CollectionAssert.AreEqual(new[] { "expected 5 Cases but 4 are registered" }, report.Errors.ToArray());
        CollectionAssert.AreEqual(new[] { "Suite.Passes", "Suite.Fails", "Suite.Throws", "Suite.Skipped" }, report.Cases.Select(c => c.Name).ToArray());
        CollectionAssert.AreEqual(new[] { "passed", "failed", "failed", "skipped" }, report.Cases.Select(c => c.Outcome).ToArray());
        Assert.AreEqual("gpu", report.Cases[3].Capabilities.Single());
        Assert.AreEqual(1.5, report.Cases[0].DurationMs);
        Assert.IsTrue(report.Complete);
        Assert.IsFalse(report.Ok);
    }

    [TestMethod]
    public void Parse_ignores_lines_that_are_not_events_such_as_host_console_noise()
    {
        var report = CaseReports.Parse("mono: loading runtime\n" + Ndjson + "\n");

        Assert.AreEqual(4, report.Cases.Count);
    }

    [TestMethod]
    public void Parse_marks_a_run_without_run_end_as_incomplete_and_not_ok()
    {
        var report = CaseReports.Parse("""{"event":"run-start","registered":1}""" + "\n" + """{"event":"case","name":"a","capabilities":[],"outcome":"passed","durationMs":0.0}""" + "\n");

        Assert.IsFalse(report.Complete);
        Assert.IsFalse(report.Ok);
    }

    [TestMethod]
    public void Parse_rejects_a_malformed_event_line()
    {
        Assert.ThrowsExactly<FormatException>(() => CaseReports.Parse("{\"event\":\"case\",\n"));
    }

    [TestMethod]
    public void Trx_is_a_well_formed_TestRun_with_consistent_ids_counters_and_outcomes()
    {
        var doc = CaseReports.ToTrx(CaseReports.Parse(Ndjson), "Suite on CoreCLR", Start);

        var root = doc.Root!;
        Assert.AreEqual(XName.Get("TestRun", TrxNamespace), root.Name);
        Assert.AreEqual("Suite on CoreCLR", (string?)root.Attribute("name"));
        Assert.IsTrue(Guid.TryParse((string?)root.Attribute("id"), out _));

        var ns = XNamespace.Get(TrxNamespace);
        Assert.IsNotNull(root.Element(ns + "Times"));
        var results = root.Element(ns + "Results")!.Elements(ns + "UnitTestResult").ToArray();
        CollectionAssert.AreEqual(new[] { "Passed", "Failed", "Failed", "NotExecuted" }, results.Select(r => (string?)r.Attribute("outcome")).ToArray());
        CollectionAssert.AreEqual(new[] { "Suite.Passes", "Suite.Fails", "Suite.Throws", "Suite.Skipped" }, results.Select(r => (string?)r.Attribute("testName")).ToArray());
        Assert.AreEqual("00:00:00.0015000", (string?)results[0].Attribute("duration"));

        // Every result points at a definition and an entry; ids are unique GUIDs.
        var definitions = root.Element(ns + "TestDefinitions")!.Elements(ns + "UnitTest").ToArray();
        var entries = root.Element(ns + "TestEntries")!.Elements(ns + "TestEntry").ToArray();
        Assert.AreEqual(4, definitions.Length);
        Assert.AreEqual(4, entries.Length);
        var testIds = results.Select(r => (string?)r.Attribute("testId")).ToArray();
        Assert.AreEqual(4, testIds.Distinct().Count());
        CollectionAssert.AreEquivalent(testIds, definitions.Select(d => (string?)d.Attribute("id")).ToArray());
        CollectionAssert.AreEquivalent(testIds, entries.Select(e => (string?)e.Attribute("testId")).ToArray());
        foreach (var result in results)
        {
            Assert.IsTrue(Guid.TryParse((string?)result.Attribute("testId"), out _));
            Assert.IsTrue(Guid.TryParse((string?)result.Attribute("executionId"), out _));
            var listId = (string?)result.Attribute("testListId");
            Assert.IsTrue(root.Element(ns + "TestLists")!.Elements(ns + "TestList").Any(l => (string?)l.Attribute("id") == listId));
        }

        var counters = root.Element(ns + "ResultSummary")!.Element(ns + "Counters")!;
        Assert.AreEqual("Failed", (string?)root.Element(ns + "ResultSummary")!.Attribute("outcome"));
        Assert.AreEqual("4", (string?)counters.Attribute("total"));
        Assert.AreEqual("3", (string?)counters.Attribute("executed"));
        Assert.AreEqual("1", (string?)counters.Attribute("passed"));
        Assert.AreEqual("2", (string?)counters.Attribute("failed"));
        Assert.AreEqual("1", (string?)counters.Attribute("notExecuted"));

        // The failure message survives (control characters escaped, markup characters escaped by XML itself); the stack is the detail.
        var failure = results[1].Element(ns + "Output")!.Element(ns + "ErrorInfo")!;
        Assert.AreEqual("Expected <1> but was <2>.\\u0001 <&>", (string?)failure.Element(ns + "Message"));
        Assert.IsTrue(((string?)results[2].Element(ns + "Output")!.Element(ns + "ErrorInfo")!.Element(ns + "StackTrace"))!.Contains("at Suite.Throws()", StringComparison.Ordinal));

        // The run-level error appears as a RunInfo.
        var info = root.Element(ns + "ResultSummary")!.Element(ns + "RunInfos")!.Element(ns + "RunInfo")!;
        Assert.AreEqual("Error", (string?)info.Attribute("outcome"));
        Assert.AreEqual("expected 5 Cases but 4 are registered", (string?)info.Element(ns + "Text"));
    }

    [TestMethod]
    public void Trx_survives_a_save_and_reload_and_ids_are_stable_between_conversions()
    {
        var first = CaseReports.ToTrx(CaseReports.Parse(Ndjson), "x", Start);
        var second = CaseReports.ToTrx(CaseReports.Parse(Ndjson), "x", Start);
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".trx");
        try
        {
            first.Save(path);
            var reloaded = XDocument.Load(path);
            Assert.AreEqual(first.ToString(), reloaded.ToString());
        }
        finally
        {
            File.Delete(path);
        }

        var ns = XNamespace.Get(TrxNamespace);
        CollectionAssert.AreEqual(
            first.Root!.Element(ns + "Results")!.Elements().Select(e => (string?)e.Attribute("testId")).ToArray(),
            second.Root!.Element(ns + "Results")!.Elements().Select(e => (string?)e.Attribute("testId")).ToArray());
    }

    [TestMethod]
    public void JUnit_is_a_testsuites_document_with_consistent_counts_failures_and_skips()
    {
        var doc = CaseReports.ToJUnit(CaseReports.Parse(Ndjson), "Suite on CoreCLR", Start);

        var root = doc.Root!;
        Assert.AreEqual("testsuites", root.Name.LocalName);
        var suite = root.Elements("testsuite").Single();
        Assert.AreEqual("Suite on CoreCLR", (string?)suite.Attribute("name"));
        var cases = suite.Elements("testcase").ToArray();

        // Four Cases plus one synthetic testcase carrying the run-level error.
        Assert.AreEqual(5, cases.Length);
        Assert.AreEqual("5", (string?)suite.Attribute("tests"));
        Assert.AreEqual("2", (string?)suite.Attribute("failures"));
        Assert.AreEqual("1", (string?)suite.Attribute("errors"));
        Assert.AreEqual("1", (string?)suite.Attribute("skipped"));
        Assert.AreEqual("5", (string?)root.Attribute("tests"));
        Assert.AreEqual("2", (string?)root.Attribute("failures"));
        Assert.AreEqual("1", (string?)root.Attribute("errors"));
        Assert.AreEqual("1", (string?)root.Attribute("skipped"));
        Assert.AreEqual(2, cases.Count(c => c.Element("failure") is not null));
        Assert.AreEqual(1, cases.Count(c => c.Element("skipped") is not null));
        Assert.AreEqual(1, cases.Count(c => c.Element("error") is not null));
        Assert.IsTrue(cases.All(c => (string?)c.Attribute("name") is { Length: > 0 } && (string?)c.Attribute("classname") is { Length: > 0 } && double.TryParse((string?)c.Attribute("time"), System.Globalization.CultureInfo.InvariantCulture, out _)));

        var failure = cases.Single(c => (string?)c.Attribute("name") == "Suite.Fails").Element("failure")!;
        Assert.AreEqual("Expected <1> but was <2>.\\u0001 <&>", (string?)failure.Attribute("message"));
        Assert.AreEqual("0.0015", (string?)cases[0].Attribute("time"));
        Assert.AreEqual("expected 5 Cases but 4 are registered", (string?)cases.Single(c => c.Element("error") is not null).Element("error")!.Attribute("message"));
    }

    [TestMethod]
    public void A_clean_run_converts_to_a_passing_report()
    {
        var report = CaseReports.Parse("""{"event":"run-start","registered":1}""" + "\n" + """{"event":"case","name":"a","capabilities":[],"outcome":"passed","durationMs":0.5}""" + "\n" + """{"event":"run-end","total":1,"passed":1,"failed":0,"skipped":0,"ok":true}""" + "\n");

        var ns = XNamespace.Get(TrxNamespace);
        Assert.AreEqual("Completed", (string?)CaseReports.ToTrx(report, "x", Start).Root!.Element(ns + "ResultSummary")!.Attribute("outcome"));
        var suite = CaseReports.ToJUnit(report, "x", Start).Root!.Element("testsuite")!;
        Assert.AreEqual("0", (string?)suite.Attribute("failures"));
        Assert.AreEqual("0", (string?)suite.Attribute("errors"));
    }

    [TestMethod]
    public void The_convert_cases_command_writes_both_files()
    {
        var dir = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var input = Path.Combine(dir, "run.ndjson");
            File.WriteAllText(input, Ndjson);
            var output = new StringWriter();

            var exit = BuildProgram.Run(["convert-cases", input, "--trx", Path.Combine(dir, "run.trx"), "--junit", Path.Combine(dir, "junit.xml"), "--name", "Suite"], output);

            Assert.AreEqual(0, exit, output.ToString());
            Assert.AreEqual("TestRun", XDocument.Load(Path.Combine(dir, "run.trx")).Root!.Name.LocalName);
            Assert.AreEqual("testsuites", XDocument.Load(Path.Combine(dir, "junit.xml")).Root!.Name.LocalName);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [TestMethod]
    public void The_convert_cases_command_needs_an_input_and_at_least_one_output()
    {
        Assert.AreEqual(2, BuildProgram.Run(["convert-cases"], new StringWriter()));
        Assert.AreEqual(2, BuildProgram.Run(["convert-cases", "run.ndjson"], new StringWriter()));
    }
}
