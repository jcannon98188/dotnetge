using System;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Images.Cases;

/// <summary>
/// Execution differentials against Tint (ADR 0020, ADR 0009): the same WGSL is compiled by our Shader Compiler and by Tint, both modules are executed by the same Vulkan adapter,
/// and the two pictures must agree within a named tolerance. Tint is a native Oracle fetched into the Oracle cache, so the Cases are live-only: skipped loudly on a developer
/// machine that has no Tint and failed in CI that has none.
/// </summary>
public static class TintCases
{
    [Case(ImageCapabilities.Vulkan)]
    public static void Our_triangle_and_Tints_triangle_agree_on_the_same_adapter() => Agree(Scenes.Triangle);

    [Case(ImageCapabilities.Vulkan)]
    public static void Our_interpolated_triangle_and_Tints_interpolated_triangle_agree_on_the_same_adapter() => Agree(Scenes.ColoredTriangle);

    private static void Agree(Scene scene)
    {
        var tint = TintOracle.Require();
        var vertex = tint.Compile(Shaders.PathOf(scene.Shader), "vs");
        var fragment = tint.Compile(Shaders.PathOf(scene.Shader), "fs");

        using var context = ImageContext.Open();
        var ours = scene.Render(context);
        var theirs = scene.Render(context, vertex, fragment);

        var tolerances = ImageTolerances.Load();
        var channel = (int)tolerances[scene.Name + "-tint-channel"];
        var fraction = tolerances[scene.Name + "-tint-edge-fraction"];
        var diff = ImageDiff.Compare(scene.Width, scene.Height, ours, theirs, channel);
        Assert.True(
            diff.Fraction <= fraction,
            $"{scene.Name}: {diff.Differing} of {scene.Width * scene.Height} texels differ between our SPIR-V and Tint's by more than {channel} per channel (largest difference {diff.MaxDelta}, " +
            $"first at ({diff.FirstX}, {diff.FirstY})), above the tolerance '{scene.Name}-tint-edge-fraction' of {fraction:P2}; adapter {context.Adapter.Name}.");
    }
}
