using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace DotNetGE.Build;

/// <summary>What a release run was asked to do. See <see cref="ReleaseLane.Run"/>.</summary>
public sealed record ReleaseOptions
{
    /// <summary>The version to pack at. Defaults to the version of <see cref="Tag"/>, then to the repo's EngineVersion.</summary>
    public string? Version { get; init; }

    /// <summary>The git tag being released (<c>vX.Y.Z</c>); checked against the version.</summary>
    public string? Tag { get; init; }

    /// <summary>The NuGet feed to push to. Defaults to a local folder feed (a dry run) unless <see cref="Publish"/> is set.</summary>
    public string? Source { get; init; }

    /// <summary>Push to nuget.org. Allowed only from a tag build in GitHub Actions with a short-lived key (ADR 0030).</summary>
    public bool Publish { get; init; }

    /// <summary>Where packages, notes and the dry-run feed go. Defaults to <c>artifacts/release</c>.</summary>
    public string? Out { get; init; }
}

/// <summary>
/// The release pipeline (ADR 0030): pack every package at one lockstep Engine Version, verify the lot, generate the release
/// notes from Change Fragments and push. Without <c>--publish</c> everything but the push to nuget.org runs, into a local
/// folder feed, so the pipeline is exercised on every Merge Gate run and on any developer machine.
/// </summary>
public static class ReleaseLane
{
    public const string NuGetSource = "https://api.nuget.org/v3/index.json";

    /// <summary>The release version must be the Engine Version the repo aims at (a prerelease of it is fine) and match the tag.</summary>
    public static Diagnostic? CheckVersion(string version, string engineVersion, string? tag)
    {
        if (!EngineVersion.TryParse(version, out var v))
        {
            return new Diagnostic("DNGE0405", $"The release version '{version}' is not X.Y.Z or X.Y.Z-prerelease.");
        }

        if (!EngineVersion.TryParse(engineVersion, out var engine))
        {
            return new Diagnostic("DNGE0405", $"The EngineVersion '{engineVersion}' in Directory.Build.props is not X.Y.Z.");
        }

        if (v.Core != engine.Core)
        {
            return new Diagnostic("DNGE0405", $"The release version {version} does not match the EngineVersion {engineVersion} in Directory.Build.props. Raise EngineVersion in the change that prepares the release.");
        }

        return tag is not null && tag != "v" + version
            ? new Diagnostic("DNGE0405", $"The tag '{tag}' does not match the release version {version} (expected 'v{version}').")
            : null;
    }

    /// <summary>
    /// A real publish needs a tag build in GitHub Actions and a short-lived NuGet API key (the trusted-publishing exchange of
    /// <c>NuGet/login</c>), and never publishes a prerelease to nuget.org: nightlies go to their own feed.
    /// </summary>
    public static Diagnostic? CheckPublishAllowed(string version, Func<string, string?> getenv)
    {
        if (getenv("GITHUB_ACTIONS") != "true" || getenv("GITHUB_REF_TYPE") != "tag")
        {
            return new Diagnostic("DNGE0406", "Publishing to nuget.org is only possible from a tag build in GitHub Actions (GITHUB_ACTIONS=true, GITHUB_REF_TYPE=tag).");
        }

        if (string.IsNullOrEmpty(getenv("NUGET_API_KEY")))
        {
            return new Diagnostic("DNGE0406", "NUGET_API_KEY is not set. Publishing uses the short-lived key from NuGet trusted publishing (the NuGet/login action); there is no long-lived secret.");
        }

        return !EngineVersion.TryParse(version, out var v) || v.Prerelease is not null
            ? new Diagnostic("DNGE0406", $"{version} is a prerelease; stable releases go to nuget.org, prereleases to the nightly feed.")
            : null;
    }

