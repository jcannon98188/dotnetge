using System;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;

namespace DotNetGE.Build;

/// <summary>
/// The 3D stress demo lane (ADR 0044): the stress sample under <c>samples/Stress3D</c>, built the way a player gets it, by the pattern of the sample game lane (ADR 0029). For the host's OS it publishes the
/// desktop Launcher with NativeAOT and runs it on SDL's dummy video driver for a fixed number of Frames on a level with a crowd, and checks what it prints. Then it publishes the browser Launcher with Mono AOT,
/// runs it in headless Chromium in both Game placements and applies the browser budget of <c>eng/browser-budget.json</c>. Every published build is archived under <c>artifacts/stress-3d/archives</c> for the
/// release candidate (ADR 0030). A missing prerequisite (the wasm-tools workload, a Chromium, an SDL3 library) is a loud skip on a developer machine and a failure in CI, as in the browser lane (ADR 0020);
/// the skeleton is <see cref="DemoLane"/>.
/// What the lane proves is that the published builds start and run the Game; it does not time anything (the demo's own <c>--bench</c> does, on a GPU, and the lane's Chromium has none).
/// </summary>
public static partial class Stress3DLane
{
    public const string SampleDirectory = "samples/Stress3D";

    /// <summary>The Frames the desktop Launcher runs before it exits by itself.</summary>
    public const int LauncherFrames = 120;

    /// <summary>The level the Launcher starts on: 4000 instances, 64 of them skinned characters, so the crowd and the animation run and not just the loop.</summary>
    public const int LauncherLevel = 3;

    /// <summary>The Game's tick the Launcher must have reached after <see cref="LauncherFrames"/> Frames: the rules and the animation ran, not just the loop.</summary>
    public const int MinimumTick = 30;

    public static string BrowserProject => SampleDirectory + "/Stress3D.Launcher.Browser";

    [GeneratedRegex(@"^stress-3d: ran (\d+) Frames, level (\d+) \([^)]*\), tick (\d+), (\d+) Entities\s*$", RegexOptions.Multiline | RegexOptions.CultureInvariant)]
    private static partial Regex LauncherLine();

    /// <summary>The desktop Launcher project of a runtime identifier, relative to the repo root.</summary>
    public static string DesktopProject(string rid) =>
        SampleDirectory + (rid.StartsWith("win", StringComparison.Ordinal) ? "/Stress3D.Launcher.Windows" : "/Stress3D.Launcher.Linux");

    /// <summary>The file name of the published desktop Launcher.</summary>
    public static string ExecutableName(string rid) =>
        "Stress3D.Launcher." + (rid.StartsWith("win", StringComparison.Ordinal) ? "Windows.exe" : "Linux");

    /// <summary>The arguments the lane runs the desktop Launcher with.</summary>
    public static string[] LauncherArguments() =>
        ["--driver", "dummy", "--frames", LauncherFrames.ToString(CultureInfo.InvariantCulture), "--level", LauncherLevel.ToString(CultureInfo.InvariantCulture)];

    /// <summary>What is wrong with what the desktop Launcher printed, or null when it ran the requested Frames on the requested level and the rules advanced.</summary>
    public static string? CheckLauncherOutput(string stdout, int frames, int level)
    {
        var match = LauncherLine().Match(stdout);
        if (!match.Success)
        {
            return "the Launcher did not print its 'stress-3d: ran N Frames' line";
        }

        var ran = int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture);
        var ranLevel = int.Parse(match.Groups[2].Value, CultureInfo.InvariantCulture);
        var tick = int.Parse(match.Groups[3].Value, CultureInfo.InvariantCulture);
        var entities = int.Parse(match.Groups[4].Value, CultureInfo.InvariantCulture);
        if (ran != frames)
        {
            return $"the Launcher ran {ran} Frames, expected {frames}";
        }

        if (ranLevel != level)
        {
            return $"the Launcher ended on level {ranLevel}, expected {level}";
        }

        if (tick < MinimumTick)
        {
            return $"the Game's tick reached only {tick}: the rules did not run (expected at least {MinimumTick})";
        }

        return entities <= 0 ? "the Game held no Entities" : null;
    }

    /// <summary>The file name of an archive: <c>Stress3D-1.2.3-win-x64.zip</c>; Linux builds are tarballs, which keep the executable bit.</summary>
    public static string ArchiveName(string version, string target) =>
        $"Stress3D-{version}-{target}" + (target.StartsWith("linux", StringComparison.Ordinal) ? ".tar.gz" : ".zip");

    public static DemoLaneSpec Spec { get; } = new(
        Heading: "== 3D stress demo: the sample game, published and run as a player gets it",
        Title: "3D stress demo",
        Name: "Stress3D",
        WorkName: "stress-3d",
        BrowserProject: BrowserProject,
        DesktopProject: DesktopProject,
        ExecutableName: ExecutableName,
        LauncherArguments: LauncherArguments(),
        CheckLauncherOutput: stdout => CheckLauncherOutput(stdout, LauncherFrames, LauncherLevel),
        ArchiveName: ArchiveName,
        PublishCode: 440,
        LauncherCode: 441,
        BrowserPublishCode: 442,
        BrowserRunCode: 443,
        UnavailableCode: 444);

    public static int Run(string repo, ReleaseOptions options, TextWriter output, Func<string, string?> environment) =>
        DemoLane.Run(Spec, repo, options, output, environment);
}
