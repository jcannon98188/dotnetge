using System;
using System.Linq;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Images.Cases;

/// <summary>
/// BC-compressed textures sampled by the Vulkan and Direct3D 12 Backends (ADR 0037). One hand-built block each of BC1, BC3, BC5 and BC7 is drawn as a cell of 4x4 squares (<see cref="BlockTextureScene"/>); the texels are
/// literals worked out from the blocks' layout, so a format a Backend decodes wrongly (a swapped endpoint, a lost alpha, the red and green of BC5 swapped, a BC7 weight off) fails a probe, and the whole picture is held
/// to the golden the Vulkan Backend made. A Device without <c>texture-compression-bc</c> skips the Case: the browser decodes the blocks on the CPU instead and is held to its own Cases (ADR 0037).
/// </summary>
public static class BlockTextureCases
{
    private const string Prefix = "d3d12-";
    private static BlockTextureScene s_scene => Scenes.BlockTextures;

    // Row 3 of BC1 and BC7 are the interpolated colours, which implementations round by a step or two; the rest of the picture is the endpoints, which are exact.
    private const string ProbeName = "bc-textures-probe";

    [Case(ImageCapabilities.Vulkan)]
    public static void The_BC1_texture_samples_its_endpoints_and_the_two_colours_between_them_on_Vulkan() => WithProbes(ImageBackendKind.Vulkan, Bc1Texels);

    [Case(ImageCapabilities.Vulkan)]
    public static void The_BC3_texture_samples_its_colour_and_its_alpha_on_Vulkan() => WithProbes(ImageBackendKind.Vulkan, (pixels, _) => Bc3Texels(pixels));

    [Case(ImageCapabilities.Vulkan)]
    public static void The_BC5_texture_samples_red_and_green_in_the_right_channels_on_Vulkan() => WithProbes(ImageBackendKind.Vulkan, (pixels, _) => Bc5Texels(pixels));

    [Case(ImageCapabilities.Vulkan)]
    public static void The_BC7_texture_samples_its_endpoints_and_an_interpolated_row_on_Vulkan() => WithProbes(ImageBackendKind.Vulkan, Bc7Texels);

    [Case(ImageCapabilities.Vulkan)]
    public static void The_block_textures_match_their_golden() => WithPicture(ImageBackendKind.Vulkan, (pixels, context) => Goldens.AssertMatches(s_scene, pixels, context, ImageTolerances.Load()));

    [Case(ImageCapabilities.D3D12)]
    public static void The_BC1_texture_samples_its_endpoints_and_the_two_colours_between_them_on_Direct3D_12() => WithProbes(ImageBackendKind.D3D12, Bc1Texels);

    [Case(ImageCapabilities.D3D12)]
    public static void The_BC3_texture_samples_its_colour_and_its_alpha_on_Direct3D_12() => WithProbes(ImageBackendKind.D3D12, (pixels, _) => Bc3Texels(pixels));

    [Case(ImageCapabilities.D3D12)]
    public static void The_BC5_texture_samples_red_and_green_in_the_right_channels_on_Direct3D_12() => WithProbes(ImageBackendKind.D3D12, (pixels, _) => Bc5Texels(pixels));

    [Case(ImageCapabilities.D3D12)]
    public static void The_BC7_texture_samples_its_endpoints_and_an_interpolated_row_on_Direct3D_12() => WithProbes(ImageBackendKind.D3D12, Bc7Texels);

    [Case(ImageCapabilities.D3D12)]
    public static void The_block_textures_match_the_Vulkan_golden_on_Direct3D_12() => WithPicture(ImageBackendKind.D3D12, (pixels, context) => Goldens.AssertMatches(s_scene, pixels, context, ImageTolerances.Load(), Prefix));

    private static void WithPicture(ImageBackendKind kind, Action<byte[], ImageContext> check)
    {
        using var context = ImageContext.Open(kind);
        if (!context.Device.Features.Contains(BlockTextureScene.FeatureName))
        {
            Assert.Skip($"{context.Adapter.Name} does not have {BlockTextureScene.FeatureName}, so it cannot sample block textures.");
        }

        check(s_scene.Render(context), context);
    }

    private static void WithProbes(ImageBackendKind kind, Action<byte[], double> check) => WithPicture(kind, (pixels, _) => check(pixels, ImageTolerances.Load()[ProbeName]));

    /// <summary>The picture's texel at the middle of the 4x4 square of texel (<paramref name="x"/>, <paramref name="y"/>) of the texture in cell <paramref name="cell"/>.</summary>
    private static void Texel(byte[] pixels, double tolerance, int cell, int x, int y, Rgba expected, string what) =>
        Probe.Near(pixels, s_scene, (cell * BlockTextureScene.Cell) + (x * 4) + 2, (y * 4) + 2, expected, tolerance, $"texel ({x}, {y}) of the texture in cell {cell}, {what}");

