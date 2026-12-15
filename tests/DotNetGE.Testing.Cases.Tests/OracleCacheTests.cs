using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using DotNetGE.Testing.Cases;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Assert = Microsoft.VisualStudio.TestTools.UnitTesting.Assert;
using CaseAssert = DotNetGE.Testing.Cases.Assert;

namespace DotNetGE.Tests.TestingCases;

/// <summary>
/// ADR 0020: a Case that needs a missing native Oracle is skipped loudly on a developer machine and fails in CI.
/// The cache layout is written by the fetch script (eng/Build, <c>oracles fetch</c>): one directory per Oracle with a <c>.oracle.json</c> marker.
/// </summary>
[TestClass]
public sealed class OracleCacheTests
{
    private static string NewCache()
    {
        var root = Path.Combine(Path.GetTempPath(), "dnge-oracles-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        return root;
    }

    private static void Install(string cacheRoot, string name, string? executable = null)
    {
        var dir = Path.Combine(cacheRoot, name);
        Directory.CreateDirectory(dir);
        var marker = executable is null
            ? $$"""{ "name": "{{name}}", "version": "1.0.0", "sha256": "00" }"""
            : $$"""{ "name": "{{name}}", "version": "1.0.0", "sha256": "00", "executable": "{{executable}}" }""";
        File.WriteAllText(Path.Combine(dir, OracleCache.MarkerFile), marker);
    }

    private static CaseOutcomeAndMessage Run(Action body)
    {
        var writer = new StringWriter();
        CaseRunner.Run([new Case("oracle.case", [], body)], new CaseRunOptions(), writer);
        var line = writer.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => JsonDocument.Parse(l).RootElement.Clone()).Single(e => e.GetProperty("event").GetString() == "case");
        return new CaseOutcomeAndMessage(line.GetProperty("outcome").GetString()!, line.TryGetProperty("message", out var m) ? m.GetString() : null);
    }

    private sealed record CaseOutcomeAndMessage(string Outcome, string? Message);

    [TestMethod]
    public void Skipping_from_inside_a_Case_reports_it_as_skipped_with_the_reason()
    {
        var result = Run(() => CaseAssert.Skip("needs a GPU"));

        Assert.AreEqual("skipped", result.Outcome);
        Assert.AreEqual("needs a GPU", result.Message);
    }

    [TestMethod]
    public void A_fetched_Oracle_is_found_in_the_cache()
    {
        var cache = NewCache();
        Install(cache, "unicode");

        Assert.AreEqual(Path.Combine(cache, "unicode"), OracleCache.Find("unicode", cache));
        Assert.IsNull(OracleCache.Find("harfbuzz", cache));
    }

    [TestMethod]
    public void A_missing_Oracle_skips_the_Case_on_a_developer_machine_and_says_how_to_fetch_it()
    {
        var cache = NewCache();

        var result = Run(() => OracleCache.Require("glslang", cache, isCi: false));

        Assert.AreEqual("skipped", result.Outcome);
        StringAssert.Contains(result.Message, "glslang");
        StringAssert.Contains(result.Message, "oracles fetch");
    }

    [TestMethod]
    public void A_missing_Oracle_fails_the_Case_in_CI()
    {
        var cache = NewCache();

        var result = Run(() => OracleCache.Require("glslang", cache, isCi: true));

        Assert.AreEqual("failed", result.Outcome);
        StringAssert.Contains(result.Message, "glslang");
        StringAssert.Contains(result.Message, "oracles fetch");
    }

    [TestMethod]
    public void Require_returns_the_directory_of_a_present_Oracle_in_either_environment()
    {
        var cache = NewCache();
        Install(cache, "unicode");

        Assert.AreEqual(Path.Combine(cache, "unicode"), OracleCache.Require("unicode", cache, isCi: true));
        Assert.AreEqual(Path.Combine(cache, "unicode"), OracleCache.Require("unicode", cache, isCi: false));
    }

    [TestMethod]
    public void RequireExecutable_resolves_the_tool_path_recorded_by_the_fetch_script()
    {
        var cache = NewCache();
        Install(cache, "glslang", "bin/glslang");

        Assert.AreEqual(Path.Combine(cache, "glslang", "bin", "glslang"), OracleCache.RequireExecutable("glslang", cache, isCi: true));
    }

    [TestMethod]
    public void RequireExecutable_on_a_corpus_Oracle_with_no_executable_fails_the_Case_even_on_a_developer_machine()
    {
        var cache = NewCache();
        Install(cache, "unicode");

        var result = Run(() => OracleCache.RequireExecutable("unicode", cache, isCi: false));

        Assert.AreEqual("failed", result.Outcome);
        StringAssert.Contains(result.Message, "no executable");
    }
}
