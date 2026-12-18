using System;
using System.Numerics;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Images.Cases;

/// <summary>
/// The 3D Renderer's alpha-masked shadows (ADR 0038), drawn through the RHI on the Vulkan Backend and read back: the picture against a golden the Vulkan reference Backend made, and the shape of the shadow
/// against the shape of the surface that casts it, with texels worked out from the scene's geometry and lighting (see <see cref="MaskedShadowScene"/>), which no golden can drift away from.
/// </summary>
public static class MaskedShadowCases
{
    private static Rgba Texel(byte[] pixels, MaskedShadowScene scene, Vector3 point)
    {
        var (x, y) = MaskedShadowScene.Project(point);
        return Probe.At(pixels, scene, x, y);
    }

    [Case(ImageCapabilities.Vulkan)]
    public static void The_wall_with_its_alpha_masked_shadow_matches_its_golden()
    {
        using var context = ImageContext.Open();
        var pixels = Scenes.MaskedShadow.Render(context);

        Goldens.AssertMatches(Scenes.MaskedShadow, pixels, context, ImageTolerances.Load());
    }

    /// <summary>
    /// The wall faces away from the sun and gets the ambient light alone: its opaque cells are the colour (0.9, 0.1, 0.1) times the white texel times the ambient 0.2, which is (0.18, 0.02, 0.02) in linear light and
    /// (141, 26, 26) stored once the renderer tone maps it (ADR 0039, `ToneMapOracle`). The cut-out cells are not drawn, so the top right cell shows what is behind the wall: past the far edge of the ground, the camera's clear colour, blue; and the bottom left shows the ground in the
    /// sun, a bright grey.
    /// </summary>
    [Case(ImageCapabilities.Vulkan)]
    public static void The_walls_cut_out_cells_are_not_drawn_and_its_opaque_cells_are_lit_by_the_ambient_light_alone()
    {
        using var context = ImageContext.Open();
        var scene = Scenes.MaskedShadow;
        var pixels = scene.Render(context);
        var tolerance = ImageTolerances.Load()["pbr-probe"];

        foreach (var (column, row) in new[] { (0, 0), (1, 1) })
        {
            var (x, y) = MaskedShadowScene.Project(MaskedShadowScene.Cell(column, row));
            Probe.NearRgb(pixels, scene, x, y, ToneMapOracle.Stored(new Vector3(0.18f, 0.02f, 0.02f)), tolerance, $"the opaque cell ({column}, {row}) is the wall's colour in ambient light");
        }

        var (skyX, skyY) = MaskedShadowScene.Project(MaskedShadowScene.Cell(1, 0));
        Probe.Is(pixels, scene, skyX, skyY, new Rgba(0, 0, 255, 255), "the cut-out cell (1, 0) shows the sky behind the wall");
        var ground = Texel(pixels, scene, MaskedShadowScene.Cell(0, 1));
        Assert.True(ground.R > 150 && ground.R == ground.G && ground.G == ground.B, $"the cut-out cell (0, 1) shows the ground in the sun behind the wall, a bright grey, not {ground}");
    }

    /// <summary>
    /// The shadow of a cell of the wall is the cell's centre carried along the sun's direction to the ground: at height h it is 4/7 h to the right and h toward the camera, so the opaque cell at the top left
    /// (centre at height 2.25) casts its shadow on (0.29, 0, 2.25) and the one at the bottom right (height 0.75) on (1.43, 0, 0.75). The ground there is lit by the ambient light alone, 0.2 of grey 0.5, which is 0.1 in
    /// linear light and (99, 99, 99) stored through the tone-mapping curve (ADR 0039, `ToneMapOracle`). The cut-out cells cast none: the ground at the shadow of the top right cell, (2.29, 0, 2.25), and of the bottom left, (-0.57, 0, 0.75), is in the sun, as bright as the ground out in the open. The shadow is thus
    /// the shape of the surface, cell for cell. The same wall with an opaque material has the shadow of all four cells.
    /// </summary>
    [Case(ImageCapabilities.Vulkan)]
    public static void The_shadow_of_the_wall_has_the_shape_of_its_opaque_cells()
    {
        using var context = ImageContext.Open();
        var masked = Scenes.MaskedShadow.Render(context);
        var opaque = Scenes.MaskedShadowOpaque.Render(context);
        var tolerances = ImageTolerances.Load();
        var probe = tolerances["pbr-probe"];
        var same = tolerances["pbr-shadow-agreement"];

        var open = Texel(masked, Scenes.MaskedShadow, new Vector3(-3, 0, -2));
        Assert.True(open.R > 150 && open.R == open.G && open.G == open.B, $"the ground in the open is lit by the sun, a bright grey, not {open}");

        foreach (var (column, row) in new[] { (0, 0), (1, 1), (1, 0), (0, 1) })
        {
            var shadow = MaskedShadowScene.ShadowOf(MaskedShadowScene.Cell(column, row));
            var (x, y) = MaskedShadowScene.Project(shadow);
            if (MaskedShadowScene.Opaque(column, row))
            {
                Probe.NearRgb(masked, Scenes.MaskedShadow, x, y, ToneMapOracle.StoredGrey(0.1), probe, $"the ground in the shadow of the opaque cell ({column}, {row}) gets the ambient light only");
            }
            else
            {
                var lit = Probe.At(masked, Scenes.MaskedShadow, x, y);
                Assert.True(
                    Math.Abs(lit.R - open.R) <= same && Math.Abs(lit.G - open.G) <= same && Math.Abs(lit.B - open.B) <= same,
                    $"the ground at the shadow of the cut-out cell ({column}, {row}) is in the sun like the ground in the open ({open}), not {lit}");
                Probe.NearRgb(opaque, Scenes.MaskedShadowOpaque, x, y, ToneMapOracle.StoredGrey(0.1), probe, $"with an opaque material the cell ({column}, {row}) casts a shadow too");
            }
        }
    }

