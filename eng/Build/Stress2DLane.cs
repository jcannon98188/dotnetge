using System;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;

namespace DotNetGE.Build;

/// <summary>
/// The 2D stress demo lane (ADR 0045, showcase-demos/13): <c>samples/Stress2D</c>, built the way a player gets it and shipped through the same release pipeline as Crate Dash.
/// For the host's OS it publishes the desktop Launcher with NativeAOT and runs it on SDL's dummy video driver for a fixed number of Frames, checking that the swarm, the Particles and the
/// physics section ran. Then it publishes the browser Launcher with Mono AOT, runs it in headless Chromium in both Game placements and applies the browser budget of
/// <c>eng/browser-budget.json</c> (the Canvas bundle ceiling and the linear-memory ceiling, as for the 3D stress demo). Every published build is archived
/// under <c>artifacts/stress-2d/archives</c> for the release candidate. A missing prerequisite is a loud skip on a developer
/// machine and a failure in CI, as in the browser lane (ADR 0020); the skeleton is <see cref="DemoLane"/>. The lane proves the demo boots, runs and ships; the frame-time numbers come from the Launcher's own <c>--report</c> mode on a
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

    public static DemoLaneSpec Spec { get; } = new(
        Heading: "== 2D stress demo: the showcase game, published and run as a player gets it",
        Title: "2D stress demo",
        Name: "Stress2D",
        WorkName: "stress-2d",
        BrowserProject: BrowserProject,
        DesktopProject: DesktopProject,
        ExecutableName: ExecutableName,
        LauncherArguments: ["--driver", "dummy", "--frames", LauncherFrames.ToString(CultureInfo.InvariantCulture)],
        CheckLauncherOutput: stdout => CheckLauncherOutput(stdout, LauncherFrames),
        ArchiveName: ArchiveName,
        PublishCode: 445,
        LauncherCode: 446,
        BrowserPublishCode: 447,
        BrowserRunCode: 448,
        UnavailableCode: 449);

    public static int Run(string repo, ReleaseOptions options, TextWriter output, Func<string, string?> environment) =>
        DemoLane.Run(Spec, repo, options, output, environment);
}
