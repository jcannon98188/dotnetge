using System;
using System.Numerics;
using DotNetGE.Graphics;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Images.Cases;

/// <summary>
/// The 3D Renderer's skinned and morphed scenes (ADR 0028, ADR 0020), drawn through the RHI on the Vulkan Backend and read back: each picture against a golden, and the things the pictures are about against the positions
/// <see cref="SkinnedScene.Deformed"/> works out on the CPU, which no golden can drift away from. A probe stands where the scene's own camera projects the centre of a deformed triangle (a texel that is the ribbon's if the
/// vertex stage deformed it as the CPU did), or a point the bind pose would have covered and the deformed ribbon does not (a texel that is the sky's, or the lit ground's).
/// </summary>
public static class SkinnedCases
{
    private static readonly Rgba s_sky = new(0, 0, 255, 255);

    private static Rgba Texel(byte[] pixels, SkinnedScene scene, Vector3 point)
    {
        var (x, y) = scene.Project(point);
        return Probe.At(pixels, scene, x, y);
    }

    private static void Near(byte[] pixels, SkinnedScene scene, Vector3 point, Rgba expected, double tolerance, string what)
    {
        var (x, y) = scene.Project(point);
        Probe.NearRgb(pixels, scene, x, y, expected, tolerance, what);
    }

    /// <summary>The point of the ground a point of the sun-lit world casts its shadow on: along the sun's direction to the ground at height 0.</summary>
    private static Vector3 ShadowOf(Vector3 point) => point + (PbrScene.SunDirection * (point.Y / -PbrScene.SunDirection.Y));

    [Case]
    public static void The_CPU_oracle_puts_the_vertices_where_working_the_blend_out_by_hand_does()
    {
        var palette = SkinnedScene.Palette();

        // The top row's right vertex, (0.5, 2): the joint that holds it turns about (0, 1) by a quarter turn clockwise, so its offset from the joint, (0.5, 1), becomes (1, -0.5): the vertex is at (1, 0.5).
        AssertNear(new Vector3(1, 0.5f, 0), SkinnedScene.Deformed(5, default, palette), "the top right vertex");

        // The middle row's left vertex, (-0.5, 1), is half on each joint: the one that does not move leaves it at (-0.5, 1); the one that turns gives the offset (-0.5, 0) becoming (0, 0.5), so the vertex at (0, 1.5); the half way is (-0.25, 1.25).
        AssertNear(new Vector3(-0.25f, 1.25f, 0), SkinnedScene.Deformed(2, default, palette), "the middle left vertex");

        // The morph target acts before the skin: rise lifts the top right vertex to (0.5, 2.5), whose offset from the joint (0.5, 1.5) becomes (1.5, -0.5), so (1.5, 0.5); slide by half moves the bottom left vertex (-0.5, 0) to (0.5, 0), which the joint that stays holds.
        AssertNear(new Vector3(1.5f, 0.5f, 0), SkinnedScene.Deformed(5, SkinnedScene.BentWeights, palette), "the top right vertex lifted before the bend");
        AssertNear(new Vector3(0.5f, 0, 0), SkinnedScene.Deformed(0, SkinnedScene.SlideWeights, null), "the bottom left vertex slid by half, with no palette");
    }

    private static void AssertNear(Vector3 expected, Vector3 actual, string what) =>
        Assert.True(Vector3.Distance(expected, actual) < 1e-5f, $"{what}: the oracle gives {actual} but working it out gives {expected}");

    [Case(ImageCapabilities.Vulkan)]
    public static void The_bent_and_morphed_ribbons_match_their_golden()
    {
        using var context = ImageContext.Open();
        var pixels = Scenes.Skinned.Render(context);

        Goldens.AssertMatches(Scenes.Skinned, pixels, context, ImageTolerances.Load());
    }

    [Case(ImageCapabilities.Vulkan)]
    public static void The_bent_ribbons_shadow_matches_its_golden()
    {
        using var context = ImageContext.Open();
        var pixels = Scenes.SkinnedShadow.Render(context);

        Goldens.AssertMatches(Scenes.SkinnedShadow, pixels, context, ImageTolerances.Load());
    }

