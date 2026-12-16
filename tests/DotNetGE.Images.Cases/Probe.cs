using System;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Images.Cases;

/// <summary>Checks single texels against literal colors worked out by hand, which no golden can drift away from.</summary>
internal static class Probe
{
    /// <summary>Reads the texel at (<paramref name="x"/>, <paramref name="y"/>), the first row being the top of the picture.</summary>
    public static Rgba At(byte[] pixels, Scene scene, int x, int y)
    {
        Assert.True(x >= 0 && x < scene.Width && y >= 0 && y < scene.Height, $"probe ({x}, {y}) is outside the {scene.Width} by {scene.Height} picture");
        var at = (y * scene.Width + x) * 4;
        return new Rgba(pixels[at], pixels[at + 1], pixels[at + 2], pixels[at + 3]);
    }

    /// <summary>Asserts that every channel of the texel is within <paramref name="tolerance"/> (a named tolerance, in channel steps of 0 to 255) of <paramref name="expected"/>.</summary>
    public static void Near(byte[] pixels, Scene scene, int x, int y, Rgba expected, double tolerance, string what)
    {
        var actual = At(pixels, scene, x, y);
        Assert.True(
            Math.Abs(actual.R - expected.R) <= tolerance && Math.Abs(actual.G - expected.G) <= tolerance && Math.Abs(actual.B - expected.B) <= tolerance && Math.Abs(actual.A - expected.A) <= tolerance,
            $"{scene.Name} at ({x}, {y}), {what}: the texel is {actual} but should be {expected} within {tolerance} per channel");
    }

    /// <summary>Like <see cref="Near"/> but looks at the colour channels only, for texels that were blended (what the blend leaves in alpha is not what the Case is about).</summary>
    public static void NearRgb(byte[] pixels, Scene scene, int x, int y, Rgba expected, double tolerance, string what)
    {
        var actual = At(pixels, scene, x, y);
        Assert.True(
            Math.Abs(actual.R - expected.R) <= tolerance && Math.Abs(actual.G - expected.G) <= tolerance && Math.Abs(actual.B - expected.B) <= tolerance,
            $"{scene.Name} at ({x}, {y}), {what}: the texel is {actual} but should be {expected} in red, green and blue within {tolerance} per channel");
    }

    /// <summary>Asserts that the texel is exactly <paramref name="expected"/>.</summary>
    public static void Is(byte[] pixels, Scene scene, int x, int y, Rgba expected, string what)
    {
        var actual = At(pixels, scene, x, y);
        Assert.True(actual == expected, $"{scene.Name} at ({x}, {y}), {what}: the texel is {actual} but should be {expected}");
    }
}
