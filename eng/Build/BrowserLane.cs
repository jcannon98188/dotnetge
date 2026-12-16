using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;

namespace DotNetGE.Build;

/// <summary>
/// The browser lane (ADRs 0006, 0027 and 0029): publishes the browser Launcher <c>tests/DotNetGE.Launcher.Browser.Smoke</c> with Mono AOT, loads the published
/// build in headless Chromium (the pinned chrome-headless-shell Oracle) in both Game placements, and checks the memory budget of <c>eng/browser-budget.json</c>
/// against what it measured: the bundle bytes of the publish and the linear-memory high-water mark of the running Game. Then it proves the check bites:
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

    /// <summary>True when the publish output says the Mono AOT toolchain (the <c>wasm-tools</c> workload) is not installed.</summary>
    public static bool IsMissingWorkload(string publishOutput) =>
        publishOutput.Contains("NETSDK1147", StringComparison.Ordinal) || publishOutput.Contains("wasm-tools", StringComparison.Ordinal) && publishOutput.Contains("workload", StringComparison.OrdinalIgnoreCase);

    /// <summary>The lane is part of a CI run (the Merge Gate): a missing prerequisite is a failure there and a loud skip on a developer machine (ADR 0020).</summary>
    public static bool InCi(Func<string, string?> environment) =>
        !string.IsNullOrEmpty(environment("CI")) || !string.IsNullOrEmpty(environment("GITHUB_ACTIONS"));

    public static int Run(string repo, TextWriter output, Func<string, string?> environment)
    {
        BrowserBudget budget;
        try
        {
            budget = BrowserBudget.Load(repo);
        }
        catch (Exception e) when (e is FormatException or IOException)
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
        output.WriteLine($"== Browser: publish {Project} with Mono AOT, run it in headless Chromium, check {BrowserBudget.RelativePath}");

        var (publishExit, publishOutput) = Capture(repo, "dotnet", ["publish", Project, "-c", "Release", "-o", publish, "-nologo"], output);
        if (publishExit != 0)
        {
            if (IsMissingWorkload(publishOutput))
            {
                return Unavailable(inCi, "the Mono AOT publish needs the wasm-tools workload (dotnet workload install wasm-tools)", output);
            }

            output.WriteLine("   The AOT publish of the browser Launcher failed.");
            return 1;
        }

        var wwwroot = Path.Combine(publish, "wwwroot");
        var bundle = BrowserBudget.BundleSize(wwwroot);
        output.WriteLine($"   published bundle: {bundle} bytes (budget {budget.MaxBundleBytes})");

        var failures = new List<string>();

        var worker = RunBrowser(repo, wwwroot, work, "worker", [], output, out var workerMissing);
        if (workerMissing)
        {
            return Unavailable(inCi, "no Chromium: run `build oracles fetch` for the pinned chrome-headless-shell, or set DOTNETGE_CHROME", output);
        }

        failures.AddRange(worker.Problems);
        failures.AddRange(budget.Check(bundle, worker.LinearMemoryBytes).Select(d => d.ToString()));
        output.WriteLine($"   worker placement: linear memory {worker.LinearMemoryBytes} bytes (budget {budget.MaxLinearMemoryBytes})");

        var sameThread = RunBrowser(repo, wwwroot, work, "same-thread", [], output, out _);
        failures.AddRange(sameThread.Problems.Select(p => "same-thread placement: " + p));
        output.WriteLine($"   same-thread placement: linear memory {sameThread.LinearMemoryBytes} bytes");

        // The check must bite: a Game that holds more memory than a tightened budget allows, and a bundle one byte over its budget, each fail the build.
        var tightened = budget with { MaxLinearMemoryBytes = TightenedMemoryBudget, MaxBundleBytes = bundle - 1 };
        var greedy = RunBrowser(repo, wwwroot, work, "worker", ["--allocate-mib", AllocateMib.ToString(System.Globalization.CultureInfo.InvariantCulture)], output, out _, "allocating");
        failures.AddRange(greedy.Problems.Select(p => "over-budget run: " + p));
        if (!tightened.Check(bundle, greedy.LinearMemoryBytes).Any(d => d.Id == "DNGE0411"))
        {
            failures.Add($"error DNGE0413: The memory budget check did not fail a Game that allocated {AllocateMib} MiB against a {TightenedMemoryBudget} byte budget (it reached {greedy.LinearMemoryBytes} bytes).");
        }

        if (!tightened.Check(bundle, worker.LinearMemoryBytes).Any(d => d.Id == "DNGE0410"))
        {
            failures.Add("error DNGE0413: The bundle budget check did not fail a bundle one byte over its budget.");
        }

        var canvasExit = RunCanvas(repo, work, budget.ForCanvas(), inCi, output, failures);
        if (canvasExit is not null)
        {
            return canvasExit.Value;
        }

        foreach (var failure in failures)
        {
            output.WriteLine("   " + failure);
        }

        output.WriteLine(failures.Count == 0
            ? "Browser lane passed: the published Launchers run in headless Chromium within their budgets, the Canvas Launcher's frame matches its golden and its tone is heard, and the budget check fails what exceeds them."
            : $"Browser lane failed: {failures.Count} problem(s).");
        return failures.Count == 0 ? 0 : 1;
    }

    /// <summary>
    /// The second half of the lane (ticket 58): publishes the Canvas Launcher with Mono AOT and runs it in both placements. Its Cases check that the Game draws live to the page's canvas with the 2D, 3D and GUI
    /// Renderers, that a presented frame matches the golden within the named tolerance, that resize and device pixel ratio changes are followed, that the tone reaches the page's audio output and that surface loss
    /// and restore leave no console error. Returns an exit code only when the lane cannot go on (a missing prerequisite); problems are added to <paramref name="failures"/>.
    /// </summary>
    private static int? RunCanvas(string repo, string work, BrowserBudget budget, bool inCi, TextWriter output, List<string> failures)
    {
        var publish = Path.Combine(work, "publish-canvas");
        if (Directory.Exists(publish))
        {
            Directory.Delete(publish, recursive: true);
        }

        output.WriteLine($"== Browser: publish {CanvasProject} with Mono AOT, run it in headless Chromium, compare its canvas to the golden and listen to its audio output");
        var (publishExit, publishOutput) = Capture(repo, "dotnet", ["publish", CanvasProject, "-c", "Release", "-o", publish, "-nologo"], output);
        if (publishExit != 0)
        {
            if (IsMissingWorkload(publishOutput))
            {
                return Unavailable(inCi, "the Mono AOT publish needs the wasm-tools workload (dotnet workload install wasm-tools)", output);
            }

            failures.Add("error DNGE0415: The AOT publish of the browser Canvas Launcher failed.");
            return null;
        }

        var wwwroot = Path.Combine(publish, "wwwroot");
        var bundle = BrowserBudget.BundleSize(wwwroot);
        output.WriteLine($"   published canvas bundle: {bundle} bytes (budget {budget.MaxBundleBytes})");

        foreach (var placement in new[] { "worker", "same-thread" })
        {
            var run = RunBrowser(repo, wwwroot, work, placement, [], output, out var noBrowser, "canvas-" + placement, CanvasProject);
            if (noBrowser)
            {
                return Unavailable(inCi, "no Chromium: run `build oracles fetch` for the pinned chrome-headless-shell, or set DOTNETGE_CHROME", output);
            }

            failures.AddRange(run.Problems.Select(p => $"canvas {placement} placement: {p}"));
            failures.AddRange(budget.Check(bundle, run.LinearMemoryBytes).Select(d => $"canvas {placement} placement: {d}"));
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

        output.WriteLine($"   SKIPPED (loudly): the browser lane cannot run here: {what}. CI fails instead of skipping.");
        return 0;
    }

    private static BrowserRun RunBrowser(string repo, string wwwroot, string work, string placement, string[] extra, TextWriter output, out bool noBrowser, string? label = null, string project = Project)
    {
        var (exit, stdout) = Capture(repo, "node", [Path.Combine(repo, project.Replace('/', Path.DirectorySeparatorChar), "main.mjs"), wwwroot, "--placement", placement, .. extra], output);
        File.WriteAllText(Path.Combine(work, $"Launcher.Browser.{label ?? placement}.ndjson"), stdout);
        noBrowser = exit == 2;
        var run = BrowserRun.Parse(stdout);
        if (exit != 0 && !noBrowser)
        {
            run.Problems.Add($"the browser run exited with code {exit}");
        }

        return run;
    }

    internal static (int Exit, string Stdout) Capture(string workingDirectory, string file, IEnumerable<string> arguments, TextWriter output)
    {
        output.WriteLine("> " + file + " " + string.Join(' ', arguments));
        output.Flush();
        var psi = new ProcessStartInfo(file) { WorkingDirectory = workingDirectory, UseShellExecute = false, RedirectStandardOutput = true, StandardOutputEncoding = Encoding.UTF8 };
        foreach (var a in arguments)
        {
            psi.ArgumentList.Add(a);
        }

        using var process = Process.Start(psi) ?? throw new InvalidOperationException("Could not start " + file);
        var stdout = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        if (file == "dotnet")
        {
            output.Write(stdout); // a build's output is for the reader; a browser run's is NDJSON the lane summarises
        }

        return (process.ExitCode, stdout);
    }
}
