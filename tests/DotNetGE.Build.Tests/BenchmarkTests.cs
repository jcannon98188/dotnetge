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

    // Text layout (showcase-demos/09): three fixed texts, each reported with time and allocation per layout, in the nightly comparison.
    private static readonly string[] TextScenes = ["text-layout-short", "text-layout-paragraph", "text-layout-long"];

    private const string ConfigWithAllocations =
        """{ "regressionPercent": 25, "window": 5, "minimumRuns": 3, "reason": "test", "allocations": { "regressionPercent": 10, "scenes": ["text-layout-short"], "reason": "test" } }""";

    private static BenchmarkRun TextRun(string commit, double shortBytes, double otherBytes = 1000) =>
        new(
            commit,
            "2026-12-16T03:00:00Z",
            new System.Collections.Generic.Dictionary<string, double> { ["text-layout-short"] = 100, ["mixer"] = 100 },
            new System.Collections.Generic.Dictionary<string, double> { ["text-layout-short"] = shortBytes, ["mixer"] = otherBytes });

    private static string TextHistoryOf(params double[] shortBytes) =>
        string.Concat(shortBytes.Select((value, i) => BenchmarkHistory.Serialize(TextRun("c" + i, value)) + "\n"));

    [TestMethod]
    public void The_text_layout_scenes_are_required_every_night()
    {
        CollectionAssert.IsSubsetOf(TextScenes, BenchmarkConfig.RequiredScenes.ToArray());
        var withoutText = new BenchmarkRun("c", "w", new System.Collections.Generic.Dictionary<string, double> { ["ecs-iteration"] = 1, ["mixer"] = 1, ["physics2d-step"] = 1, ["gui-layout"] = 1 });

        CollectionAssert.AreEquivalent(TextScenes, withoutText.Missing().ToArray());
    }

    [TestMethod]
    public void An_allocation_threshold_needs_a_positive_percentage_scenes_and_its_own_reason()
    {
        var config = BenchmarkConfig.Parse(ConfigWithAllocations);

        Assert.IsNotNull(config.Allocations);
        Assert.AreEqual(10.0, config.Allocations.RegressionPercent);
        CollectionAssert.AreEqual(new[] { "text-layout-short" }, config.Allocations.Scenes.ToArray());
        Assert.IsNull(BenchmarkConfig.Parse(ConfigJson).Allocations);
        Assert.ThrowsExactly<FormatException>(() => BenchmarkConfig.Parse("""{ "regressionPercent": 25, "window": 5, "minimumRuns": 3, "reason": "r", "allocations": { "regressionPercent": 10, "scenes": ["a"] } }"""));
        Assert.ThrowsExactly<FormatException>(() => BenchmarkConfig.Parse("""{ "regressionPercent": 25, "window": 5, "minimumRuns": 3, "reason": "r", "allocations": { "regressionPercent": 0, "scenes": ["a"], "reason": "r" } }"""));
        Assert.ThrowsExactly<FormatException>(() => BenchmarkConfig.Parse("""{ "regressionPercent": 25, "window": 5, "minimumRuns": 3, "reason": "r", "allocations": { "regressionPercent": 10, "scenes": [], "reason": "r" } }"""));
    }

    [TestMethod]
    public void The_config_file_of_this_repo_holds_an_allocation_threshold_with_a_reason_for_every_text_layout_scene()
    {
        var config = BenchmarkConfig.Load(RepoPaths.Root);

        Assert.IsNotNull(config.Allocations);
        CollectionAssert.IsSubsetOf(TextScenes, config.Allocations.Scenes.ToArray());
        StringAssert.Contains(System.IO.File.ReadAllText(System.IO.Path.Combine(RepoPaths.Root, "eng", "benchmarks.json")), "text layout");
    }

    [TestMethod]
    public void The_runner_output_carries_the_allocated_bytes_of_each_scene_and_an_older_output_carries_none()
    {
        var json = """{ "results": [ { "name": "text-layout-short", "medianNanoseconds": 5000, "allocatedBytes": 24000.5 }, { "name": "mixer", "medianNanoseconds": 99 } ] }""";

        var run = BenchmarkRun.FromRunnerOutput(json, "abc", new DateTimeOffset(2026, 12, 16, 3, 0, 0, TimeSpan.Zero));

        Assert.AreEqual(24000.5, run.MedianAllocatedBytes["text-layout-short"]);
        Assert.IsFalse(run.MedianAllocatedBytes.ContainsKey("mixer"));
    }

    [TestMethod]
    public void A_history_line_keeps_the_allocations_and_a_line_without_them_still_parses()
    {
        var parsed = BenchmarkHistory.Parse(BenchmarkHistory.Serialize(TextRun("abc", 4096)) + "\n").Single();

        Assert.AreEqual(4096.0, parsed.MedianAllocatedBytes["text-layout-short"]);
        Assert.IsEmpty(BenchmarkHistory.Parse(BenchmarkHistory.Serialize(Run("old", 1)) + "\n").Single().MedianAllocatedBytes);
        Assert.IsFalse(BenchmarkHistory.Serialize(Run("old", 1)).Contains("allocations", StringComparison.Ordinal));
    }

    [TestMethod]
    public void A_configured_scene_that_allocates_more_than_the_threshold_raises_an_alert_and_others_do_not()
    {
        var config = BenchmarkConfig.Parse(ConfigWithAllocations);
        var history = BenchmarkHistory.Parse(TextHistoryOf(1000, 1000, 1000, 1000));

        Assert.IsEmpty(BenchmarkHistory.Compare(config, history, TextRun("now", 1100)));
        Assert.IsEmpty(BenchmarkHistory.Compare(config, history, TextRun("now", 500)));
        var alert = BenchmarkHistory.Compare(config, history, TextRun("now", 1200)).Single();

        Assert.AreEqual("DNGE0422", alert.Id);
        StringAssert.Contains(alert.Message, "text-layout-short");
        StringAssert.Contains(alert.Message, "alloc");
        StringAssert.Contains(alert.Message, "20");
        // The mixer allocates 100 times more than its history, but it is not in the allocation threshold's scenes.
        Assert.IsEmpty(BenchmarkHistory.Compare(config, history, TextRun("now", 1000, otherBytes: 100_000)));
        // Without an allocation threshold in the config no allocation alerts.
        Assert.IsEmpty(BenchmarkHistory.Compare(BenchmarkConfig.Parse(ConfigJson), history, TextRun("now", 100_000)));
        // Too little history of allocations: no alert.
        Assert.IsEmpty(BenchmarkHistory.Compare(config, BenchmarkHistory.Parse(TextHistoryOf(1000, 1000)), TextRun("now", 100_000)));
    }

    [TestMethod]
    public void A_scene_that_starts_to_allocate_after_allocating_nothing_raises_an_alert()
    {
        var config = BenchmarkConfig.Parse(ConfigWithAllocations);

        var alert = BenchmarkHistory.Compare(config, BenchmarkHistory.Parse(TextHistoryOf(0, 0, 0, 0)), TextRun("now", 64)).Single();

        StringAssert.Contains(alert.Message, "text-layout-short");
        Assert.IsEmpty(BenchmarkHistory.Compare(config, BenchmarkHistory.Parse(TextHistoryOf(0, 0, 0, 0)), TextRun("now", 0)));
    }

    // The runner itself lays the three texts out, so a layout that breaks (or a scene that drops out of the runner) fails here, not on the self-hosted machine at night.
    [TestMethod]
    public void The_runner_lays_each_text_out_and_reports_time_and_allocation_per_layout()
    {
        var cache = Environment.GetEnvironmentVariable("DOTNETGE_ORACLE_CACHE") ?? System.IO.Path.Combine(RepoPaths.Root, "eng", "oracles", ".cache");
        if (!System.IO.File.Exists(System.IO.Path.Combine(cache, "font-lato-regular", "Lato-Regular.ttf")))
        {
            const string Message = "The font 'font-lato-regular' is not fetched; run `oracles fetch font-lato-regular`.";
            // The ci lane fetches every pinned Oracle first and sets DOTNETGE_REQUIRE_ORACLES=1, so a font that is not there is a failure in CI and not an inconclusive pass.
            if (Environment.GetEnvironmentVariable("DOTNETGE_REQUIRE_ORACLES") == "1")
            {
                Assert.Fail("DOTNETGE_REQUIRE_ORACLES=1 but " + Message);
            }

            Assert.Inconclusive(Message);
        }

        var results = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "dotnetge-text-layout-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            foreach (var scene in TextScenes)
            {
                var (exit, stdout) = Proc.Capture(RepoPaths.Root, "dotnet", ["run", "--project", BenchmarksLane.Project, "--", "--scene", scene, "--runs", "2", "--out", results], System.IO.TextWriter.Null);

                Assert.AreEqual(0, exit, stdout);
                using var doc = System.Text.Json.JsonDocument.Parse(System.IO.File.ReadAllText(results));
                var result = doc.RootElement.GetProperty("results").EnumerateArray().Single();
                Assert.AreEqual(scene, result.GetProperty("name").GetString());
                Assert.IsTrue(result.GetProperty("operations").GetInt32() > 0);
                Assert.IsTrue(result.GetProperty("medianNanoseconds").GetDouble() > 0);
                Assert.IsTrue(result.GetProperty("nanosecondsPerOperation").GetDouble() > 0);
                Assert.IsTrue(result.GetProperty("allocatedBytesPerOperation").GetDouble() > 0, "a layout allocates its line boxes and glyphs");
                StringAssert.Contains(result.GetProperty("description").GetString(), "left-to-right");
            }
        }
        finally
        {
            System.IO.File.Delete(results);
        }
    }
}
