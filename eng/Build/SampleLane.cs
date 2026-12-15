using System;
using System.IO;

namespace DotNetGE.Build;

/// <summary>
/// The sample lane (ADR 0020): builds <c>samples/PlatformLayer.Stub</c>, an out-of-tree Platform Layer, from the packed packages only, then runs the
/// Platform Layer Conformance Suite against it and the defect check that proves the suite fails a deliberately broken layer. The sample is outside
/// <c>DotNetGE.slnx</c> and has its own build props, so the only way it finds the engine is the local feed that the (dry-run) release lane filled.
/// </summary>
public static class SampleLane
{
    /// <summary>The sample project, relative to the repo root.</summary>
    public const string Project = "samples/PlatformLayer.Stub";

    /// <summary>Runs the sample against the feed <paramref name="release"/> describes. Returns 0 when the suite passes and every defect is caught.</summary>
    public static int Run(string repo, ReleaseOptions release, TextWriter output)
    {
        var version = release.Version ?? GitChangeSet.ReadEngineVersion(repo);
        if (version is null)
        {
            output.WriteLine("error DNGE0405: Directory.Build.props does not define <EngineVersion>.");
            return 1;
        }

        var outDir = Path.GetFullPath(release.Out ?? Path.Combine(repo, "artifacts", "release"));
        var feed = Path.GetFullPath(release.Source ?? Path.Combine(outDir, "feed"));
        if (!Directory.Exists(feed))
        {
            output.WriteLine($"error DNGE0408: The package feed {feed} does not exist: run the release lane (a dry run is enough) before the sample lane.");
            return 1;
        }

        output.WriteLine($"== Sample: {Project} against the packed packages in {feed} at {version}");

        // A restore from scratch every time, so the sample can only be satisfied by the packages in the feed and never by an earlier restore.
        var project = Path.Combine(repo, Project.Replace('/', Path.DirectorySeparatorChar));
        var obj = Path.Combine(project, "obj");
        if (Directory.Exists(obj))
        {
            Directory.Delete(obj, recursive: true);
        }

        var versionProperty = "-p:DotNetGEVersion=" + version;
        if (BuildProgram.Dotnet(repo, output, "restore", Project, "--source", feed, versionProperty, "-nologo") != 0)
        {
            return 1;
        }

        string[] run = ["run", "--project", Project, "--no-restore", "--configuration", "Release", versionProperty, "--"];
        if (BuildProgram.Dotnet(repo, output, [.. run]) != 0)
        {
            output.WriteLine("   The Platform Layer Conformance Suite failed on the stub layer.");
            return 1;
        }

        if (BuildProgram.Dotnet(repo, output, [.. run, "--verify-defects"]) != 0)
        {
            output.WriteLine("   The suite did not catch every deliberate defect of the stub layer.");
            return 1;
        }

        output.WriteLine("   Sample ok: the stub layer passes the suite and every deliberate defect fails it.");
        return 0;
    }
}
