using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace DotNetGE.Text.Shaping.Cases;

/// <summary>The embedded fonts, recordings and allowlist: a NativeAOT or WASM host has no repo to read from.</summary>
internal static class Resources
{
    /// <summary>The bytes of an embedded resource, or null when it is not embedded.</summary>
    public static byte[]? TryRead(string name)
    {
        using var stream = typeof(Resources).Assembly.GetManifestResourceStream(name);
        if (stream is null)
        {
            return null;
        }

        var bytes = new byte[stream.Length];
        stream.ReadExactly(bytes);
        return bytes;
    }

    /// <summary>The UTF-8 text of an embedded resource that must exist.</summary>
    public static string ReadText(string name)
    {
        var bytes = TryRead(name) ?? throw new InvalidOperationException("Embedded resource '" + name + "' is missing.");
        return Encoding.UTF8.GetString(bytes);
    }
}

/// <summary>The justified differences from HarfBuzz, parsed from the embedded allowlist.txt.</summary>
internal static class Allowlist
{
    private static readonly Dictionary<string, Dictionary<int, string>> Entries = Parse(Resources.ReadText("allowlist.txt"));

    /// <summary>The allowed line numbers of a recording (for example <c>lato-regular.default</c>), each with its reason.</summary>
    public static Dictionary<int, string> For(string recording) =>
        Entries.TryGetValue(recording, out var lines) ? lines : new Dictionary<int, string>();

    internal static Dictionary<string, Dictionary<int, string>> Parse(string text)
    {
        var result = new Dictionary<string, Dictionary<int, string>>();
        foreach (var raw in HbShapeFormat.Lines(text))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line[0] == '#')
            {
                continue;
            }

            var colon = line.IndexOf(':');
            var space = line.IndexOf(' ');
            if (colon < 0 || space < 0 || space > colon || !int.TryParse(line.AsSpan(space + 1, colon - space - 1), out var number))
            {
                throw new FormatException("Bad allowlist entry (expected '<recording> <line>: <reason>'): " + line);
            }

            var reason = line[(colon + 1)..].Trim();
            if (reason.Length == 0)
            {
                throw new FormatException("An allowlist entry needs a reason: " + line);
            }

            var recording = line[..space];
            if (!result.TryGetValue(recording, out var lines))
            {
                result[recording] = lines = new Dictionary<int, string>();
            }

            lines[number] = reason;
        }

        return result;
    }
}
