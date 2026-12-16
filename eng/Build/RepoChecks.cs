using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace DotNetGE.Build;

/// <summary>
/// The repo-level Merge Gate checks of ADR 0029 and ADR 0033: the deny-by-default dependency allow-list
/// (<c>eng/dependencies.json</c>), cycle detection, the per-project README check and the "no iOS or Android" guard.
/// </summary>
public static partial class RepoChecks
{
    public const string AllowListPath = "eng/dependencies.json";

    private static readonly string[] ProjectRoots = ["src", "tools", "tests", "samples"];

    public static IReadOnlyList<Diagnostic> Run(string repoRoot)
    {
        var diagnostics = new List<Diagnostic>();
        var allowList = LoadAllowList(repoRoot, diagnostics);
        var projects = LoadProjects(repoRoot);

        CheckAllowList(projects, allowList, diagnostics);
        CheckCycles(projects, diagnostics);
        CheckReadmes(repoRoot, projects, allowList, diagnostics);
        CheckNoMobile(repoRoot, diagnostics);
        CheckAssemblyLoadContextOptOut(repoRoot, diagnostics);
        diagnostics.AddRange(OracleChecks.Run(repoRoot));
        return diagnostics;
    }

    private sealed record Project(string Name, string Directory, string RelativePath, string[] ProjectReferences, string[] PackageReferences);

    private sealed record Allowed(HashSet<string> Projects, HashSet<string> Packages);

    private static Dictionary<string, Allowed> LoadAllowList(string repoRoot, List<Diagnostic> diagnostics)
    {
        var result = new Dictionary<string, Allowed>(StringComparer.Ordinal);
        var path = Path.Combine(repoRoot, AllowListPath);
        if (!File.Exists(path))
        {
            diagnostics.Add(new Diagnostic("DNGE0001", $"The dependency allow-list {AllowListPath} does not exist, so every project is denied.", AllowListPath));
            return result;
        }

        using var doc = JsonDocument.Parse(File.ReadAllText(path));
        foreach (var entry in doc.RootElement.GetProperty("projects").EnumerateObject())
        {
            result[entry.Name] = new Allowed(Strings(entry.Value, "projects"), Strings(entry.Value, "packages"));
        }

        return result;

        static HashSet<string> Strings(JsonElement e, string name) =>
            e.TryGetProperty(name, out var arr)
                ? arr.EnumerateArray().Select(x => x.GetString()!).ToHashSet(StringComparer.Ordinal)
                : [];
    }

