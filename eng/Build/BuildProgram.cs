using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;

namespace DotNetGE.Build;

/// <summary>
/// The one repo build script (ADR 0029). Every CI lane is a thin workflow wrapper over one lane of this program
/// (ADR 0027), so any lane reproduces locally with the same command: <c>./build.sh ci</c> or <c>build.cmd ci</c>.
/// </summary>
public static class BuildProgram
{
    private const string Usage = """
        Usage: build [lane] [--repo <path>] [--configuration Debug|Release] [--hosts coreclr,aot,wasm] [--case <name>] [--seed <n>]
               build convert-cases <ndjson> [--trx <file>] [--junit <file>] [--name <text>]

        Lanes:
          check   Repo checks only: dependency allow-list, cycles, READMEs, no iOS or Android (DNGE0001-DNGE0007).
          build   check, then restore and build DotNetGE.slnx with analyzers and warnings as errors. This is the default.
          test    build, then run every test project.
          cases   build, then run every Case suite in eng/case-counts.json on CoreCLR, as a NativeAOT executable and on
                  Mono WASM under Node (--hosts picks a subset), checking the expected Case count, and write NDJSON, TRX
                  and JUnit reports to artifacts/cases.
          ci      The Merge Gate lane: fetch the pinned Oracles, test, then cases.

        --case runs one Case (in whichever suite lists it) and --seed forces the seed of a random Case: this is the one-line rerun a failed random Case prints.

        convert-cases turns the NDJSON of a Case run into TRX and/or JUnit XML.
        oracles fetch downloads the pinned native Oracles into eng/oracles/.cache; see 'build oracles' for the other Oracle commands.
        """;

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
        for (var i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--repo" when i + 1 < args.Length:
                    repo = args[++i];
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

        if (lane is not ("check" or "build" or "test" or "cases" or "ci"))
        {
            output.WriteLine("Unknown lane: " + lane);
            output.WriteLine(Usage);
            return 2;
        }

        repo = Path.GetFullPath(repo ?? FindRepoRoot());

        var failures = Check(repo, output);
        if (failures != 0 || lane == "check")
        {
            return failures != 0 ? 1 : 0;
        }

        if (Dotnet(repo, output, "build", "DotNetGE.slnx", "--configuration", configuration, "-nologo") != 0)
        {
            return 1;
        }

        if (lane == "build")
        {
            return 0;
        }

        if (lane == "ci" && OracleFetcher.Fetch(repo, OracleFetcher.CurrentPlatform(), null, new HttpOracleDownloader(), output) != 0)
        {
            return 1;
        }

        if (lane != "cases" && Dotnet(repo, output, "test", "--solution", "DotNetGE.slnx", "--configuration", configuration, "--no-build") != 0)
        {
            return 1;
        }

        if (lane == "test")
        {
            return 0;
        }

        return CasesLane.Run(repo, configuration, hosts, output, caseName, seed) == 0 ? 0 : 1;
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

    private static int Dotnet(string workingDirectory, TextWriter output, params string[] arguments)
    {
        output.WriteLine("> dotnet " + string.Join(' ', arguments));
        output.Flush();
        var psi = new ProcessStartInfo("dotnet") { WorkingDirectory = workingDirectory, UseShellExecute = false };
        foreach (var a in arguments)
        {
            psi.ArgumentList.Add(a);
        }

        using var process = Process.Start(psi) ?? throw new InvalidOperationException("Could not start dotnet.");
        process.WaitForExit();
        return process.ExitCode;
    }
}
