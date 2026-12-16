using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace DotNetGE.Build;

/// <summary>
/// The browser lane (ADRs 0006, 0027 and 0029): publishes the browser Launcher <c>tests/DotNetGE.Launcher.Browser.Smoke</c> with Mono AOT, loads the published
/// build in headless Chromium (the pinned chrome-headless-shell Oracle) in both Game placements, and checks the memory budget of <c>eng/browser-budget.json</c>
/// against what it measured: the bundle bytes of the publish and the linear-memory high-water mark of the running Game in each placement. Each run must also execute
/// exactly the Cases <c>eng/case-counts.json</c> declares for its Launcher. Then it proves the check bites:
/// the same build with a Game that allocates more, and a bundle one byte over a tightened budget, must each fail with their diagnostic.
/// </summary>
public static class BrowserLane
{
    /// <summary>The Launcher the lane publishes and runs, relative to the repo root.</summary>
    public const string Project = "tests/DotNetGE.Launcher.Browser.Smoke";

    /// <summary>The Launcher whose Game draws to the page's canvas and is heard, relative to the repo root (ticket 58).</summary>
    public const string CanvasProject = "tests/DotNetGE.Launcher.Browser.Canvas";

    /// <summary>How much the over-budget run asks the Game to allocate (MiB). The budget it is checked against is <see cref="TightenedMemoryBudget"/>.</summary>
    private const int AllocateMib = 96;

    /// <summary>The linear memory budget of the defect check: more than the ordinary run reaches, less than the allocating run does.</summary>
    private const long TightenedMemoryBudget = 64L * 1024 * 1024;

    private const string NoWorkload = "the Mono AOT publish needs the wasm-tools workload (dotnet workload install wasm-tools)";

    private const string NoChromium = "no Chromium: run `build oracles fetch` for the pinned chrome-headless-shell, or set DOTNETGE_CHROME";

    /// <summary>True when the publish output says the Mono AOT toolchain (the <c>wasm-tools</c> workload) is not installed.</summary>
    public static bool IsMissingWorkload(string publishOutput) =>
        publishOutput.Contains("NETSDK1147", StringComparison.Ordinal) || publishOutput.Contains("wasm-tools", StringComparison.Ordinal) && publishOutput.Contains("workload", StringComparison.OrdinalIgnoreCase);

    /// <summary>The lane is part of a CI run (the Merge Gate): a missing prerequisite is a failure there and a loud skip on a developer machine (ADR 0020).</summary>
    public static bool InCi(Func<string, string?> environment) =>
        !string.IsNullOrEmpty(environment("CI")) || !string.IsNullOrEmpty(environment("GITHUB_ACTIONS"));

    /// <summary>
    /// What one placement's run adds to the lane's failures: the run's own problems, and the budget findings for what it measured (its linear memory, and the bundle when
    /// <paramref name="bundleBytes"/> is given). ADR 0006 budgets the linear memory of both Game placements, so the lane calls this for the worker and the same-thread run alike.
    /// Each line starts with <paramref name="label"/> when there is one.
    /// </summary>
    public static IReadOnlyList<string> PlacementFailures(string? label, BrowserRun run, BrowserBudget budget, long? bundleBytes)
    {
        var findings = bundleBytes is { } bundle ? budget.Check(bundle, run.LinearMemoryBytes) : budget.CheckMemory(run.LinearMemoryBytes);
        return [.. run.Problems.Concat(findings.Select(d => d.ToString())).Select(p => label is null ? p : $"{label}: {p}")];
    }

