using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;

namespace DotNetGE.Build.Tests;

/// <summary>
/// A throwaway project outside the repo that imports the repo's <c>src/</c> build rules, so a test can build code
/// exactly as an engine package would be built and read the compiler's diagnostics.
/// </summary>
internal sealed class FixtureBuild : IDisposable
{
    private readonly FakeRepo _dir = new();

    public FixtureBuild(string extraProperties = "")
    {
        var repo = RepoPaths.Root.Replace('\\', '/');
        _dir.Write("Directory.Build.props", $"<Project><Import Project=\"{repo}/src/Directory.Build.props\" /></Project>");
        _dir.Write("Directory.Packages.props", $"<Project><Import Project=\"{repo}/Directory.Packages.props\" /></Project>");
        _dir.Write("Fixture.csproj", $"""
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <OutputType>Library</OutputType>
                <DotNetGEApiSurface>false</DotNetGEApiSurface>
                {extraProperties}
              </PropertyGroup>
            </Project>
            """);
    }

    public void AddSource(string fileName, string source) => _dir.Write(fileName, source);

    public BuildResult Build()
    {
        var psi = new ProcessStartInfo("dotnet")
        {
            WorkingDirectory = _dir.Root,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        foreach (var arg in new[] { "build", "Fixture.csproj", "-nologo", "-v:minimal", "-nodeReuse:false", "-p:UseSharedCompilation=false", "--disable-build-servers" })
        {
            psi.ArgumentList.Add(arg);
        }

        psi.Environment["DOTNET_CLI_UI_LANGUAGE"] = "en";
        psi.Environment["DOTNET_NOLOGO"] = "1";
        using var process = Process.Start(psi)!;
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        process.WaitForExit();
        var lines = new List<string>();
        lines.AddRange(stdout.Result.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
        lines.AddRange(stderr.Result.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
        return new BuildResult(process.ExitCode, lines);
    }

    public void Dispose() => _dir.Dispose();
}

internal sealed record BuildResult(int ExitCode, IReadOnlyList<string> Lines)
{
    /// <summary>The error lines that name <paramref name="fileName"/>, e.g. "Activator.cs(3,5): error RS0030: ...".</summary>
    public IEnumerable<string> ErrorsIn(string fileName)
    {
        foreach (var line in Lines)
        {
            if (line.Contains(fileName + "(", StringComparison.Ordinal) && line.Contains(" error ", StringComparison.Ordinal))
            {
                yield return line;
            }
        }
    }

    public override string ToString() => $"exit {ExitCode}{Environment.NewLine}" + string.Join(Environment.NewLine, Lines);
}
