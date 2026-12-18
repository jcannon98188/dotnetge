using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace DotNetGE.Build;

/// <summary>
/// The one repo build script (ADR 0029). Every CI lane is a thin workflow wrapper over one lane of this program
/// (ADR 0027), so any lane reproduces locally with the same command: <c>./build.sh ci</c> or <c>build.cmd ci</c>.
/// </summary>
public static class BuildProgram
{
    /// <summary>One lane of the build program: its name and the lines of its description in <c>build --help</c>. This list is the one source of the lane names the program accepts, its usage text and (checked by a test) the README.</summary>
    public sealed record LaneInfo(string Name, IReadOnlyList<string> Description);

    public static readonly IReadOnlyList<LaneInfo> Lanes =
    [
        new("check", [
            "Repo checks only: dependency allow-list, cycles, READMEs, no iOS or Android (DNGE0001-DNGE0007).",
        ]),
        new("build", [
            "check, then restore and build DotNetGE.slnx with analyzers and warnings as errors. This is the default.",
        ]),
        new("test", [
            "build, then run every test project.",
        ]),
        new("cases", [
            "build, then run every Case suite in eng/case-counts.json on CoreCLR, as a NativeAOT executable and on",
            "Mono WASM under Node (--hosts picks a subset), checking the expected Case count, and write NDJSON, TRX",
            "and JUnit reports to artifacts/cases.",
        ]),
        new("fragments", [
            "The Change Fragment gate (ADR 0030): fails when the public-API files differ from the merge base with --base and",
            "no matching Change Fragment was added. Every lane that runs the repo checks also runs it when --base or",
            "DOTNETGE_BASE_REF is given.",
        ]),
        new("release", [
            "Pack every package at one lockstep Engine Version in Release, verify the packages, generate release notes from",
            "the Change Fragments and push. Without --publish it is a dry run into artifacts/release/feed. Options:",
            "--version X.Y.Z, --tag vX.Y.Z, --source <feed>, --out <dir>, --publish (tag builds in GitHub Actions only).",
        ]),
        new("release-gates", [
            "Fail unless every workflow in eng/release-gates.json has a successful run on --sha, read from the",
            "GitHub runs JSON in --runs <file>.",
        ]),
        new("sample", [
            "Build samples/PlatformLayer.Stub (an out-of-tree Platform Layer) from the packed packages in the release feed only, then",
            "run the Platform Layer Conformance Suite on it and the check that the suite fails each of its deliberate defects.",
            "Needs the feed a release dry run fills (--version, --source and --out as for release).",
        ]),
        new("crate-dash", [
            "The sample game (samples/CrateDash, ADR 0029): NativeAOT-publish its desktop Launcher and dedicated Server for this OS and run them (the Launcher",
            "for a fixed number of Frames on SDL's dummy driver, the Server's self-test over UDP and WebSocket), Mono-AOT-publish its browser Launcher and run it in headless",
            "Chromium in both placements within eng/browser-budget.json, and archive every build under artifacts/crate-dash/archives (--out picks another directory)",
            "for the release candidate. A missing wasm-tools workload or Chromium is a loud skip on a developer machine and a failure in CI.",
        ]),
        new("stress-3d", [
            "The 3D stress demo (samples/Stress3D, ADR 0044): NativeAOT-publish its desktop Launcher for this OS and run it for a fixed number of Frames on SDL's dummy driver",
            "on a level with a crowd of skinned characters, Mono-AOT-publish its browser Launcher and run it in headless Chromium in both placements within",
            "eng/browser-budget.json, and archive every build under artifacts/stress-3d/archives (--out picks another directory) for the release candidate.",
            "A missing wasm-tools workload or Chromium is a loud skip on a developer machine and a failure in CI. It times nothing: the Launcher's --bench does, on a GPU.",
        ]),
        new("stress-2d", [
            "The 2D stress demo (samples/Stress2D, ADR 0045): NativeAOT-publish its desktop Launcher for this OS and run it for a fixed number of Frames on SDL's dummy driver,",
            "Mono-AOT-publish its browser Launcher and run it in headless Chromium in both placements within eng/browser-budget.json, and archive every build under",
            "artifacts/stress-2d/archives (--out picks another directory) for the release candidate. A missing wasm-tools workload or Chromium is a loud skip on a developer machine and a failure in CI.",
        ]),
        new("browser", [
            "Publish the browser Launcher (tests/DotNetGE.Launcher.Browser.Smoke) with Mono AOT, run it in headless Chromium in both Game",
            "placements and check the bundle size and the linear-memory high-water mark against eng/browser-budget.json, then check that",
            "an over-budget build fails. Then publish the Canvas Launcher (tests/DotNetGE.Launcher.Browser.Canvas) the same way and check that its",
            "canvas frame matches the golden, that resize and pixel-ratio changes are followed, that its tone is heard and that surface loss and",
            "restore are recovered. Needs the wasm-tools workload and the pinned chrome-headless-shell (build oracles fetch): a loud",
            "skip on a developer machine, a failure in CI.",
        ]),
        new("hardware", [
            "The Hardware Lane (ADR 0027), for the self-hosted GPU runner: fetch the Oracles, build, then run the suites eng/case-counts.json marks",
            "\"hardware\" (the Vulkan Backend's result tests, the image tests, the Shader Compiler suite with its D3D12 differential) on a real GPU.",
            "Fails when a host used a software adapter or none. Reports and summary.json (naming the commit) go to artifacts/hardware.",
        ]),
        new("nightly", [
            "Fresh random seeds (DOTNETGE_SEED_SALT, printed) on every Case suite on CoreCLR, then the Oracle drift check; fails on a failing",
            "Case or a drifted Recorded Oracle Output. Never a merge gate.",
        ]),
        new("benchmarks", [
            "The wall-clock benchmarks (tests/DotNetGE.Benchmarks) in Release; with --history <dir> compares each scene with the median of",
            "the stored history in <dir>/history.ndjson, appends the run, and fails on a regression over eng/benchmarks.json's percentage.",
        ]),
        new("frame-bench", [
            "The frame-time harness (tests/DotNetGE.FrameBench) in Release on the real GPU: ECS, Physics 2D, sprites, particles and meshes at three counts, with median, p95,",
            "p99, max, allocation and collections, the hardware identity and the repeat-run spread, in artifacts/frame-bench. Fails when a warm frame allocates over its budget in",
            "eng/frame-bench.json; alerts on a median over the stored baseline (eng/frame-baseline.json) or over the last run in --history <dir>. --record renews the baseline.",
        ]),
        new("ci", [
            "The Merge Gate lane: the tolerance gate (oracles check-tolerances against the base), fetch the pinned Oracles, test, then cases, then the browser lane, then the sample game (crate-dash), then the 3D stress demo (stress-3d), then the 2D stress demo (stress-2d), then a dry-run release, then the platform-layer sample.",
        ]),
    ];

