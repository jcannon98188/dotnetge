using System;
using System.Numerics;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Images.Cases;

/// <summary>
/// How a glTF material's textures are read, drawn through the RHI on the Vulkan Backend and read back (ADR 0023, ADR 0036): the picture against a golden the Vulkan reference Backend made, and the sampler's wrap
/// modes and the occlusion texture against texels worked out here, in double precision, from the glTF specification's definitions (see <see cref="MaterialScene"/>), which no golden can drift away from.
/// </summary>
public static class MaterialCases
{
    private const int Repeat = 10497;
    private const int Clamp = 33071;
    private const int Mirror = 33648;

    /// <summary>Where along the picture, 0 to 1, a coordinate reads under a wrap mode: glTF's definitions of the three samplers.</summary>
    private static double Wrapped(double coordinate, int mode) => mode switch
    {
        Repeat => coordinate - Math.Floor(coordinate),
        Clamp => Math.Clamp(coordinate, 0, 1),
        Mirror => MirrorOf(coordinate),
        _ => throw new ArgumentOutOfRangeException(nameof(mode)),
    };

    private static double MirrorOf(double coordinate)
    {
        var folded = coordinate - (2 * Math.Floor(coordinate / 2));
        return folded > 1 ? 2 - folded : folded;
    }

    /// <summary>
    /// The texel the picture's flat quadrant that holds the point <paramref name="u"/> across and <paramref name="v"/> down ends up as once both are wrapped: the quadrant's colour is 0 or 1 on each channel
    /// in linear light, the ambient light is white, and the tone-mapping resolve (ADR 0037) stores a channel of 1 as <see cref="ToneMapOracle.Stored"/> says.
    /// </summary>
    private static Rgba Expected(double u, double v, int wrapS, int wrapT)
    {
        var across = Wrapped(u, wrapS) < 0.5 ? 0 : 1;
        var down = Wrapped(v, wrapT) < 0.5 ? 0 : 1;
        var color = MaterialScene.Quadrants[(down * 2) + across];
        return ToneMapOracle.Stored(new Vector3(color.R / 255f, color.G / 255f, color.B / 255f));
    }

    [Case(ImageCapabilities.Vulkan)]
    public static void The_materials_scene_matches_its_golden()
    {
        using var context = ImageContext.Open();
        var pixels = Scenes.PbrMaterials.Render(context);

        Goldens.AssertMatches(Scenes.PbrMaterials, pixels, context, ImageTolerances.Load());
    }

    /// <summary>
    /// Each wrap quad shows the picture twice over across and down, and a probe stands at the middle of each of the sixteen flat parts of it. The first showing is the picture itself in every mode; the second
    /// is the picture again under repeat, the picture's last row or column held under clamp, and the picture the other way round under mirror, so a Backend that ignored the sampler would have the repeat
    /// result on every quad, and one that swapped two modes would show it on the wrong quad. The last quad repeats across and clamps down, so the two axes cannot be mixed up either.
    /// </summary>
    [Case(ImageCapabilities.Vulkan)]
    public static void Each_axis_of_a_materials_sampler_wraps_the_texture_the_way_its_mode_says()
    {
        using var context = ImageContext.Open();
        var scene = Scenes.PbrMaterials;
        var pixels = scene.Render(context);
        var tolerance = ImageTolerances.Load()["pbr-materials-probe"];

        for (var quad = 0; quad < MaterialScene.WrapQuads.Length; quad++)
        {
            var (name, wrapS, wrapT) = MaterialScene.WrapQuads[quad];
            var origin = MaterialScene.WrapOrigin(quad);
            foreach (var across in new[] { 0.125, 0.375, 0.625, 0.875 })
            {
                foreach (var up in new[] { 0.125, 0.375, 0.625, 0.875 })
                {
                    // The quad's coordinates run from 0 to 2 across and, from its top, down.
                    var u = 2 * across;
                    var v = 2 * (1 - up);
                    var (x, y) = MaterialScene.Project(origin + new Vector3((float)across, (float)up, 0));
                    Probe.Near(pixels, scene, x, y, Expected(u, v, wrapS, wrapT), tolerance, $"the {name} quad at ({u}, {v}) of the picture");
                }
            }
        }
    }

    /// <summary>
    /// The occlusion image is white on its left half and a half grey (128 of 255) on its right, and the ambient light is white on a white surface, so a texel is the occlusion factor, which glTF defines as
    /// 1 + strength * (occlusion - 1), which the tone-mapping resolve (ADR 0037) maps through ACES and the sRGB target stores encoded: the left half is a light of 1 whatever the strength, and the right half is a light of
    /// 128 / 255 at strength 1, three quarters at a half, and 1 at 0.
    /// </summary>
    [Case(ImageCapabilities.Vulkan)]
    public static void The_occlusion_texture_darkens_the_ambient_light_by_the_strength_the_material_names()
    {
        using var context = ImageContext.Open();
        var scene = Scenes.PbrMaterials;
        var pixels = scene.Render(context);
        var tolerance = ImageTolerances.Load()["pbr-materials-probe"];

        for (var quad = 0; quad < MaterialScene.OcclusionQuads.Length; quad++)
        {
            var (name, strength) = MaterialScene.OcclusionQuads[quad];
            var origin = MaterialScene.OcclusionOrigin(quad);
            var dark = 1 + (strength * ((MaterialScene.DarkOcclusion / 255.0) - 1));
            var (lx, ly) = MaterialScene.Project(origin + new Vector3(0.25f, 0.5f, 0));
            var (rx, ry) = MaterialScene.Project(origin + new Vector3(0.75f, 0.5f, 0));
            Probe.Near(pixels, scene, lx, ly, ToneMapOracle.StoredGrey(1), tolerance, $"the {name} quad where the occlusion image is white");
            Probe.Near(pixels, scene, rx, ry, ToneMapOracle.StoredGrey(dark), tolerance, $"the {name} quad where the occlusion image is a half grey, at strength {strength}");
        }
    }

    [Case(ImageCapabilities.Vulkan)]
    public static void A_full_strength_occlusion_texture_is_visibly_darker_than_none_at_all()
    {
        using var context = ImageContext.Open();
        var scene = Scenes.PbrMaterials;
        var pixels = scene.Render(context);

        var (fx, fy) = MaterialScene.Project(MaterialScene.OcclusionOrigin(0) + new Vector3(0.75f, 0.5f, 0));
        var (nx, ny) = MaterialScene.Project(MaterialScene.OcclusionOrigin(2) + new Vector3(0.75f, 0.5f, 0));
        var full = Probe.At(pixels, scene, fx, fy);
        var none = Probe.At(pixels, scene, nx, ny);
        Assert.True(none.R - full.R > 20, $"the strength decides: {full} against {none}");
    }
}