    private static List<Project> LoadProjects(string repoRoot)
    {
        var projects = new List<Project>();
        foreach (var root in ProjectRoots)
        {
            var dir = Path.Combine(repoRoot, root);
            if (!System.IO.Directory.Exists(dir))
            {
                continue;
            }

            foreach (var file in System.IO.Directory.EnumerateFiles(dir, "*.csproj", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
            {
                var relative = Path.GetRelativePath(repoRoot, file).Replace('\\', '/');
                if (relative.Split('/').Any(s => s is "bin" or "obj"))
                {
                    continue;
                }

                var xml = XDocument.Load(file);
                var projectRefs = xml.Descendants("ProjectReference")
                    .Select(e => (string?)e.Attribute("Include"))
                    .Where(s => s is not null)
                    .Select(s => Path.GetFileNameWithoutExtension(s!.Replace('\\', '/')))
                    .ToArray();
                var packageRefs = xml.Descendants("PackageReference")
                    .Select(e => (string?)e.Attribute("Include"))
                    .Where(s => s is not null)
                    .Select(s => s!)
                    .ToArray();
                projects.Add(new Project(Path.GetFileNameWithoutExtension(file), Path.GetDirectoryName(file)!, relative, projectRefs, packageRefs));
            }
        }

        return projects;
    }

    private static void CheckAllowList(List<Project> projects, Dictionary<string, Allowed> allowList, List<Diagnostic> diagnostics)
    {
        foreach (var project in projects)
        {
            if (!allowList.TryGetValue(project.Name, out var allowed))
            {
                diagnostics.Add(new Diagnostic("DNGE0001", $"Project {project.Name} is not in {AllowListPath}. Add it, with its allowed references, in the same change.", project.RelativePath));
                continue;
            }

            foreach (var reference in project.ProjectReferences.Where(r => !allowed.Projects.Contains(r)))
            {
                diagnostics.Add(new Diagnostic("DNGE0002", $"Project {project.Name} references project {reference}, which is not in its allow-list entry in {AllowListPath}.", project.RelativePath));
            }

            foreach (var package in project.PackageReferences.Where(r => !allowed.Packages.Contains(r)))
            {
                diagnostics.Add(new Diagnostic("DNGE0003", $"Project {project.Name} references package {package}, which is not in its allow-list entry in {AllowListPath}.", project.RelativePath));
            }
        }
    }

    private static void CheckCycles(List<Project> projects, List<Diagnostic> diagnostics)
    {
        var edges = projects.ToDictionary(p => p.Name, p => p.ProjectReferences, StringComparer.Ordinal);
        var state = new Dictionary<string, int>(StringComparer.Ordinal); // 1 = on stack, 2 = done
        var stack = new List<string>();
        var reported = new HashSet<string>(StringComparer.Ordinal);

        foreach (var name in edges.Keys.Order(StringComparer.Ordinal))
        {
            Visit(name);
        }

        void Visit(string name)
        {
            if (state.GetValueOrDefault(name) == 2 || !edges.ContainsKey(name))
            {
                return;
            }

            if (state.GetValueOrDefault(name) == 1)
            {
                var cycle = stack.SkipWhile(s => s != name).Append(name).ToArray();
                var key = string.Join(">", cycle.Order(StringComparer.Ordinal));
                if (reported.Add(key))
                {
                    diagnostics.Add(new Diagnostic("DNGE0004", "Dependency cycle: " + string.Join(" -> ", cycle) + "."));
                }

                return;
            }

            state[name] = 1;
            stack.Add(name);
            foreach (var next in edges[name])
            {
                Visit(next);
            }

            stack.RemoveAt(stack.Count - 1);
            state[name] = 2;
        }
    }

    private static void CheckReadmes(string repoRoot, List<Project> projects, Dictionary<string, Allowed> allowList, List<Diagnostic> diagnostics)
    {
        foreach (var project in projects)
        {
            var readme = Path.Combine(project.Directory, "README.md");
            var readmeRelative = Path.GetRelativePath(repoRoot, readme).Replace('\\', '/');
            if (!File.Exists(readme))
            {
                diagnostics.Add(new Diagnostic("DNGE0005", $"Project {project.Name} has no README.md stating its role, its ADRs and its allowed references.", project.RelativePath));
                continue;
            }

            if (!allowList.TryGetValue(project.Name, out var allowed))
            {
                continue;
            }

            var expected = allowed.Projects.Concat(allowed.Packages).Order(StringComparer.Ordinal).ToArray();
            var line = File.ReadLines(readme).FirstOrDefault(l => l.StartsWith("Allowed references:", StringComparison.Ordinal));
            var actual = line is null
                ? null
                : line["Allowed references:".Length..]
                    .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                    .Select(s => s.Trim('`', ' ', '.'))
                    .Where(s => s.Length > 0 && !s.Equals("none", StringComparison.OrdinalIgnoreCase))
                    .Order(StringComparer.Ordinal)
                    .ToArray();

            if (actual is null || !actual.SequenceEqual(expected))
            {
                var want = expected.Length == 0 ? "none" : string.Join(", ", expected.Select(e => $"`{e}`"));
                diagnostics.Add(new Diagnostic("DNGE0006", $"README of {project.Name} must contain the line 'Allowed references: {want}' to match {AllowListPath}.", readmeRelative));
            }
        }
    }

    [GeneratedRegex(@"<(RuntimeIdentifiers?|TargetFrameworks?)>[^<]*(ios|android|tvos|maccatalyst)[^<]*</", RegexOptions.IgnoreCase)]
    private static partial Regex MobileIdentifier();

    [GeneratedRegex(@"(Include|Update)=""[^""]*(runtime\.(ios|android)|\.Native\.(ios|android))", RegexOptions.IgnoreCase)]
    private static partial Regex MobileNativePack();

    /// <summary>The one project allowed to opt out of the AssemblyLoadContext ban (ADR 0033).</summary>
    public const string AssemblyLoadContextProject = "tools/Tools.DevLauncher/DotNetGE.Tools.DevLauncher.csproj";

    [GeneratedRegex(@"<DotNetGEAllowAssemblyLoadContext>\s*true\s*<", RegexOptions.IgnoreCase)]
    private static partial Regex AssemblyLoadContextOptOut();

    private static IEnumerable<(string Full, string Relative)> BuildFiles(string repoRoot) =>
        System.IO.Directory.EnumerateFiles(repoRoot, "*.*", SearchOption.AllDirectories)
            .Where(f => f.EndsWith(".csproj", StringComparison.Ordinal) || f.EndsWith(".props", StringComparison.Ordinal) || f.EndsWith(".targets", StringComparison.Ordinal))
            .Select(f => (Full: f, Relative: Path.GetRelativePath(repoRoot, f).Replace('\\', '/')))
            .Where(f => !f.Relative.Split('/').Any(s => s is "bin" or "obj" or ".git" or ".claude" or "node_modules"))
            .Order();

    private static void CheckNoMobile(string repoRoot, List<Diagnostic> diagnostics)
    {
        foreach (var (full, relative) in BuildFiles(repoRoot))
        {
            var text = File.ReadAllText(full);
            if (MobileIdentifier().IsMatch(text) || MobileNativePack().IsMatch(text))
            {
                diagnostics.Add(new Diagnostic("DNGE0007", "V1 declares no iOS or Android runtime identifiers, target frameworks or native packs (ADR 0033).", relative));
            }
        }
    }

    private static void CheckAssemblyLoadContextOptOut(string repoRoot, List<Diagnostic> diagnostics)
    {
        foreach (var (full, relative) in BuildFiles(repoRoot))
        {
            if (relative == AssemblyLoadContextProject)
            {
                continue;
            }

            if (AssemblyLoadContextOptOut().IsMatch(File.ReadAllText(full)))
            {
                diagnostics.Add(new Diagnostic("DNGE0008", $"Only the dev launcher ({AssemblyLoadContextProject}) may use AssemblyLoadContext; DotNetGEAllowAssemblyLoadContext must not be set here (ADR 0033).", relative));
            }
        }
    }
}
