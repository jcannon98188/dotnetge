using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using DotNetGE.Conformance.Platform;

namespace PlatformLayerStub;

/// <summary>What one run of the suite reported: the exit code and the names of the Cases by outcome.</summary>
public sealed record SuiteResult(int ExitCode, IReadOnlyList<string> Passed, IReadOnlyList<string> Failed, IReadOnlyList<string> Skipped);

/// <summary>
/// Proves the suite catches broken layers. <see cref="Verify"/> runs it against the correct stub layer (everything must pass) and then against a
/// stub with each <see cref="StubDefects"/> bug in turn, demanding that the lifecycle or Storage Case named for that bug fails.
/// </summary>
public static class DefectCheck
{
    /// <summary>For each deliberate bug, the Case (by method name) that must fail because of it.</summary>
    public static IReadOnlyDictionary<StubDefects, string> MustFail { get; } = new Dictionary<StubDefects, string>
    {
        [StubDefects.NoFinalFrame] = "Suspend_delivers_exactly_one_final_Frame_with_the_Suspending_lifecycle",
        [StubDefects.FinalFrameNotSuspending] = "Suspend_delivers_exactly_one_final_Frame_with_the_Suspending_lifecycle",
        [StubDefects.FramesWhileSuspended] = "No_Frame_reaches_the_Game_while_the_application_is_suspended",
        [StubDefects.NoResumedEvent] = "Resume_brings_Frames_back_and_the_first_one_carries_a_Resumed_event",
        [StubDefects.SuspendWithoutFlush] = "Writes_from_the_final_Suspending_Frame_are_stored_before_the_suspension_is_acknowledged",
        [StubDefects.NonAtomicReplace] = "A_write_replaces_the_whole_blob_so_a_shorter_write_leaves_no_tail",
        [StubDefects.ClampsZeroSurface] = "A_zero_size_Surface_reaches_the_Game_with_a_new_generation_and_Frames_continue",
        [StubDefects.NoWriteCompletion] = "A_write_completes_in_a_later_Frame_with_its_id_and_the_bytes_are_stored",
    };

    /// <summary>Runs the whole suite against a stub layer with the given bugs and sorts the Cases by outcome.</summary>
    public static SuiteResult RunSuite(StubDefects defects) => RunSuite(() => new StubHarness(defects));

    /// <summary>Runs the whole suite against the layer behind <paramref name="harness"/> and sorts the Cases by outcome.</summary>
    public static SuiteResult RunSuite(Func<IPlatformLayerHarness> harness)
    {
        var output = new StringWriter();
        var exit = PlatformConformance.Run([], harness, output);
        var passed = new List<string>();
        var failed = new List<string>();
        var skipped = new List<string>();
        foreach (var line in output.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            using var json = JsonDocument.Parse(line);
            if (json.RootElement.GetProperty("event").GetString() != "case")
            {
                continue;
            }

            var name = json.RootElement.GetProperty("name").GetString()!;
            var bucket = json.RootElement.GetProperty("outcome").GetString() switch
            {
                "passed" => passed,
                "failed" => failed,
                _ => skipped,
            };
            bucket.Add(name);
        }

        return new SuiteResult(exit, passed, failed, skipped);
    }

    /// <summary>True when a Case whose method name is <paramref name="method"/> is among <paramref name="names"/>.</summary>
    public static bool Contains(IEnumerable<string> names, string method) => names.Any(n => n.EndsWith("." + method, StringComparison.Ordinal));

    /// <summary>Runs the check and prints a line per run. Returns 0 when the correct layer passes and every bugged layer is caught.</summary>
    public static int Verify(TextWriter output)
    {
        var problems = 0;
        var clean = RunSuite(StubDefects.None);
        var cleanOk = clean.ExitCode == 0 && clean.Failed.Count == 0 && clean.Passed.Count > 0;
        output.WriteLine($"{(cleanOk ? "ok  " : "FAIL")} correct layer: {clean.Passed.Count} passed, {clean.Failed.Count} failed, {clean.Skipped.Count} skipped");
        problems += cleanOk ? 0 : 1;

        foreach (var (defect, method) in MustFail)
        {
            var result = RunSuite(defect);
            var caught = result.ExitCode != 0 && Contains(result.Failed, method);
            output.WriteLine($"{(caught ? "ok  " : "FAIL")} {defect}: {(caught ? "failed " : "did NOT fail ")}{method} ({result.Failed.Count} Case(s) failed)");
            problems += caught ? 0 : 1;
        }

        output.WriteLine(problems == 0 ? "Every deliberate defect was caught." : $"{problems} problem(s).");
        return problems == 0 ? 0 : 1;
    }
}
