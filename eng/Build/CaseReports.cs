using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Xml;
using System.Xml.Linq;

namespace DotNetGE.Build;

/// <summary>One Case as the runner reported it.</summary>
public sealed record CaseRecord(string Name, IReadOnlyList<string> Capabilities, string Outcome, double DurationMs, string? Message, string? Detail);

/// <summary>A parsed NDJSON run of the Case runner (<c>DotNetGE.Testing.Cases</c>).</summary>
public sealed record CaseRunReport(int? Registered, int? Expected, IReadOnlyList<string> Errors, IReadOnlyList<CaseRecord> Cases, bool Complete, bool Ok);

/// <summary>
/// Dev-only converters from the Case runner's NDJSON to TRX and JUnit XML (ADR 0020), so CI and IDEs can read a run from any host.
/// The runner itself never links these: it stays reflection-free and serializer-free.
/// </summary>
public static class CaseReports
{
    private const string TrxNamespace = "http://microsoft.com/schemas/VisualStudio/TeamTest/2010";
    private const string UnitTestType = "13cdc9d9-ddb5-4fa4-a97d-d965ccfc6d4b";
    private const string NotInListId = "8c84fa94-04c1-424b-9868-57a2d4851a1d";
    private const string AllLoadedId = "19431567-8539-422a-85d7-44ee4e166bda";

    /// <summary>
    /// Parses a run. Lines that are not JSON objects (console noise from a host) are ignored; a line that starts a JSON object
    /// but is malformed throws <see cref="FormatException"/>.
    /// </summary>
    public static CaseRunReport Parse(string ndjson)
    {
        int? registered = null, expected = null;
        var errors = new List<string>();
        var cases = new List<CaseRecord>();
        var complete = false;
        var ok = false;

        foreach (var raw in ndjson.Split('\n'))
        {
            var line = raw.Trim();
            if (!line.StartsWith('{'))
            {
                continue;
            }

            JsonElement e;
            try
            {
                e = JsonDocument.Parse(line).RootElement.Clone();
            }
            catch (JsonException ex)
            {
                throw new FormatException("Malformed NDJSON line: " + line, ex);
            }

            switch (e.TryGetProperty("event", out var kind) ? kind.GetString() : null)
            {
                case "run-start":
                    registered = e.GetProperty("registered").GetInt32();
                    expected = e.TryGetProperty("expected", out var x) ? x.GetInt32() : null;
                    break;
                case "error":
                    errors.Add(e.GetProperty("message").GetString() ?? string.Empty);
                    break;
                case "case":
                    cases.Add(new CaseRecord(
                        e.GetProperty("name").GetString() ?? string.Empty,
                        e.GetProperty("capabilities").EnumerateArray().Select(c => c.GetString() ?? string.Empty).ToArray(),
                        e.GetProperty("outcome").GetString() ?? string.Empty,
                        e.GetProperty("durationMs").GetDouble(),
                        e.TryGetProperty("message", out var m) ? m.GetString() : null,
                        e.TryGetProperty("detail", out var d) ? d.GetString() : null));
                    break;
                case "run-end":
                    complete = true;
                    ok = e.GetProperty("ok").GetBoolean();
                    break;
            }
        }

        return new CaseRunReport(registered, expected, errors, cases, complete, complete && ok && errors.Count == 0);
    }

