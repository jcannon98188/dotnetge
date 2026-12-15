using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Xml.Linq;

namespace DotNetGE.Build;

/// <summary>
/// Checks a folder of packed packages against the lockstep rule of ADR 0030: exactly one package per project under
/// <c>src/</c>, every one at the one Engine Version, every engine dependency pinned to it, and a symbol package beside
/// every package that carries an assembly.
/// </summary>
public static class PackageVerifier
{
    /// <summary>Every project under <c>src/</c> is a published package named after its project file.</summary>
    public static IReadOnlyList<string> ExpectedPackages(string repoRoot)
    {
        var src = Path.Combine(repoRoot, "src");
        return !Directory.Exists(src)
            ? []
            : Directory.EnumerateFiles(src, "*.csproj", SearchOption.AllDirectories)
                .Where(f => !Path.GetRelativePath(src, f).Split(Path.DirectorySeparatorChar).Any(s => s is "bin" or "obj"))
                .Select(f => Path.GetFileNameWithoutExtension(f))
                .Order(StringComparer.Ordinal)
                .ToArray();
    }

    public static IReadOnlyList<Diagnostic> Verify(string packagesDir, string version, IReadOnlyCollection<string> expectedIds)
    {
        var diagnostics = new List<Diagnostic>();
        var found = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        foreach (var file in Directory.EnumerateFiles(packagesDir, "*.nupkg").Order(StringComparer.Ordinal))
        {
            using var zip = ZipFile.OpenRead(file);
            var nuspecEntry = zip.Entries.FirstOrDefault(e => e.FullName.EndsWith(".nuspec", StringComparison.Ordinal) && !e.FullName.Contains('/'));
            if (nuspecEntry is null)
            {
                diagnostics.Add(new Diagnostic("DNGE0402", "The package has no .nuspec.", Path.GetFileName(file)));
                continue;
            }

            XDocument nuspec;
            using (var stream = nuspecEntry.Open())
            {
                nuspec = XDocument.Load(stream);
            }

            var id = Meta(nuspec, "id");
            var packageVersion = Meta(nuspec, "version");
            found[id] = packageVersion;

            if (!expectedIds.Contains(id, StringComparer.OrdinalIgnoreCase))
            {
                diagnostics.Add(new Diagnostic("DNGE0402", $"{id} is packed but is not a project under src/.", Path.GetFileName(file)));
                continue;
            }

            if (packageVersion != version)
            {
                diagnostics.Add(new Diagnostic("DNGE0402", $"{id} is packed at {packageVersion}, not at the lockstep Engine Version {version}.", Path.GetFileName(file)));
            }

            foreach (var dependency in nuspec.Descendants().Where(e => e.Name.LocalName == "dependency"))
            {
                var depId = (string?)dependency.Attribute("id") ?? "";
                var depVersion = (string?)dependency.Attribute("version") ?? "";
                if (depId.StartsWith("DotNetGE.", StringComparison.Ordinal) && depVersion != version && depVersion != $"[{version}]")
                {
                    diagnostics.Add(new Diagnostic("DNGE0403", $"{id} depends on {depId} {depVersion}; engine dependencies must pin the Engine Version {version}.", Path.GetFileName(file)));
                }
            }

            var hasAssembly = zip.Entries.Any(e => e.FullName.StartsWith("lib/", StringComparison.Ordinal) && e.FullName.EndsWith(".dll", StringComparison.Ordinal));
            if (hasAssembly && !File.Exists(Path.ChangeExtension(file, ".snupkg")))
            {
                diagnostics.Add(new Diagnostic("DNGE0404", $"{id} has an assembly but no symbol package (.snupkg) beside it.", Path.GetFileName(file)));
            }
        }

        foreach (var id in expectedIds.Where(e => !found.ContainsKey(e)))
        {
            diagnostics.Add(new Diagnostic("DNGE0401", $"{id} was not packed. Every project under src/ ships in every release."));
        }

        return diagnostics;
    }

    private static string Meta(XDocument nuspec, string name) =>
        nuspec.Descendants().FirstOrDefault(e => e.Name.LocalName == name && e.Parent?.Name.LocalName == "metadata")?.Value.Trim() ?? "";
}
