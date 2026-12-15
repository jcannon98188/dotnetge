using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace DotNetGE.Testing.Cases;

/// <summary>
/// A tolerance file beside a test (ADR 0020): <c>{ "tolerances": { "name": { "value": 0.001, "reason": "..." } } }</c>. A Case reads its
/// tolerance by name and passes it to <see cref="Assert.Near(double, double, double, string?)"/>. The rule that loosening needs a recorded
/// reason is enforced by <c>eng/Build</c> (<c>oracles check-tolerances</c>), not here. CoreCLR dev and CI use; AOT and WASM suites embed their values.
/// </summary>
public sealed class ToleranceFile
{
    private readonly Dictionary<string, double> _values;

    private ToleranceFile(Dictionary<string, double> values)
    {
        _values = values;
    }

    /// <summary>The tolerance called <paramref name="name"/>; fails the Case when the file has none.</summary>
    public double this[string name] =>
        _values.TryGetValue(name, out var value)
            ? value
            : throw new CaseAssertionException($"No tolerance named '{name}' in the tolerance file; it has: {string.Join(", ", _values.Keys)}.");

    /// <summary>Reads a tolerance file.</summary>
    public static ToleranceFile Load(string path)
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(path));
        var values = new Dictionary<string, double>(System.StringComparer.Ordinal);
        foreach (var entry in doc.RootElement.GetProperty("tolerances").EnumerateObject())
        {
            values[entry.Name] = entry.Value.GetProperty("value").GetDouble();
        }

        return new ToleranceFile(values);
    }
}