    /// <summary>Writes the run as a Visual Studio TRX document.</summary>
    public static XDocument ToTrx(CaseRunReport report, string runName, DateTimeOffset start)
    {
        var ns = XNamespace.Get(TrxNamespace);
        var machine = Environment.MachineName;
        var finish = start + TimeSpan.FromMilliseconds(report.Cases.Sum(c => c.DurationMs));
        var runId = StableGuid("run:" + runName);

        var results = new XElement(ns + "Results");
        var definitions = new XElement(ns + "TestDefinitions");
        var entries = new XElement(ns + "TestEntries");
        var cursor = start;
        foreach (var c in report.Cases)
        {
            var testId = StableGuid("test:" + c.Name);
            var executionId = StableGuid("execution:" + runName + ":" + c.Name);
            var duration = TimeSpan.FromMilliseconds(c.DurationMs);
            var outcome = c.Outcome switch { "passed" => "Passed", "failed" => "Failed", _ => "NotExecuted" };

            var result = new XElement(
                ns + "UnitTestResult",
                new XAttribute("executionId", executionId),
                new XAttribute("testId", testId),
                new XAttribute("testName", XmlSafe(c.Name)),
                new XAttribute("computerName", machine),
                new XAttribute("duration", duration.ToString("c", CultureInfo.InvariantCulture)),
                new XAttribute("startTime", Iso(cursor)),
                new XAttribute("endTime", Iso(cursor + duration)),
                new XAttribute("testType", UnitTestType),
                new XAttribute("outcome", outcome),
                new XAttribute("testListId", NotInListId),
                new XAttribute("relativeResultsDirectory", executionId));
            if (c.Outcome == "failed")
            {
                result.Add(new XElement(ns + "Output", new XElement(ns + "ErrorInfo", new XElement(ns + "Message", XmlSafe(c.Message ?? "failed")), new XElement(ns + "StackTrace", XmlSafe(c.Detail ?? "")))));
            }
            else if (c.Outcome == "skipped")
            {
                result.Add(new XElement(ns + "Output", new XElement(ns + "StdOut", XmlSafe(c.Message ?? "skipped"))));
            }

            results.Add(result);
            definitions.Add(new XElement(
                ns + "UnitTest",
                new XAttribute("name", XmlSafe(c.Name)),
                new XAttribute("storage", XmlSafe(runName)),
                new XAttribute("id", testId),
                new XElement(ns + "Execution", new XAttribute("id", executionId)),
                new XElement(ns + "TestMethod", new XAttribute("codeBase", XmlSafe(runName)), new XAttribute("className", XmlSafe(ClassOf(c.Name))), new XAttribute("name", XmlSafe(c.Name)))));
            entries.Add(new XElement(ns + "TestEntry", new XAttribute("testId", testId), new XAttribute("executionId", executionId), new XAttribute("testListId", NotInListId)));
            cursor += duration;
        }

        int Count(string outcome) => report.Cases.Count(c => c.Outcome == outcome);
        var passed = Count("passed");
        var failed = Count("failed");
        var skipped = Count("skipped");
        var counters = new XElement(
            ns + "Counters",
            new XAttribute("total", report.Cases.Count),
            new XAttribute("executed", passed + failed),
            new XAttribute("passed", passed),
            new XAttribute("failed", failed),
            new XAttribute("error", 0),
            new XAttribute("timeout", 0),
            new XAttribute("aborted", 0),
            new XAttribute("inconclusive", 0),
            new XAttribute("passedButRunAborted", 0),
            new XAttribute("notRunnable", 0),
            new XAttribute("notExecuted", skipped),
            new XAttribute("disconnected", 0),
            new XAttribute("warning", 0),
            new XAttribute("completed", 0),
            new XAttribute("inProgress", 0),
            new XAttribute("pending", 0));
        var summary = new XElement(ns + "ResultSummary", new XAttribute("outcome", report.Ok ? "Completed" : "Failed"), counters);
        var runErrors = report.Errors.ToList();
        if (!report.Complete)
        {
            runErrors.Add("the run did not finish: there is no run-end event");
        }

        if (runErrors.Count > 0)
        {
            summary.Add(new XElement(ns + "RunInfos", runErrors.Select(text => new XElement(ns + "RunInfo", new XAttribute("computerName", machine), new XAttribute("outcome", "Error"), new XAttribute("timestamp", Iso(finish)), new XElement(ns + "Text", XmlSafe(text))))));
        }

        var root = new XElement(
            ns + "TestRun",
            new XAttribute("id", runId),
            new XAttribute("name", XmlSafe(runName)),
            new XAttribute("runUser", ""),
            new XElement(ns + "Times", new XAttribute("creation", Iso(start)), new XAttribute("queuing", Iso(start)), new XAttribute("start", Iso(start)), new XAttribute("finish", Iso(finish))),
            new XElement(ns + "TestSettings", new XAttribute("name", "default"), new XAttribute("id", StableGuid("settings:" + runName))),
            results,
            definitions,
            entries,
            new XElement(ns + "TestLists", new XElement(ns + "TestList", new XAttribute("name", "Results Not in a List"), new XAttribute("id", NotInListId)), new XElement(ns + "TestList", new XAttribute("name", "All Loaded Results"), new XAttribute("id", AllLoadedId))),
            summary);
        return new XDocument(new XDeclaration("1.0", "UTF-8", null), root);
    }

