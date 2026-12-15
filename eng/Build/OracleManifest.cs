using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace DotNetGE.Build;

/// <summary>One downloadable file of an Oracle for one platform (<c>any</c> matches every platform).</summary>
public sealed record OracleArtifact(string Platform, string Source, string Sha256, string Archive, string? File, string? Executable);

/// <summary>One Oracle: a native tool or a corpus, pinned by version, source and SHA-256 (ADR 0020).</summary>
public sealed record OracleEntry(string Name, string Tool, string Kind, string Version, IReadOnlyList<OracleArtifact> Artifacts);

/// <summary>
/// The Oracle manifest, <c>eng/oracles/manifest.json</c> (ADRs 0020 and 0029): every native Oracle and every corpus above about 1 MB by tool,
/// version, source and SHA-256. Nothing is vendored and nothing is built from source; <c>oracles fetch</c> downloads these into the git-ignored cache.
/// </summary>
public sealed partial class OracleManifest
{
    public const string RelativePath = "eng/oracles/manifest.json";

    public const string CacheRelativePath = "eng/oracles/.cache";

    public static readonly IReadOnlyList<string> Platforms = ["any", "win-x64", "linux-x64", "linux-arm64"];

    public static readonly IReadOnlyList<string> Archives = ["none", "zip", "tar.gz"];

    private OracleManifest(IReadOnlyList<OracleEntry> entries)
    {
        Entries = entries;
    }

    public IReadOnlyList<OracleEntry> Entries { get; }

    public static OracleManifest Load(string repo) => Parse(File.ReadAllText(System.IO.Path.Combine(repo, RelativePath)));

    public static OracleManifest Parse(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var entries = new List<OracleEntry>();
        foreach (var e in doc.RootElement.GetProperty("oracles").EnumerateArray())
        {
            var artifacts = e.GetProperty("artifacts").EnumerateArray()
                .Select(a => new OracleArtifact(
                    a.GetProperty("platform").GetString()!,
                    a.GetProperty("source").GetString()!,
                    a.GetProperty("sha256").GetString()!.ToLowerInvariant(),
                    a.TryGetProperty("archive", out var archive) ? archive.GetString()! : "none",
                    a.TryGetProperty("file", out var file) ? file.GetString() : null,
                    a.TryGetProperty("executable", out var exe) ? exe.GetString() : null))
                .ToArray();
            entries.Add(new OracleEntry(
                e.GetProperty("name").GetString()!,
                e.GetProperty("tool").GetString()!,
                e.GetProperty("kind").GetString()!,
                e.GetProperty("version").GetString()!,
                artifacts));
        }

        return new OracleManifest(entries);
    }

    /// <summary>The artifact to fetch for <paramref name="platform"/>: the exact platform first, else <c>any</c>, else none.</summary>
    public static OracleArtifact? ArtifactFor(OracleEntry entry, string platform) =>
        entry.Artifacts.FirstOrDefault(a => a.Platform == platform) ?? entry.Artifacts.FirstOrDefault(a => a.Platform == "any");

    /// <summary>Checks the manifest text and reports every problem as <c>DNGE0020</c>.</summary>
    public static IReadOnlyList<Diagnostic> Validate(string json)
    {
        var diagnostics = new List<Diagnostic>();
        JsonDocument doc;
        try
        {
            doc = JsonDocument.Parse(json);
        }
        catch (JsonException e)
        {
            return [Bad($"{RelativePath} is not valid JSON: {e.Message}")];
        }

        using (doc)
        {
            if (!doc.RootElement.TryGetProperty("oracles", out var oracles) || oracles.ValueKind != JsonValueKind.Array)
            {
                return [Bad($"{RelativePath} must have an \"oracles\" array.")];
            }

            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (var e in oracles.EnumerateArray())
            {
                var name = Text(e, "name");
                var label = name ?? "(unnamed)";
                if (name is null)
                {
                    diagnostics.Add(Bad("An Oracle entry has no name."));
                }
                else if (!names.Add(name))
                {
                    diagnostics.Add(Bad($"Oracle {name} is listed twice (duplicate name)."));
                }

                foreach (var required in new[] { "tool", "version" })
                {
                    if (Text(e, required) is null)
                    {
                        diagnostics.Add(Bad($"Oracle {label} has no {required}."));
                    }
                }

                var kind = Text(e, "kind");
                if (kind is not ("tool" or "corpus"))
                {
                    diagnostics.Add(Bad($"Oracle {label} has kind '{kind}'; it must be 'tool' or 'corpus'."));
                }

                if (!e.TryGetProperty("artifacts", out var artifacts) || artifacts.ValueKind != JsonValueKind.Array || artifacts.GetArrayLength() == 0)
                {
                    diagnostics.Add(Bad($"Oracle {label} has no artifacts."));
                    continue;
                }

                var platforms = new HashSet<string>(StringComparer.Ordinal);
                foreach (var a in artifacts.EnumerateArray())
                {
                    ValidateArtifact(label, kind, a, platforms, diagnostics);
                }
            }
        }

        return diagnostics;

        static Diagnostic Bad(string message) => new("DNGE0020", message, RelativePath);

        static string? Text(JsonElement e, string property) =>
            e.TryGetProperty(property, out var v) && v.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(v.GetString()) ? v.GetString() : null;

        static void ValidateArtifact(string oracle, string? kind, JsonElement a, HashSet<string> platforms, List<Diagnostic> diagnostics)
        {
            var platform = Text(a, "platform");
            if (platform is null || !Platforms.Contains(platform))
            {
                diagnostics.Add(Bad($"Oracle {oracle} has an artifact with platform '{platform}'; use one of {string.Join(", ", Platforms)}."));
            }
            else if (!platforms.Add(platform))
            {
                diagnostics.Add(Bad($"Oracle {oracle} has two artifacts for platform {platform} (duplicate)."));
            }

            var source = Text(a, "source");
            if (source is null || !source.StartsWith("https://", StringComparison.Ordinal))
            {
                diagnostics.Add(Bad($"Oracle {oracle} ({platform}) must be fetched over https, but its source is '{source}'."));
            }

            var sha = Text(a, "sha256");
            if (sha is null || !Sha256Pattern().IsMatch(sha))
            {
                diagnostics.Add(Bad($"Oracle {oracle} ({platform}) needs a SHA-256: 64 hex digits, but has '{sha}'."));
            }

            var archive = Text(a, "archive") ?? "none";
            if (!Archives.Contains(archive))
            {
                diagnostics.Add(Bad($"Oracle {oracle} ({platform}) has archive '{archive}'; use one of {string.Join(", ", Archives)}."));
            }
            else if (archive == "none" && Text(a, "file") is null)
            {
                diagnostics.Add(Bad($"Oracle {oracle} ({platform}) is not an archive, so it needs a \"file\" name to save it as."));
            }

            if (kind == "tool" && Text(a, "executable") is null)
            {
                diagnostics.Add(Bad($"Oracle {oracle} ({platform}) is a tool, so it needs an \"executable\" path inside the download."));
            }
        }
    }

    [GeneratedRegex("^[0-9a-fA-F]{64}$")]
    private static partial Regex Sha256Pattern();
}