    /// <summary>
    /// Three identical instances of the masked wall (ADR 0037) are one instanced draw in the lit pass and one in the shadow pass (the post is the other draw of each), each reading its own object by the instance
    /// index and sampling the one Material. With instancing off they are a draw each. The two pictures are the same texel for texel: the batching changed the number of draws and nothing else, in particular not the
    /// shape of any shadow.
    /// </summary>
    [Case(ImageCapabilities.Vulkan)]
    public static void Batched_instances_of_the_masked_wall_cast_the_same_shadow_as_unbatched_ones_in_one_shadow_draw()
    {
        using var context = ImageContext.Open();
        var scene = Scenes.MaskedShadowInstances;
        var (batched, batchedStats) = scene.Render(context, instancing: true);
        var (unbatched, unbatchedStats) = scene.Render(context, instancing: false);

        Assert.Equal(2, batchedStats.ShadowDraws);
        Assert.Equal(scene.Copies + 1, batchedStats.ShadowInstances);
        Assert.Equal(3, batchedStats.Draws);
        Assert.Equal(scene.Copies + 1, unbatchedStats.ShadowDraws);
        Assert.Equal(scene.Copies + 2, unbatchedStats.Draws);

        var diff = ImageDiff.Compare(scene.Width, scene.Height, batched, unbatched, 0);
        Assert.True(
            diff.Differing == 0,
            $"{scene.Name}: {diff.Differing} of {scene.Width * scene.Height} texels of the unbatched picture differ from the batched one; largest difference {diff.MaxDelta}, first at ({diff.FirstX}, {diff.FirstY}); adapter {context.Adapter.Name}");
    }

    /// <summary>
    /// Each of the three batched walls casts the shadow of its own opaque cells and no shadow of its cut-out cells, where the sun carries the cell's centre to the ground: the object an instance reads in the masked
    /// shadow shader is its own, not a neighbour's, after the renderer moved the instances about to make the run.
    /// </summary>
    [Case(ImageCapabilities.Vulkan)]
    public static void Every_batched_instance_of_the_masked_wall_casts_the_shadow_of_its_own_opaque_cells()
    {
        using var context = ImageContext.Open();
        var scene = Scenes.MaskedShadowInstances;
        var (pixels, _) = scene.Render(context, instancing: true);
        var tolerances = ImageTolerances.Load();
        var probe = tolerances["pbr-probe"];
        var same = tolerances["pbr-shadow-agreement"];
        var open = Texel(pixels, scene, new Vector3(-3.5f, 0, 2));
        Assert.True(open.R > 150 && open.R == open.G && open.G == open.B, $"the ground in the open is lit by the sun, a bright grey, not {open}");

        for (var copy = 0; copy < scene.Copies; copy++)
        {
            foreach (var (column, row) in new[] { (0, 0), (1, 1), (1, 0), (0, 1) })
            {
                var (x, y) = MaskedShadowScene.Project(MaskedShadowScene.ShadowOf(scene.CellOf(copy, column, row)));
                if (MaskedShadowScene.Opaque(column, row))
                {
                    Probe.NearRgb(pixels, scene, x, y, ToneMapOracle.StoredGrey(0.1), probe, $"the ground in the shadow of the opaque cell ({column}, {row}) of wall {copy} gets the ambient light only");
                }
                else
                {
                    var lit = Probe.At(pixels, scene, x, y);
                    Assert.True(
                        Math.Abs(lit.R - open.R) <= same && Math.Abs(lit.G - open.G) <= same && Math.Abs(lit.B - open.B) <= same,
                        $"the ground at the shadow of the cut-out cell ({column}, {row}) of wall {copy} is in the sun like the ground in the open ({open}), not {lit}");
                }
            }
        }
    }
}
