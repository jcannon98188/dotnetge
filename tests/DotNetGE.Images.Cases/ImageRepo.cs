using System;
using System.IO;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Images.Cases;

/// <summary>Where the image Cases keep their shaders, goldens and tolerances: found from <c>DotNetGE.slnx</c>, like the other suites that read the repository.</summary>
internal static class ImageRepo
{
    private static readonly Lazy<string> s_root = new(FindRoot);

    /// <summary>The repository root.</summary>
    public static string Root => s_root.Value;

    /// <summary>The Cases project's directory, which holds <c>shaders</c>, <c>goldens</c> and <c>tolerances.json</c>.</summary>
    public static string Project => Path.Combine(Root, "tests", "DotNetGE.Images.Cases");

    /// <summary>The directory a failing comparison leaves its actual and difference images in (git-ignored with the rest of <c>artifacts</c>).</summary>
    public static string Artifacts => Path.Combine(Root, "artifacts", "images");

    private static string FindRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "DotNetGE.slnx")))
            {
                return dir.FullName;
            }
        }

        throw new CaseAssertionException("The repository root (DotNetGE.slnx) was not found above " + AppContext.BaseDirectory + ".");
    }
}
