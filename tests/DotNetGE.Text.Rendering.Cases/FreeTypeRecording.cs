using System;
using System.Collections.Generic;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace DotNetGE.Text.Rendering.Cases;

/// <summary>One recorded FreeType glyph raster: the bitmap of a character of a font at a pixel size.</summary>
internal sealed record RecordedGlyph(string Font, int PixelSize, int CodePoint, int GlyphIndex, int Left, int Top, int Width, int Height, byte[] Pixels);

/// <summary>
/// The Recorded Oracle Output of FreeType (ADR 0020), a text file the Host's <c>record-freetype</c> command writes from the live library. Its
/// header names the FreeType version and the hash of every font it was recorded from, and the hash of the body, so a hand edit, a font
/// that changed and a recording from another FreeType are each caught by a Case instead of passing silently.
/// </summary>
internal sealed class FreeTypeRecording
{
    public const string Title = "# DotNetGE FreeType raster recording v1";

    private FreeTypeRecording(string version, Dictionary<string, string> fontHashes, string bodyHash, string computedBodyHash, List<RecordedGlyph> glyphs)
    {
        Version = version;
        FontHashes = fontHashes;
        BodyHash = bodyHash;
        ComputedBodyHash = computedBodyHash;
        Glyphs = glyphs;
    }

    /// <summary>The FreeType version the recording was made with, such as <c>2.13.2</c>.</summary>
    public string Version { get; }

    /// <summary>The SHA-256 of each font's bytes, by font name.</summary>
    public Dictionary<string, string> FontHashes { get; }

    /// <summary>The body hash the header claims.</summary>
    public string BodyHash { get; }

    /// <summary>The body hash computed from the glyph lines.</summary>
    public string ComputedBodyHash { get; }

    /// <summary>The recorded glyphs.</summary>
    public List<RecordedGlyph> Glyphs { get; }

    public static string Sha256(ReadOnlySpan<byte> data) => Convert.ToHexStringLower(SHA256.HashData(data));

    public static string FormatGlyph(RecordedGlyph g)
    {
        var text = new StringBuilder();
        text.Append("g ").Append(g.Font).Append(' ').Append(g.PixelSize).Append(' ').Append(g.CodePoint).Append(' ').Append(g.GlyphIndex).Append(' ')
            .Append(g.Left).Append(' ').Append(g.Top).Append(' ').Append(g.Width).Append(' ').Append(g.Height).Append(' ').Append(g.Pixels.Length == 0 ? "-" : Convert.ToHexStringLower(g.Pixels));
        return text.ToString();
    }

    public static FreeTypeRecording Parse(string text)
    {
        var version = string.Empty;
        var fontHashes = new Dictionary<string, string>(StringComparer.Ordinal);
        var bodyHash = string.Empty;
        var glyphs = new List<RecordedGlyph>();
        var body = new StringBuilder();
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.TrimEnd('\r');
            if (line.Length == 0)
            {
                continue;
            }

            if (line[0] == '#')
            {
                var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length == 3 && parts[1] == "freetype")
                {
                    version = parts[2];
                }
                else if (parts.Length == 4 && parts[1] == "font" && parts[0] == "#")
                {
                    fontHashes[parts[2]] = parts[3];
                }
                else if (parts.Length == 3 && parts[1] == "body-sha256")
                {
                    bodyHash = parts[2];
                }

                continue;
            }

            body.Append(line).Append('\n');
            var f = line.Split(' ');
            if (f.Length != 10 || f[0] != "g")
            {
                throw new FormatException("Bad FreeType recording line: " + line);
            }

            var width = int.Parse(f[7], CultureInfo.InvariantCulture);
            var height = int.Parse(f[8], CultureInfo.InvariantCulture);
            var pixels = f[9] == "-" ? [] : Convert.FromHexString(f[9]);
            if (pixels.Length != width * height)
            {
                throw new FormatException("A recorded bitmap does not have width * height pixels: " + line[..Math.Min(line.Length, 60)]);
            }

            glyphs.Add(new RecordedGlyph(
                f[1],
                int.Parse(f[2], CultureInfo.InvariantCulture),
                int.Parse(f[3], CultureInfo.InvariantCulture),
                int.Parse(f[4], CultureInfo.InvariantCulture),
                int.Parse(f[5], CultureInfo.InvariantCulture),
                int.Parse(f[6], CultureInfo.InvariantCulture),
                width,
                height,
                pixels));
        }

        return new FreeTypeRecording(version, fontHashes, bodyHash, Sha256(Encoding.UTF8.GetBytes(body.ToString())), glyphs);
    }
}
