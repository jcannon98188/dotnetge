using System;
using System.IO;
using DotNetGE.Testing.Cases;

namespace DotNetGE.FrameBench.Cases;

/// <summary>Where the stored thresholds and baseline live: found from <c>DotNetGE.slnx</c>, like the other suites that read the repository.</summary>
internal static class BenchRepo
{
    private static readonly Lazy<string> s_root = new(FindRoot);

    /// <summary>The repository root.</summary>
    public static string Root => s_root.Value;

    /// <summary>The thresholds, each with its reason.</summary>
    public static string ConfigPath => Path.Combine(Root, "eng", "frame-bench.json");

    /// <summary>The stored baseline.</summary>
    public static string BaselinePath => Path.Combine(Root, "eng", "frame-baseline.json");

    /// <summary>The thresholds of <c>eng/frame-bench.json</c>.</summary>
    public static BenchConfig LoadConfig() => BenchConfig.FromJson(File.ReadAllText(ConfigPath));

    /// <summary>The baseline of <c>eng/frame-baseline.json</c>.</summary>
    public static BenchReport LoadBaseline() => BenchReport.FromJson(File.ReadAllText(BaselinePath));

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