    public static int Run(string repo, TextWriter output, Func<string, string?> environment)
    {
        BrowserBudget budget;
        int smokeCases;
        int canvasCases;
        try
        {
            budget = BrowserBudget.Load(repo);
            smokeCases = CasesLane.BrowserExpectedCount(repo, Project);
            canvasCases = CasesLane.BrowserExpectedCount(repo, CanvasProject);
        }
        catch (Exception e) when (e is FormatException or IOException or JsonException)
        {
            output.WriteLine("error DNGE0412: " + e.Message);
            return 1;
        }

        var work = Path.Combine(repo, "artifacts", "browser");
        var publish = Path.Combine(work, "publish");
        if (Directory.Exists(publish))
        {
            Directory.Delete(publish, recursive: true);
        }

        Directory.CreateDirectory(work);
        var inCi = InCi(environment);
        var failures = new List<string>();
        output.WriteLine($"== Browser: publish {Project} with Mono AOT, run it in headless Chromium, check {BrowserBudget.RelativePath}");

        var (publishExit, publishOutput) = Proc.Capture(repo, "dotnet", ["publish", Project, "-c", "Release", "-o", publish, "-nologo"], output, echoStdout: true);
        if (publishExit != 0)
        {
            if (IsMissingWorkload(publishOutput))
            {
                return Conclude(inCi, NoWorkload, failures, output);
            }

            failures.Add("The AOT publish of the browser Launcher failed.");
            return Conclude(inCi, null, failures, output);
        }

        var wwwroot = Path.Combine(publish, "wwwroot");
        var bundle = BrowserBudget.BundleSize(wwwroot);
        output.WriteLine($"   published bundle: {bundle} bytes (budget {budget.MaxBundleBytes})");

        var worker = RunBrowser(repo, wwwroot, work, "worker", [], smokeCases, output, out var workerMissing);
        if (workerMissing)
        {
            return Conclude(inCi, NoChromium, failures, output);
        }

        failures.AddRange(PlacementFailures(null, worker, budget, bundle));
        output.WriteLine($"   worker placement: linear memory {worker.LinearMemoryBytes} bytes (budget {budget.MaxLinearMemoryBytes})");

        var sameThread = RunBrowser(repo, wwwroot, work, "same-thread", [], smokeCases, output, out _);
        failures.AddRange(PlacementFailures("same-thread placement", sameThread, budget, null));
        output.WriteLine($"   same-thread placement: linear memory {sameThread.LinearMemoryBytes} bytes (budget {budget.MaxLinearMemoryBytes})");

        // The check must bite: a Game that holds more memory than a tightened budget allows, and a bundle one byte over its budget, each fail the build.
        var tightened = budget with { MaxLinearMemoryBytes = TightenedMemoryBudget, MaxBundleBytes = bundle - 1 };
        var greedy = RunBrowser(repo, wwwroot, work, "worker", ["--allocate-mib", AllocateMib.ToString(System.Globalization.CultureInfo.InvariantCulture)], smokeCases, output, out _, "allocating");
        failures.AddRange(greedy.Problems.Select(p => "over-budget run: " + p));
        if (!tightened.Check(bundle, greedy.LinearMemoryBytes).Any(d => d.Id == "DNGE0411"))
        {
            failures.Add($"error DNGE0413: The memory budget check did not fail a Game that allocated {AllocateMib} MiB against a {TightenedMemoryBudget} byte budget (it reached {greedy.LinearMemoryBytes} bytes).");
        }

        if (!tightened.Check(bundle, worker.LinearMemoryBytes).Any(d => d.Id == "DNGE0410"))
        {
            failures.Add("error DNGE0413: The bundle budget check did not fail a bundle one byte over its budget.");
        }

        var skipped = RunCanvas(repo, work, budget.ForCanvas(), canvasCases, output, failures);
        return Conclude(inCi, skipped, failures, output);
    }

    /// <summary>
    /// The end of the lane. Every failure is printed and fails the lane whatever else happened: a prerequisite that went missing part-way (the Canvas half) never hides a failure the
    /// first half already found. A skip is only reported when nothing failed, and it is never reported as a pass: in CI it fails the lane (DNGE0414); elsewhere it is a loud,
    /// explicit skip that says the lane did NOT run (ADR 0020).
    /// </summary>
    public static int Conclude(bool inCi, string? skipped, IReadOnlyList<string> failures, TextWriter output)
    {
        foreach (var failure in failures)
        {
            output.WriteLine("   " + failure);
        }

        if (failures.Count > 0)
        {
            output.WriteLine($"Browser lane failed: {failures.Count} problem(s)." + (skipped is null ? string.Empty : $" The rest of the lane also did NOT run: {skipped}."));
            return 1;
        }

        if (skipped is not null)
        {
            var exit = Unavailable(inCi, skipped, output);
            output.WriteLine(exit == 0
                ? "Browser lane SKIPPED, not passed: nothing here was published or run in a browser, so no browser budget or Case was checked. CI fails this instead of skipping."
                : "Browser lane failed: it could not run, which is a failure in CI.");
            return exit;
        }

        output.WriteLine("Browser lane passed: the published Launchers run in headless Chromium within their budgets in both placements, the Canvas Launcher's frame matches its golden and its tone is heard, and the budget check fails what exceeds them.");
        return 0;
    }

