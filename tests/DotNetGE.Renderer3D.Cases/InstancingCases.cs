using System.Linq;
using System.Numerics;
using System.Runtime.InteropServices;
using DotNetGE.Graphics;
using DotNetGE.Graphics.Cases;
using DotNetGE.Rhi;
using DotNetGE.Rhi.CommandStream;
using DotNetGE.Rhi.Null;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Renderer3D.Cases;

/// <summary>
/// Instancing in the 3D Renderer (ADR 0037) on the null Backend: which draws are one instanced draw, where each instance's object sits in the object buffer, and which draws stay single. Whether the batched draws
/// put the same pixels on the screen as the unbatched ones is the image Cases' business.
/// </summary>
public static class InstancingCases
{
    private const int ObjectSize = 144;

    private static MeshCandidate At(BakedModels models, string mesh, ulong entity, float z, byte layer = 0, MeshInstanceFlags flags = MeshInstanceFlags.None, MaterialAsset? material = null) =>
        Fixtures.Candidate(models, mesh, entity, -0.5f, -0.5f, z, layer, flags, material);

    private static float[] ObjectZs(RecordedFrame frame, int objects)
    {
        var write = frame.Of(Opcode.WriteBuffer).Single(w => w.Bytes("data").Length == objects * ObjectSize);
        var floats = MemoryMarshal.Cast<byte, float>(write.Bytes("data"));
        var zs = new float[objects];
        for (var i = 0; i < objects; i++)
        {
            zs[i] = floats[(i * 36) + 14];
        }

        return zs;
    }

    private static (uint InstanceCount, uint FirstInstance)[] Draws(RecordedFrame frame, int skip = 0) =>
        frame.Of(Opcode.DrawIndexed).Skip(skip).Select(d => (d.U32("instanceCount"), d.U32("firstInstance"))).ToArray();

    [Case]
    public static void Identical_instances_are_one_instanced_draw_over_consecutive_objects()
    {
        var stage = Stage.Create(Fixtures.Scene());
        var meshes = Enumerable.Range(0, 5).Select(i => At(stage.Models, "Copper", (ulong)(i + 1), -5 - i)).ToArray();

        var (frame, stats) = stage.Draw([Fixtures.Input(Fixtures.Looking())], meshes);

        Assert.Equal(new MeshRenderStats(Passes: 1, Draws: 1, ShadowDraws: 0, Instances: 5), stats);
        Assert.SequenceEqual(new[] { (5u, 0u) }, Draws(frame));
        Assert.SequenceEqual(new[] { -5f, -6f, -7f, -8f, -9f }, ObjectZs(frame, 5), "the objects are uploaded in the order of their slots");
    }

    [Case]
    public static void Instances_of_different_meshes_are_grouped_into_runs_by_mesh_and_the_objects_follow_the_groups()
    {
        var stage = Stage.Create(Fixtures.Scene());
        var meshes = new[]
        {
            At(stage.Models, "Copper", 1, -5),
            At(stage.Models, "Steel", 2, -6),
            At(stage.Models, "Copper", 3, -7),
            At(stage.Models, "Steel", 4, -8),
            At(stage.Models, "Copper", 5, -9),
        };

        var (frame, stats) = stage.Draw([Fixtures.Input(Fixtures.Looking())], meshes);

        Assert.Equal(2, stats.Draws);
        Assert.Equal(5, stats.Instances);
        Assert.SequenceEqual(new[] { (3u, 0u), (2u, 3u) }, Draws(frame), "three coppers from slot 0, then two steels from slot 3");
        Assert.SequenceEqual(new[] { -5f, -7f, -9f, -6f, -8f }, ObjectZs(frame, 5), "the coppers' objects, then the steels'");
    }

    [Case]
    public static void A_culled_instance_ends_a_run_and_the_next_instance_starts_another()
    {
        var stage = Stage.Create(Fixtures.Scene());
        var meshes = new[]
        {
            At(stage.Models, "Copper", 1, -5),
            At(stage.Models, "Copper", 2, 5),
            At(stage.Models, "Copper", 3, -6),
            At(stage.Models, "Copper", 4, -7),
        };

        var (frame, stats) = stage.Draw([Fixtures.Input(Fixtures.Looking())], meshes);

        Assert.Equal(new MeshRenderStats(Passes: 1, Draws: 2, ShadowDraws: 0, Instances: 3), stats);
        Assert.SequenceEqual(new[] { (1u, 0u), (2u, 2u) }, Draws(frame), "the one before the culled slot, and the two after it");
    }

