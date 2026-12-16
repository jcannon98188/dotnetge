using System;
using System.Numerics;
using DotNetGE.Rhi;

namespace CrateDash.Presentation;

/// <summary>
/// The colour space Crate Dash is drawn for (engine-v1-build/59). The engine's shaders write linear colour values and sample sRGB textures decoded, so a target that is an sRGB format stores them encoded, which is what a
/// display wants; the surface every Backend presents to is a plain UNORM format (<c>Bgra8Unorm</c>), which stores them as they are, and a picture made for the first looks dark on the second. For a target that does not encode,
/// the picture is made with the encoding done by hand: the art's texels, the sky, the HUD's Theme and the sparks are given the values the sRGB transfer function would have stored, so the picture a window shows is the picture
/// the sRGB golden shows.
/// </summary>
public static class CrateDashColors
{
    /// <summary>True when a target of <paramref name="format"/> encodes the linear values the shaders write (an sRGB format), so the colours are drawn as they are.</summary>
    public static bool Encodes(TextureFormat format) => format is TextureFormat.Rgba8UnormSrgb or TextureFormat.Bgra8UnormSrgb;

    /// <summary>The sRGB transfer function of one linear channel in 0 to 1.</summary>
    public static float Encode(float linear)
    {
        var c = Math.Clamp(linear, 0f, 1f);
        return c <= 0.0031308f ? 12.92f * c : (1.055f * MathF.Pow(c, 1f / 2.4f)) - 0.055f;
    }

    /// <summary>The colour with its red, green and blue encoded; alpha is coverage and stays.</summary>
    public static Vector4 Encode(Vector4 linear) => new(Encode(linear.X), Encode(linear.Y), Encode(linear.Z), linear.W);

    /// <summary>
    /// The 8-bit channel value to store in a texture that the sampler decodes from sRGB, so that the sampler hands the shader <paramref name="wanted"/> over 255 and a target that does not encode shows
    /// <paramref name="wanted"/>: the encoding of it, rounded.
    /// </summary>
    public static byte PreEncode(byte wanted) => (byte)Math.Clamp((int)MathF.Round(Encode(wanted / 255f) * 255f), 0, 255);
}
