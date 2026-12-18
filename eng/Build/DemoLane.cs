using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace DotNetGE.Build;

/// <summary>
/// What a demo lane (a sample Game published the way a player gets it, ADR 0029) differs in: where its projects are, what its desktop Launcher is run with and prints, and its diagnostic codes.
/// <see cref="DemoLane"/> holds the one skeleton the 3D and 2D stress demo lanes share; the Crate Dash lane (which also runs a Server) uses its browser half and its missing-SDL3 rule.
/// </summary>
public sealed record DemoLaneSpec(
    string Heading,
    string Title,
    string Name,
    string WorkName,
    string BrowserProject,
    Func<string, string> DesktopProject,
    Func<string, string> ExecutableName,
    string[] LauncherArguments,
    Func<string, string?> CheckLauncherOutput,
    Func<string, string, string> ArchiveName,
    int PublishCode,
    int LauncherCode,
    int BrowserPublishCode,
    int BrowserRunCode,
    int UnavailableCode);

/// <summary>
/// The skeleton of a demo lane: publish the desktop Launcher with NativeAOT and run it on SDL's dummy video driver, publish the browser Launcher with Mono AOT and run it in headless Chromium in
/// both Game placements against <c>eng/browser-budget.json</c>, and archive every published build for the release candidate (ADR 0030). A missing prerequisite (the wasm-tools workload, a Chromium,
/// an SDL3 library) is a loud skip on a developer machine and a failure in CI, as in the browser lane (ADR 0020).
/// </summary>
public static class DemoLane
{
    public static int Run(DemoLaneSpec spec, string repo, ReleaseOptions options, TextWriter output, Func<string, string?> environment)
    {
        var engineVersion = GitChangeSet.ReadEngineVersion(repo);
        if (engineVersion is null)
        {
            output.WriteLine("error DNGE0405: Directory.Build.props does not define <EngineVersion>.");
            return 1;
        }

        var version = CrateDashLane.ResolveVersion(options, engineVersion, environment);
        var work = Path.Combine(repo, "artifacts", spec.WorkName);
        var archives = Path.GetFullPath(options.Out ?? Path.Combine(work, "archives"));
        if (Directory.Exists(work))
        {
            Directory.Delete(work, recursive: true);
        }

        Directory.CreateDirectory(archives);
        var inCi = BrowserLane.InCi(environment);
        var failures = new List<string>();

        output.WriteLine(spec.Heading);
        var rid = CrateDashLane.CurrentRid();
        if (rid is null)
        {
            output.WriteLine("   No desktop Launcher is built for this host (win-x64, linux-x64 and linux-arm64 are); the desktop build is skipped.");
        }
        else
        {
            Desktop(spec, repo, rid, work, archives, version, inCi, output, failures);
        }

        Browser(spec, repo, work, archives, version, inCi, output, failures);

        foreach (var failure in failures)
        {
            output.WriteLine("   " + failure);
        }

        output.WriteLine(failures.Count == 0
            ? $"{spec.Title} lane passed: archives in {archives}."
            : $"{spec.Title} lane failed: {failures.Count} problem(s).");
        return failures.Count == 0 ? 0 : 1;
    }

    /// <summary>
    /// What a missing SDL3 library next to a published desktop Launcher means: on a developer machine a loud skip (the build is still archived), in CI a failure, as for the browser half
    /// (ADR 0020). Returns whether the Launcher can be run.
    /// </summary>
    public static bool SdlPresent(bool inCi, string rid, string launcherDirectory, int code, TextWriter output, List<string> failures)
    {
        var sdl = CrateDashLane.SdlLibrary(rid);
        if (sdl is not null && File.Exists(Path.Combine(launcherDirectory, sdl)))
        {
            return true;
        }

        var why = $"there is no SDL3 library for {rid} next to the published Launcher (ADR 0007), so it cannot start here";
        if (inCi)
        {
            failures.Add($"error DNGE{code.ToString("0000", CultureInfo.InvariantCulture)}: The desktop Launcher was not run: {why}. In CI that is a failure, not a skip (ADR 0020).");
        }
        else
        {
            output.WriteLine($"   SKIPPED (loudly): the desktop Launcher was NOT run: {why}. It is published and archived. This is not a pass. In CI the same condition fails the build (ADR 0020).");
        }

        return false;
    }

