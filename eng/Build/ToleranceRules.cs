using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace DotNetGE.Build;

/// <summary>
/// Tolerance files and their one rule (ADR 0020): every approximate comparison has an explicit, named tolerance recorded beside the test;
/// tightening needs no review, loosening needs a recorded reason. A file is
/// <c>{ "tolerances": { "name": { "value": 0.001, "reason": "...", "loosened": [ { "from": 0.0005, "to": 0.001, "reason": "..." } ] } } }</c>.
/// <c>DNGE0024</c> reports a violation and <c>DNGE0026</c> a gate that had nothing to compare with. The comparison against a base is made by <c>oracles check-tolerances --base &lt;git ref&gt;</c>.
/// </summary>
public static class ToleranceRules
{
    public const string FileName = "tolerances.json";

    private static readonly string[] Roots = ["tests", "eng", "src"];

    private sealed record Tolerance(double Value, string Reason, IReadOnlyList<Loosening> Loosened);

    private sealed record Loosening(double From, double To, string Reason);

    /// <summary>Checks <paramref name="current"/> and, when <paramref name="baseJson"/> is given, that nothing was loosened without a new recorded reason.</summary>
    public static IReadOnlyList<Diagnostic> Check(string path, string? baseJson, string current)
    {
        var diagnostics = new List<Diagnostic>();
        var now = Parse(path, current, diagnostics);
        if (now is null || baseJson is null)
        {
            return diagnostics;
        }

        var before = Parse(path, baseJson, []) ?? [];
        foreach (var (name, tolerance) in now)
        {
            if (!before.TryGetValue(name, out var old) || tolerance.Value <= old.Value)
            {
                continue;
            }

            var recorded = tolerance.Loosened.Where(l => l.From == old.Value && l.To == tolerance.Value && !string.IsNullOrWhiteSpace(l.Reason))
                .Any(l => !old.Loosened.Contains(l));
            if (!recorded)
            {
                diagnostics.Add(Bad(path, $"Tolerance {name} was loosened from {Format(old.Value)} to {Format(tolerance.Value)} without a recorded reason. Add a \"loosened\" entry {{ \"from\": {Format(old.Value)}, \"to\": {Format(tolerance.Value)}, \"reason\": \"...\" }}, or tighten it instead."));
            }
        }

        return diagnostics;
    }

    /// <summary>The offline structural check of every tolerance file in the repo, run by the <c>check</c> lane.</summary>
    public static IReadOnlyList<Diagnostic> CheckStructure(string repo) =>
        FindFiles(repo).SelectMany(f => Check(f, null, File.ReadAllText(Path.Combine(repo, f.Replace('/', Path.DirectorySeparatorChar))))).ToArray();

    /// <summary>Compares every tolerance file in the working tree with its version at <paramref name="baseRef"/>. Returns the number of violations.</summary>
    public static int CheckAgainst(string repo, string baseRef, TextWriter output)
    {
        var diagnostics = new List<Diagnostic>();
        foreach (var file in FindFiles(repo))
        {
            diagnostics.AddRange(Check(file, ShowAtRef(repo, baseRef, file), File.ReadAllText(Path.Combine(repo, file.Replace('/', Path.DirectorySeparatorChar)))));
        }

        foreach (var d in diagnostics)
        {
            output.WriteLine(d);
        }

        output.WriteLine(diagnostics.Count == 0 ? $"Tolerance check against {baseRef} passed." : $"Tolerance check against {baseRef} failed: {diagnostics.Count} violation(s).");
        return diagnostics.Count;
    }

