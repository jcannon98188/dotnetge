using System;
using System.Numerics;
using DotNetGE.Rhi;

namespace Stress2D.Presentation;

/// <summary>
/// The colour space the stress demo is drawn for, the same matter as Crate Dash's (engine-v1-build/59): the engine's shaders write linear values and every Backend's surface is a plain UNORM format that stores them as they
/// are, so for such a target the clear colour, the atlas texels, the tints and the Particles' colours are given the values the sRGB transfer function would have stored. A target that does encode (the Cases' <c>Rgba8UnormSrgb</c>)
/// is drawn with the colours as they are.
/// </summary>
public static class StressColors
{
    /// <summary>True when a target of <paramref name="format"/> encodes the linear values the shaders write (an sRGB format).</summary>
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
    /// The 8-bit channel value to store in a texture that the sampler decodes from sRGB, so that a target that does not encode shows <paramref name="wanted"/>: the encoding of it, rounded.
    /// </summary>
    public static byte PreEncode(byte wanted) => (byte)Math.Clamp((int)MathF.Round(Encode(wanted / 255f) * 255f), 0, 255);
}
