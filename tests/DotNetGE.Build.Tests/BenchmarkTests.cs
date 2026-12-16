using System;
using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace DotNetGE.Build.Tests;

/// <summary>
/// The nightly wall-clock benchmarks (ADR 0027): never a gate, a named percentage regression against the median of the stored history raises an
/// alert. The history is a file of one JSON run per line, kept on the orphan <c>benchmarks</c> branch.
/// </summary>
[TestClass]
public sealed class BenchmarkTests
{
    private const string ConfigJson = """{ "regressionPercent": 25, "window": 5, "minimumRuns": 3, "reason": "test" }""";

    private static BenchmarkRun Run(string commit, double ecs, double mixer = 100) =>
        new(commit, "2026-12-16T03:00:00Z", new System.Collections.Generic.Dictionary<string, double> { ["ecs-iteration"] = ecs, ["mixer"] = mixer });

    private static string HistoryOf(params double[] ecs) =>
        string.Concat(ecs.Select((value, i) => BenchmarkHistory.Serialize(Run("c" + i, value)) + "\n"));

    [TestMethod]
    public void A_config_needs_a_positive_percentage_window_minimum_and_a_reason()
    {
        var config = BenchmarkConfig.Parse(ConfigJson);

        Assert.AreEqual(25.0, config.RegressionPercent);
        Assert.AreEqual(5, config.Window);
        Assert.AreEqual(3, config.MinimumRuns);
        Assert.ThrowsExactly<FormatException>(() => BenchmarkConfig.Parse("""{ "regressionPercent": 0, "window": 5, "minimumRuns": 3, "reason": "r" }"""));
        Assert.ThrowsExactly<FormatException>(() => BenchmarkConfig.Parse("""{ "regressionPercent": 25, "window": 5, "minimumRuns": 3 }"""));
        Assert.ThrowsExactly<FormatException>(() => BenchmarkConfig.Parse("not json"));
    }

    [TestMethod]
    public void The_config_file_of_this_repo_parses()
    {
        var config = BenchmarkConfig.Load(RepoPaths.Root);

        Assert.IsTrue(config.RegressionPercent > 0);
    }

    [TestMethod]
    public void A_run_survives_the_round_trip_through_a_history_line()
    {
        var run = Run("abc", 1234.5);

        var parsed = BenchmarkHistory.Parse(BenchmarkHistory.Serialize(run) + "\n").Single();

        Assert.AreEqual("abc", parsed.Commit);
        Assert.AreEqual(1234.5, parsed.MedianNanoseconds["ecs-iteration"]);
    }

    [TestMethod]
    public void A_scene_within_the_threshold_of_the_history_median_raises_no_alert()
    {
        var config = BenchmarkConfig.Parse(ConfigJson);

        Assert.IsEmpty(BenchmarkHistory.Compare(config, BenchmarkHistory.Parse(HistoryOf(100, 100, 100, 100)), Run("now", 125)));
        Assert.IsEmpty(BenchmarkHistory.Compare(config, BenchmarkHistory.Parse(HistoryOf(100, 100, 100, 100)), Run("now", 10)));
    }

    [TestMethod]
    public void A_scene_slower_than_the_threshold_raises_an_alert_naming_the_scene_and_the_percentage()
    {
        var config = BenchmarkConfig.Parse(ConfigJson);

        var alert = BenchmarkHistory.Compare(config, BenchmarkHistory.Parse(HistoryOf(100, 100, 100, 100)), Run("now", 130)).Single();

        Assert.AreEqual("DNGE0422", alert.Id);
        StringAssert.Contains(alert.Message, "ecs-iteration");
        StringAssert.Contains(alert.Message, "30");
        StringAssert.Contains(alert.Message, "25");
    }

    [TestMethod]
    public void The_baseline_is_the_median_of_the_last_window_runs_so_one_noisy_night_does_not_move_it()
    {
        var config = BenchmarkConfig.Parse(ConfigJson);
        var history = BenchmarkHistory.Parse(HistoryOf(10, 10, 100, 100, 500, 100, 100));

        Assert.IsEmpty(BenchmarkHistory.Compare(config, history, Run("now", 120)));
        Assert.HasCount(1, BenchmarkHistory.Compare(config, history, Run("now", 130)));
    }

    [TestMethod]
    public void A_scene_with_too_little_history_raises_no_alert()
    {
        var config = BenchmarkConfig.Parse(ConfigJson);

        Assert.IsEmpty(BenchmarkHistory.Compare(config, BenchmarkHistory.Parse(HistoryOf(100, 100)), Run("now", 1000)));
        Assert.IsEmpty(BenchmarkHistory.Compare(config, BenchmarkHistory.Parse(string.Empty), Run("now", 1000)));
    }

    [TestMethod]
    public void The_runner_output_is_parsed_into_a_run_for_the_commit()
    {
        var json = """{ "results": [ { "name": "ecs-iteration", "medianNanoseconds": 1500.5, "samples": 15 }, { "name": "mixer", "medianNanoseconds": 99, "samples": 15 } ] }""";

        var run = BenchmarkRun.FromRunnerOutput(json, "abc", new DateTimeOffset(2026, 12, 16, 3, 0, 0, TimeSpan.Zero));

        Assert.AreEqual("abc", run.Commit);
        Assert.AreEqual("2026-12-16T03:00:00Z", run.When);
        Assert.AreEqual(1500.5, run.MedianNanoseconds["ecs-iteration"]);
        Assert.AreEqual(2, run.MedianNanoseconds.Count);
    }

    [TestMethod]
    public void The_scenes_of_the_issue_are_the_ones_the_ADR_names()
    {
        CollectionAssert.IsSubsetOf(new[] { "ecs-iteration", "mixer", "physics2d-step" }, BenchmarkConfig.RequiredScenes.ToArray());
    }
}
