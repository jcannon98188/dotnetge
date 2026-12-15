using System;
using System.Collections.Generic;
using System.Linq;

namespace DotNetGE.Build;

/// <summary>The kinds a Change Fragment can carry (ADR 0030).</summary>
public static class FragmentKinds
{
    public const string Breaking = "breaking";
    public const string Feature = "feature";
    public const string Fix = "fix";
    public const string Spi = "spi";

    public static readonly IReadOnlyList<string> All = [Breaking, Feature, Fix, Spi];

    /// <summary>The order sections appear in generated release notes.</summary>
    public static string Heading(string kind) => kind switch
    {
        Breaking => "Breaking changes",
        Feature => "Features",
        Fix => "Fixes",
        Spi => "SPI changes",
        _ => kind,
    };
}

/// <summary>
/// A Change Fragment: a small Markdown file in <c>changes/</c> with a front matter naming its <c>kind</c> and the
/// <c>packages</c> it touches, then the migration note (ADR 0030, schema in <c>changes/README.md</c>).
/// </summary>
public sealed record ChangeFragment(string Path, string Kind, IReadOnlyList<string> Packages, string Body)
{
    public sealed record ParseResult(ChangeFragment? Fragment, Diagnostic? Diagnostic);

    public static ParseResult Parse(string path, string text)
    {
        var lines = text.Replace("\r\n", "\n").Split('\n');
        if (lines.Length < 3 || lines[0].Trim() != "---")
        {
            return Fail(path, "must start with a '---' front matter naming kind and packages");
        }

        var end = Array.FindIndex(lines, 1, l => l.Trim() == "---");
        if (end < 0)
        {
            return Fail(path, "front matter is not closed with '---'");
        }

        string? kind = null;
        string[]? packages = null;
        foreach (var line in lines[1..end].Where(l => l.Trim().Length > 0))
        {
            var colon = line.IndexOf(':');
            if (colon < 0)
            {
                return Fail(path, $"front matter line '{line}' is not 'key: value'");
            }

            var key = line[..colon].Trim();
            var value = line[(colon + 1)..].Trim();
            switch (key)
            {
                case "kind":
                    kind = value;
                    break;
                case "packages":
                    packages = value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                    break;
                default:
                    return Fail(path, $"unknown front matter key '{key}' (expected kind and packages)");
            }
        }

        if (kind is null || !FragmentKinds.All.Contains(kind))
        {
            return Fail(path, $"kind must be one of {string.Join(", ", FragmentKinds.All)}");
        }

        if (packages is null || packages.Length == 0 || packages.Any(p => !p.StartsWith("DotNetGE.", StringComparison.Ordinal)))
        {
            return Fail(path, "packages must list one or more DotNetGE.* package ids, comma-separated");
        }

        var body = string.Join('\n', lines[(end + 1)..]).Trim();
        if (body.Length == 0)
        {
            return Fail(path, "the migration note is empty");
        }

        return new ParseResult(new ChangeFragment(path, kind, packages, body + "\n"), null);
    }

    /// <summary>A breaking fragment carries a before and an after code block (two fenced blocks at least).</summary>
    public bool HasBeforeAndAfterCode() => Body.Split('\n').Count(l => l.TrimStart().StartsWith("```", StringComparison.Ordinal)) >= 4;

    private static ParseResult Fail(string path, string reason) =>
        new(null, new Diagnostic("DNGE0203", $"Malformed Change Fragment: {reason}.", path));
}
