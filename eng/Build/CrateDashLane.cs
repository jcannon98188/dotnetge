using System;
using System.Collections.Generic;
using System.Formats.Tar;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace DotNetGE.Build;

/// <summary>
/// The sample game lane (ADR 0029): Crate Dash, the sample Game under <c>samples/CrateDash</c>, built the way a player gets it. For the host's OS it publishes the desktop
/// Launcher and the dedicated Server with NativeAOT, runs the Launcher on SDL's dummy video driver for a fixed number of Frames and the Server's self-test over UDP and over
/// WebSocket, and checks what they print. Then it publishes the browser Launcher with Mono AOT, runs it in headless Chromium in both Game placements and applies the browser
/// budget of <c>eng/browser-budget.json</c>. Every published build is archived under <c>artifacts/crate-dash/archives</c> for the release candidate (ADR 0030).
/// A missing prerequisite (the wasm-tools workload, a Chromium, an SDL3 library) is a loud skip on a developer machine and a failure in CI, as in the browser lane (ADR 0020).
/// </summary>
public static partial class CrateDashLane
{
    public const string SampleDirectory = "samples/CrateDash";

    /// <summary>The Frames the desktop Launcher runs before it exits by itself.</summary>
    public const int LauncherFrames = 120;

    /// <summary>The Hero's round clock the Launcher must have reached after <see cref="LauncherFrames"/> Frames: the rules and the physics ran, not just the loop.</summary>
    public const int MinimumRoundTick = 30;

    public static string BrowserProject => SampleDirectory + "/CrateDash.Launcher.Browser";

    [GeneratedRegex(@"^crate-dash: ran (\d+) Frames, round tick (\d+), (\d+) Entities\s*$", RegexOptions.Multiline | RegexOptions.CultureInvariant)]
    private static partial Regex LauncherLine();

    /// <summary>The runtime identifier a NativeAOT publish for this host uses, or null when no desktop Launcher is built for it.</summary>
    public static string? HostRid(bool windows, bool linux, Architecture architecture) => (windows, linux, architecture) switch
    {
        (true, _, Architecture.X64) => "win-x64",
        (_, true, Architecture.X64) => "linux-x64",
        (_, true, Architecture.Arm64) => "linux-arm64",
        _ => null,
    };

    /// <summary>The runtime identifier of the machine running the lane.</summary>
    public static string? CurrentRid() => HostRid(OperatingSystem.IsWindows(), OperatingSystem.IsLinux(), RuntimeInformation.OSArchitecture);

    /// <summary>The desktop Launcher project of a runtime identifier, relative to the repo root.</summary>
    public static string DesktopProject(string rid) =>
        SampleDirectory + (rid.StartsWith("win", StringComparison.Ordinal) ? "/CrateDash.Launcher.Windows" : "/CrateDash.Launcher.Linux");

    /// <summary>The Server project, relative to the repo root.</summary>
    public static string ServerProject => SampleDirectory + "/CrateDash.Server";

    /// <summary>The SDL3 library the desktop Launcher needs next to it, by runtime identifier; the build copies it only where it has one (eng/Sdl3Native.targets).</summary>
    public static string? SdlLibrary(string rid) => rid switch
    {
        "win-x64" => "SDL3.dll",
        "linux-x64" => "libSDL3.so.0",
        _ => null,
    };

    /// <summary>The arguments of the NativeAOT publish of one project.</summary>
    public static string[] PublishArguments(string project, string rid, string outDirectory) =>
        ["publish", project, "-c", "Release", "-r", rid, "-p:PublishNativeAot=true", "-o", outDirectory, "-nologo"];

    /// <summary>What is wrong with what the desktop Launcher printed, or null when it ran the requested Frames and the rules advanced.</summary>
    public static string? CheckLauncherOutput(string stdout, int frames)
    {
        var match = LauncherLine().Match(stdout);
        if (!match.Success)
        {
            return "the Launcher did not print its 'crate-dash: ran N Frames' line";
        }

        var ran = int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture);
        var tick = int.Parse(match.Groups[2].Value, CultureInfo.InvariantCulture);
        var entities = int.Parse(match.Groups[3].Value, CultureInfo.InvariantCulture);
        if (ran != frames)
        {
            return $"the Launcher ran {ran} Frames, expected {frames}";
        }

        if (tick < MinimumRoundTick)
        {
            return $"the round clock reached only {tick}: the rules did not run (expected at least {MinimumRoundTick})";
        }