    private static void Desktop(DemoLaneSpec spec, string repo, string rid, string work, string archives, string version, bool inCi, TextWriter output, List<string> failures)
    {
        var launcherDirectory = Path.Combine(work, rid, "launcher");

        output.WriteLine($"-- {rid}: NativeAOT publish of the desktop Launcher");
        if (Proc.Dotnet(repo, output, CrateDashLane.PublishArguments(spec.DesktopProject(rid), rid, launcherDirectory)) != 0)
        {
            failures.Add($"error DNGE{spec.PublishCode:0000}: The NativeAOT publish of the {rid} desktop Launcher failed.");
            return;
        }

        // The build copies an SDL3 library next to the Launcher only where one exists for the host (win-x64, and linux-x64 where it is built from source).
        if (SdlPresent(inCi, rid, launcherDirectory, spec.LauncherCode, output, failures))
        {
            var (exit, stdout) = Proc.Capture(repo, Path.Combine(launcherDirectory, spec.ExecutableName(rid)), spec.LauncherArguments, output);
            output.Write(stdout);
            if (exit != 0)
            {
                failures.Add($"error DNGE{spec.LauncherCode:0000}: The desktop Launcher exited with code {exit}.");
            }
            else if (spec.CheckLauncherOutput(stdout) is { } problem)
            {
                failures.Add($"error DNGE{spec.LauncherCode:0000}: " + problem + ".");
            }
        }

        CrateDashLane.Archive(launcherDirectory, Path.Combine(archives, spec.ArchiveName(version, rid)), null, output);
    }

    /// <summary>
    /// The browser half: publishes the browser Launcher with Mono AOT, runs it in headless Chromium in both Game placements and applies the browser budget, then archives it.
    /// The browser Launcher of a demo carries the same Renderers, shaders and Content Build as the Canvas Launcher, so it takes the Canvas bundle ceiling.
    /// </summary>
    public static void Browser(DemoLaneSpec spec, string repo, string work, string archives, string version, bool inCi, TextWriter output, List<string> failures)
    {
        BrowserBudget budget;
        int expectedCases;
        try
        {
            budget = BrowserBudget.Load(repo).ForCanvas();
            expectedCases = CasesLane.BrowserExpectedCount(repo, spec.BrowserProject);
        }
        catch (Exception e) when (e is FormatException or IOException or System.Text.Json.JsonException)
        {
            output.WriteLine("error DNGE0412: " + e.Message);
            failures.Add("error DNGE0412: " + e.Message);
            return;
        }

        var publish = Path.Combine(work, "browser", "publish");
        output.WriteLine("-- browser: Mono AOT publish of the browser Launcher, run in headless Chromium");
        var (publishExit, publishOutput) = Proc.Capture(repo, "dotnet", ["publish", spec.BrowserProject, "-c", "Release", "-o", publish, "-nologo"], output, echoStdout: true);
        if (publishExit != 0)
        {
            if (BrowserLane.IsMissingWorkload(publishOutput))
            {
                Unavailable(spec, inCi, "the Mono AOT publish needs the wasm-tools workload (dotnet workload install wasm-tools)", output, failures);
                return;
            }

            failures.Add($"error DNGE{spec.BrowserPublishCode:0000}: The Mono AOT publish of the browser Launcher failed.");
            return;
        }

        var wwwroot = Path.Combine(publish, "wwwroot");
        var bundle = BrowserBudget.BundleSize(wwwroot);
        output.WriteLine($"   published bundle: {bundle} bytes (budget {budget.MaxBundleBytes})");
        foreach (var placement in new[] { "worker", "same-thread" })
        {
            var (exit, stdout) = Proc.Capture(repo, "node", [Path.Combine(repo, spec.BrowserProject.Replace('/', Path.DirectorySeparatorChar), "main.mjs"), wwwroot, "--placement", placement], output);
            File.WriteAllText(Path.Combine(work, $"{spec.Name}.Launcher.Browser.{placement}.ndjson"), stdout);
            if (exit == 2)
            {
                Unavailable(spec, inCi, "no Chromium: run `build oracles fetch` for the pinned chrome-headless-shell, or set DOTNETGE_CHROME", output, failures);
                return;
            }

            var run = BrowserRun.Parse(stdout, expectedCases);
            failures.AddRange(BrowserLane.PlacementFailures($"{placement} placement", run, budget, placement == "worker" ? bundle : null));
            if (exit != 0)
            {
                failures.Add($"error DNGE{spec.BrowserRunCode:0000}: The browser run in the {placement} placement exited with code {exit}.");
            }

            output.WriteLine($"   {placement} placement: linear memory {run.LinearMemoryBytes} bytes (budget {budget.MaxLinearMemoryBytes})");
        }

        CrateDashLane.Archive(wwwroot, Path.Combine(archives, spec.ArchiveName(version, "browser")), null, output);
    }

    private static void Unavailable(DemoLaneSpec spec, bool inCi, string what, TextWriter output, List<string> failures)
    {
        if (BrowserLane.Unavailable(inCi, what, output) != 0)
        {
            failures.Add($"error DNGE{spec.UnavailableCode:0000}: The browser half of the {spec.Title} lane could not run (see above).");
        }
    }
}