    /// <summary>
    /// BC1: endpoints 0xF800 (red, 255, 0, 0) and 0x001F (blue, 0, 0, 255), the first the larger so the block has four colours and no transparency; the indices are 0 1 0 1 / 1 0 1 0 / 0 0 1 1 / 2 3 2 3, and the colours
    /// 2 and 3 are two thirds red and one third blue (170, 0, 85) and one third red and two thirds blue (85, 0, 170).
    /// </summary>
    private static void Bc1Texels(byte[] pixels, double tolerance)
    {
        Rgba red = new(255, 0, 0, 255), blue = new(0, 0, 255, 255);
        Texel(pixels, 0, 0, 0, 0, red, "index 0");
        Texel(pixels, 0, 0, 1, 0, blue, "index 1");
        Texel(pixels, 0, 0, 2, 0, red, "index 0");
        Texel(pixels, 0, 0, 3, 0, blue, "index 1");
        Texel(pixels, 0, 0, 0, 1, blue, "index 1");
        Texel(pixels, 0, 0, 1, 1, red, "index 0");
        Texel(pixels, 0, 0, 0, 2, red, "index 0");
        Texel(pixels, 0, 0, 3, 2, blue, "index 1");
        Texel(pixels, tolerance, 0, 0, 3, new Rgba(170, 0, 85, 255), "index 2, two thirds of the way to the first endpoint");
        Texel(pixels, tolerance, 0, 1, 3, new Rgba(85, 0, 170, 255), "index 3, one third of the way to the first endpoint");
        Texel(pixels, tolerance, 0, 3, 3, new Rgba(85, 0, 170, 255), "index 3");
    }

    /// <summary>
    /// BC3: alpha endpoints 255 and 0 with the top two rows at the first and the bottom two at the second, and colour endpoints 0x07E0 (green) and 0xFFE0 (yellow) with the odd columns at the second. The colour does not
    /// depend on the alpha: the bottom rows are transparent and still green and yellow.
    /// </summary>
    private static void Bc3Texels(byte[] pixels)
    {
        Texel(pixels, 0, 1, 0, 0, new Rgba(0, 255, 0, 255), "green, opaque");
        Texel(pixels, 0, 1, 1, 0, new Rgba(255, 255, 0, 255), "yellow, opaque");
        Texel(pixels, 0, 1, 2, 1, new Rgba(0, 255, 0, 255), "green, opaque");
        Texel(pixels, 0, 1, 3, 1, new Rgba(255, 255, 0, 255), "yellow, opaque");
        Texel(pixels, 0, 1, 0, 2, new Rgba(0, 255, 0, 0), "green, transparent");
        Texel(pixels, 0, 1, 1, 2, new Rgba(255, 255, 0, 0), "yellow, transparent");
        Texel(pixels, 0, 1, 2, 3, new Rgba(0, 255, 0, 0), "green, transparent");
        Texel(pixels, 0, 1, 3, 3, new Rgba(255, 255, 0, 0), "yellow, transparent");
    }

    /// <summary>BC5: red is 64 in the even columns and 192 in the odd ones, green is 32 in the top two rows and 224 in the bottom two; blue is 0 and alpha 1 as the shader writes them.</summary>
    private static void Bc5Texels(byte[] pixels)
    {
        for (var y = 0; y < 4; y++)
        {
            for (var x = 0; x < 4; x++)
            {
                Texel(pixels, 0, 2, x, y, new Rgba((byte)(x % 2 == 0 ? 64 : 192), (byte)(y < 2 ? 32 : 224), 0, 255), x % 2 == 0 ? "red 64" : "red 192");
            }
        }
    }

    /// <summary>
    /// BC7 in mode 6: the endpoints are (201, 101, 41, 255) and (61, 121, 221, 21), and a texel at interpolation index 0 shows the first and one at 15 the second. The top three rows are a checkerboard of the two with
    /// (0, 0) the first, and the bottom row is index 8, whose weight is 34 of 64: ((64 - 34) * e0 + 34 * e1 + 32) / 64 is (127, 112, 137, 131).
    /// </summary>
    private static void Bc7Texels(byte[] pixels, double tolerance)
    {
        Rgba first = new(201, 101, 41, 255), second = new(61, 121, 221, 21);
        for (var y = 0; y < 3; y++)
        {
            for (var x = 0; x < 4; x++)
            {
                var even = (x + y) % 2 == 0;
                Texel(pixels, 0, 3, x, y, even ? first : second, even ? "the first endpoint" : "the second endpoint");
            }
        }

        for (var x = 0; x < 4; x++)
        {
            Texel(pixels, tolerance, 3, x, 3, new Rgba(127, 112, 137, 131), "index 8, between the endpoints");
        }
    }
}
