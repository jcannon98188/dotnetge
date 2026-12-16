using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.Json;
using DotNetGE.Testing.Cases;
using DotNetGE.Text.Fonts;
using DotNetGE.Text.Layout;
using DotNetGE.Text.Shaping;

namespace DotNetGE.Text.Editing.Cases;

/// <summary>The embedded font, recording and allowlist: a NativeAOT or WASM host has no repo to read from.</summary>
internal static class Resources
{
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

    public static string ReadText(string name)
    {
        var bytes = TryRead(name) ?? throw new InvalidOperationException("Embedded resource '" + name + "' is missing.");
        return Encoding.UTF8.GetString(bytes);
    }
}

/// <summary>The font and layout the editing Cases use: Lato Regular at 20 px, as the Chromium page does, laid out for a width.</summary>
internal sealed class EditFonts : IFontProvider
{
    /// <summary>The font id the Cases' styles name.</summary>
    public const ulong Lato = 1;

    /// <summary>The font size the oracle page uses.</summary>
    public const float Size = 20f;

    private static EditFonts? s_shared;
    private readonly FontFace _face;
    private readonly Dictionary<FontFace, Shaper> _shapers = [];

    private EditFonts(FontFace face) => _face = face;

    public static EditFonts Load()
    {
        if (s_shared is { } shared)
        {
            return shared;
        }

        var bytes = Resources.TryRead("fonts/lato-regular");
        if (bytes is null)
        {
            Assert.Skip("The font 'lato-regular' is not embedded; fetch it with `oracles fetch`.");
        }

        return s_shared = new EditFonts(FontFace.Parse(bytes!));
    }

    public FontFace? GetFont(ulong font) => font == Lato ? _face : null;

    /// <summary>The layout of a plain text at the oracle page's style for a width in pixels.</summary>
    public TextLayout Layout(string text, float width) =>
        TextLayoutBuilder.Build(new DotNetGE.Ecs.TextValue(text), TextStyle.Plain(Lato, Size), width, this, _shapers);
}

/// <summary>One scenario of the recorded Chromium run: a text, the operations applied to it and the (anchor, focus, text) after each, with the initial state first.</summary>
internal sealed record Scenario(string Id, string Text, float Width, string[] Ops, (int Anchor, int Focus, string Text)[] Trace);

/// <summary>The recorded Chromium Oracle output (<c>tests/recordings/text-edit/text-edit.out.html</c>), parsed.</summary>
internal static class ChromiumRecording
{
    private const string Marker = "id=\"result\">";
    private static Scenario[]? s_scenarios;

    public static Scenario[] Scenarios => s_scenarios ??= Parse(Resources.ReadText("text-edit.out.html"));

    private static Scenario[] Parse(string html)
    {
        var start = html.IndexOf(Marker, StringComparison.Ordinal);
        if (start < 0)
        {
            throw new InvalidOperationException("The recording has no result script.");
        }

        start += Marker.Length;
        var end = html.IndexOf("</script>", start, StringComparison.Ordinal);
        using var doc = JsonDocument.Parse(html.AsMemory(start, end - start));
        var list = new List<Scenario>();
        foreach (var s in doc.RootElement.GetProperty("scenarios").EnumerateArray())
        {
            var ops = new List<string>();
            foreach (var op in s.GetProperty("ops").EnumerateArray())
            {
                ops.Add(op.GetString()!);
            }

            var trace = new List<(int, int, string)>();
            foreach (var step in s.GetProperty("trace").EnumerateArray())
            {
                trace.Add((step[0].GetInt32(), step[1].GetInt32(), step[2].GetString()!));
            }

            list.Add(new Scenario(s.GetProperty("id").GetString()!, s.GetProperty("text").GetString()!, s.GetProperty("width").GetSingle(), [.. ops], [.. trace]));
        }

        return [.. list];
    }
}
