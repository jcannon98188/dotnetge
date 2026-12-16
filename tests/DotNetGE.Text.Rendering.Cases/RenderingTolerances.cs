using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.Json;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Text.Rendering.Cases;

/// <summary>
/// The named tolerances of the suite, read from the embedded tolerances.json (the same file the <c>check-tolerances</c> ratchet of ADR 0020 reads
/// from the repo: a value may only tighten, and every value carries its reason). Embedded because a NativeAOT or WASM host has no repo to read.
/// </summary>
internal static class RenderingTolerances
{
    private static readonly Lazy<Dictionary<string, double>> Values = new(Load);

    public static double Get(string name) =>
        Values.Value.TryGetValue(name, out var value)
            ? value
            : throw new CaseAssertionException("No tolerance named '" + name + "' in tolerances.json; it has: " + string.Join(", ", Values.Value.Keys) + ".");

    private static Dictionary<string, double> Load()
    {
        using var doc = JsonDocument.Parse(Resources.ReadText("tolerances.json"));
        var values = new Dictionary<string, double>(StringComparer.Ordinal);
        foreach (var entry in doc.RootElement.GetProperty("tolerances").EnumerateObject())
        {
            values[entry.Name] = entry.Value.GetProperty("value").GetDouble();
        }

        return values;
    }

    /// <summary>Formats a measurement for a failure message.</summary>
    public static string F(double v) => v.ToString("0.###", CultureInfo.InvariantCulture);
}