    /// <summary>True when <paramref name="lane"/> is one of <see cref="Lanes"/>.</summary>
    public static bool IsLane(string lane) => Lanes.Any(l => l.Name == lane);

    /// <summary>The text of <c>build --help</c>, with the lanes written out from <see cref="Lanes"/>.</summary>
    public static string Usage { get; } = string.Join(
        "\n",
        [
            "Usage: build [lane] [--repo <path>] [--configuration Debug|Release] [--hosts coreclr,aot,wasm] [--case <name>] [--seed <n>] [--base <git ref>]",
            "       build convert-cases <ndjson> [--trx <file>] [--junit <file>] [--name <text>]",
            string.Empty,
            "Lanes:",
            .. Lanes.SelectMany(l => l.Description.Select((line, n) => n == 0 ? "  " + l.Name.PadRight(14) + line : new string(' ', 16) + line)),
            string.Empty,
            "--case runs one Case (in whichever suite lists it) and --seed forces the seed of a random Case: this is the one-line rerun a failed random Case prints.",
            string.Empty,
            "convert-cases turns the NDJSON of a Case run into TRX and/or JUnit XML.",
            "oracles fetch downloads the pinned native Oracles into eng/oracles/.cache; see 'build oracles' for the other Oracle commands.",
        ]);

