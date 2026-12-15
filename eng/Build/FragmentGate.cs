using System;
using System.Collections.Generic;
using System.Linq;

namespace DotNetGE.Build;

/// <summary>The two public-API files of one package: shipped (the last release) and unshipped (since it). Null when absent.</summary>
public sealed record ApiFiles(string? Shipped, string? Unshipped);

/// <summary>
/// What the fragment gate looks at: the public-API files of every package at the base and at the head of a change, the
/// Change Fragments the change adds, and the Engine Version the change is aiming at.
/// </summary>
public sealed record ChangeSet(
    string EngineVersion,
    IReadOnlyDictionary<string, ApiFiles> BaseApi,
    IReadOnlyDictionary<string, ApiFiles> HeadApi,
    IReadOnlyList<ChangeFragment> AddedFragments)
{
    /// <summary>Fragments the change adds that did not parse; each fails the gate.</summary>
    public IReadOnlyList<Diagnostic> MalformedFragments { get; init; } = [];
}

/// <summary>
/// The Merge Gate's change-fragment check (ADR 0030): a PR whose public-API diff changes a package needs an added Change
/// Fragment of the kind the change calls for, for that package, and the kind must be allowed at the Engine Version
/// the repo is aiming at. API files are the ones the API analyzer maintains (<c>PublicAPI.Shipped.txt</c> and
/// <c>PublicAPI.Unshipped.txt</c>; <c>*REMOVED*</c> lines, <c>[unstable]</c> tier tags).
/// </summary>
public static class FragmentGate
{
    public const string UnstableTag = "[unstable] ";
    public const string RemovedMarker = "*REMOVED*";

    public static IReadOnlyList<Diagnostic> Check(ChangeSet change)
    {
        var diagnostics = new List<Diagnostic>(change.MalformedFragments);

        foreach (var fragment in change.AddedFragments.Where(f => f.Kind == FragmentKinds.Breaking && !f.HasBeforeAndAfterCode()))
        {
            diagnostics.Add(new Diagnostic("DNGE0204", "A breaking Change Fragment needs a before and an after code block in its migration note.", fragment.Path));
        }

        foreach (var project in change.HeadApi.Keys.Concat(change.BaseApi.Keys).Distinct().Order(StringComparer.Ordinal))
        {
            var baseSurface = Surface.Of(change.BaseApi.GetValueOrDefault(project));
            var headSurface = Surface.Of(change.HeadApi.GetValueOrDefault(project));
            var package = "DotNetGE." + project[(project.LastIndexOf('/') + 1)..];

            var added = headSurface.Effective.Except(baseSurface.Effective).ToArray();
            var broken = headSurface.Broken.Except(baseSurface.Broken).ToArray();
            var required = new SortedSet<string>(StringComparer.Ordinal);
            if (broken.Any(IsStable))
            {
                required.Add(FragmentKinds.Breaking);
            }
            else if (added.Any(IsStable))
            {
                required.Add(FragmentKinds.Feature);
            }

            if (broken.Concat(added).Any(l => !IsStable(l)))
            {
                required.Add(FragmentKinds.Spi);
            }

            foreach (var kind in required)
            {
                if (!KindAllowed(kind, change.EngineVersion, out var why))
                {
                    diagnostics.Add(new Diagnostic("DNGE0202", $"{package} needs a '{kind}' Change Fragment, but {why}", project));
                }
                else if (!change.AddedFragments.Any(f => f.Kind == kind && f.Packages.Contains(package, StringComparer.Ordinal)))
                {
                    var sample = (kind == FragmentKinds.Spi ? broken.Concat(added).Where(l => !IsStable(l)) : kind == FragmentKinds.Breaking ? broken.Where(IsStable) : added.Where(IsStable)).Order(StringComparer.Ordinal).First();
                    diagnostics.Add(new Diagnostic(
                        "DNGE0201",
                        $"{package} changes its public API (for example '{sample}') but this change adds no '{kind}' Change Fragment naming it. Add changes/<name>.md with 'kind: {kind}' and 'packages: {package}' (see changes/README.md).",
                        project));
                }
            }
        }

        return diagnostics;
    }

