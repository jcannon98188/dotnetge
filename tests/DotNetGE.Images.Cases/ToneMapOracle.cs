using System;
using System.Numerics;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Images.Cases;

/// <summary>
/// What the 3D Renderer's tone-mapping resolve makes of light (ADR 0036), worked out in double precision on the CPU: the exposure scales the light by 2 to the power of its stops, Krzysztof Narkowicz's fit of
/// the ACES filmic curve maps each channel into 0 to 1, and the sRGB target stores that through the sRGB transfer function. The image Cases use it to say what a surface lit to a known linear colour should
/// look like, so a probe stands on the curve and not on a golden that could have drifted with it.
/// </summary>
internal static class ToneMapOracle
{
    /// <summary>The fit of the ACES curve at <paramref name="light"/>: 0 stays 0, and from about 16 up it is 1.</summary>
    public static double Aces(double light)
    {
        var mapped = (light * ((2.51 * light) + 0.03)) / ((light * ((2.43 * light) + 0.59)) + 0.14);
        return Math.Clamp(mapped, 0, 1);
    }

    /// <summary>The light after <paramref name="stops"/> stops of exposure.</summary>
    public static double Exposed(double light, double stops) => light * Math.Pow(2, stops);

    /// <summary>The 8-bit value an sRGB target stores for <paramref name="linear"/>, a value between 0 and 1 in linear light.</summary>
    public static byte Srgb(double linear)
    {
        var encoded = linear <= 0.0031308 ? 12.92 * linear : (1.055 * Math.Pow(linear, 1 / 2.4)) - 0.055;
        return (byte)Math.Round(Math.Clamp(encoded, 0, 1) * 255);
    }

    /// <summary>The texel an opaque surface lit to the linear colour <paramref name="light"/> ends up as when the camera's exposure is <paramref name="stops"/> stops.</summary>
    public static Rgba Stored(Vector3 light, double stops = 0) =>
        new(Srgb(Aces(Exposed(light.X, stops))), Srgb(Aces(Exposed(light.Y, stops))), Srgb(Aces(Exposed(light.Z, stops))), 255);

    /// <summary>The texel of grey light of strength <paramref name="light"/>.</summary>
    public static Rgba StoredGrey(double light, double stops = 0)
    {
        var value = Srgb(Aces(Exposed(light, stops)));
        return new Rgba(value, value, value, 255);
    }

    /// <summary>The oracle against values of the curve worked out by hand, so a probe that stands on the oracle stands on the curve and not on a transcription error.</summary>
    public static void AssertHandWorked()
    {
        // 0.18, the grey of a photographer's card: 0.18 * (2.51 * 0.18 + 0.03) = 0.18 * 0.4818 = 0.086724 over 0.18 * (2.43 * 0.18 + 0.59) + 0.14 = 0.18 * 1.0274 + 0.14 = 0.324932, so 0.26689.
        Assert.Near(0.26689, Aces(0.18), 1e-4, "ACES at 0.18");

        // 1: (2.51 + 0.03) over (2.43 + 0.59 + 0.14) = 2.54 over 3.16 = 0.80380.
        Assert.Near(0.80380, Aces(1), 1e-4, "ACES at 1");
        Assert.Equal(0.0, Aces(0), "ACES keeps black black");
        Assert.Equal(1.0, Aces(100), "the curve is capped at 1 and brighter light is white");

        // The target stores linear 0.5 as 188 (sRGB 0.7354 * 255 = 187.5) and linear 1 as 255.
        Assert.Equal((byte)188, Srgb(0.5), "sRGB of 0.5");
        Assert.Equal((byte)255, Srgb(1), "sRGB of 1");
        Assert.Equal(1.0, Exposed(0.25, 2), "two stops are four times the light");
        Assert.Equal(0.125, Exposed(0.25, -1), "minus one stop halves it");
    }
}
