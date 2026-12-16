using System;
using System.Numerics;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Images.Cases;

/// <summary>
/// The 3D Renderer's PBR scenes (ADR 0010, ADR 0020), drawn through the RHI on the Vulkan Backend and read back: each picture against a golden the Vulkan reference Backend made, and the things the
/// pictures are about against values worked out from the scene's geometry and lighting (see <see cref="PbrScene"/>), which no golden can drift away from. A probe stands where the camera's own matrices
/// put a chosen point of the scene.
/// </summary>
public static class PbrCases
{
    private static (int X, int Y) At(float x, float y, float z) => PbrScene.Project(new Vector3(x, y, z));

    private static Rgba Texel(byte[] pixels, PbrScene scene, Vector3 point)
    {
        var (x, y) = PbrScene.Project(point);
        return Probe.At(pixels, scene, x, y);
    }

    private static void AssertSame(Rgba expected, Rgba actual, double tolerance, string what)
    {
        Assert.True(
            Math.Abs(expected.R - actual.R) <= tolerance && Math.Abs(expected.G - actual.G) <= tolerance && Math.Abs(expected.B - actual.B) <= tolerance,
            $"{what}: the texel is {actual} but should be {expected} within {tolerance} per channel");
    }

    [Case(ImageCapabilities.Vulkan)]
    public static void The_scene_without_a_shadow_matches_its_golden()
    {
        using var context = ImageContext.Open();
        var pixels = Scenes.Pbr.Render(context);

        Goldens.AssertMatches(Scenes.Pbr, pixels, context, ImageTolerances.Load());
    }

    [Case(ImageCapabilities.Vulkan)]
    public static void The_scene_with_the_suns_shadow_matches_its_golden()
    {
        using var context = ImageContext.Open();
        var pixels = Scenes.PbrShadow.Render(context);

        Goldens.AssertMatches(Scenes.PbrShadow, pixels, context, ImageTolerances.Load());
    }

    /// <summary>
    /// The sky is the camera's clear colour, blue (0, 0, 255) on an sRGB target. The front of the box, which faces the camera and away from the sun, gets the ambient light alone: the stone is (0.8, 0.3, 0.2), the ambient
    /// light 0.2, so the surface is (0.16, 0.06, 0.04) in linear light, which the target stores as (111, 69, 56). Ground in the sun is much brighter than that.
    /// </summary>
    [Case(ImageCapabilities.Vulkan)]
    public static void Surfaces_are_lit_by_the_ambient_light_and_the_sun_as_their_normals_say()
    {
        using var context = ImageContext.Open();
        var scene = Scenes.Pbr;
        var pixels = scene.Render(context);
        var tolerance = ImageTolerances.Load()["pbr-probe"];

        Probe.Is(pixels, scene, 4, 4, new Rgba(0, 0, 255, 255), "the sky is the camera's clear colour");
        Probe.Near(pixels, scene, At(-1, 0.5f, 0.5f).X, At(-1, 0.5f, 0.5f).Y, new Rgba(111, 69, 56, 255), tolerance, "the front of the box faces away from the sun and gets the ambient light only");

        var sunlit = Texel(pixels, scene, new Vector3(3, 0, -1));
        Assert.True(sunlit.R > 150 && sunlit.R < 230 && sunlit.R == sunlit.G && sunlit.G == sunlit.B, $"the ground in the sun is a bright grey, not {sunlit}");
        var top = Texel(pixels, scene, new Vector3(-1, 1, 0));
        Assert.True(top.R - top.B > 40, $"the stone box's top face is warm, red over blue, not {top}");
    }

