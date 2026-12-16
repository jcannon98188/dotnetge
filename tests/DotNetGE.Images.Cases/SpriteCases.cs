using DotNetGE.Testing.Cases;

namespace DotNetGE.Images.Cases;

/// <summary>
/// The 2D Renderer's sprite scene (ADR 0010, ADR 0020), drawn through the RHI on the Vulkan Backend and read back: the whole picture against a golden the Vulkan reference Backend made, and the
/// things the picture is about against texels worked out from the scene's geometry (see <see cref="SpriteScene"/>), which no golden can drift away from.
/// </summary>
public static class SpriteCases
{
    private static readonly Rgba Red = new(255, 0, 0, 255);
    private static readonly Rgba Green = new(0, 255, 0, 255);
    private static readonly Rgba Blue = new(0, 0, 255, 255);
    private static readonly Rgba Magenta = new(255, 0, 255, 255);
    private static readonly Rgba Cyan = new(0, 255, 255, 255);

    [Case(ImageCapabilities.Vulkan)]
    public static void The_sprite_scene_matches_its_golden()
    {
        using var context = ImageContext.Open();
        var pixels = Scenes.Sprites.Render(context);

        Goldens.AssertMatches(Scenes.Sprites, pixels, context, ImageTolerances.Load());
    }

    /// <summary>
    /// The split image is red on its left and green on its right and covers x 24 to 40 and y 24 to 40, the half boundary at x 32; drawn mirrored at x 88 to 104 and y 4 to 20 the halves swap. Texels are 2 pixels
    /// wide, so every probe is inside a texel and not on a boundary.
    /// </summary>
    [Case(ImageCapabilities.Vulkan)]
    public static void Sprites_are_placed_sampled_and_mirrored_as_the_geometry_says()
    {
        using var context = ImageContext.Open();
        var pixels = Scenes.Sprites.Render(context);
        var scene = Scenes.Sprites;

        Probe.Is(pixels, scene, 2, 2, Blue, "the background is the camera's clear color");
        Probe.Is(pixels, scene, 28, 36, Red, "the left half of the split image");
        Probe.Is(pixels, scene, 36, 36, Green, "the right half of the split image");
        Probe.Is(pixels, scene, 28, 23, Blue, "just above the split image's top edge at y 24");
        Probe.Is(pixels, scene, 23, 36, Blue, "just left of the split image's left edge at x 24");
        Probe.Is(pixels, scene, 40, 36, Blue, "just right of the split image's right edge at x 40");
        Probe.Is(pixels, scene, 92, 12, Green, "the mirrored image has its green half on the left");
        Probe.Is(pixels, scene, 100, 12, Red, "and its red half on the right");
    }

    /// <summary>
    /// The white image at half opacity is drawn after the split image (sort layer 1, though it comes first in the list): over the blue background half of white and half of blue in linear light
    /// is (0.5, 0.5, 1), which the sRGB target stores as (188, 188, 255); over the split image's green half it is (0.5, 1, 0.5), stored as (188, 255, 188). Drawn the other way round the opaque green
    /// would cover it and the second probe would read (0, 255, 0).
    /// </summary>
    [Case(ImageCapabilities.Vulkan)]
    public static void A_translucent_sprite_on_a_higher_sort_layer_blends_over_what_is_below()
    {
        using var context = ImageContext.Open();
        var pixels = Scenes.Sprites.Render(context);
        var scene = Scenes.Sprites;
        var tolerance = ImageTolerances.Load()["sprites-blend-probe"];

        Probe.NearRgb(pixels, scene, 44, 20, new Rgba(188, 188, 255, 255), tolerance, "the white image over the blue background");
        Probe.NearRgb(pixels, scene, 36, 26, new Rgba(188, 255, 188, 255), tolerance, "the white image over the split image's green half");
        Probe.Is(pixels, scene, 28, 26, Red, "the split image's red half, which the white image (from x 32) does not reach");
    }

    /// <summary>
    /// The second camera shows layer 1 only, into the bottom right quarter (x 64 to 128, y 32 to 64) without clearing: the magenta image is there at x 92 to 100, y 44 to 52, and not in the main
    /// camera's picture at the middle (64, 32); the first camera's picture survives; and the cyan image, which reaches above the quarter, stops at its top edge at y 32.
    /// </summary>
    [Case(ImageCapabilities.Vulkan)]
    public static void A_second_camera_draws_its_layer_into_its_viewport_only()
    {
        using var context = ImageContext.Open();
        var pixels = Scenes.Sprites.Render(context);
        var scene = Scenes.Sprites;

        Probe.Is(pixels, scene, 96, 48, Magenta, "the inset camera's magenta image");
        Probe.Is(pixels, scene, 66, 34, Blue, "the inset's own empty corner, left as the main camera cleared it");
        Probe.Is(pixels, scene, 64, 31, Blue, "the main camera does not draw layer 1: the magenta image would be here");
        Probe.Is(pixels, scene, 96, 35, Cyan, "the cyan image inside the viewport");
        Probe.Is(pixels, scene, 96, 31, Blue, "the cyan image is cut at the viewport's top edge, y 32");
        Probe.Is(pixels, scene, 28, 36, Red, "what the main camera drew is still there: the second camera does not clear");
    }
}
