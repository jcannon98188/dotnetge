using System;
using System.Linq;
using System.Numerics;
using DotNetGE.Graphics;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Renderer3D.Cases;

/// <summary>
/// The pure half of the 3D Renderer (ADR 0010): which mesh instances a camera draws and in what order. The camera is a 60 degree perspective camera at the origin looking down -Z, over a target
/// 200 by 100; the meshes are unit quads, so a quad whose lower-left corner is at (-0.5, -0.5, -5) sits in the middle of the view.
/// </summary>
public static class MeshBatcherCases
{
    private static int[] Candidates(MeshBatcher batcher) => batcher.Draws.ToArray().Select(d => d.Candidate).ToArray();

    [Case]
    public static void A_mesh_in_view_is_drawn_and_one_behind_beyond_the_far_plane_or_off_to_the_side_is_not()
    {
        var models = Fixtures.Scene();
        var batcher = new MeshBatcher();
        var meshes = new[]
        {
            Fixtures.Candidate(models, "Copper", 1, -0.5f, -0.5f, -5),
            Fixtures.Candidate(models, "Copper", 2, -0.5f, -0.5f, 5),
            Fixtures.Candidate(models, "Copper", 3, -100, 0, -5),
            Fixtures.Candidate(models, "Copper", 4, -0.5f, -0.5f, -2000),
            Fixtures.Candidate(models, "Copper", 5, -0.5f, 80, -5),
        };

        var count = batcher.Build(Fixtures.View(Fixtures.Looking()), meshes);

        Assert.Equal(1, count);
        Assert.SequenceEqual(new[] { 0 }, Candidates(batcher));
    }

    [Case]
    public static void A_mesh_that_straddles_the_edge_of_the_view_is_kept()
    {
        var models = Fixtures.Scene();
        var batcher = new MeshBatcher();
        var edge = 5 * MathF.Tan(MathF.PI / 6) * 2;

        batcher.Build(Fixtures.View(Fixtures.Looking()), [Fixtures.Candidate(models, "Copper", 1, edge - 0.5f, 0, -5)]);

        Assert.SequenceEqual(new[] { 0 }, Candidates(batcher), "the quad's left half is inside the right edge of the view");
    }

    [Case]
    public static void A_mesh_on_a_render_layer_the_camera_does_not_show_is_left_out()
    {
        var models = Fixtures.Scene();
        var batcher = new MeshBatcher();
        var camera = Fixtures.Looking();
        camera.LayerMask = 1u << 3;
        var meshes = new[]
        {
            Fixtures.Candidate(models, "Copper", 1, -0.5f, -0.5f, -5, layer: 0),
            Fixtures.Candidate(models, "Copper", 2, -0.5f, -0.5f, -5, layer: 3),
            Fixtures.Candidate(models, "Copper", 3, -0.5f, -0.5f, -5, layer: 40),
        };

        batcher.Build(Fixtures.View(camera), meshes);

        Assert.SequenceEqual(new[] { 1 }, Candidates(batcher), "only layer 3 is shown, and a layer past 31 is shown by no mask");
    }

    [Case]
    public static void Opaque_draws_are_grouped_by_material_in_the_order_each_first_appears_and_keep_input_order_within_one()
    {
        var models = Fixtures.Scene();
        var batcher = new MeshBatcher();
        var meshes = new[]
        {
            Fixtures.Candidate(models, "Steel", 1, -0.5f, -0.5f, -5),
            Fixtures.Candidate(models, "Copper", 2, -0.5f, -0.5f, -5),
            Fixtures.Candidate(models, "Steel", 3, -0.5f, -0.5f, -6),
            Fixtures.Candidate(models, "Copper", 4, -0.5f, -0.5f, -6),
            Fixtures.Candidate(models, "Steel", 5, -0.5f, -0.5f, -7),
        };

        batcher.Build(Fixtures.View(Fixtures.Looking()), meshes);

        Assert.SequenceEqual(new[] { 0, 2, 4, 1, 3 }, Candidates(batcher), "steel appears first, so steel's three come first, in input order");
        Assert.Equal(5, batcher.OpaqueCount);
    }