    public static int Run(string[] args, TextWriter output)
    {
        if (args.Length > 0 && args[0] == "convert-cases")
        {
            return CaseReports.Convert(args[1..], output);
        }

        if (args.Length > 0 && args[0] == "oracles")
        {
            return OraclesCommand.Run(args[1..], output);
        }

        var lane = "build";
        string? repo = null;
        var configuration = "Debug";
        string? caseName = null;
        ulong? seed = null;
        IReadOnlyCollection<string> hosts = CasesLane.AllHosts;
        var baseRef = Environment.GetEnvironmentVariable("DOTNETGE_BASE_REF");
        var release = new ReleaseOptions();
        string? runsFile = null;
        string? sha = null;
        string? historyDirectory = null;
        var recordBaseline = false;
        for (var i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--repo" when i + 1 < args.Length:
                    repo = args[++i];
                    break;
                case "--base" when i + 1 < args.Length:
                    baseRef = args[++i];
                    break;
                case "--version" when i + 1 < args.Length:
                    release = release with { Version = args[++i] };
                    break;
                case "--tag" when i + 1 < args.Length:
                    release = release with { Tag = args[++i] };
                    break;
                case "--source" when i + 1 < args.Length:
                    release = release with { Source = args[++i] };
                    break;
                case "--out" when i + 1 < args.Length:
                    release = release with { Out = args[++i] };
                    break;
                case "--publish":
                    release = release with { Publish = true };
                    break;
                case "--runs" when i + 1 < args.Length:
                    runsFile = args[++i];
                    break;
                case "--sha" when i + 1 < args.Length:
                    sha = args[++i];
                    break;
                case "--history" when i + 1 < args.Length:
                    historyDirectory = args[++i];
                    break;
                case "--record":
                    recordBaseline = true;
                    break;
                case "--configuration" when i + 1 < args.Length:
                    configuration = args[++i];
                    break;
                case "--hosts" when i + 1 < args.Length:
                    hosts = args[++i].Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                    if (hosts.Any(h => !CasesLane.AllHosts.Contains(h)))
                    {
                        output.WriteLine("Unknown host in --hosts: " + args[i]);
                        return 2;
                    }

                    break;
                case "--case" when i + 1 < args.Length:
                    caseName = args[++i];
                    break;
                case "--seed" when i + 1 < args.Length:
                    if (!ulong.TryParse(args[++i], System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var parsedSeed))
                    {
                        output.WriteLine("--seed needs a whole number: " + args[i]);
                        return 2;
                    }

                    seed = parsedSeed;
                    break;
                case "-h" or "--help":
                    output.WriteLine(Usage);
                    return 0;
                case var a when !a.StartsWith('-') && i == 0:
                    lane = a;
                    break;
                default:
                    output.WriteLine("Unknown argument: " + args[i]);
                    output.WriteLine(Usage);
                    return 2;
            }
        }

        if (!IsLane(lane))
        {
            output.WriteLine("Unknown lane: " + lane);
            output.WriteLine(Usage);
            return 2;
        }

        repo = Path.GetFullPath(repo ?? FindRepoRoot());

        if (lane == "fragments" && string.IsNullOrWhiteSpace(baseRef))
        {
            output.WriteLine("The fragments lane needs --base <git ref> (or DOTNETGE_BASE_REF).");
            return 2;
        }

        if (lane == "fragments")
        {
            return Fragments(repo, baseRef!, output);
        }

        if (lane == "release-gates")
        {
            if (runsFile is null || sha is null)
            {
                output.WriteLine("The release-gates lane needs --runs <workflow runs json> and --sha <commit>.");
                return 2;
            }

            return ReleaseLane.CheckGates(repo, runsFile, sha, output);
        }

        if (lane == "release")
        {
            return ReleaseLane.Run(repo, release, Environment.GetEnvironmentVariable, output);
        }

        if (lane == "sample")
        {
            return SampleLane.Run(repo, release, output);
        }

        if (lane == "crate-dash")
        {
            return CrateDashLane.Run(repo, release, output, Environment.GetEnvironmentVariable);
        }

        if (lane == "stress-3d")
        {
            return Stress3DLane.Run(repo, release, output, Environment.GetEnvironmentVariable);
        }

        if (lane == "stress-2d")
        {
            return Stress2DLane.Run(repo, release, output, Environment.GetEnvironmentVariable);
        }

        if (lane == "browser")
        {
            return BrowserLane.Run(repo, output, Environment.GetEnvironmentVariable);
        }

        if (lane == "benchmarks")
        {
            return BenchmarksLane.Run(repo, historyDirectory, output, Environment.GetEnvironmentVariable) == 0 ? 0 : 1;
        }

        if (lane == "frame-bench")
        {
            return FrameBenchLane.Run(repo, historyDirectory, recordBaseline, output, Environment.GetEnvironmentVariable) == 0 ? 0 : 1;
        }

        var failures = Check(repo, output);
        if (!string.IsNullOrWhiteSpace(baseRef))
        {
            var fragmentExit = Fragments(repo, baseRef, output);
            if (fragmentExit != 0)
            {
                return fragmentExit;
            }
        }

        if (failures != 0 || lane == "check")
        {
            return failures != 0 ? 1 : 0;
        }

        // The Merge Gate compares the tolerance files with the base before it builds anything: a loosened tolerance without a recorded reason must fail fast (ADR 0020).
        if (lane == "ci" && ToleranceRules.Gate(repo, baseRef, BrowserLane.InCi(Environment.GetEnvironmentVariable), output) != 0)
        {
            return 1;
        }

