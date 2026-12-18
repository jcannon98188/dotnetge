using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace DotNetGE.Build.Tests;

/// <summary>What the browser lane reads back from the driver page of a published Launcher (tests/DotNetGE.Launcher.Browser.Smoke/smoke.mjs).</summary>
[TestClass]
public sealed class BrowserRunTests
{
    private const string Good = """
        {"event":"run-start","registered":2}
        {"event":"case","name":"Launcher.Browser.A","capabilities":[],"outcome":"passed","durationMs":1}
        {"event":"case","name":"Launcher.Browser.B","capabilities":[],"outcome":"passed","durationMs":1}
        {"event":"browser-run","placement":"worker","linearMemoryBytes":33554432,"title":"smoke:frame:60"}
        {"event":"run-end","total":2,"passed":2,"failed":0,"skipped":0,"ok":true}
        """;

    [TestMethod]
    public void A_passing_run_reports_its_placement_and_the_linear_memory_it_reached()
    {
        var run = BrowserRun.Parse(Good, 2);

        Assert.AreEqual(0, run.Problems.Count, string.Join("\n", run.Problems));
        Assert.AreEqual("worker", run.Placement);
        Assert.AreEqual(33554432L, run.LinearMemoryBytes);
    }

    [TestMethod]
    public void A_failed_Case_is_a_problem_that_names_it()
    {
        var run = BrowserRun.Parse(Good.Replace("\"name\":\"Launcher.Browser.B\",\"capabilities\":[],\"outcome\":\"passed\"", "\"name\":\"Launcher.Browser.B\",\"capabilities\":[],\"outcome\":\"failed\",\"message\":\"no frames\"", System.StringComparison.Ordinal)
            .Replace("\"failed\":0,\"skipped\":0,\"ok\":true", "\"failed\":1,\"skipped\":0,\"ok\":false", System.StringComparison.Ordinal), 2);

        Assert.IsTrue(run.Problems.Exists(p => p.Contains("Launcher.Browser.B", System.StringComparison.Ordinal) && p.Contains("no frames", System.StringComparison.Ordinal)), string.Join("\n", run.Problems));
    }

    [TestMethod]
    public void A_run_counts_the_Cases_that_passed()
    {
        Assert.AreEqual(2, BrowserRun.Parse(Good, 2).Passed);
    }

    [TestMethod]
    public void A_skipped_Case_is_a_problem_because_a_browser_Case_that_does_not_run_proves_nothing()
    {
        var run = BrowserRun.Parse(Good.Replace("\"name\":\"Launcher.Browser.B\",\"capabilities\":[],\"outcome\":\"passed\"", "\"name\":\"Launcher.Browser.B\",\"capabilities\":[],\"outcome\":\"skipped\"", System.StringComparison.Ordinal), 2);

        Assert.IsTrue(run.Problems.Exists(p => p.Contains("skipped", System.StringComparison.Ordinal) && p.Contains("Launcher.Browser.B", System.StringComparison.Ordinal)), string.Join("\n", run.Problems));
        Assert.AreEqual(1, run.Passed);
    }

    [TestMethod]
    public void A_run_that_executed_no_Cases_is_a_problem_even_though_it_finished_ok_with_memory_measured()
    {
        const string ZeroCases = """
            {"event":"run-start","registered":0}
            {"event":"browser-run","placement":"worker","linearMemoryBytes":33554432,"title":"smoke:frame:60"}
            {"event":"run-end","total":0,"passed":0,"failed":0,"skipped":0,"ok":true}
            """;

        var run = BrowserRun.Parse(ZeroCases, 4);

        Assert.IsTrue(run.Problems.Exists(p => p.Contains("expected 4 Cases", System.StringComparison.Ordinal) && p.Contains("executed 0", System.StringComparison.Ordinal)), string.Join("\n", run.Problems));
    }

    [TestMethod]
    public void A_run_that_executed_fewer_Cases_than_the_suite_declares_is_a_problem()
    {
        var run = BrowserRun.Parse(Good, 3);

        Assert.IsTrue(run.Problems.Exists(p => p.Contains("expected 3 Cases", System.StringComparison.Ordinal) && p.Contains("executed 2", System.StringComparison.Ordinal)), string.Join("\n", run.Problems));
    }

    [TestMethod]
    public void A_run_that_executed_more_Cases_than_the_suite_declares_is_a_problem_because_the_declared_count_is_stale()
    {
        var run = BrowserRun.Parse(Good, 1);

        Assert.IsTrue(run.Problems.Exists(p => p.Contains("expected 1 Cases", System.StringComparison.Ordinal) && p.Contains("executed 2", System.StringComparison.Ordinal)), string.Join("\n", run.Problems));
    }

    [TestMethod]
    public void The_Case_count_of_a_browser_Launcher_comes_from_case_counts_json()
    {
        Assert.AreEqual(4, CasesLane.BrowserExpectedCount(RepoPaths.Root, BrowserLane.Project));
        Assert.AreEqual(11, CasesLane.BrowserExpectedCount(RepoPaths.Root, BrowserLane.CanvasProject));
        Assert.AreEqual(10, CasesLane.BrowserExpectedCount(RepoPaths.Root, CrateDashLane.BrowserProject));
        Assert.AreEqual(7, CasesLane.BrowserExpectedCount(RepoPaths.Root, Stress3DLane.BrowserProject));
    }

    [TestMethod]
    public void A_browser_Launcher_with_no_declared_Case_count_is_a_format_error()
    {
        using var repo = new FakeRepo();
        repo.Write("eng/case-counts.json", """{ "suites": [], "browserSuites": [] }""");

        Assert.ThrowsExactly<System.FormatException>(() => CasesLane.BrowserExpectedCount(repo.Root, "tests/Nope"));
    }

    [TestMethod]
    public void A_run_that_never_finished_is_a_problem()
    {
        var run = BrowserRun.Parse("{\"event\":\"run-start\",\"registered\":2}\n", 2);

        Assert.IsTrue(run.Problems.Count > 0);
        Assert.IsTrue(run.Problems.Exists(p => p.Contains("never finished", System.StringComparison.Ordinal)), string.Join("\n", run.Problems));
    }

    [TestMethod]
    public void A_run_with_no_memory_measurement_is_a_problem_because_the_budget_could_not_be_checked()
    {
        var run = BrowserRun.Parse(string.Join("\n", Good.Split('\n').Where(l => !l.Contains("browser-run", System.StringComparison.Ordinal))), 2);

        Assert.IsTrue(run.Problems.Exists(p => p.Contains("linear memory", System.StringComparison.Ordinal)), string.Join("\n", run.Problems));
        Assert.AreEqual(0L, run.LinearMemoryBytes);
    }
}
