using DotNetGE.Renderer2D;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Images.Cases;

/// <summary>
/// The 2D Renderer's lit scene (ADR 0010, ADR 0020), drawn through the RHI on the Vulkan Backend and read back: the whole picture against a golden the Vulkan reference Backend made, and single
/// pixels against colours worked out from the lighting model by hand (see <see cref="LitScene"/>), which no golden can drift away from.
/// </summary>
public static class LitCases
{
    private static readonly LitScene Scene = new();

    [Case(ImageCapabilities.Vulkan)]
    public static void The_lit_scene_matches_its_golden()
    {
        using var context = ImageContext.Open();
        var pixels = Scene.Render(context);

        Goldens.AssertMatches(Scene, pixels, context, ImageTolerances.Load());
    }

    [Case(ImageCapabilities.Vulkan)]
    public static void The_lit_sprite_shader_compiles_with_our_shader_compiler()
    {
        var spirv = Shaders.SpirvOf("lit-sprites", LitSpriteShader.Wgsl);

        Assert.True(spirv.Length > 0 && spirv.Length % 4 == 0, $"the lit sprite shader compiled to {spirv.Length} bytes, which is not a SPIR-V module");
    }

    /// <summary>
    /// With no lighting the lit renderer draws the sprites' own colours: the white floor and the orange crate (sRGB 255, 128, 0), the crate at x 28 to 36 and y 38 to 42.
    /// </summary>
    [Case(ImageCapabilities.Vulkan)]
    public static void Without_lighting_the_sprites_keep_their_own_colors()
    {
        using var context = ImageContext.Open();
        var pixels = Scene.Render(context, lit: false, casters: false);

        Probe.Is(pixels, Scene, 2, 62, new Rgba(255, 255, 255, 255), "the floor far from every light");
        Probe.Is(pixels, Scene, 12, 12, new Rgba(255, 255, 255, 255), "the floor where the red light is");
        Probe.Is(pixels, Scene, 32, 40, new Rgba(255, 128, 0, 255), "the crate");
    }

    /// <summary>
    /// A fragment out of every light's reach has the ambient colour, 0.1 in linear light, which the sRGB target stores as 89 (0.1 encodes to 89.5 and the Backend may round either way). The red light's
    /// pixel, 0.0884 units from it, is 1 - 0.0078 / 6.25 = 0.99875 squared = 0.9975 of its colour, plus the ambient colour, which clamps red to 255. The falloff pixel is 1.3139 units away: 1 - 1.7266 / 6.25
    /// = 0.72375, squared 0.52381, plus 0.1 is 0.62381 in linear red, stored as 207.
    /// </summary>
    [Case(ImageCapabilities.Vulkan)]
    public static void A_point_light_adds_its_color_by_the_distance_squared_falloff()
    {
        using var context = ImageContext.Open();
        var pixels = Scene.Render(context);
        var tolerance = ImageTolerances.Load()["lit-probe"];

        Probe.Near(pixels, Scene, 2, 62, new Rgba(89, 89, 89, 255), tolerance, "far from every light: the ambient colour");
        Probe.Near(pixels, Scene, 12, 12, new Rgba(255, 89, 89, 255), tolerance, "at the red light: its colour at full strength over the ambient colour");
        Probe.Near(pixels, Scene, 22, 12, new Rgba(207, 89, 89, 255), tolerance, "a pixel 1.31 units from the red light, 0.52 of its strength");
    }

    /// <summary>
    /// The blue spot light at (2.5, 3.5) points down. On its axis 2.06 units away it is inside the inner cone, so it adds (1 - 4.2578 / 16) squared = 0.5386 of its colour: 0.6386 linear blue with the ambient
    /// colour, stored as 209. A pixel to its left at the same distance is at nearly 90 degrees to its axis, outside the outer cone of 0.6 radians, so it gets the ambient colour only. A pixel 1.0625 left and
    /// 1.9375 below the light is at 0.502 radians to the axis, between the cones: its cone factor is (cos 0.502 - cos 0.6) / (cos 0.2 - cos 0.6) = (0.8768 - 0.8253) / (0.9801 - 0.8253) = 0.3328, times
    /// (1 - 4.8828 / 16) squared = 0.4828 for the distance, is 0.1607; with the ambient colour 0.2607 linear blue, stored as 140.
    /// </summary>
    [Case(ImageCapabilities.Vulkan)]
    public static void A_spot_light_lights_its_cone_and_fades_at_the_edge()
    {
        using var context = ImageContext.Open();
        var pixels = Scene.Render(context);
        var tolerance = ImageTolerances.Load()["lit-probe"];

        Probe.Near(pixels, Scene, 51, 20, new Rgba(89, 89, 209, 255), tolerance, "on the spot's axis, inside the inner cone");
        Probe.Near(pixels, Scene, 35, 4, new Rgba(89, 89, 89, 255), tolerance, "beside the spot light, outside the outer cone");
        Probe.Near(pixels, Scene, 43, 19, new Rgba(89, 89, 140, 255), tolerance, "between the inner and the outer cone");
    }

    /// <summary>
    /// The green light at (0, -2.5) has radius 2.5 and intensity 1.5. A pixel at (0.0625, -0.4375), 2.06 units above it, would get 1.5 times (1 - 4.2578 / 6.25) squared = 0.1524 of green, stored as 138 with the
    /// ambient colour: that is what it reads when the crate's hull is not in the frame. With the hull in the frame the crate, 1 unit wide, is between the pixel and the light and the pixel has the ambient
    /// colour only. A pixel at (0.9375, -1.4375) is to the side of the crate, in the light's reach with a clear line to it: 0.7910 linear green, stored as 230.
    /// </summary>
    [Case(ImageCapabilities.Vulkan)]
    public static void A_shadow_caster_blocks_the_light_behind_it_and_nothing_to_its_side()
    {
        using var context = ImageContext.Open();
        var shadowed = Scene.Render(context);
        var open = Scene.Render(context, lit: true, casters: false);
        var tolerance = ImageTolerances.Load()["lit-probe"];

        Probe.Near(open, Scene, 32, 35, new Rgba(89, 138, 89, 255), tolerance, "without the hull the pixel behind the crate is lit by the green light");
        Probe.Near(shadowed, Scene, 32, 35, new Rgba(89, 89, 89, 255), tolerance, "with the hull the same pixel is in its shadow: the ambient colour");
        Probe.Near(shadowed, Scene, 39, 43, new Rgba(89, 230, 89, 255), tolerance, "beside the crate, the light's line to the pixel misses the hull");
        Probe.Near(open, Scene, 39, 43, new Rgba(89, 230, 89, 255), tolerance, "and it makes no difference without the hull");
    }

    /// <summary>
    /// The light multiplies the sprite's texel, and a convex hull does not shadow what is inside it. The crate's pixel at (0.0625, -1.0625) is inside its own hull, 2.07 units from the green light: the light
    /// there is (0.1, 0.1 + 0.6708, 0.1) linear, times the orange texel (1, 0.2159, 0) is (0.1, 0.1664, 0): stored as (89, 113, 0).
    /// </summary>
    [Case(ImageCapabilities.Vulkan)]
    public static void A_lit_sprite_is_its_texel_times_the_light_and_is_not_shadowed_by_its_own_hull()
    {
        using var context = ImageContext.Open();
        var pixels = Scene.Render(context);
        var tolerance = ImageTolerances.Load()["lit-probe"];

        Probe.Near(pixels, Scene, 32, 40, new Rgba(89, 113, 0, 255), tolerance, "the crate lit by the green light through the ambient colour");
    }
}
