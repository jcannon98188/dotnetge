using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace DotNetGE.Build.Tests;

/// <summary>
/// ADR 0020: a missing prerequisite is a loud skip locally and a failure in CI. A Case suite whose Cases all skip (the Vulkan suites on a Windows runner without a Vulkan driver) must not read as a pass:
/// each suite declares in <c>eng/case-counts.json</c> how many Cases it must execute (passed or failed) in each scope, and the lane fails below that.
/// </summary>
[TestClass]
public sealed class CasesLaneExecutedTests
{
    private static CasesLane.Suite Suite(int expected, params (string Scope, int Count)[] required) =>
        new("S", "tests/S", null, expected, RequiredExecuted: required.Length == 0 ? null : required.ToDictionary(r => r.Scope, r => r.Count));

    [TestMethod]
    public void A_suite_with_no_declaration_must_execute_every_Case_in_every_scope()
    {
        var problem = CasesLane.ExecutedProblem(Suite(10), "linux", passed: 7, failed: 0, skipped: 3);

        Assert.IsNotNull(problem);
        StringAssert.Contains(problem, "3 skipped");
        StringAssert.Contains(problem, "NOT executed");
        StringAssert.Contains(problem, "10");
        Assert.IsNull(CasesLane.ExecutedProblem(Suite(10), "linux", passed: 9, failed: 1, skipped: 0));
    }

    [TestMethod]
    public void A_declared_minimum_for_the_scope_replaces_the_default()
    {
        var suite = Suite(72, ("linux", 72), ("windows", 0), ("hardware", 60));

        Assert.IsNull(CasesLane.ExecutedProblem(suite, "windows", passed: 0, failed: 0, skipped: 72));
        Assert.IsNull(CasesLane.ExecutedProblem(suite, "hardware", passed: 60, failed: 0, skipped: 12));
        StringAssert.Contains(CasesLane.ExecutedProblem(suite, "hardware", passed: 59, failed: 0, skipped: 13)!, "at least 60");
        StringAssert.Contains(CasesLane.ExecutedProblem(suite, "linux", passed: 0, failed: 0, skipped: 72)!, "72 skipped");
    }

    [TestMethod]
    public void A_scope_the_suite_does_not_declare_falls_back_to_executing_every_Case()
    {
        var suite = Suite(5, ("windows", 0));

        Assert.IsNotNull(CasesLane.ExecutedProblem(suite, "linux", passed: 0, failed: 0, skipped: 5));
    }

    [TestMethod]
    public void The_scope_is_hardware_for_the_hardware_lane_and_the_operating_system_otherwise()
    {
        Assert.AreEqual("hardware", CasesLane.ScopeName(hardware: true));
        Assert.AreEqual(System.OperatingSystem.IsWindows() ? "windows" : "linux", CasesLane.ScopeName(hardware: false));
        Assert.AreEqual("wasm", CasesLane.ScopeName(hardware: false, host: "wasm"));
    }

    [TestMethod]
    public void The_committed_declarations_name_only_known_scopes_and_never_exceed_the_expected_count()
    {
        var suites = CasesLane.LoadSuites(RepoPaths.Root);

        foreach (var suite in suites.Where(s => s.RequiredExecuted is not null))
        {
            foreach (var (scope, count) in suite.RequiredExecuted!)
            {
                CollectionAssert.Contains(new[] { "windows", "linux", "hardware", "wasm" }, scope, suite.Name);
                Assert.IsTrue(count >= 0 && count <= suite.ExpectedCount, $"{suite.Name}: requiredExecuted.{scope} = {count} of {suite.ExpectedCount}");
            }
        }
    }

    [TestMethod]
    public void The_Vulkan_suites_declare_what_a_Windows_runner_without_a_Vulkan_driver_still_executes_and_all_of_it_on_hardware()
    {
        var suites = CasesLane.LoadSuites(RepoPaths.Root).ToDictionary(s => s.Name);

        // The Backend suite needs the Backend for every Case; the image suite also has Direct3D 12 Cases (WARP) and Cases that need no Backend, which run on a Windows runner.
        Assert.AreEqual(0, suites["Rhi.Vulkan"].RequiredExecuted!["windows"]);
        Assert.IsTrue(suites["Images.Vulkan"].RequiredExecuted!["windows"] > 0);
        foreach (var name in new[] { "Rhi.Vulkan", "Images.Vulkan" })
        {
            Assert.AreEqual(suites[name].ExpectedCount, suites[name].RequiredExecuted!["hardware"], name);
        }
    }

    [TestMethod]
    public void Cases_that_cannot_run_in_a_browser_or_without_WARP_are_declared_not_forgiven()
    {
        var suites = CasesLane.LoadSuites(RepoPaths.Root).ToDictionary(s => s.Name);

        Assert.AreEqual(suites["Net"].ExpectedCount - 3, suites["Net"].RequiredExecuted!["wasm"]);
        Assert.AreEqual(suites["ShadersCompiler"].ExpectedCount - 4, suites["ShadersCompiler"].RequiredExecuted!["linux"]);
    }

    [TestMethod]
    public void The_lane_summary_says_how_many_Cases_were_skipped_and_not_executed()
    {
        var output = new StringWriter();

        CasesLane.WriteSummary(output, passed: 3, failed: 0, skipped: 2, "artifacts/cases/S");

        StringAssert.Contains(output.ToString(), "3 passed");
        StringAssert.Contains(output.ToString(), "2 skipped (NOT executed)");
    }
}
