using DotNetGE.Testing.Cases;

namespace DotNetGE.Images.Cases;

/// <summary>
/// The first end-to-end rendering slice (ADR 0008, ADR 0009, ADR 0020): a triangle from a WGSL shader compiled by our own Shader Compiler, drawn through the RHI on the Vulkan
/// Backend and read back. The shape is checked against probes worked out by hand and against a golden the Vulkan reference Backend made.
/// </summary>
public static class TriangleCases
{
    [Case(ImageCapabilities.Vulkan)]
    public static void The_triangle_matches_its_golden()
    {
        using var context = ImageContext.Open();
        var pixels = Scenes.Triangle.Render(context);

        Goldens.AssertMatches(Scenes.Triangle, pixels, context, ImageTolerances.Load());
    }

    /// <summary>
    /// The triangle's apex is the top of the picture: WebGPU's clip space has +Y up and the first row of a readback is the top row. Vulkan's own clip space has +Y down, so a Backend
    /// that forgot to flip it would draw the triangle upside down. The expected texels are literals worked out from the vertices: apex (0, 0.8) is pixel (32, 6.4), base corners
    /// (-0.7, -0.6) and (0.6, -0.5) are pixels (9.6, 51.2) and (51.2, 48) of the 64 by 64 target.
    /// </summary>
    [Case(ImageCapabilities.Vulkan)]
    public static void The_triangle_points_up_with_the_first_row_at_the_top()
    {
        using var context = ImageContext.Open();
        var pixels = Scenes.Triangle.Render(context);

        Probe.Is(pixels, Scenes.Triangle, 32, 12, Scenes.TriangleColor, "just below the apex, inside the triangle");
        Probe.Is(pixels, Scenes.Triangle, 30, 35, Scenes.TriangleColor, "the middle of the triangle");
        Probe.Is(pixels, Scenes.Triangle, 32, 2, Scenes.BackgroundColor, "above the apex");
        Probe.Is(pixels, Scenes.Triangle, 32, 56, Scenes.BackgroundColor, "below the base, where an upside-down triangle would have its apex");
        Probe.Is(pixels, Scenes.Triangle, 2, 2, Scenes.BackgroundColor, "the top-left corner");
        Probe.Is(pixels, Scenes.Triangle, 61, 61, Scenes.BackgroundColor, "the bottom-right corner");
    }

    [Case(ImageCapabilities.Vulkan)]
    public static void The_interpolated_triangle_matches_its_golden()
    {
        using var context = ImageContext.Open();
        var pixels = Scenes.ColoredTriangle.Render(context);

        Goldens.AssertMatches(Scenes.ColoredTriangle, pixels, context, ImageTolerances.Load());
    }

    /// <summary>
    /// The fragment stage receives the corner colors interpolated across the triangle. The texel (30, 35) has its center at clip (-0.046875, -0.109375), whose barycentric weights
    /// worked out by hand from the vertices (0, 0.8), (-0.7, -0.6), (0.6, -0.5) are 0.32714 (red apex), 0.34661 (green) and 0.32625 (blue): 83.4, 88.4 and 83.2 of 255.
    /// The texel (32, 8) has weights 0.95036, 0.0109 and 0.0387: 242.4, 2.8 and 9.9 of 255.
    /// </summary>
    [Case(ImageCapabilities.Vulkan)]
    public static void The_interpolated_triangle_blends_the_corner_colors_by_barycentric_weights()
    {
        using var context = ImageContext.Open();
        var pixels = Scenes.ColoredTriangle.Render(context);
        var tolerance = ImageTolerances.Load()["colored-triangle-probe"];

        Probe.Near(pixels, Scenes.ColoredTriangle, 30, 35, new Rgba(83, 88, 83, 255), tolerance, "near the centroid, where the three colors weigh about equally");
        Probe.Near(pixels, Scenes.ColoredTriangle, 32, 8, new Rgba(242, 3, 10, 255), tolerance, "just below the apex, where red weighs 0.95036");
        Probe.Is(pixels, Scenes.ColoredTriangle, 2, 2, Scenes.ColoredTriangle.Background, "outside the triangle, the clear color");
    }
}
