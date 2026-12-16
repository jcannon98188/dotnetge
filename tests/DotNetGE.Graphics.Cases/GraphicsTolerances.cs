using System;
using System.Text.Json;

namespace DotNetGE.Graphics.Cases;

/// <summary>The named tolerances of this suite (ADR 0020), read from the embedded <c>tolerances.json</c>; the file records the reason beside each value.</summary>
internal static class GraphicsTolerances
{
    public static double Get(string name)
    {
        using var stream = typeof(GraphicsTolerances).Assembly.GetManifestResourceStream("tolerances.json")
            ?? throw new InvalidOperationException("Missing embedded resource tolerances.json");
        using var doc = JsonDocument.Parse(stream);
        return doc.RootElement.GetProperty("tolerances").GetProperty(name).GetProperty("value").GetDouble();
    }
}
