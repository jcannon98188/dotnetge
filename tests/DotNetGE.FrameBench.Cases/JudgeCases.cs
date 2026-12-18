using System.Linq;
using DotNetGE.Testing.Cases;

namespace DotNetGE.FrameBench.Cases;

/// <summary>
/// What a run amounts to (<see cref="BenchJudge"/>): an allocation over budget, a missing result or a software adapter fails the lane; a slowdown against the stored baseline or the previous run of the same machine is an
/// alert and never a failure (ADR 0027); a result from another machine is not compared; a noisy result is a warning; and the history file keeps one report on each line.
/// </summary>
public static class JudgeCases
{
    /// <summary>A full run: every scene at every count on the CPU and on the Vulkan Backend of <see cref="ReportCases.Machine"/>.</summary>
    private static BenchReport Complete(double medianMs = 1, long sprites = 0, double spread = 1) =>
        ReportCases.Report([.. BenchScenes.All.Select(s => ReportCases.Scene(
            s.Name,
            s.NeedsGpu ? "Vulkan" : "cpu",
            [.. s.Counts.Select(c => ReportCases.Count(c, medianMs, spread, s.Name == "sprites" ? sprites : 0))]))]);

    [Case]
    public static void A_clean_complete_run_has_no_failures_alerts_or_warnings()
    {
        var verdict = BenchJudge.Judge(Complete(), ReportCases.Config, baseline: null, history: []);

        Assert.Equal(0, verdict.Failures.Count, "failures");
        Assert.Equal(0, verdict.Regressions.Count, "regressions");
        Assert.Equal(0, verdict.Warnings.Count, "warnings");
        Assert.True(verdict.Notes.Count == 2 && verdict.Notes.All(n => n.StartsWith("There is no ", System.StringComparison.Ordinal)), "it says nothing was there to compare with: " + string.Join("; ", verdict.Notes));
    }

    /// <summary>A frame over its budget is a failure of the run: the finding names the scene, the Backend and the count.</summary>
    [Case]
    public static void A_frame_that_allocates_over_its_budget_fails_the_run()
    {
        var verdict = BenchJudge.Judge(Complete(sprites: 4096), ReportCases.Config, baseline: null, history: []);

        Assert.True(verdict.Failures.Count == 3, "one finding for each of the sprite scene's three counts: " + string.Join("; ", verdict.Failures));
        Assert.True(verdict.Failures.All(f => f.Scene == "sprites" && f.Backend == "Vulkan"), "they name the scene and Backend");
    }

    /// <summary>A scene the run has no result for is a failure, so a run that quietly dropped a scene cannot pass.</summary>
    [Case]
    public static void A_run_that_lacks_a_scene_fails()
    {
        var full = Complete();
        var without = full with { Scenes = [.. full.Scenes.Where(s => s.Scene != "particles")] };

        var verdict = BenchJudge.Judge(without, ReportCases.Config, baseline: null, history: []);

        Assert.True(verdict.Failures.Any(f => f.Scene.StartsWith("particles/", System.StringComparison.Ordinal)), "the missing scene is named: " + string.Join("; ", verdict.Failures));
    }

    /// <summary>A slowdown of the same machine against the stored baseline is an alert and not a failure, and so is one against the previous run in the history.</summary>
    [Case]
    public static void A_slowdown_on_the_same_machine_is_an_alert_not_a_failure()
    {
        var verdict = BenchJudge.Judge(Complete(medianMs: 2), ReportCases.Config, baseline: Complete(medianMs: 1), history: []);

        Assert.Equal(0, verdict.Failures.Count, "failures: a slower frame never fails the run");
        Assert.True(verdict.Regressions.Count == BenchScenes.All.Sum(s => s.Counts.Count), "every result doubled: " + verdict.Regressions.Count);
        Assert.True(verdict.Regressions[0].Message.Contains("stored baseline", System.StringComparison.Ordinal), "it says what it was compared with");

        var fromHistory = BenchJudge.Judge(Complete(medianMs: 2), ReportCases.Config, baseline: null, history: [Complete(medianMs: 1)]);
        Assert.True(fromHistory.Regressions.Count > 0 && fromHistory.Regressions[0].Message.Contains("history", System.StringComparison.Ordinal), "the history is compared too");
    }

    /// <summary>A baseline from another machine is not compared with, whatever the numbers say, and the note says why.</summary>
    [Case]
    public static void A_result_from_another_machine_is_not_compared()
    {
        var otherMachine = Complete(medianMs: 1) with { Hardware = ReportCases.Machine with { Cpu = "Another CPU" } };

        var verdict = BenchJudge.Judge(Complete(medianMs: 5), ReportCases.Config, otherMachine, [otherMachine]);

        Assert.Equal(0, verdict.Regressions.Count, "regressions against another machine");
        Assert.Equal(2, verdict.Notes.Count(n => n.StartsWith("Not compared with", System.StringComparison.Ordinal) && n.Contains("Another CPU", System.StringComparison.Ordinal)), "both comparisons say they were not made and why");
    }

    /// <summary>The history is compared with its latest run taken on this machine, not just its last line.</summary>
    [Case]
    public static void The_history_is_compared_with_its_latest_run_from_the_same_machine()
    {
        var otherMachine = Complete(medianMs: 1) with { Hardware = ReportCases.Machine with { Cpu = "Another CPU" } };
        var sameMachine = Complete(medianMs: 1);

        var verdict = BenchJudge.Judge(Complete(medianMs: 2), ReportCases.Config, baseline: null, history: [sameMachine, otherMachine]);

        Assert.True(verdict.Regressions.Count > 0, "the run before the other machine's is the one compared with");
    }

    [Case]
    public static void A_noisy_result_is_a_warning()
    {
        var verdict = BenchJudge.Judge(Complete(spread: 60), ReportCases.Config, baseline: null, history: []);

        Assert.Equal(BenchScenes.All.Sum(s => s.Counts.Count), verdict.Warnings.Count, "every result moved more than the 20 percent of the thresholds");
        Assert.Equal(0, verdict.Failures.Count, "noise is not a failure");
    }

    /// <summary>The history file has one report on each line and reads back in order with its hardware identity.</summary>
    [Case]
    public static void The_history_holds_one_report_on_each_line()
    {
        var first = Complete(medianMs: 1) with { Commit = "one" };
        var second = Complete(medianMs: 2) with { Commit = "two" };
        var text = first.ToJsonLine() + "\n" + second.ToJsonLine() + "\n";

        var read = BenchReport.ParseHistory(text);

        Assert.False(first.ToJsonLine().Contains('\n', System.StringComparison.Ordinal), "a report is one line");
        Assert.Equal(2, read.Count, "reports");
        Assert.Equal("one", read[0].Commit, "oldest first");
        Assert.Equal("two", read[1].Commit, "latest last");
        Assert.Equal("Test CPU 3.0GHz", read[1].Hardware.Cpu, "the hardware identity is kept");
    }
}
