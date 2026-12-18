using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace DotNetGE.Build.Tests;

/// <summary>
/// The Hardware Lane and nightly workflows (ADR 0027) are thin wrappers over build lanes. What is worth pinning is what keeps the self-hosted
/// runner safe (no pull request ever reaches it) and what keeps a release honest (the Hardware Lane's name is the one the release gate waits for).
/// </summary>
[TestClass]
public sealed partial class HardwareAndNightlyWorkflowTests
{
    private static string Workflow(string name) => File.ReadAllText(Path.Combine(RepoPaths.Root, ".github", "workflows", name));

    [GeneratedRegex(@"^name:\s*(.+?)\s*$", RegexOptions.Multiline)]
    private static partial Regex WorkflowName();

    [TestMethod]
    public void Every_workflow_the_release_gate_requires_exists_under_exactly_that_name()
    {
        var required = JsonSerializer.Deserialize<string[]>(File.ReadAllText(Path.Combine(RepoPaths.Root, "eng", "release-gates.json")))!;
        var names = Directory.EnumerateFiles(Path.Combine(RepoPaths.Root, ".github", "workflows"), "*.yml")
            .Select(f => WorkflowName().Match(File.ReadAllText(f)).Groups[1].Value)
            .ToArray();

        foreach (var workflow in required)
        {
            CollectionAssert.Contains(names, workflow, $"The release gate waits for a '{workflow}' run, but no workflow has that name.");
        }
    }

    [TestMethod]
    public void The_hardware_lane_runs_on_the_self_hosted_GPU_runner_and_never_for_a_pull_request()
    {
        var lane = Workflow("hardware-lane.yml");

        StringAssert.Contains(lane, "runs-on: [self-hosted, windows, gpu]");
        Assert.IsFalse(lane.Contains("pull_request", System.StringComparison.Ordinal), "A pull request must never run code on the self-hosted runner.");
        Assert.IsFalse(Regex.IsMatch(lane, @"^\s*push:", RegexOptions.Multiline), "Only the schedule and a manual dispatch start the Hardware Lane.");
        StringAssert.Contains(lane, "schedule:");
        StringAssert.Contains(lane, "workflow_dispatch:");
    }

    [TestMethod]
    public void The_hardware_lane_is_the_hardware_build_lane_and_attaches_its_results_to_the_run()
    {
        var lane = Workflow("hardware-lane.yml");

        StringAssert.Contains(lane, "build.cmd hardware");
        StringAssert.Contains(lane, "actions/upload-artifact@");
        StringAssert.Contains(lane, "artifacts/hardware");
        StringAssert.Contains(lane, "if-no-files-found: error");
        StringAssert.Contains(lane, "if: always()", "The results of a failed run are attached too.");
        // The release gate matches a run's head_sha with the release commit, so the run must test exactly the commit it is recorded against: the
        // ref the dispatch was started on, never a free-text input that could name another commit.
        StringAssert.Contains(lane, "ref: ${{ github.sha }}");
        Assert.IsFalse(lane.Contains("inputs.", System.StringComparison.Ordinal), "A dispatch input could make the run test a commit other than its head_sha.");
    }

    [TestMethod]
    public void The_hardware_lane_holds_no_secret_and_only_reads_the_repository()
    {
        var lane = Workflow("hardware-lane.yml");

        Assert.IsFalse(Regex.IsMatch(lane, @"secrets\.(?!GITHUB_TOKEN)"), "The self-hosted runner needs no secret.");
        StringAssert.Contains(lane, "contents: read");
    }

    [TestMethod]
    public void The_nightly_runs_fresh_seeds_with_the_drift_check_on_hosted_runners_and_the_benchmarks_on_the_self_hosted_one()
    {
        var nightly = Workflow("nightly.yml");

        StringAssert.Contains(nightly, "schedule:");
        StringAssert.Contains(nightly, "nightly");
        StringAssert.Contains(nightly, "${{ matrix.build }} nightly");
        StringAssert.Contains(nightly, "benchmarks --history");
        StringAssert.Contains(nightly, "runs-on: [self-hosted, windows, gpu]");
        Assert.IsFalse(nightly.Contains("pull_request", System.StringComparison.Ordinal));
    }

    [TestMethod]
    public void The_nightly_reproduces_the_frame_time_harness_on_the_GPU_runner_whatever_the_benchmarks_found()
    {
        var nightly = Workflow("nightly.yml");

        StringAssert.Contains(nightly, "build.cmd frame-bench --history benchmark-history");
        StringAssert.Contains(nightly, "artifacts/frame-bench");
        var step = nightly[nightly.IndexOf("Run the frame-time harness", System.StringComparison.Ordinal)..];
        StringAssert.Contains(step[..step.IndexOf("build.cmd frame-bench", System.StringComparison.Ordinal)], "if: always()", "A benchmark alert must not skip the frame-time run.");
    }

    [TestMethod]
    public void The_frame_bench_lane_is_documented_and_its_thresholds_each_have_a_reason()
    {
        var docs = File.ReadAllText(Path.Combine(RepoPaths.Root, "docs", "engine", "build-and-test.md"));
        var config = JsonDocument.Parse(File.ReadAllText(Path.Combine(RepoPaths.Root, "eng", "frame-bench.json"))).RootElement;

        StringAssert.Contains(docs, "`frame-bench`");
        Assert.IsFalse(string.IsNullOrWhiteSpace(config.GetProperty("reason").GetString()));
        Assert.IsFalse(string.IsNullOrWhiteSpace(config.GetProperty("noiseReason").GetString()));
        Assert.IsFalse(string.IsNullOrWhiteSpace(config.GetProperty("regressionReason").GetString()));
        foreach (var budget in config.GetProperty("budgets").EnumerateArray())
        {
            Assert.IsFalse(string.IsNullOrWhiteSpace(budget.GetProperty("reason").GetString()), "a budget without a reason: " + budget.GetProperty("scene"));
        }
    }

    [TestMethod]
    public void A_nightly_failure_opens_a_tracked_failure()
    {
        var nightly = Workflow("nightly.yml");

        StringAssert.Contains(nightly, "if: failure()");
        StringAssert.Contains(nightly, "gh issue");
        StringAssert.Contains(nightly, "issues: write");
    }

    [TestMethod]
    public void The_drift_check_lives_in_the_nightly_so_it_is_not_scheduled_twice()
    {
        Assert.IsFalse(File.Exists(Path.Combine(RepoPaths.Root, ".github", "workflows", "oracle-drift.yml")));
    }
}
