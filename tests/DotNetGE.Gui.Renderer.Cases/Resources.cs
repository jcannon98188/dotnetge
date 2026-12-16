using DotNetGE.Testing.Cases;

namespace DotNetGE.Gui.Renderer.Cases;

/// <summary>The embedded font and tolerances: a NativeAOT or WASM host has no repo to read from.</summary>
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

    /// <summary>Lato, the font the text Cases draw with; the Case is skipped on a developer machine that has not fetched the Oracle cache, and fails in CI (ADR 0020).</summary>
    public static byte[] LatoOrSkip()
    {
        var data = TryRead("fonts/lato-regular");
        if (data is null)
        {
            var message = "The font 'lato-regular' was not embedded: fetch it with 'dotnet run --project eng/Build -- oracles fetch' and rebuild.";
            if (OracleCache.IsCi)
            {
                Assert.Fail("A missing Oracle fails CI (ADR 0020). " + message);
            }

            Assert.Skip("SKIPPED, Oracle missing: " + message);
        }

        return data!;
    }

    /// <summary>A font set holding Lato as font 0.</summary>
    public static GuiFonts Fonts()
    {
        var fonts = new GuiFonts();
        fonts.Add(0, LatoOrSkip());
        return fonts;
    }
}