    /// <summary>Writes the run as JUnit XML. A run-level error (count mismatch, a run that never finished) becomes one synthetic erroring testcase so no consumer misses it.</summary>
    public static XDocument ToJUnit(CaseRunReport report, string suiteName, DateTimeOffset start)
    {
        var suite = new XElement("testsuite");
        var seconds = 0.0;
        foreach (var c in report.Cases)
        {
            var time = c.DurationMs / 1000.0;
            seconds += time;
            var testcase = new XElement("testcase", new XAttribute("classname", XmlSafe(ClassOf(c.Name))), new XAttribute("name", XmlSafe(c.Name)), new XAttribute("time", Seconds(time)));
            if (c.Outcome == "failed")
            {
                testcase.Add(new XElement("failure", new XAttribute("message", XmlSafe(c.Message ?? "failed")), new XAttribute("type", "CaseFailure"), XmlSafe(c.Detail ?? c.Message ?? "failed")));
            }
            else if (c.Outcome == "skipped")
            {
                testcase.Add(new XElement("skipped", new XAttribute("message", XmlSafe(c.Message ?? "skipped"))));
            }

            suite.Add(testcase);
        }

        var runErrors = report.Errors.ToList();
        if (!report.Complete)
        {
            runErrors.Add("the run did not finish: there is no run-end event");
        }

        foreach (var text in runErrors)
        {
            suite.Add(new XElement("testcase", new XAttribute("classname", XmlSafe(suiteName)), new XAttribute("name", "(run)"), new XAttribute("time", "0"), new XElement("error", new XAttribute("message", XmlSafe(text)), new XAttribute("type", "RunError"), XmlSafe(text))));
        }

        var tests = suite.Elements("testcase").Count();
        var failures = suite.Elements("testcase").Count(t => t.Element("failure") is not null);
        var errors = suite.Elements("testcase").Count(t => t.Element("error") is not null);
        var skipped = suite.Elements("testcase").Count(t => t.Element("skipped") is not null);
        void Totals(XElement e)
        {
            e.SetAttributeValue("name", XmlSafe(suiteName));
            e.SetAttributeValue("tests", tests);
            e.SetAttributeValue("failures", failures);
            e.SetAttributeValue("errors", errors);
            e.SetAttributeValue("skipped", skipped);
            e.SetAttributeValue("time", Seconds(seconds));
        }

        Totals(suite);
        suite.SetAttributeValue("timestamp", start.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture));
        suite.SetAttributeValue("hostname", Environment.MachineName);
        var root = new XElement("testsuites", suite);
        Totals(root);
        return new XDocument(new XDeclaration("1.0", "UTF-8", null), root);
    }

    /// <summary>The <c>convert-cases</c> command: <c>convert-cases &lt;ndjson&gt; [--trx file] [--junit file] [--name text]</c>.</summary>
    public static int Convert(string[] args, TextWriter output)
    {
        string? input = null, trx = null, junit = null, name = null;
        for (var i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--trx" when i + 1 < args.Length:
                    trx = args[++i];
                    break;
                case "--junit" when i + 1 < args.Length:
                    junit = args[++i];
                    break;
                case "--name" when i + 1 < args.Length:
                    name = args[++i];
                    break;
                case var a when !a.StartsWith('-') && input is null:
                    input = a;
                    break;
                default:
                    return Usage(output, "Unexpected argument: " + args[i]);
            }
        }

        if (input is null || (trx is null && junit is null))
        {
            return Usage(output, "convert-cases needs an input file and at least one of --trx or --junit.");
        }

        var report = Parse(File.ReadAllText(input));
        var title = name ?? Path.GetFileNameWithoutExtension(input);
        var now = DateTimeOffset.UtcNow;
        if (trx is not null)
        {
            Save(ToTrx(report, title, now), trx);
        }

        if (junit is not null)
        {
            Save(ToJUnit(report, title, now), junit);
        }

        output.WriteLine($"{title}: {report.Cases.Count} Case(s), {(report.Ok ? "ok" : "NOT ok")}.");
        return 0;
    }

    private static int Usage(TextWriter output, string problem)
    {
        output.WriteLine(problem);
        output.WriteLine("Usage: build convert-cases <ndjson> [--trx <file>] [--junit <file>] [--name <text>]");
        return 2;
    }

    private static void Save(XDocument document, string path)
    {
        var full = Path.GetFullPath(path);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        using var writer = XmlWriter.Create(full, new XmlWriterSettings { Indent = true, Encoding = new UTF8Encoding(false) });
        document.Save(writer);
    }

    private static string ClassOf(string name)
    {
        var dot = name.LastIndexOf('.');
        return dot > 0 ? name[..dot] : name;
    }

    private static string Seconds(double seconds) => seconds.ToString("0.######", CultureInfo.InvariantCulture);

    private static string Iso(DateTimeOffset time) => time.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.fffffff'Z'", CultureInfo.InvariantCulture);

    /// <summary>The same input gives the same id, so two conversions of one run produce identical documents.</summary>
    private static string StableGuid(string text) => new Guid(SHA256.HashData(Encoding.UTF8.GetBytes("DotNetGE.Cases:" + text)).AsSpan(0, 16)).ToString();

    /// <summary>XML 1.0 cannot hold most control characters, even escaped; they are written as visible \uXXXX text instead.</summary>
    private static string XmlSafe(string text)
    {
        if (text.All(XmlConvert.IsXmlChar))
        {
            return text;
        }

        var safe = new StringBuilder(text.Length);
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (char.IsHighSurrogate(c) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]))
            {
                safe.Append(c).Append(text[++i]);
            }
            else if (XmlConvert.IsXmlChar(c))
            {
                safe.Append(c);
            }
            else
            {
                safe.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
            }
        }

        return safe.ToString();
    }
}