        return entities <= 0 ? "the Game held no Entities" : null;
    }

    /// <summary>What is wrong with what the Server's self-test printed over a transport, or null when it passed.</summary>
    public static string? CheckServerOutput(string stdout, string transport) =>
        stdout.Contains("crate-dash-server: self-test ok over " + transport, StringComparison.Ordinal)
            ? null
            : $"the Server self-test did not report success over {transport}";

    /// <summary>The file name of an archive: <c>CrateDash-1.2.3-win-x64.zip</c>; Linux builds are tarballs, which keep the executable bit.</summary>
    public static string ArchiveName(string version, string target) =>
        $"CrateDash-{version}-{target}" + (target.StartsWith("linux", StringComparison.Ordinal) ? ".tar.gz" : ".zip");

    /// <summary>The version the archives are named with: the explicit version, then the tag's, then the Engine Version, as the release lane resolves it.</summary>
    public static string ResolveVersion(ReleaseOptions options, string engineVersion, Func<string, string?> environment)
    {
        var tag = options.Tag ?? (environment("GITHUB_REF_TYPE") == "tag" ? environment("GITHUB_REF_NAME") : null);
        return options.Version ?? (tag is { Length: > 1 } && tag[0] == 'v' ? tag[1..] : engineVersion);
    }

    /// <summary>A port nothing listens on now (the Server's self-test needs a real socket, and some ports are reserved on a Windows machine).</summary>
    public static int FreePort(bool udp)
    {
        if (udp)
        {
            using var socket = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
            return ((IPEndPoint)socket.Client.LocalEndPoint!).Port;
        }

        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        try
        {
            return ((IPEndPoint)listener.LocalEndpoint).Port;
        }
        finally
        {
            listener.Stop();
        }
    }

    public static int Run(string repo, ReleaseOptions options, TextWriter output, Func<string, string?> environment)
    {
        var engineVersion = GitChangeSet.ReadEngineVersion(repo);
        if (engineVersion is null)
        {
            output.WriteLine("error DNGE0405: Directory.Build.props does not define <EngineVersion>.");
            return 1;
        }

        var version = ResolveVersion(options, engineVersion, environment);
        var work = Path.Combine(repo, "artifacts", "crate-dash");
        var archives = Path.GetFullPath(options.Out ?? Path.Combine(work, "archives"));
        if (Directory.Exists(work))
        {
            Directory.Delete(work, recursive: true);
        }

        Directory.CreateDirectory(archives);
        var inCi = BrowserLane.InCi(environment);
        var failures = new List<string>();

        output.WriteLine("== Crate Dash: the sample game, published and run as a player gets it");
        var rid = CurrentRid();
        if (rid is null)
        {
            output.WriteLine("   No desktop Launcher is built for this host (win-x64, linux-x64 and linux-arm64 are); the desktop and Server builds are skipped.");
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
            ? $"Crate Dash lane passed: archives in {archives}."
            : $"Crate Dash lane failed: {failures.Count} problem(s).");
        return failures.Count == 0 ? 0 : 1;
    }

    private static void Desktop(string repo, string rid, string work, string archives, string version, TextWriter output, List<string> failures)
    {
        var launcherDirectory = Path.Combine(work, rid, "launcher");
        var serverDirectory = Path.Combine(work, rid, "server");

        output.WriteLine($"-- {rid}: NativeAOT publish of the desktop Launcher and the Server");
        if (Proc.Dotnet(repo, output, PublishArguments(DesktopProject(rid), rid, launcherDirectory)) != 0)
        {
            failures.Add($"error DNGE0430: The NativeAOT publish of the {rid} desktop Launcher failed.");
            return;
        }

        if (Proc.Dotnet(repo, output, PublishArguments(ServerProject, rid, serverDirectory)) != 0)
        {
            failures.Add($"error DNGE0430: The NativeAOT publish of the {rid} Server failed.");
            return;
        }

        var executable = Path.Combine(launcherDirectory, "CrateDash.Launcher." + (rid.StartsWith("win", StringComparison.Ordinal) ? "Windows.exe" : "Linux"));
        var server = Path.Combine(serverDirectory, "CrateDash.Server" + (rid.StartsWith("win", StringComparison.Ordinal) ? ".exe" : string.Empty));

        // The build copies an SDL3 library next to the Launcher only where one exists for the host (win-x64, and linux-x64 where it is built from source).
        var sdl = SdlLibrary(rid);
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
                failures.Add($"error DNGE0431: The desktop Launcher exited with code {exit}.");
            }
            else if (CheckLauncherOutput(stdout, LauncherFrames) is { } problem)
            {
                failures.Add("error DNGE0431: " + problem + ".");
            }
        }

        foreach (var (name, scheme, suffix, udp) in new[] { ("Udp", "udp", string.Empty, true), ("WebSocket", "ws", "/", false) })
        {
            var port = FreePort(udp).ToString(CultureInfo.InvariantCulture);
            var transport = udp ? "udp" : "websocket";
            var (exit, stdout) = Proc.Capture(repo, server, ["--self-test", "--transport", transport, "--address", $"{scheme}://127.0.0.1:{port}{suffix}"], output);
            output.Write(stdout);
            if (exit != 0)
            {
                failures.Add($"error DNGE0432: The Server self-test over {name} exited with code {exit}.");
            }
            else if (CheckServerOutput(stdout, name) is { } problem)
            {
                failures.Add("error DNGE0432: " + problem + ".");
            }
        }

        Archive(launcherDirectory, Path.Combine(archives, ArchiveName(version, rid)), serverDirectory, output);
    }

    private static void Browser(string repo, string work, string archives, string version, bool inCi, TextWriter output, List<string> failures)
    {
        BrowserBudget budget;
        int expectedCases;
        try
        {
            // The Crate Dash browser Launcher carries the same Renderers, shaders, Content Build and audio engine as the Canvas Launcher, so it takes the Canvas bundle ceiling.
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

            failures.Add("error DNGE0433: The Mono AOT publish of the browser Launcher failed.");
            return;
        }

        var wwwroot = Path.Combine(publish, "wwwroot");
        var bundle = BrowserBudget.BundleSize(wwwroot);
        output.WriteLine($"   published bundle: {bundle} bytes (budget {budget.MaxBundleBytes})");
        foreach (var placement in new[] { "worker", "same-thread" })
        {
            var (exit, stdout) = Proc.Capture(repo, "node", [Path.Combine(repo, BrowserProject.Replace('/', Path.DirectorySeparatorChar), "main.mjs"), wwwroot, "--placement", placement], output);
            File.WriteAllText(Path.Combine(work, $"CrateDash.Launcher.Browser.{placement}.ndjson"), stdout);
            if (exit == 2)
            {
                Unavailable(inCi, "no Chromium: run `build oracles fetch` for the pinned chrome-headless-shell, or set DOTNETGE_CHROME", output, failures);
                return;
            }

            var run = BrowserRun.Parse(stdout, expectedCases);
            failures.AddRange(BrowserLane.PlacementFailures($"{placement} placement", run, budget, placement == "worker" ? bundle : null));
            if (exit != 0)
            {
                failures.Add($"error DNGE0434: The browser run in the {placement} placement exited with code {exit}.");
            }

            output.WriteLine($"   {placement} placement: linear memory {run.LinearMemoryBytes} bytes (budget {budget.MaxLinearMemoryBytes})");
        }

        Archive(wwwroot, Path.Combine(archives, ArchiveName(version, "browser")), null, output);
    }

    private static void Unavailable(bool inCi, string what, TextWriter output, List<string> failures)
    {
        if (BrowserLane.Unavailable(inCi, what, output) != 0)
        {
            failures.Add("error DNGE0435: The browser half of the Crate Dash lane could not run (see above).");
        }
    }

    /// <summary>Archives a published directory (and, beside it, a second one under <c>server/</c>) without its debug symbols.</summary>
    internal static void Archive(string directory, string archive, string? serverDirectory, TextWriter output)
    {
        var staging = archive + ".staging";
        if (Directory.Exists(staging))
        {
            Directory.Delete(staging, recursive: true);
        }

        Copy(directory, serverDirectory is null ? staging : Path.Combine(staging, "launcher"));
        if (serverDirectory is not null)
        {
            Copy(serverDirectory, Path.Combine(staging, "server"));
        }

        if (archive.EndsWith(".tar.gz", StringComparison.Ordinal))
        {
            using var file = File.Create(archive);
            using var gzip = new GZipStream(file, CompressionLevel.Optimal);
            TarFile.CreateFromDirectory(staging, gzip, includeBaseDirectory: false);
        }
        else
        {
            ZipFile.CreateFromDirectory(staging, archive, CompressionLevel.Optimal, includeBaseDirectory: false);
        }

        Directory.Delete(staging, recursive: true);
        output.WriteLine($"   archive: {archive} ({new FileInfo(archive).Length} bytes)");
    }

    private static void Copy(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (var file in Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories))
        {
            if (file.EndsWith(".pdb", StringComparison.OrdinalIgnoreCase) || file.EndsWith(".dbg", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var target = Path.Combine(to, Path.GetRelativePath(from, file));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target, overwrite: true);
        }
    }
}
