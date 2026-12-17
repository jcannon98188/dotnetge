using System;
using System.Numerics;
using DotNetGE.Rhi;
using DotNetGE.Rhi.Null;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Images.Cases;

/// <summary>
/// A skinned and animated glTF model, imported by the Content Build and drawn by the 3D Renderer through the RHI on the Vulkan Backend (ADR 0028, ADR 0036, ADR 0023): the posed picture against a golden the Vulkan reference
/// Backend made, and against texels worked out here from the model's numbers alone: where the clip puts the joints (<see cref="SkinnedGltfScene.Palette"/>) and so where every vertex of each of the three instances is
/// (<see cref="SkinnedScene.Deformed"/>), which no golden can drift away from.
/// </summary>
public static class SkinnedGltfCases
{
    /// <summary>How far, in texels, a probe stays from the edge of a triangle, which rasterizers may disagree on.</summary>
    private const float Margin = 1.5f;

    private static readonly Rgba s_sky = new(0, 0, 255, 255);

    [Case]
    public static void The_imported_clip_poses_the_skin_as_the_closed_form_of_the_model_says()
    {
        var imported = SkinnedGltfScene.Import(DeviceFactory.Create(new NullBackend()));
        var tolerance = ImageTolerances.Load()["skinned-gltf-palette"];

        Assert.Equal(2, imported.Skeleton.JointCount, "the skin has two joints");
        Assert.Equal(SkinnedScene.Vertices, imported.Skin.VertexCount, "the skin has a row of influences for each vertex of the mesh");
        foreach (var time in new[] { 0, 0.25, 0.5, 0.75, 0.9 })
        {
            var posed = SkinnedGltfScene.Posed(imported, time);
            var expected = SkinnedGltfScene.Palette(time);
            for (var joint = 0; joint < 2; joint++)
            {
                var e = Elements(expected[joint]);
                var a = Elements(posed[joint]);
                for (var i = 0; i < 16; i++)
                {
                    Assert.Near(e[i], a[i], tolerance, $"joint {joint} at {time} s, element {i}");
                }
            }
        }
    }

    private static float[] Elements(Matrix4x4 m) =>
        [m.M11, m.M12, m.M13, m.M14, m.M21, m.M22, m.M23, m.M24, m.M31, m.M32, m.M33, m.M34, m.M41, m.M42, m.M43, m.M44];

    [Case(ImageCapabilities.Vulkan)]
    public static void The_posed_glTF_ribbons_match_their_golden()
    {
        using var context = ImageContext.Open();
        var pixels = Scenes.SkinnedGltf.Render(context);

        Goldens.AssertMatches(Scenes.SkinnedGltf, pixels, context, ImageTolerances.Load());
    }

    /// <summary>
    /// A grid of probes over the whole picture, every third texel: each stands on texel centre and expects the ribbon's colour where that point lies inside a triangle the clip has put the imported vertices in, and the
    /// sky where it lies outside all of them, both by more than a texel and a half; the texels near an edge are left to the golden. The three instances share one mesh, one skin and one material and differ only in the
    /// time of their pose (a quarter, a half and three quarters of a turn's quarter), so a Renderer that drew one palette for all of them, or the bind pose, would fail on the instances that are not in it.
    /// </summary>
    [Case(ImageCapabilities.Vulkan)]
    public static void Each_instance_of_the_ribbon_is_drawn_where_the_clip_has_put_its_vertices()
    {
        using var context = ImageContext.Open();
        var scene = Scenes.SkinnedGltf;
        var pixels = scene.Render(context);
        var tolerance = ImageTolerances.Load()["skinned-gltf-probe"];
        var stone = SkinnedScene.Stored(SkinnedScene.StoneColor);
        var triangles = Triangles();

        var covered = 0;
        var sky = 0;
        for (var y = 1; y < scene.Height; y += 3)
        {
            for (var x = 1; x < scene.Width; x += 3)
            {
                var centre = new Vector2(x + 0.5f, y + 0.5f);
                var depth = triangles.Length == 0 ? float.NegativeInfinity : Depth(triangles, centre);
                if (depth > Margin)
                {
                    covered++;
                    Probe.NearRgb(pixels, scene, x, y, stone, tolerance, $"inside a ribbon at ({x}, {y})");
                }
                else if (depth < -Margin)
                {
                    sky++;
                    Probe.NearRgb(pixels, scene, x, y, s_sky, tolerance, $"outside every ribbon at ({x}, {y})");
                }
            }
        }

        Assert.True(covered > 100, $"the probes found the ribbons: {covered} inside");
        Assert.True(sky > 100, $"the probes found the sky: {sky} outside");
    }