    /// <summary>Whether a fragment of <paramref name="kind"/> can ship in <paramref name="engineVersion"/> (ADR 0030).</summary>
    public static bool KindAllowed(string kind, string engineVersion, out string why)
    {
        why = "";
        if (!EngineVersion.TryParse(engineVersion, out var v))
        {
            why = $"the Engine Version '{engineVersion}' is not X.Y.Z.";
            return false;
        }

        if (v.Major == 0 || kind == FragmentKinds.Fix)
        {
            return true;
        }

        if (kind == FragmentKinds.Breaking && (v.Minor != 0 || v.Patch != 0))
        {
            why = $"a Stable API breaks only in a major version and the repo is aiming at {engineVersion}. Raise the Engine Version to {v.Major + 1}.0.0 or keep the API compatible, deprecating it first.";
            return false;
        }

        if (kind != FragmentKinds.Breaking && v.Patch != 0)
        {
            why = $"the repo is aiming at the patch release {engineVersion}, which carries fixes only. Raise the Engine Version to {v.Major}.{v.Minor + 1}.0.";
            return false;
        }

        return true;
    }

    private static bool IsStable(string line) => !line.StartsWith(UnstableTag, StringComparison.Ordinal);

    private sealed record Surface(HashSet<string> Effective, HashSet<string> Broken)
    {
        public static Surface Of(ApiFiles? files)
        {
            var shipped = Lines(files?.Shipped).Where(l => !l.StartsWith(RemovedMarker, StringComparison.Ordinal)).ToHashSet(StringComparer.Ordinal);
            var unshipped = Lines(files?.Unshipped).ToArray();
            var removed = unshipped.Where(l => l.StartsWith(RemovedMarker, StringComparison.Ordinal)).Select(l => l[RemovedMarker.Length..]).ToHashSet(StringComparer.Ordinal);
            var added = unshipped.Where(l => !l.StartsWith(RemovedMarker, StringComparison.Ordinal));
            var effective = shipped.Concat(added).Where(l => !removed.Contains(l)).ToHashSet(StringComparer.Ordinal);
            var broken = shipped.Where(removed.Contains).ToHashSet(StringComparer.Ordinal);
            return new Surface(effective, broken);
        }

        private static IEnumerable<string> Lines(string? text) =>
            (text ?? "").Replace("\r\n", "\n").Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0 && !l.StartsWith('#'));
    }
}

/// <summary>A parsed <c>X.Y.Z[-prerelease]</c> Engine Version.</summary>
public readonly record struct EngineVersion(int Major, int Minor, int Patch, string? Prerelease)
{
    public static bool TryParse(string text, out EngineVersion version)
    {
        version = default;
        var core = text;
        string? pre = null;
        var dash = text.IndexOf('-');
        if (dash >= 0)
        {
            core = text[..dash];
            pre = text[(dash + 1)..];
            if (pre.Length == 0 || pre.Any(c => !(char.IsAsciiLetterOrDigit(c) || c is '.' or '-')))
            {
                return false;
            }
        }

        var parts = core.Split('.');
        if (parts.Length != 3 || parts.Any(p => p.Length == 0 || p.Length > 1 && p[0] == '0' || !p.All(char.IsAsciiDigit)) || parts.Any(p => !int.TryParse(p, out _)))
        {
            return false;
        }

        version = new EngineVersion(int.Parse(parts[0]), int.Parse(parts[1]), int.Parse(parts[2]), pre);
        return true;
    }

    public string Core => $"{Major}.{Minor}.{Patch}";

    public override string ToString() => Prerelease is null ? Core : Core + "-" + Prerelease;
}
