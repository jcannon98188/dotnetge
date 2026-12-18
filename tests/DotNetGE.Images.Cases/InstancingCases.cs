using System;
using System.Numerics;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Images.Cases;

/// <summary>
/// Instancing in the 3D Renderer (ADR 0037), seen through the Vulkan Backend: the picture of ten thousand instances of three meshes that the renderer draws as a handful of instanced draws must be the picture it
/// draws as ten thousand single draws, and match the golden the Vulkan reference Backend made of it (see <see cref="InstancingScene"/>), and the number of draws it took is asserted, so a renderer that stops batching fails
/// here as well as in the null Backend's Cases.
/// </summary>
public static class InstancingCases
{
    [Case(ImageCapabilities.Vulkan)]
    public static void The_batched_scene_matches_its_golden_in_four_draws_and_three_shadow_draws()
    {
        using var context = ImageContext.Open();
        var (pixels, stats) = Scenes.Instancing.Render(context, instancing: true);

        Assert.Equal(4, stats.Draws);
        Assert.Equal(3, stats.ShadowDraws);
        Assert.Equal(InstancingScene.Count + 1, stats.Instances);
        Assert.Equal(InstancingScene.Count, stats.ShadowInstances);
        Goldens.AssertMatches(Scenes.Instancing, pixels, context, ImageTolerances.Load());
    }

    /// <summary>
    /// The same scene with instancing off is a draw for each of the ten thousand and one instances (and ten thousand for the shadow map), and the picture is the batched one within the named tolerance: the grid
    /// is made of quads that overlap by depth, so the order the draws come in does not change a texel and the batching changed nothing but the number of draws.
    /// </summary>
    [Case(ImageCapabilities.Vulkan)]
    public static void The_unbatched_scene_is_ten_thousand_draws_and_the_same_picture_as_the_batched_one()
    {
        using var context = ImageContext.Open();
        var scene = Scenes.Instancing;
        var (batched, _) = scene.Render(context, instancing: true);
        var (unbatched, stats) = scene.Render(context, instancing: false);
        var tolerances = ImageTolerances.Load();

        Assert.Equal(InstancingScene.Count + 1, stats.Draws);
        Assert.Equal(InstancingScene.Count, stats.ShadowDraws);

        var channel = (int)tolerances["instancing-unbatched-channel"];
        var fraction = tolerances["instancing-unbatched-edge-fraction"];
        var diff = ImageDiff.Compare(scene.Width, scene.Height, batched, unbatched, channel);
        Assert.True(
            diff.Fraction <= fraction,
            $"{scene.Name}: {diff.Differing} of {scene.Width * scene.Height} texels ({diff.Fraction:P2}) of the unbatched picture differ from the batched one by more than {channel} per channel, above the tolerance 'instancing-unbatched-edge-fraction' of {fraction:P2}; largest difference {diff.MaxDelta}, first at ({diff.FirstX}, {diff.FirstY}); adapter {context.Adapter.Name}");
    }

    /// <summary>
    /// A quad of the grid stands where the camera's matrices put its centre, and it is the colour of its own mesh (red, green or blue, by <c>(column + row) % 3</c>), so the instances were each given the object
    /// that goes with their mesh, not a neighbour's, after the renderer moved them about to make the runs. The block of instances at the middle of the picture is where the wave has moved a quad least in the picture.
    /// </summary>
    [Case(ImageCapabilities.Vulkan)]
    public static void Each_instance_is_the_colour_of_its_own_mesh_where_the_camera_projects_it()
    {
        using var context = ImageContext.Open();
        var scene = Scenes.Instancing;
        var pixels = scene.Render(context);

        for (var row = 46; row < 54; row++)
        {
            for (var column = 46; column < 54; column++)
            {
                var (x, y) = InstancingScene.Project(InstancingScene.CentreOf(column, row));
                var texel = Probe.At(pixels, scene, x, y);
                var mesh = InstancingScene.MeshOf(column, row);
                var channels = new[] { (int)texel.R, texel.G, texel.B };
                var dominant = channels[mesh];
                var others = Math.Max(channels[(mesh + 1) % 3], channels[(mesh + 2) % 3]);
                Assert.True(dominant - others > 40, $"the instance at column {column}, row {row} is mesh {mesh} but the texel at ({x}, {y}) is {texel}");
            }
        }
    }
}