    /// <summary>
    /// The Merge Gate's tolerance check (ADR 0020): compares every tolerance file with its version at the merge base of <paramref name="baseRef"/> and HEAD. Without a <paramref name="baseRef"/> it tries
    /// <c>origin/main</c>, then <c>main</c>. A base that was asked for and cannot be found fails (DNGE0026); with none given and none found it is a loud skip on a developer machine and a failure in CI,
    /// so the gate never silently stops comparing. On <c>main</c> itself the merge base is HEAD, so there is nothing to compare: loosening is stopped when it is proposed, in the pull request.
    /// </summary>
    public static int Gate(string repo, string? baseRef, bool inCi, TextWriter output)
    {
        var asked = !string.IsNullOrWhiteSpace(baseRef);
        foreach (var candidate in asked ? [baseRef!] : DefaultBases)
        {
            if (GitChangeSet.MergeBase(repo, candidate) is { Length: > 0 } mergeBase)
            {
                output.WriteLine($"Tolerance gate: comparing with {candidate} (merge base {mergeBase[..Math.Min(8, mergeBase.Length)]}).");
                return CheckAgainst(repo, mergeBase, output) == 0 ? 0 : 1;
            }
        }

        if (asked || inCi)
        {
            output.WriteLine($"error DNGE0026: The tolerance gate found no base to compare with ({(asked ? "'" + baseRef + "'" : "origin/main or main")} has no merge base with HEAD): fetch it (fetch-depth: 0), or pass --base <git ref>. Without a base a loosened tolerance would go unnoticed.");
            return 1;
        }

        output.WriteLine("   SKIPPED (loudly): the tolerance gate did NOT run: no origin/main or main to compare with. CI fails instead of skipping.");
        return 0;
    }

    private static readonly string[] DefaultBases = ["origin/main", "main"];

    private static List<string> FindFiles(string repo)
    {
        var files = new List<string>();
        foreach (var root in Roots)
        {
            var dir = Path.Combine(repo, root);
            if (!Directory.Exists(dir))
            {
                continue;
            }

            files.AddRange(Directory.EnumerateFiles(dir, FileName, SearchOption.AllDirectories)
                .Select(f => Path.GetRelativePath(repo, f).Replace('\\', '/'))
                .Where(f => !f.Split('/').Any(s => s is "bin" or "obj")));
        }

        return files.Order(StringComparer.Ordinal).ToList();
    }

    private static string? ShowAtRef(string repo, string baseRef, string relativePath)
    {
        var psi = new ProcessStartInfo("git") { WorkingDirectory = repo, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
        psi.ArgumentList.Add("show");
        psi.ArgumentList.Add(baseRef + ":" + relativePath);
        using var process = Process.Start(psi) ?? throw new InvalidOperationException("Could not start git.");
        var stdout = process.StandardOutput.ReadToEndAsync();
        process.StandardError.ReadToEnd();
        process.WaitForExit();
        return process.ExitCode == 0 ? stdout.GetAwaiter().GetResult() : null;
    }

    private static Dictionary<string, Tolerance>? Parse(string path, string json, List<Diagnostic> diagnostics)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var result = new Dictionary<string, Tolerance>(StringComparer.Ordinal);
            foreach (var entry in doc.RootElement.GetProperty("tolerances").EnumerateObject())
            {
                if (!entry.Value.TryGetProperty("value", out var value) || value.ValueKind != JsonValueKind.Number || value.GetDouble() <= 0)
                {
                    diagnostics.Add(Bad(path, $"Tolerance {entry.Name} needs a positive numeric \"value\"."));
                    continue;
                }

                var reason = entry.Value.TryGetProperty("reason", out var r) ? r.GetString() : null;
                if (string.IsNullOrWhiteSpace(reason))
                {
                    diagnostics.Add(Bad(path, $"Tolerance {entry.Name} needs a \"reason\": why it is not tighter."));
                }

                var loosened = new List<Loosening>();
                if (entry.Value.TryGetProperty("loosened", out var list))
                {
                    loosened.AddRange(list.EnumerateArray().Select(l => new Loosening(
                        l.GetProperty("from").GetDouble(),
                        l.GetProperty("to").GetDouble(),
                        l.TryGetProperty("reason", out var lr) ? lr.GetString() ?? string.Empty : string.Empty)));
                }

                result[entry.Name] = new Tolerance(value.GetDouble(), reason ?? string.Empty, loosened);
            }

            return result;
        }
        catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException or FormatException)
        {
            diagnostics.Add(Bad(path, "Not a valid tolerance file: " + e.Message));
            return null;
        }
    }

    private static string Format(double value) => value.ToString("R", CultureInfo.InvariantCulture);

    private static Diagnostic Bad(string path, string message) => new("DNGE0024", message, path);
}