    /// <summary>
    /// The bent ribbon covers the centres of its four triangles as the CPU worked them out, which are far from where the bind pose has them, and not the bind pose's own upper half, which is the sky. A ribbon the
    /// vertex stage did not skin, or skinned by the wrong joints, or bent before the morph, would cover other texels. The ambient light is 1, so a surface is its colour, tone mapped by the resolve and stored through the sRGB transfer function.
    /// </summary>
    [Case(ImageCapabilities.Vulkan)]
    public static void Joints_bend_the_ribbon_where_the_blend_of_their_matrices_puts_it_after_the_morph_has_lifted_it()
    {
        using var context = ImageContext.Open();
        var scene = Scenes.Skinned;
        var pixels = scene.Render(context);
        var tolerance = ImageTolerances.Load()["skinned-probe"];
        var stone = SkinnedScene.Stored(SkinnedScene.StoneColor);

        for (var t = 0; t < SkinnedScene.Triangles.Length; t++)
        {
            var centre = SkinnedScene.Centre(t, scene.BentModel, SkinnedScene.BentWeights, SkinnedScene.Palette());
            Near(pixels, scene, centre, stone, tolerance, $"the centre of the ribbon's triangle {t}, bent and lifted");
        }

        Near(pixels, scene, new Vector3(-1.5f, 1.75f, 0), s_sky, 0, "above the bent ribbon, where the bind pose's top quad was");
        Near(pixels, scene, new Vector3(-1.5f, 0.5f, 0), stone, tolerance, "the bottom quad hangs on the joint that does not move, so it is where the bind pose has it");
    }

    /// <summary>
    /// The second ribbon has no palette, so its weight on the slide target is all that moves it: half of two metres, to the right, over the bind pose's place, which is the sky. Its triangle centres are the CPU's.
    /// </summary>
    [Case(ImageCapabilities.Vulkan)]
    public static void A_ribbon_with_no_palette_is_moved_by_its_morph_weights_alone()
    {
        using var context = ImageContext.Open();
        var scene = Scenes.Skinned;
        var pixels = scene.Render(context);
        var tolerance = ImageTolerances.Load()["skinned-probe"];
        var green = SkinnedScene.Stored(SkinnedScene.GreenColor);

        for (var t = 0; t < SkinnedScene.Triangles.Length; t++)
        {
            var centre = SkinnedScene.Centre(t, SkinnedScene.MorphedModel, SkinnedScene.SlideWeights, null);
            Near(pixels, scene, centre, green, tolerance, $"the centre of the ribbon's triangle {t}, slid");
        }

        Near(pixels, scene, new Vector3(1.25f, 1, 0), s_sky, 0, "the left part of the ribbon's bind pose, which the slide has moved away from");
    }

    /// <summary>
    /// The sun's light falls along its direction onto the ground a metre below the flat ribbon, so the shadow of each triangle's centre is the centre moved along that direction to the ground, where the ground has only the
    /// ambient light: 0.2 of grey 0.5, which is 0.1 in linear light, tone mapped and stored (ToneMapOracle). The bind pose's own shadow, of a ribbon that the shadow pass did not skin, falls where the bent ribbon's does not, and there the ground is in the sun.
    /// </summary>
    [Case(ImageCapabilities.Vulkan)]
    public static void The_shadow_pass_deforms_the_caster_so_the_shadow_is_the_bent_ribbons()
    {
        using var context = ImageContext.Open();
        var scene = Scenes.SkinnedShadow;
        var pixels = scene.Render(context);
        var tolerance = ImageTolerances.Load()["skinned-probe"];

        for (var t = 0; t < SkinnedScene.Triangles.Length; t++)
        {
            var centre = SkinnedScene.Centre(t, scene.BentModel, default, SkinnedScene.Palette());
            Near(pixels, scene, ShadowOf(centre), ToneMapOracle.StoredGrey(0.1), tolerance, $"the ground in the shadow of the ribbon's triangle {t}, bent");
        }

        var bindCentre = (SkinnedScene.Bind(2) + SkinnedScene.Bind(3) + SkinnedScene.Bind(5) + SkinnedScene.Bind(4)) / 4;
        var lit = Texel(pixels, scene, ShadowOf(Vector3.Transform(bindCentre, scene.BentModel)));
        Assert.True(lit.R > 150 && lit.R == lit.G && lit.G == lit.B, $"the ground where the bind pose's upper quad would shadow it is in the sun, a bright grey, not {lit}");

        var top = Texel(pixels, scene, SkinnedScene.Centre(0, scene.BentModel, default, SkinnedScene.Palette()));
        Assert.True(top.R > 120 && top.R - top.B > 40, $"the ribbon's face, turned to the sun, is lit and warm, red over blue, not {top}");
    }
}