    /// <summary>
    /// The second half of the lane (ticket 58): publishes the Canvas Launcher with Mono AOT and runs it in both placements. Its Cases check that the Game draws live to the page's canvas with the 2D, 3D and GUI
    /// Renderers, that a presented frame matches the golden within the named tolerance, that resize and device pixel ratio changes are followed, that the tone reaches the page's audio output and that surface loss
    /// and restore leave no console error. Returns why the half could not run (a missing prerequisite) or null; problems are added to <paramref name="failures"/>.
    /// </summary>
    private static string? RunCanvas(string repo, string work, BrowserBudget budget, int expectedCases, TextWriter output, List<string> failures)
    {
        var publish = Path.Combine(work, "publish-canvas");
        if (Directory.Exists(publish))
        {
            Directory.Delete(publish, recursive: true);
        }

        output.WriteLine($"== Browser: publish {CanvasProject} with Mono AOT, run it in headless Chromium, compare its canvas to the golden and listen to its audio output");
        var (publishExit, publishOutput) = Proc.Capture(repo, "dotnet", ["publish", CanvasProject, "-c", "Release", "-o", publish, "-nologo"], output, echoStdout: true);
        if (publishExit != 0)
        {
            if (IsMissingWorkload(publishOutput))
            {
                return NoWorkload;
            }

            failures.Add("error DNGE0415: The AOT publish of the browser Canvas Launcher failed.");
            return null;
        }

        var wwwroot = Path.Combine(publish, "wwwroot");
        var bundle = BrowserBudget.BundleSize(wwwroot);
        output.WriteLine($"   published canvas bundle: {bundle} bytes (budget {budget.MaxBundleBytes})");

        foreach (var placement in new[] { "worker", "same-thread" })
        {
            var run = RunBrowser(repo, wwwroot, work, placement, [], expectedCases, output, out var noBrowser, "canvas-" + placement, CanvasProject);
            if (noBrowser)
            {
                return NoChromium;
            }

            // The bundle is the same files in both placements: it is checked once.
            failures.AddRange(PlacementFailures($"canvas {placement} placement", run, budget, placement == "worker" ? bundle : null));
            output.WriteLine($"   canvas {placement} placement: {run.Passed} Case(s) passed, linear memory {run.LinearMemoryBytes} bytes");
        }

        return null;
    }

    internal static int Unavailable(bool inCi, string what, TextWriter output)
    {
        if (inCi)
        {
            output.WriteLine($"error DNGE0414: The browser lane cannot run: {what}. In CI that is a failure, not a skip (ADR 0020).");
            return 1;
        }

        output.WriteLine($"   SKIPPED (loudly): the browser checks did NOT run here: {what}. This is not a pass. In CI the same condition fails the build (ADR 0020).");
        return 0;
    }

    private static BrowserRun RunBrowser(string repo, string wwwroot, string work, string placement, string[] extra, int expectedCases, TextWriter output, out bool noBrowser, string? label = null, string project = Project)
    {
        var (exit, stdout) = Proc.Capture(repo, "node", [Path.Combine(repo, project.Replace('/', Path.DirectorySeparatorChar), "main.mjs"), wwwroot, "--placement", placement, .. extra], output);
        File.WriteAllText(Path.Combine(work, $"Launcher.Browser.{label ?? placement}.ndjson"), stdout);
        noBrowser = exit == 2;
        var run = BrowserRun.Parse(stdout, expectedCases);
        if (exit != 0 && !noBrowser)
        {
            run.Problems.Add($"the browser run exited with code {exit}");
        }

        return run;
    }
}
