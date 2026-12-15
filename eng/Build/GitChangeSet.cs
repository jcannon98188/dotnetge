using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace DotNetGE.Build;

/// <summary>Loads the <see cref="ChangeSet"/> of the working tree against the merge base with a base ref, using git.</summary>
public static partial class GitChangeSet
{
    public const string ApiShipped = "PublicAPI.Shipped.txt";
    public const string ApiUnshipped = "PublicAPI.Unshipped.txt";

    /// <summary>Reads <c>&lt;EngineVersion&gt;</c> from the repo's root <c>Directory.Build.props</c>: the version the next release carries.</summary>
    public static string? ReadEngineVersion(string repoRoot)
    {
        var path = Path.Combine(repoRoot, "Directory.Build.props");
        if (!File.Exists(path))
        {
            return null;
        }

        var match = EngineVersionElement().Match(File.ReadAllText(path));
        return match.Success ? match.Groups[1].Value.Trim() : null;
    }

    /// <summary>Resolves <paramref name="baseRef"/> to the merge base with HEAD, or null when git cannot (unknown ref, shallow clone).</summary>
    public static string? MergeBase(string repoRoot, string baseRef) =>
        Git(repoRoot, "merge-base", baseRef, "HEAD") is { ExitCode: 0 } r ? r.Output.Trim() : null;

    public static ChangeSet Load(string repoRoot, string mergeBase, string engineVersion)
    {
        var baseApi = new Dictionary<string, ApiFiles>(StringComparer.Ordinal);
        var tracked = Git(repoRoot, "ls-tree", "-r", "--name-only", mergeBase, "src").Output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        foreach (var project in tracked.Where(IsApiFile).Select(ProjectOf).Distinct(StringComparer.Ordinal))
        {
            baseApi[project] = new ApiFiles(Show(repoRoot, mergeBase, project + "/" + ApiShipped), Show(repoRoot, mergeBase, project + "/" + ApiUnshipped));
        }

        var headApi = new Dictionary<string, ApiFiles>(StringComparer.Ordinal);
        var src = Path.Combine(repoRoot, "src");
        if (Directory.Exists(src))
        {
            foreach (var dir in Directory.EnumerateDirectories(src).Order(StringComparer.Ordinal))
            {
                var shipped = Path.Combine(dir, ApiShipped);
                var unshipped = Path.Combine(dir, ApiUnshipped);
                if (File.Exists(shipped) || File.Exists(unshipped))
                {
                    headApi["src/" + Path.GetFileName(dir)] = new ApiFiles(ReadOrNull(shipped), ReadOrNull(unshipped));
                }
            }
        }

        var existed = Git(repoRoot, "ls-tree", "-r", "--name-only", mergeBase, "changes").Output
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToHashSet(StringComparer.Ordinal);
        var fragments = new List<ChangeFragment>();
        var parseErrors = new List<Diagnostic>();
        var changes = Path.Combine(repoRoot, "changes");
        if (Directory.Exists(changes))
        {
            foreach (var file in Directory.EnumerateFiles(changes, "*.md").Order(StringComparer.Ordinal))
            {
                var relative = "changes/" + Path.GetFileName(file);
                if (Path.GetFileName(file).Equals("README.md", StringComparison.OrdinalIgnoreCase) || existed.Contains(relative))
                {
                    continue;
                }

                var parsed = ChangeFragment.Parse(relative, File.ReadAllText(file));
                if (parsed.Fragment is not null)
                {
                    fragments.Add(parsed.Fragment);
                }
                else
                {
                    parseErrors.Add(parsed.Diagnostic!);
                }
            }
        }

        return new ChangeSet(engineVersion, baseApi, headApi, fragments) { MalformedFragments = parseErrors };
    }

    private static bool IsApiFile(string path) => path.EndsWith("/" + ApiShipped, StringComparison.Ordinal) || path.EndsWith("/" + ApiUnshipped, StringComparison.Ordinal);

    private static string ProjectOf(string path) => path[..path.LastIndexOf('/')];

    private static string? ReadOrNull(string path) => File.Exists(path) ? File.ReadAllText(path) : null;

    private static string? Show(string repoRoot, string rev, string path) => Git(repoRoot, "show", rev + ":" + path) is { ExitCode: 0 } r ? r.Output : null;

    private sealed record GitResult(int ExitCode, string Output);

    private static GitResult Git(string workingDirectory, params string[] args)
    {
        var psi = new ProcessStartInfo("git") { WorkingDirectory = workingDirectory, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        foreach (var a in args)
        {
            psi.ArgumentList.Add(a);
        }

        using var process = Process.Start(psi) ?? throw new InvalidOperationException("Could not start git.");
        var stdout = process.StandardOutput.ReadToEndAsync();
        process.StandardError.ReadToEndAsync();
        process.WaitForExit();
        return new GitResult(process.ExitCode, stdout.Result);
    }

    [GeneratedRegex(@"<EngineVersion[^>]*>([^<]+)</EngineVersion>")]
    private static partial Regex EngineVersionElement();
}
