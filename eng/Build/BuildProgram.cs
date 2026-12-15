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
        Usage: build [lane] [--repo <path>] [--configuration Debug|Release]

        Lanes:
          check   Repo checks only: dependency allow-list, cycles, READMEs, no iOS or Android (DNGE0001-DNGE0007).
          build   check, then restore and build DotNetGE.slnx with analyzers and warnings as errors. This is the default.
          test    build, then run every test project.
          ci      The Merge Gate lane: test.
        """;

    public static int Run(string[] args, TextWriter output)
    {
        var lane = "build";
        string? repo = null;
        var configuration = "Debug";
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

        if (lane is not ("check" or "build" or "test" or "ci"))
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

        return Dotnet(repo, output, "test", "--solution", "DotNetGE.slnx", "--configuration", configuration, "--no-build") == 0 ? 0 : 1;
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

    private static string FindRepoRoot()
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
