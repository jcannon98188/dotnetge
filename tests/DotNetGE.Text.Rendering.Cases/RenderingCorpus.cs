using System;
using System.IO;
using System.Text;

namespace DotNetGE.Text.Rendering.Cases;

/// <summary>The embedded fonts and recordings: a NativeAOT or WASM host has no repo to read from.</summary>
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

/// <summary>
/// What the FreeType recording covers: four OFL fonts (three TrueType, one CFF), three integer pixel sizes and a set of characters that includes
/// round, straight and diagonal shapes, counters, composite accented glyphs and symbols.
/// </summary>
internal static class RasterCorpus
{
    /// <summary>The fonts, by embedded name; each maps to its file in the Oracle cache.</summary>
    public static readonly (string Name, string CacheFile)[] Fonts =
    [
        ("gentium-plus-regular", "font-gentium-plus-regular/GentiumPlus-Regular.ttf"),
        ("lato-regular", "font-lato-regular/Lato-Regular.ttf"),
        ("source-sans-3-regular", "font-source-sans-3-regular/SourceSans3-Regular.otf"),
        ("spectral-regular", "font-spectral-regular/Spectral-Regular.ttf"),
    ];

    /// <summary>The pixel sizes. Integer sizes only: FreeType rounds fractional sizes of some fonts to whole pixels, and the atlas draws any size the same way.</summary>
    public static readonly int[] Sizes = [12, 20, 36];

    /// <summary>The characters, as a string of BMP code points.</summary>
    public const string Characters = "AaBgHjMOQRsy&@%1éÅ";

    /// <summary>The path of the recording in the repo, relative to the repo root.</summary>
    public const string RecordingPath = "tests/recordings/freetype/rasters.txt";

    /// <summary>Finds a repo root by walking up from <paramref name="start"/> to the folder that holds DotNetGE.slnx.</summary>
    public static string FindRepoRoot(string start)
    {
        for (var dir = new DirectoryInfo(start); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "DotNetGE.slnx")))
            {
                return dir.FullName;
            }
        }

        throw new InvalidOperationException("DotNetGE.slnx was not found above " + start + ".");
    }
}