    [Case]
    public static void An_override_material_makes_a_group_of_its_own_and_the_same_mesh_with_its_own_material_does_not_join_it()
    {
        var stage = Stage.Create(Fixtures.Scene());
        var steel = stage.Models.GetMesh("Steel").Submeshes[0].Material;
        var meshes = new[]
        {
            At(stage.Models, "Copper", 1, -5),
            At(stage.Models, "Copper", 2, -6, material: steel),
            At(stage.Models, "Copper", 3, -7),
            At(stage.Models, "Copper", 4, -8, material: steel),
        };

        var (frame, stats) = stage.Draw([Fixtures.Input(Fixtures.Looking())], meshes);

        Assert.Equal(2, stats.Draws);
        Assert.SequenceEqual(new[] { (2u, 0u), (2u, 2u) }, Draws(frame), "the plain coppers, then the coppers drawn as steel");
        Assert.SequenceEqual(new[] { -5f, -7f, -6f, -8f }, ObjectZs(frame, 4));
    }

    [Case]
    public static void The_submeshes_of_a_mesh_are_each_instanced_over_the_same_objects()
    {
        var stage = Stage.Create(Fixtures.Scene());
        var meshes = Enumerable.Range(0, 3).Select(i => At(stage.Models, "Pair", (ulong)(i + 1), -5 - i)).ToArray();

        var (frame, stats) = stage.Draw([Fixtures.Input(Fixtures.Looking())], meshes);

        Assert.Equal(new MeshRenderStats(Passes: 1, Draws: 2, ShadowDraws: 0, Instances: 6), stats);
        Assert.SequenceEqual(new[] { (3u, 0u), (3u, 0u) }, Draws(frame), "the copper submesh of three instances, and the steel one of the same three");
    }

    [Case]
    public static void Blended_draws_stay_single_and_far_to_near()
    {
        var stage = Stage.Create(Fixtures.Scene());
        var meshes = Enumerable.Range(0, 3).Select(i => At(stage.Models, "Glass", (ulong)(i + 1), -5 - i)).ToArray();

        var (frame, stats) = stage.Draw([Fixtures.Input(Fixtures.Looking())], meshes);

        Assert.Equal(new MeshRenderStats(Passes: 1, Draws: 3, ShadowDraws: 0, Instances: 3), stats);
        Assert.SequenceEqual(new[] { (1u, 2u), (1u, 1u), (1u, 0u) }, Draws(frame), "farthest first, each on its own: the order is the blend's, so the draws cannot be merged");
    }

    [Case]
    public static void With_instancing_off_every_instance_is_a_draw_of_its_own_by_its_index_in_the_list()
    {
        var stage = Stage.Create(Fixtures.Scene());
        stage.Renderer.InstancingEnabled = false;
        var meshes = new[]
        {
            At(stage.Models, "Copper", 1, -5),
            At(stage.Models, "Steel", 2, -6),
            At(stage.Models, "Copper", 3, -7),
            At(stage.Models, "Copper", 4, -8),
        };

        var (frame, stats) = stage.Draw([Fixtures.Input(Fixtures.Looking())], meshes);

        Assert.Equal(new MeshRenderStats(Passes: 1, Draws: 4, ShadowDraws: 0, Instances: 4), stats);
        Assert.SequenceEqual(new[] { (1u, 0u), (1u, 2u), (1u, 3u), (1u, 1u) }, Draws(frame), "grouped by material as before, in list order within it");
        Assert.SequenceEqual(new[] { -5f, -6f, -7f, -8f }, ObjectZs(frame, 4), "the objects are in the list's order");
    }

