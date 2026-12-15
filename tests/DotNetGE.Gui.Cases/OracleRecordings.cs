using System;
using System.IO;
using System.Text.Json;

namespace DotNetGE.Gui.Cases;

/// <summary>The recorded Oracle outputs, the tolerances and the deviation list, read from the assembly's embedded resources (portable to AOT and WASM).</summary>
internal static class OracleRecordings
{
    private const string Marker = "id=\"result\">";

    public static string ReadText(string resource)
    {
        using var stream = typeof(OracleRecordings).Assembly.GetManifestResourceStream(resource)
            ?? throw new InvalidOperationException("Missing embedded resource " + resource);
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    /// <summary>The JSON document of one recorded page (<c>--dump-dom</c> output holding only the result script).</summary>
    public static JsonDocument LoadPage(string fixture)
    {
        var html = ReadText("gui-layout/" + fixture + ".out.html");
        var start = html.IndexOf(Marker, StringComparison.Ordinal);
        if (start < 0)
        {
            throw new InvalidOperationException(fixture + ": the recording has no result script.");
        }

        start += Marker.Length;
        var end = html.IndexOf("</script>", start, StringComparison.Ordinal);
        return JsonDocument.Parse(html.AsMemory(start, end - start));
    }

    public static double Tolerance(string name)
    {
        using var doc = JsonDocument.Parse(ReadText("tolerances.json"));
        return doc.RootElement.GetProperty("tolerances").GetProperty(name).GetProperty("value").GetDouble();
    }
}