        // The Merge Gate fetches the Oracles before it builds: suites that embed a fetched corpus (the shaping fonts) read it at build time.
        if ((lane is "ci" or "hardware" or "nightly") && OracleFetcher.Fetch(repo, OracleFetcher.CurrentPlatform(), null, new HttpOracleDownloader(), output) != 0)
        {
            return 1;
        }

        // The fetch above succeeded, so a test that finds a pinned Oracle missing is a failure here, not an inconclusive pass (the tests read this like DOTNETGE_REQUIRE_VULKAN).
        if (lane == "ci")
        {
            Environment.SetEnvironmentVariable("DOTNETGE_REQUIRE_ORACLES", "1");
        }

        if (Proc.Dotnet(repo, output, "build", "DotNetGE.slnx", "--configuration", configuration, "-nologo") != 0)
        {
            return 1;
        }

        if (lane == "build")
        {
            return 0;
        }

        if (lane == "hardware")
        {
            return HardwareLane.Run(repo, configuration, output, Environment.GetEnvironmentVariable) == 0 ? 0 : 1;
        }

        if (lane == "nightly")
        {
            return NightlyLane.Run(repo, configuration, output, Environment.GetEnvironmentVariable) == 0 ? 0 : 1;
        }

        if (lane != "cases" && Proc.Dotnet(repo, output, "test", "--solution", "DotNetGE.slnx", "--configuration", configuration, "--no-build") != 0)
        {
            return 1;
        }

        if (lane == "test")
        {
            return 0;
        }

        if (CasesLane.Run(repo, configuration, hosts, output, caseName, seed) != 0)
        {
            return 1;
        }

        // The Merge Gate packs everything at the one lockstep version on every run, so a release never finds a packaging problem first.
        if (lane != "ci")
        {
            return 0;
        }

        if (BrowserLane.Run(repo, output, Environment.GetEnvironmentVariable) != 0)
        {
            return 1;
        }

        if (CrateDashLane.Run(repo, release, output, Environment.GetEnvironmentVariable) != 0)
        {
            return 1;
        }

        if (Stress3DLane.Run(repo, release, output, Environment.GetEnvironmentVariable) != 0)
        {
            return 1;
        }

        if (Stress2DLane.Run(repo, release, output, Environment.GetEnvironmentVariable) != 0)
        {
            return 1;
        }

        var releaseExit = ReleaseLane.Run(repo, release, Environment.GetEnvironmentVariable, output);

        // The sample builds an out-of-tree layer from the packages the release dry run just wrote, so it follows it (and never runs on a real publish).
        return releaseExit != 0 || release.Publish ? releaseExit : SampleLane.Run(repo, release, output);
    }

    private static int Check(string repo, TextWriter output)
    {
        var diagnostics = RepoChecks.Run(repo);
        foreach (var d in diagnostics)
        {
            output.WriteLine(d);
        }

        output.WriteLine(diagnostics.Count == 0 ? "Repo checks passed." : $"Repo checks failed: {diagnostics.Count} diagnostic(s).");
        return diagnostics.Count;
    }

    private static int Fragments(string repo, string baseRef, TextWriter output)
    {
        var mergeBase = GitChangeSet.MergeBase(repo, baseRef);
        if (mergeBase is null)
        {
            output.WriteLine($"Cannot find a merge base with git ref '{baseRef}' (unknown ref, or a shallow clone: fetch it, or use fetch-depth: 0).");
            return 2;
        }

        var version = GitChangeSet.ReadEngineVersion(repo);
        if (version is null)
        {
            output.WriteLine("error DNGE0202: Directory.Build.props does not define <EngineVersion>.");
            return 1;
        }

        var diagnostics = FragmentGate.Check(GitChangeSet.Load(repo, mergeBase, version));
        foreach (var d in diagnostics)
        {
            output.WriteLine(d);
        }

        output.WriteLine(diagnostics.Count == 0 ? "Change Fragment gate passed." : $"Change Fragment gate failed: {diagnostics.Count} diagnostic(s).");
        return diagnostics.Count == 0 ? 0 : 1;
    }

    internal static string FindRepoRoot()
    {
        for (var dir = new DirectoryInfo(Directory.GetCurrentDirectory()); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "DotNetGE.slnx")))
            {
                return dir.FullName;
            }
        }

        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "DotNetGE.slnx")))
            {
                return dir.FullName;
            }
        }

        throw new InvalidOperationException("DotNetGE.slnx not found; run from inside the repo or pass --repo.");
    }
}
