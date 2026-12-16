using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace DotNetGE.Build;

/// <summary>
/// The browser budgets of ADR 0027 and ADR 0006, read from <c>eng/browser-budget.json</c>: the most bytes a published browser bundle may have and the most
/// WebAssembly linear memory a running Game may hold (ADR 0006 sets 512 MB; linear memory never shrinks, so the number that matters is the high-water mark).
/// The browser lane measures both for the published launcher and fails the build when either is over (DNGE0410, DNGE0411).
/// </summary>
public sealed record BrowserBudget(long MaxBundleBytes, long MaxLinearMemoryBytes)
{
    public const string RelativePath = "eng/browser-budget.json";

    /// <summary>
    /// The most bytes the published bundle of the Canvas Launcher (the 2D, 3D and GUI Renderers, the shaders, the Content Build and the audio engine on top of the Smoke Launcher's runtime) may have.
    /// Absent from the file it is <see cref="MaxBundleBytes"/>.
    /// </summary>
    public long MaxCanvasBundleBytes { get; init; } = MaxBundleBytes;

    /// <summary>The budget the Canvas Launcher's publish is checked against: this one with its bundle ceiling replaced by <see cref="MaxCanvasBundleBytes"/>.</summary>
    public BrowserBudget ForCanvas() => this with { MaxBundleBytes = MaxCanvasBundleBytes };

    /// <summary>Parses the budget file; a missing or non-positive number is a <see cref="FormatException"/>.</summary>
    public static BrowserBudget Parse(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var budget = new BrowserBudget(Positive(doc.RootElement, "maxBundleBytes"), Positive(doc.RootElement, "maxLinearMemoryBytes"));
            return doc.RootElement.TryGetProperty("maxCanvasBundleBytes", out _) ? budget with { MaxCanvasBundleBytes = Positive(doc.RootElement, "maxCanvasBundleBytes") } : budget;
        }
        catch (JsonException e)
        {
            throw new FormatException($"{RelativePath} is not valid JSON: {e.Message}", e);
        }
    }

    public static BrowserBudget Load(string repo) => Parse(File.ReadAllText(Path.Combine(repo, RelativePath.Replace('/', Path.DirectorySeparatorChar))));

    /// <summary>
    /// The size of a published browser bundle: every file under <paramref name="wwwroot"/> counted once. The <c>.br</c> and <c>.gz</c> copies the publish writes
    /// beside each file are the same bytes compressed, so they are not counted again.
    /// </summary>
    public static long BundleSize(string wwwroot) => Directory.EnumerateFiles(wwwroot, "*", SearchOption.AllDirectories)
        .Where(f => !f.EndsWith(".br", StringComparison.Ordinal) && !f.EndsWith(".gz", StringComparison.Ordinal))
        .Sum(f => new FileInfo(f).Length);

    /// <summary>The findings for a measurement: empty when both numbers are within budget.</summary>
    public IReadOnlyList<Diagnostic> Check(long bundleBytes, long linearMemoryBytes)
    {
        var findings = new List<Diagnostic>();
        if (bundleBytes > MaxBundleBytes)
        {
            findings.Add(new Diagnostic("DNGE0410", $"The published browser bundle is {bundleBytes} bytes, over its budget of {MaxBundleBytes} bytes ({RelativePath}, ADR 0027)."));
        }

        findings.AddRange(CheckMemory(linearMemoryBytes));
        return findings;
    }

    /// <summary>The finding for the linear-memory high-water mark of one Game placement (ADR 0006 budgets both the worker and the same-thread placement): empty when it is within budget.</summary>
    public IReadOnlyList<Diagnostic> CheckMemory(long linearMemoryBytes) =>
        linearMemoryBytes > MaxLinearMemoryBytes
            ? [new Diagnostic("DNGE0411", $"The Game's WebAssembly linear memory reached {linearMemoryBytes} bytes, over its budget of {MaxLinearMemoryBytes} bytes ({RelativePath}, ADR 0006).")]
            : [];

    private static long Positive(JsonElement root, string name)
    {
        if (!root.TryGetProperty(name, out var value) || value.ValueKind != JsonValueKind.Number || !value.TryGetInt64(out var number) || number <= 0)
        {
            throw new FormatException($"{RelativePath}: '{name}' must be a positive whole number.");
        }

        return number;
    }
}