    public static int Run(string repo, ReleaseOptions options, Func<string, string?> getenv, TextWriter output)
    {
        var engineVersion = GitChangeSet.ReadEngineVersion(repo);
        if (engineVersion is null)
        {
            output.WriteLine("error DNGE0405: Directory.Build.props does not define <EngineVersion>.");
            return 1;
        }

        var tag = options.Tag ?? (getenv("GITHUB_REF_TYPE") == "tag" ? getenv("GITHUB_REF_NAME") : null);
        var version = options.Version ?? (tag is { Length: > 1 } && tag[0] == 'v' ? tag[1..] : engineVersion);

        if (CheckVersion(version, engineVersion, tag) is { } versionProblem)
        {
            output.WriteLine(versionProblem);
            return 1;
        }

        if (options.Publish && CheckPublishAllowed(version, getenv) is { } publishProblem)
        {
            output.WriteLine(publishProblem);
            return 1;
        }

        var outDir = Path.GetFullPath(options.Out ?? Path.Combine(repo, "artifacts", "release"));
        var packages = Path.Combine(outDir, "packages");
        if (Directory.Exists(packages))
        {
            Directory.Delete(packages, recursive: true);
        }

        Directory.CreateDirectory(packages);

        var packArguments = new List<string> { "pack", "DotNetGE.slnx", "--configuration", "Release", "-p:Version=" + version, "--output", packages, "-nologo" };
        if (options.Publish)
        {
            // The native packs carry the pinned SDL3 libraries (ADR 0007). A dry run may pack without them; a publishing release never ships an empty pack.
            if (OracleFetcher.Fetch(repo, OracleFetcher.CurrentPlatform(), ["sdl3-win-x64", "sdl3-source"], new HttpOracleDownloader(), output) != 0)
            {
                return 1;
            }

            packArguments.Add("-p:DotNetGERequireNatives=true");
        }

        if (Dotnet(repo, output, packArguments.ToArray()) != 0)
        {
            return 1;
        }

        var diagnostics = PackageVerifier.Verify(packages, version, PackageVerifier.ExpectedPackages(repo));
        foreach (var d in diagnostics)
        {
            output.WriteLine(d);
        }

        if (diagnostics.Count != 0)
        {
            output.WriteLine($"Package verification failed: {diagnostics.Count} diagnostic(s).");
            return 1;
        }

        var count = Directory.EnumerateFiles(packages, "*.nupkg").Count();
        output.WriteLine($"Packed {count} package(s) at {version}, lockstep verified.");

        var fragments = ReadFragments(repo, output, out var malformed);
        if (malformed != 0)
        {
            return 1;
        }

        var notesPath = Path.Combine(outDir, "RELEASE_NOTES.md");
        File.WriteAllText(notesPath, ReleaseNotes.Generate(version, fragments));
        output.WriteLine($"Release notes ({fragments.Count} Change Fragment(s)): {notesPath}");

        var source = options.Source ?? (options.Publish ? NuGetSource : Path.Combine(outDir, "feed"));
        if (!options.Publish && !Uri.IsWellFormedUriString(source, UriKind.Absolute))
        {
            Directory.CreateDirectory(source);
        }

        output.WriteLine(options.Publish ? $"Publishing to {source}." : $"Dry run: pushing to {source} instead of nuget.org.");
        foreach (var pattern in new[] { "*.nupkg", "*.snupkg" })
        {
            // nuget.org takes a package's symbols from the same push; a folder feed needs both pushed explicitly.
            if (options.Publish && pattern == "*.snupkg")
            {
                continue;
            }

            var arguments = new List<string> { "nuget", "push", Path.Combine(packages, pattern), "--source", source };
            if (Uri.IsWellFormedUriString(source, UriKind.Absolute) && source.StartsWith("http", StringComparison.OrdinalIgnoreCase))
            {
                arguments.Add("--skip-duplicate");
            }

            if (options.Publish)
            {
                arguments.AddRange(["--api-key", getenv("NUGET_API_KEY")!]);
            }

            if (Dotnet(repo, output, arguments.ToArray()) != 0)
            {
                return 1;
            }
        }

        return 0;
    }

    /// <summary>The <c>release-gates</c> lane: every required workflow is green on the release commit (ADR 0027).</summary>
    public static int CheckGates(string repo, string runsFile, string sha, TextWriter output)
    {
        var requiredFile = Path.Combine(repo, ReleaseGates.RequiredWorkflowsPath);
        if (!File.Exists(requiredFile))
        {
            output.WriteLine($"error DNGE0407: {ReleaseGates.RequiredWorkflowsPath} is missing.");
            return 1;
        }

        var required = JsonSerializer.Deserialize<string[]>(File.ReadAllText(requiredFile)) ?? [];
        var diagnostics = ReleaseGates.Check(File.ReadAllText(runsFile), sha, required);
        foreach (var d in diagnostics)
        {
            output.WriteLine(d);
        }

        output.WriteLine(diagnostics.Count == 0 ? $"Release gates are green on {sha}." : $"Release gates failed: {diagnostics.Count} diagnostic(s).");
        return diagnostics.Count == 0 ? 0 : 1;
    }

    private static List<ChangeFragment> ReadFragments(string repo, TextWriter output, out int malformed)
    {
        malformed = 0;
        var fragments = new List<ChangeFragment>();
        var dir = Path.Combine(repo, "changes");
        if (!Directory.Exists(dir))
        {
            return fragments;
        }

        foreach (var file in Directory.EnumerateFiles(dir, "*.md").Where(f => !Path.GetFileName(f).Equals("README.md", StringComparison.OrdinalIgnoreCase)).Order(StringComparer.Ordinal))
        {
            var result = ChangeFragment.Parse("changes/" + Path.GetFileName(file), File.ReadAllText(file));
            if (result.Fragment is { } fragment)
            {
                fragments.Add(fragment);
            }
            else
            {
                malformed++;
                output.WriteLine(result.Diagnostic);
            }
        }

        return fragments;
    }

    private static int Dotnet(string workingDirectory, TextWriter output, params string[] arguments)
    {
        // Never echo the API key.
        var shown = arguments.Select((a, i) => i > 0 && arguments[i - 1] == "--api-key" ? "***" : a);
        output.WriteLine("> dotnet " + string.Join(' ', shown));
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
