using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace DotNetGE.Build;

/// <summary>
/// The 2D stress demo lane (ADR 0045, showcase-demos/13): <c>samples/Stress2D</c>, built the way a player gets it and shipped through the same release pipeline as Crate Dash.
/// For the host's OS it publishes the desktop Launcher with NativeAOT and runs it on SDL's dummy video driver for a fixed number of Frames, checking that the swarm, the Particles and the
/// physics section ran. Then it publishes the browser Launcher with Mono AOT, runs it in headless Chromium in both Game placements and applies the browser budget of
/// <c>eng/browser-budget.json</c>. Every published build is archived under <c>artifacts/stress-2d/archives</c> for the release candidate. A missing prerequisite is a loud skip on a developer
/// machine and a failure in CI, as in the browser lane (ADR 0020). The lane proves the demo boots, runs and ships; the frame-time numbers come from the Launcher's own <c>--report</c> mode on a
/// real adapter (<c>docs/engine/performance.md</c>), which a software renderer cannot stand in for.
/// </summary>
public static partial class Stress2DLane
{
    public const string SampleDirectory = "samples/Stress2D";

    /// <summary>The Frames the desktop Launcher runs before it exits by itself.</summary>
    public const int LauncherFrames = 120;

    public static string BrowserProject => SampleDirectory + "/Stress2D.Launcher.Browser";

    [GeneratedRegex(@"^stress-2d: ran (\d+) Frames, step (\d+) of (\d+), (\d+) sprites, (\d+) particles, (\d+) bodies, (\d+) Entities\s*$", RegexOptions.Multiline | RegexOptions.CultureInvariant)]
    private static partial Regex LauncherLine();

    /// <summary>The desktop Launcher project of a runtime identifier, relative to the repo root.</summary>
    public static string DesktopProject(string rid) =>
        SampleDirectory + (rid.StartsWith("win", StringComparison.Ordinal) ? "/Stress2D.Launcher.Windows" : "/Stress2D.Launcher.Linux");

    /// <summary>The file name of the published desktop Launcher.</summary>
    public static string ExecutableName(string rid) =>
        "Stress2D.Launcher." + (rid.StartsWith("win", StringComparison.Ordinal) ? "Windows.exe" : "Linux");

    /// <summary>What is wrong with what the desktop Launcher printed, or null when it ran the requested Frames and the swarm, the Particles and the bodies were there.</summary>
    public static string? CheckLauncherOutput(string stdout, int frames)
    {
        var match = LauncherLine().Match(stdout);
        if (!match.Success)
        {
            return "the Launcher did not print its 'stress-2d: ran N Frames' line";
        }

        int Number(int group) => int.Parse(match.Groups[group].Value, CultureInfo.InvariantCulture);
        var ran = Number(1);
        if (ran != frames)
        {
            return $"the Launcher ran {ran} Frames, expected {frames}";
        }

        if (Number(3) < 2)
        {
            return "the ladder has fewer than two steps";
        }

        if (Number(4) <= 0)
        {
            return "the swarm held no sprites: the rules did not run";
        }

        if (Number(5) <= 0)
        {
            return "no Particle was alive: the Emitters did not run";
        }

        if (Number(6) <= 0)
        {
            return "the physics section held no bodies";
        }

        return Number(7) <= 0 ? "the Game held no Entities" : null;
    }

    /// <summary>The file name of an archive: <c>Stress2D-1.2.3-win-x64.zip</c>; Linux builds are tarballs, which keep the executable bit.</summary>
    public static string ArchiveName(string version, string target) =>
        $"Stress2D-{version}-{target}" + (target.StartsWith("linux", StringComparison.Ordinal) ? ".tar.gz" : ".zip");

    public static int Run(string repo, ReleaseOptions options, TextWriter output, Func<string, string?> environment)
    {
        var engineVersion = GitChangeSet.ReadEngineVersion(repo);
        if (engineVersion is null)
        {
            output.WriteLine("error DNGE0405: Directory.Build.props does not define <EngineVersion>.");
            return 1;
        }

        var version = CrateDashLane.ResolveVersion(options, engineVersion, environment);
        var work = Path.Combine(repo, "artifacts", "stress-2d");
        var archives = Path.GetFullPath(options.Out ?? Path.Combine(work, "archives"));
        if (Directory.Exists(work))
        {
            Directory.Delete(work, recursive: true);
        }

        Directory.CreateDirectory(archives);
        var inCi = BrowserLane.InCi(environment);
        var failures = new List<string>();

        output.WriteLine("== 2D stress demo: the showcase game, published and run as a player gets it");
        var rid = CrateDashLane.CurrentRid();
        if (rid is null)
        {
            output.WriteLine("   No desktop Launcher is built for this host (win-x64, linux-x64 and linux-arm64 are); the desktop build is skipped.");
        }
        else
        {
            Desktop(repo, rid, work, archives, version, output, failures);
        }

        Browser(repo, work, archives, version, inCi, output, failures);

        foreach (var failure in failures)
        {
            output.WriteLine("   " + failure);
        }

        output.WriteLine(failures.Count == 0
            ? $"2D stress demo lane passed: archives in {archives}."
            : $"2D stress demo lane failed: {failures.Count} problem(s).");
        return failures.Count == 0 ? 0 : 1;
    }

