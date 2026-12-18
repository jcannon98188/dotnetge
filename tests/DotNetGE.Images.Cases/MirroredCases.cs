using System.Numerics;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Images.Cases;

/// <summary>
/// A mirrored instance in the 3D Renderer, drawn through the RHI on the Vulkan Backend and read back (see <see cref="MirroredScene"/>): a transform that reverses the winding of a mesh's triangles must not make
/// the renderer cull the mesh's outside as a back face.
/// </summary>
public static class MirroredCases
{
    /// <summary>
    /// The quad is red in ambient light, (0.9, 0.1, 0.1) times 0.2, which is (0.18, 0.02, 0.02) in linear light and the stored colour of the tone-mapping curve (ADR 0039, `ToneMapOracle`); the quad mirrored about
    /// its middle covers the same texels with the same colour, so its picture is the unmirrored one texel for texel.
    /// </summary>
    [Case(ImageCapabilities.Vulkan)]
    public static void A_mirrored_quad_is_drawn_the_same_picture_as_the_unmirrored_one()
    {
        using var context = ImageContext.Open();
        var scene = Scenes.Mirrored;
        var (plain, _) = scene.Render(context, mirrored: false);
        var (mirrored, stats) = scene.Render(context, mirrored: true);

        Assert.Equal(1, stats.Draws);
        var (x, y) = MirroredScene.Project(MirroredScene.Centre);
        var expected = ToneMapOracle.Stored(new Vector3(0.18f, 0.02f, 0.02f));
        var tolerance = ImageTolerances.Load()["pbr-probe"];
        Probe.NearRgb(plain, scene, x, y, expected, tolerance, "the quad is the colour of its material in ambient light");
        Probe.NearRgb(mirrored, scene, x, y, expected, tolerance, "the mirrored quad is drawn: its front face is the outside it has been given, not the back face of the winding it is mirrored into");
        var diff = ImageDiff.Compare(scene.Width, scene.Height, plain, mirrored, 0);
        Assert.True(
            diff.Differing == 0,
            $"{scene.Name}: {diff.Differing} of {scene.Width * scene.Height} texels of the mirrored picture differ from the unmirrored one; largest difference {diff.MaxDelta}, first at ({diff.FirstX}, {diff.FirstY}); adapter {context.Adapter.Name}");
    }
}