    [Case]
    public static void Blended_draws_follow_the_opaque_ones_farthest_first_and_level_ones_keep_input_order()
    {
        var models = Fixtures.Scene();
        var batcher = new MeshBatcher();
        var meshes = new[]
        {
            Fixtures.Candidate(models, "Glass", 1, -0.5f, -0.5f, -3),
            Fixtures.Candidate(models, "Copper", 2, -0.5f, -0.5f, -5),
            Fixtures.Candidate(models, "Glass", 3, -0.5f, -0.5f, -9),
            Fixtures.Candidate(models, "Glass", 4, -0.5f, -0.5f, -6),
            Fixtures.Candidate(models, "Glass", 5, -0.5f, -0.5f, -6),
        };

        batcher.Build(Fixtures.View(Fixtures.Looking()), meshes);

        Assert.SequenceEqual(new[] { 1, 2, 3, 4, 0 }, Candidates(batcher), "the opaque copper, then the glass from 9 away to 3 away, with the two at 6 in input order");
        Assert.Equal(1, batcher.OpaqueCount);
        Assert.SequenceEqual(new[] { false, true, true, true, true }, batcher.Draws.ToArray().Select(d => d.Blended));
    }

    [Case]
    public static void A_mesh_with_two_submeshes_makes_a_draw_for_each_with_the_submesh_own_material()
    {
        var models = Fixtures.Scene();
        var batcher = new MeshBatcher();

        batcher.Build(Fixtures.View(Fixtures.Looking()), [Fixtures.Candidate(models, "Pair", 1, -0.5f, -0.5f, -5)]);

        var draws = batcher.Draws.ToArray();
        Assert.Equal(2, draws.Length);
        Assert.SequenceEqual(new[] { 0, 1 }, draws.Select(d => d.Submesh));
        Assert.True(ReferenceEquals(models.GetMaterial("Copper"), draws[0].Material), "the first submesh is copper");
        Assert.True(ReferenceEquals(models.GetMaterial("Steel"), draws[1].Material), "the second submesh is steel");
    }

    [Case]
    public static void A_material_override_stands_in_for_the_material_of_every_submesh_and_decides_whether_the_draw_blends()
    {
        var models = Fixtures.Scene();
        var batcher = new MeshBatcher();
        var glass = models.GetMaterial("Glass");

        batcher.Build(Fixtures.View(Fixtures.Looking()), [Fixtures.Candidate(models, "Pair", 1, -0.5f, -0.5f, -5, material: glass)]);

        var draws = batcher.Draws.ToArray();
        Assert.Equal(2, draws.Length);
        Assert.True(draws.All(d => ReferenceEquals(glass, d.Material) && d.Blended), "both submeshes are drawn with the glass");
        Assert.Equal(0, batcher.OpaqueCount);
    }

    [Case]
    public static void The_drawing_matrix_squeezes_clip_space_into_the_cameras_viewport_while_culling_uses_the_whole_view()
    {
        var tolerance = Renderer3DTolerances.Get("clip-position");
        var camera = Fixtures.Looking();
        camera.ViewportX = 0;
        camera.ViewportWidth = 0.5f;

        var view = Fixtures.View(camera);

        // A point straight ahead is in the middle of the camera's view, which is the middle of the left half of the target: x = -0.5 in normalized device coordinates.
        var ahead = new Vector4(0, 0, -10, 1);
        var clip = Vector4.Transform(ahead, view.Clip);
        var cull = Vector4.Transform(ahead, view.Cull);
        Assert.Near(-0.5, clip.X / clip.W, tolerance, "the drawn clip x");
        Assert.Near(0, cull.X / cull.W, tolerance, "the culling clip x");
        Assert.Near(clip.Z / clip.W, cull.Z / cull.W, tolerance, "depth is untouched");
    }

    [Case]
    public static void A_camera_view_carries_where_the_camera_is_and_the_layers_it_shows()
    {
        var camera = Fixtures.Looking();
        camera.LayerMask = 6;

        var view = MeshCameraView.Create(camera, Fixtures.At(1, 2, 3), 200, 100);

        Assert.Equal(new Vector3(1, 2, 3), view.Position);
        Assert.Equal(6u, view.LayerMask);
        Assert.Equal(new Vector3(0, 0, -7), Vector3.Transform(new Vector3(1, 2, -4), view.View), "view space is the point relative to the camera");
    }
}