    private static void Desktop(string repo, string rid, string work, string archives, string version, TextWriter output, List<string> failures)
    {
        var launcherDirectory = Path.Combine(work, rid, "launcher");

        output.WriteLine($"-- {rid}: NativeAOT publish of the desktop Launcher");
        if (Proc.Dotnet(repo, output, CrateDashLane.PublishArguments(DesktopProject(rid), rid, launcherDirectory)) != 0)
        {
            failures.Add($"error DNGE0445: The NativeAOT publish of the {rid} desktop Launcher failed.");
            return;
        }

        var executable = Path.Combine(launcherDirectory, ExecutableName(rid));

        // The build copies an SDL3 library next to the Launcher only where one exists for the host (win-x64, and linux-x64 where it is built from source).
        var sdl = CrateDashLane.SdlLibrary(rid);
        if (sdl is null || !File.Exists(Path.Combine(launcherDirectory, sdl)))
        {
            output.WriteLine($"   Not run: there is no SDL3 library for {rid} next to the published Launcher (ADR 0007), so it cannot start here. It is published and archived.");
        }
        else
        {
            var (exit, stdout) = Proc.Capture(repo, executable, ["--driver", "dummy", "--frames", LauncherFrames.ToString(CultureInfo.InvariantCulture)], output);
            output.Write(stdout);
            if (exit != 0)
            {
                failures.Add($"error DNGE0446: The desktop Launcher exited with code {exit}.");
            }
            else if (CheckLauncherOutput(stdout, LauncherFrames) is { } problem)
            {
                failures.Add("error DNGE0446: " + problem + ".");
            }
        }

        CrateDashLane.Archive(launcherDirectory, Path.Combine(archives, ArchiveName(version, rid)), null, output);
    }

    private static void Browser(string repo, string work, string archives, string version, bool inCi, TextWriter output, List<string> failures)
    {
        BrowserBudget budget;
        int expectedCases;
        try
        {
            // The browser Launcher carries the same Renderers, shaders and Content Build as the Canvas Launcher, so it takes the Canvas bundle ceiling.
            budget = BrowserBudget.Load(repo).ForCanvas();
            expectedCases = CasesLane.BrowserExpectedCount(repo, BrowserProject);
        }
        catch (Exception e) when (e is FormatException or IOException or System.Text.Json.JsonException)
        {
            output.WriteLine("error DNGE0412: " + e.Message);
            failures.Add("error DNGE0412: " + e.Message);
            return;
        }

        var publish = Path.Combine(work, "browser", "publish");
        output.WriteLine("-- browser: Mono AOT publish of the browser Launcher, run in headless Chromium");
        var (publishExit, publishOutput) = Proc.Capture(repo, "dotnet", ["publish", BrowserProject, "-c", "Release", "-o", publish, "-nologo"], output, echoStdout: true);
        if (publishExit != 0)
        {
            if (BrowserLane.IsMissingWorkload(publishOutput))
            {
                Unavailable(inCi, "the Mono AOT publish needs the wasm-tools workload (dotnet workload install wasm-tools)", output, failures);
                return;
            }

            failures.Add("error DNGE0447: The Mono AOT publish of the browser Launcher failed.");
            return;
        }

        var wwwroot = Path.Combine(publish, "wwwroot");
        var bundle = BrowserBudget.BundleSize(wwwroot);
        output.WriteLine($"   published bundle: {bundle} bytes (budget {budget.MaxBundleBytes})");
        foreach (var placement in new[] { "worker", "same-thread" })
        {
            var (exit, stdout) = Proc.Capture(repo, "node", [Path.Combine(repo, BrowserProject.Replace('/', Path.DirectorySeparatorChar), "main.mjs"), wwwroot, "--placement", placement], output);
            File.WriteAllText(Path.Combine(work, $"Stress2D.Launcher.Browser.{placement}.ndjson"), stdout);
            if (exit == 2)
            {
                Unavailable(inCi, "no Chromium: run `build oracles fetch` for the pinned chrome-headless-shell, or set DOTNETGE_CHROME", output, failures);
                return;
            }

            var run = BrowserRun.Parse(stdout, expectedCases);
            failures.AddRange(BrowserLane.PlacementFailures($"{placement} placement", run, budget, placement == "worker" ? bundle : null));
            if (exit != 0)
            {
                failures.Add($"error DNGE0448: The browser run in the {placement} placement exited with code {exit}.");
            }

            output.WriteLine($"   {placement} placement: linear memory {run.LinearMemoryBytes} bytes (budget {budget.MaxLinearMemoryBytes})");
        }

        CrateDashLane.Archive(wwwroot, Path.Combine(archives, ArchiveName(version, "browser")), null, output);
    }

    private static void Unavailable(bool inCi, string what, TextWriter output, List<string> failures)
    {
        if (BrowserLane.Unavailable(inCi, what, output) != 0)
        {
            failures.Add("error DNGE0449: The browser half of the 2D stress demo lane could not run (see above).");
        }
    }
}
