using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace DotNetGE.Build.Tests;

/// <summary>The decisions of the browser lane that do not need a browser: when a missing prerequisite is a skip and when it fails the build (ADR 0020).</summary>
[TestClass]
public sealed class BrowserLaneTests
{
    [TestMethod]
    public void The_missing_wasm_tools_workload_is_recognised_from_the_publish_output()
    {
        Assert.IsTrue(BrowserLane.IsMissingWorkload("error NETSDK1147: To build this project, the following workloads must be installed: wasm-tools"));
        Assert.IsFalse(BrowserLane.IsMissingWorkload("error CS0103: The name 'x' does not exist in the current context"));
    }

    [TestMethod]
    public void A_CI_run_is_recognised_by_either_variable()
    {
        Assert.IsTrue(BrowserLane.InCi(Env(("CI", "true"))));
        Assert.IsTrue(BrowserLane.InCi(Env(("GITHUB_ACTIONS", "true"))));
        Assert.IsFalse(BrowserLane.InCi(Env()));
        Assert.IsFalse(BrowserLane.InCi(Env(("CI", ""))));
    }

    [TestMethod]
    public void A_missing_prerequisite_is_a_loud_skip_outside_CI_that_says_the_lane_did_not_pass()
    {
        var output = new StringWriter();

        var exit = BrowserLane.Conclude(inCi: false, "no Chromium", [], output);

        Assert.AreEqual(0, exit);
        StringAssert.Contains(output.ToString(), "SKIPPED");
        StringAssert.Contains(output.ToString(), "no Chromium");
        StringAssert.Contains(output.ToString(), "did NOT run");
        Assert.IsFalse(output.ToString().Contains("lane passed", System.StringComparison.OrdinalIgnoreCase), output.ToString());
    }

    [TestMethod]
    public void A_missing_prerequisite_fails_the_lane_in_CI_with_DNGE0414()
    {
        var output = new StringWriter();

        var exit = BrowserLane.Conclude(inCi: true, "no Chromium", [], output);

        Assert.AreEqual(1, exit);
        StringAssert.Contains(output.ToString(), "DNGE0414");
    }

    [TestMethod]
    public void Failures_found_before_a_skip_are_printed_and_fail_the_lane_even_outside_CI()
    {
        var output = new StringWriter();

        var exit = BrowserLane.Conclude(inCi: false, "no Chromium", ["same-thread placement: Case failed: A: boom"], output);

        Assert.AreEqual(1, exit);
        StringAssert.Contains(output.ToString(), "same-thread placement: Case failed: A: boom");
        StringAssert.Contains(output.ToString(), "Browser lane failed");
    }

    [TestMethod]
    public void A_run_with_no_failures_and_no_skip_passes()
    {
        var output = new StringWriter();

        Assert.AreEqual(0, BrowserLane.Conclude(inCi: false, skipped: null, [], output));
        StringAssert.Contains(output.ToString(), "Browser lane passed");
    }

    [TestMethod]
    public void The_memory_of_the_same_thread_placement_is_checked_against_the_budget_too()
    {
        var budget = new BrowserBudget(MaxBundleBytes: 1000, MaxLinearMemoryBytes: 100);
        var sameThread = new BrowserRun("same-thread", LinearMemoryBytes: 101, []);

        var failures = BrowserLane.PlacementFailures("same-thread placement", sameThread, budget, bundleBytes: null);

        Assert.AreEqual(1, failures.Count, string.Join("; ", failures));
        StringAssert.StartsWith(failures[0], "same-thread placement: ");
        StringAssert.Contains(failures[0], "DNGE0411");
    }

    [TestMethod]
    public void A_placement_within_its_budget_adds_no_failures_and_the_bundle_is_only_checked_when_given()
    {
        var budget = new BrowserBudget(MaxBundleBytes: 1000, MaxLinearMemoryBytes: 100);
        var run = new BrowserRun("worker", LinearMemoryBytes: 100, []);

        Assert.AreEqual(0, BrowserLane.PlacementFailures(null, run, budget, bundleBytes: 1000).Count);
        Assert.AreEqual(0, BrowserLane.PlacementFailures(null, run, budget, bundleBytes: null).Count);
        StringAssert.Contains(BrowserLane.PlacementFailures(null, run, budget, bundleBytes: 1001).Single(), "DNGE0410");
    }

    [TestMethod]
    public void A_placement_reports_the_problems_of_its_run_under_its_label()
    {
        var budget = new BrowserBudget(MaxBundleBytes: 1000, MaxLinearMemoryBytes: 100);
        var run = new BrowserRun("worker", LinearMemoryBytes: 1, ["Case failed: A: boom"]);

        Assert.AreEqual("canvas worker placement: Case failed: A: boom", BrowserLane.PlacementFailures("canvas worker placement", run, budget, bundleBytes: null).Single());
    }

    private static System.Func<string, string?> Env(params (string Name, string Value)[] values)
    {
        var map = new Dictionary<string, string>();
        foreach (var (name, value) in values)
        {
            map[name] = value;
        }

        return name => map.TryGetValue(name, out var value) ? value : null;
    }
}