    /// <summary>
    /// The ground at (-0.25, 0, 0) is in the box's shadow: the sun's light is cut off and the ground is lit by the ambient light alone, 0.2 of grey 0.5, which is 0.1 in linear light and (89, 89, 89) stored.
    /// Without the shadow the same ground is in the sun, as bright as the ground out in the open. Everything that is not in the shadow is the same picture in both scenes, so the shadow map neither
    /// darkens a surface that faces the light (acne) nor lets the light through where the box is in the way.
    /// </summary>
    [Case(ImageCapabilities.Vulkan)]
    public static void The_boxs_shadow_darkens_the_ground_and_nothing_else()
    {
        using var context = ImageContext.Open();
        var bare = Scenes.Pbr.Render(context);
        var shadowed = Scenes.PbrShadow.Render(context);
        var tolerances = ImageTolerances.Load();
        var probe = tolerances["pbr-probe"];
        var same = tolerances["pbr-shadow-agreement"];

        var inShadow = new Vector3(-0.25f, 0, 0);
        Probe.NearRgb(shadowed, Scenes.PbrShadow, PbrScene.Project(inShadow).X, PbrScene.Project(inShadow).Y, new Rgba(89, 89, 89, 255), probe, "the ground in the box's shadow gets the ambient light only");
        Assert.True(Texel(bare, Scenes.Pbr, inShadow).R > 150, "with no shadow that ground is in the sun");

        foreach (var (name, point) in new (string, Vector3)[]
        {
            ("the ground in the open", new Vector3(3, 0, -1)),
            ("the ground in front of the box", new Vector3(-1, 0, 1.2f)),
            ("the ground behind the box", new Vector3(-1, 0, -2)),
            ("the ground far to the left", new Vector3(-3, 0, -1)),
            ("the box's top, which faces the sun", new Vector3(-1, 1, 0)),
            ("the box's front, which faces away from the sun", new Vector3(-1, 0.5f, 0.5f)),
            ("the red plate", new Vector3(1, 0.5f, 2)),
        })
        {
            AssertSame(Texel(bare, Scenes.Pbr, point), Texel(shadowed, Scenes.PbrShadow, point), same, name + " is the same with and without shadows");
        }
    }

    /// <summary>
    /// A surface is drawn on its front only unless its material is double sided (ADR 0023): the red plate at x 0.5 to 1.5 faces the camera and is red; the second red plate, turned half way round, shows its
    /// back and is not drawn at all, so the grey ground shows through where it stands; the green plate with a double-sided material is turned the same way and is drawn from behind, green.
    /// </summary>
    [Case(ImageCapabilities.Vulkan)]
    public static void A_plate_is_drawn_on_its_front_only_unless_the_material_is_double_sided()
    {
        using var context = ImageContext.Open();
        var scene = Scenes.Pbr;
        var pixels = scene.Render(context);

        var front = Texel(pixels, scene, new Vector3(1, 0.5f, 2));
        Assert.True(front.R - front.G > 60, $"the plate that faces the camera is red, not {front}");
        var back = Texel(pixels, scene, new Vector3(2.7f, 0.5f, 2));
        Assert.True(Math.Abs(back.R - back.G) <= 3 && Math.Abs(back.G - back.B) <= 3, $"the plate that shows its back is not drawn, so the grey ground shows: {back}");
        var doubled = Texel(pixels, scene, new Vector3(-3, 0.5f, 2));
        Assert.True(doubled.G - doubled.R > 60, $"the double-sided plate is drawn from behind, green, not {doubled}");
    }

    /// <summary>
    /// The pane of glass at z 3 blends its material's alpha of a half over the grey ground behind it, which has as much red as blue: where the glass is the texel has blue over red, and it still has
    /// the ground's red and green, which an opaque pane of blue (0.1, 0.2, 0.9) would have far less of.
    /// </summary>
    [Case(ImageCapabilities.Vulkan)]
    public static void Glass_blends_over_what_is_behind_it()
    {
        using var context = ImageContext.Open();
        var scene = Scenes.Pbr;
        var pixels = scene.Render(context);

        var glass = Texel(pixels, scene, new Vector3(-1, 0.5f, 3));
        var ground = Texel(pixels, scene, new Vector3(-2.5f, 0, 3));
        Assert.True(glass.B - glass.R > ground.B - ground.R + 8, $"the glass is bluer than the ground, not {glass}");
        Assert.True(glass.R > 40 && glass.G > 40, $"the ground shows through the glass: {glass}");
        Assert.True(ground.R == ground.B, $"the ground beside the glass is grey, not {ground}");
    }
}