    /// <summary>The pose is what is drawn: the bind pose of the middle instance, not the pose of its time, would put its top row above (0, 1.5), where the clip has bent it away.</summary>
    [Case(ImageCapabilities.Vulkan)]
    public static void The_clip_moves_the_top_row_away_from_where_the_bind_pose_has_it()
    {
        using var context = ImageContext.Open();
        var scene = Scenes.SkinnedGltf;
        var pixels = scene.Render(context);
        var tolerance = ImageTolerances.Load()["skinned-gltf-probe"];

        // The bind pose has the top row (y = 2) of every instance above the middle row; at the last instance's time the quarter turn is three quarters through.
        var bindTop = Vector3.Transform(new Vector3(0, 1.75f, 0), SkinnedGltfScene.Model(2));
        var (bx, by) = Scenes.Skinned.Project(bindTop);
        Probe.NearRgb(pixels, scene, bx, by, s_sky, tolerance, "where the bind pose has the last instance's top row, which has moved on");

        // Where the top row's own triangle is at that time: its centre is the average of the three vertices the two last triangles share.
        var centre = (SkinnedGltfScene.Placed(2, 2) + SkinnedGltfScene.Placed(2, 3) + SkinnedGltfScene.Placed(2, 5)) / 3;
        var (cx, cy) = Scenes.Skinned.Project(centre);
        Probe.NearRgb(pixels, scene, cx, cy, SkinnedScene.Stored(SkinnedScene.StoneColor), tolerance, "where the clip has put the last instance's top triangle");
    }

    /// <summary>The triangles of the three instances in texel coordinates, counter-clockwise or clockwise, each as its three corners.</summary>
    private static (Vector2 A, Vector2 B, Vector2 C)[] Triangles()
    {
        var result = new (Vector2, Vector2, Vector2)[SkinnedGltfScene.Times.Length * SkinnedScene.Triangles.Length];
        var n = 0;
        for (var instance = 0; instance < SkinnedGltfScene.Times.Length; instance++)
        {
            foreach (var (a, b, c) in SkinnedScene.Triangles)
            {
                result[n++] = (Screen(SkinnedGltfScene.Placed(instance, a)), Screen(SkinnedGltfScene.Placed(instance, b)), Screen(SkinnedGltfScene.Placed(instance, c)));
            }
        }

        return result;
    }

    /// <summary>A point of the world in texel coordinates, by the scene's own camera, without the rounding to a texel.</summary>
    private static Vector2 Screen(Vector3 point)
    {
        var scene = Scenes.Skinned;
        var view = DotNetGE.Renderer3D.MeshCameraView.Create(scene.Camera(), scene.CameraTransform(), SkinnedScene.TargetWidth, SkinnedScene.TargetHeight);
        var clip = Vector4.Transform(new Vector4(point, 1), view.Clip);
        return new Vector2(((clip.X / clip.W) + 1) / 2 * SkinnedScene.TargetWidth, (1 - (clip.Y / clip.W)) / 2 * SkinnedScene.TargetHeight);
    }

    /// <summary>
    /// How far inside the triangles a point is: the largest, over the triangles, of the smallest signed distance to the three edges' lines (positive inside). A ribbon is a plane facing the camera, so its triangles are triangles
    /// in the picture too.
    /// </summary>
    private static float Depth((Vector2 A, Vector2 B, Vector2 C)[] triangles, Vector2 point)
    {
        var best = float.NegativeInfinity;
        foreach (var (a, b, c) in triangles)
        {
            var orientation = Math.Sign(Cross(b - a, c - a));
            var depth = MathF.Min(Edge(a, b, point, orientation), MathF.Min(Edge(b, c, point, orientation), Edge(c, a, point, orientation)));
            best = MathF.Max(best, depth);
        }

        return best;
    }

    private static float Cross(Vector2 u, Vector2 v) => (u.X * v.Y) - (u.Y * v.X);

    private static float Edge(Vector2 from, Vector2 to, Vector2 point, int orientation)
    {
        var along = to - from;
        return orientation * Cross(along, point - from) / along.Length();
    }
}