    [Case]
    public static void The_shadow_pass_draws_the_casters_of_one_mesh_as_one_instanced_draw()
    {
        var stage = Stage.Create(Fixtures.Scene());
        var meshes = Enumerable.Range(0, 4).Select(i => At(stage.Models, i % 2 == 0 ? "Copper" : "Steel", (ulong)(i + 1), -5 - i)).ToArray();

        var (frame, stats) = stage.Draw([Fixtures.Input(Fixtures.Looking())], meshes, [Fixtures.Sun(new Vector3(-1, -1, -1))]);

        Assert.Equal(new MeshRenderStats(Passes: 2, Draws: 2, ShadowDraws: 2, Instances: 4, ShadowInstances: 4), stats);
        Assert.SequenceEqual(new[] { (2u, 0u), (2u, 2u) }, Draws(frame).Take(2), "the shadow pass: two coppers, then two steels");
        Assert.SequenceEqual(new[] { (2u, 0u), (2u, 2u) }, Draws(frame, skip: 2));
    }

    [Case]
    public static void A_mesh_that_casts_no_shadow_splits_the_shadow_run_and_not_the_lit_one()
    {
        var stage = Stage.Create(Fixtures.Scene());
        var meshes = new[]
        {
            At(stage.Models, "Copper", 1, -5),
            At(stage.Models, "Copper", 2, -6, flags: MeshInstanceFlags.NoCastShadows),
            At(stage.Models, "Copper", 3, -7),
        };

        var (frame, stats) = stage.Draw([Fixtures.Input(Fixtures.Looking())], meshes, [Fixtures.Sun(new Vector3(-1, -1, -1))]);

        Assert.Equal(new MeshRenderStats(Passes: 2, Draws: 1, ShadowDraws: 2, Instances: 3, ShadowInstances: 2), stats);
        Assert.SequenceEqual(new[] { (1u, 0u), (1u, 2u) }, Draws(frame).Take(2), "the shadow pass skips the slot of the one that does not cast");
        Assert.SequenceEqual(new[] { (3u, 0u) }, Draws(frame, skip: 2), "the lit pass draws all three");
    }

    [Case]
    public static void A_scene_of_ten_thousand_instances_of_two_meshes_is_two_draws_for_the_camera_and_two_for_the_shadow()
    {
        var stage = Stage.Create(Fixtures.Scene());
        var meshes = Grid(stage.Models, 100, 100);

        var (frame, stats) = stage.Draw([Fixtures.Input(Fixtures.Looking())], meshes, [Fixtures.Sun(new Vector3(-1, -1, -1))]);

        Assert.Equal(new MeshRenderStats(Passes: 2, Draws: 2, ShadowDraws: 2, Instances: 10000, ShadowInstances: 10000), stats);
        Assert.SequenceEqual(new[] { (5000u, 0u), (5000u, 5000u) }, Draws(frame, skip: 2), "the half of the grid that is copper, then the half that is steel");
    }

    [Case]
    public static void With_instancing_off_the_same_ten_thousand_instances_are_ten_thousand_draws()
    {
        var stage = Stage.Create(Fixtures.Scene());
        stage.Renderer.InstancingEnabled = false;
        var meshes = Grid(stage.Models, 100, 100);

        var (_, stats) = stage.Draw([Fixtures.Input(Fixtures.Looking())], meshes, [Fixtures.Sun(new Vector3(-1, -1, -1))]);

        Assert.Equal(new MeshRenderStats(Passes: 2, Draws: 10000, ShadowDraws: 10000, Instances: 10000, ShadowInstances: 10000), stats);
    }

    /// <summary>A grid of columns by rows of unit quads in front of the camera, tenth of a unit apart, alternately copper and steel by column so each mesh is half of the grid.</summary>
    private static MeshCandidate[] Grid(BakedModels models, int columns, int rows)
    {
        var meshes = new MeshCandidate[columns * rows];
        for (var i = 0; i < meshes.Length; i++)
        {
            var column = i % columns;
            var row = i / columns;
            meshes[i] = Fixtures.Candidate(models, column % 2 == 0 ? "Copper" : "Steel", (ulong)(i + 1), -5 + (column * 0.1f), -5 + (row * 0.1f), -20);
        }

        return meshes;
    }
}
