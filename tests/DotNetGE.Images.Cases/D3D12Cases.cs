using DotNetGE.Testing.Cases;

namespace DotNetGE.Images.Cases;

/// <summary>
/// The same scenes on the Direct3D 12 Backend (ADR 0008, ADR 0009, ADR 0020): the WGSL is lowered to DXIL by our managed DXIL backend, drawn through the RHI on WARP (or the
/// adapter <c>DOTNETGE_IMAGE_ADAPTER</c> names) and read back. Each picture must match the golden the Vulkan reference Backend made within the <c>d3d12-</c> tolerances of
/// <c>tolerances.json</c>, and the hand-worked probes must hold, so a Backend that flipped the picture or mis-interpolated cannot pass by agreeing with a wrong golden.
/// </summary>
public static class D3D12Cases
{
    private const string Prefix = "d3d12-";

    [Case(ImageCapabilities.D3D12)]
    public static void The_triangle_matches_the_Vulkan_golden()
    {
        using var context = ImageContext.Open(ImageBackendKind.D3D12);
        var pixels = Scenes.Triangle.Render(context);

        Goldens.AssertMatches(Scenes.Triangle, pixels, context, ImageTolerances.Load(), Prefix);
    }

    /// <summary>The apex is the top of the picture: Direct3D's clip space has +Y up like WebGPU's and the first row of a readback is the top row, so no flip is wanted.</summary>
    [Case(ImageCapabilities.D3D12)]
    public static void The_triangle_points_up_with_the_first_row_at_the_top()
    {
        using var context = ImageContext.Open(ImageBackendKind.D3D12);
        var pixels = Scenes.Triangle.Render(context);

        Probe.Is(pixels, Scenes.Triangle, 32, 12, Scenes.TriangleColor, "just below the apex, inside the triangle");
        Probe.Is(pixels, Scenes.Triangle, 30, 35, Scenes.TriangleColor, "the middle of the triangle");
        Probe.Is(pixels, Scenes.Triangle, 32, 2, Scenes.BackgroundColor, "above the apex");
        Probe.Is(pixels, Scenes.Triangle, 32, 56, Scenes.BackgroundColor, "below the base, where an upside-down triangle would have its apex");
        Probe.Is(pixels, Scenes.Triangle, 2, 2, Scenes.BackgroundColor, "the top-left corner");
        Probe.Is(pixels, Scenes.Triangle, 61, 61, Scenes.BackgroundColor, "the bottom-right corner");
    }

    [Case(ImageCapabilities.D3D12)]
    public static void The_interpolated_triangle_matches_the_Vulkan_golden()
    {
        using var context = ImageContext.Open(ImageBackendKind.D3D12);
        var pixels = Scenes.ColoredTriangle.Render(context);

        Goldens.AssertMatches(Scenes.ColoredTriangle, pixels, context, ImageTolerances.Load(), Prefix);
    }

    /// <summary>The same barycentric texels as the Vulkan Case, worked out by hand in <see cref="TriangleCases"/>.</summary>
    [Case(ImageCapabilities.D3D12)]
    public static void The_interpolated_triangle_blends_the_corner_colors_by_barycentric_weights()
    {
        using var context = ImageContext.Open(ImageBackendKind.D3D12);
        var pixels = Scenes.ColoredTriangle.Render(context);
        var tolerance = ImageTolerances.Load()["colored-triangle-probe"];

        Probe.Near(pixels, Scenes.ColoredTriangle, 30, 35, new Rgba(83, 88, 83, 255), tolerance, "near the centroid, where the three colors weigh about equally");
        Probe.Near(pixels, Scenes.ColoredTriangle, 32, 8, new Rgba(242, 3, 10, 255), tolerance, "just below the apex, where red weighs 0.95036");
        Probe.Is(pixels, Scenes.ColoredTriangle, 2, 2, Scenes.ColoredTriangle.Background, "outside the triangle, the clear color");
    }

    [Case(ImageCapabilities.D3D12)]
    public static void Bitmap_text_matches_the_Vulkan_golden()
    {
        using var context = ImageContext.Open(ImageBackendKind.D3D12);
        var pixels = Scenes.TextBitmap.Render(context);

        Goldens.AssertMatches(Scenes.TextBitmap, pixels, context, ImageTolerances.Load(), Prefix);
    }

    [Case(ImageCapabilities.D3D12)]
    public static void Mtsdf_text_matches_the_Vulkan_golden()
    {
        using var context = ImageContext.Open(ImageBackendKind.D3D12);
        var pixels = Scenes.TextMtsdf.Render(context);

        Goldens.AssertMatches(Scenes.TextMtsdf, pixels, context, ImageTolerances.Load(), Prefix);
    }
}
