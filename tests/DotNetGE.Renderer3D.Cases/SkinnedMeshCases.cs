using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Runtime.InteropServices;
using DotNetGE.Assets;
using DotNetGE.Ecs;
using DotNetGE.Graphics;
using DotNetGE.Graphics.Cases;
using DotNetGE.Rhi.CommandStream;
using DotNetGE.Rhi.Null;
using DotNetGE.Testing.Cases;
using DotNetGE.Transforms;

namespace DotNetGE.Renderer3D.Cases;

/// <summary>
/// Skinned and morphed meshes in the 3D Renderer (ADR 0028, ADR 0010) on the null Backend: what the Render System takes out of a World (the skin, the Skin Palette of the skeleton, the morph weights), and what
/// the renderer asks of the RHI for them (separate pipelines made on first use, the palette and the per-vertex data in storage buffers, the shadow pass deformed the same way). What the shaders do with the data is the
/// image Cases' business.
/// </summary>
public static class SkinnedMeshCases
{
    private const int ObjectSize = 144;
    private const int Vec4 = 16;

    private static readonly Vector3 Middle = new(-0.5f, -0.5f, -5);

    private static SkinAsset LoadedSkin(BakedModels models) =>
        models.Assets.TryGet(BakedModels.Skin, out var skin) && skin is not null ? skin : throw new InvalidOperationException("the skin did not load");

    private static MeshCandidate Skinned(BakedModels models, string mesh, ulong entity, float z, Matrix4x4[]? joints, MorphWeights morph = default, SkinAsset? skin = null) =>
        Fixtures.Candidate(models, mesh, entity, Middle.X, Middle.Y, z) with { Deformation = new MeshDeformation(skin ?? LoadedSkin(models), joints, morph) };

    private static float[] Floats(DecodedCommand write) => MemoryMarshal.Cast<byte, float>(write.Bytes("data")).ToArray();

    private static IEnumerable<float[]> Writes(RecordedFrame frame, int bytes) => frame.Of(Opcode.WriteBuffer).Where(w => w.Bytes("data").Length == bytes).Select(Floats);

    private static (List<MeshCameraInput> Cameras, List<MeshCandidate> Meshes, List<MeshLight> Lights) Lists() => ([], [], []);

    private static Entity AddSkinnedMesh(World world, BakedModels models, Entity skeleton, string mesh = "Copper")
    {
        var entity = world.Create();
        world.Add(entity, MeshInstance.Create(models.Mesh(mesh)));
        world.Add(entity, Fixtures.Identity);
        world.Add(entity, new SkinnedMesh { Skin = BakedModels.Skin, Skeleton = skeleton });
        return entity;
    }

    [Case]
    public static void Gather_gives_a_skinned_mesh_its_skin_and_the_palette_and_morph_weights_of_its_skeleton()
    {
        var models = Fixtures.SkinnedScene();
        var world = new World();
        var skeleton = world.Create();
        var palette = Fixtures.Palette();
        SkinPalettes.Of(world).Publish(skeleton, palette, [0.5f, 0.25f]);
        AddSkinnedMesh(world, models, skeleton);
        var (cameras, meshes, lights) = Lists();

        MeshSystems.Gather(world, models.Assets, 0f, cameras, meshes, lights);

        var deformation = meshes.Single().Deformation ?? throw new CaseAssertionException("the mesh has no deformation");
        Assert.True(ReferenceEquals(LoadedSkin(models), deformation.Skin), "the loaded skin");
        Assert.True(ReferenceEquals(palette, deformation.Joints), "the palette the skeleton's Animation System published, not a copy of it");
        Assert.Equal(0.5f, deformation.Morph.W0);
        Assert.Equal(0.25f, deformation.Morph.W1);
        Assert.Equal(0f, deformation.Morph.W2, "targets the palette has no weight for are zero");
    }

    [Case]
    public static void The_morph_weights_component_of_a_mesh_wins_over_the_weights_of_the_palette()
    {
        var models = Fixtures.SkinnedScene();
        var world = new World();
        var skeleton = world.Create();
        SkinPalettes.Of(world).Publish(skeleton, Fixtures.Palette(), [0.5f, 0.25f]);
        var mine = AddSkinnedMesh(world, models, skeleton);
        world.Add(mine, new MorphWeights { W0 = 0.9f, W1 = 0.1f, W7 = 1 });
        var (cameras, meshes, lights) = Lists();

        MeshSystems.Gather(world, models.Assets, 0f, cameras, meshes, lights);

        var morph = meshes.Single().Deformation!.Value.Morph;
        Assert.SequenceEqual(new[] { 0.9f, 0.1f, 0, 0, 0, 0, 0, 1 }, Enumerable.Range(0, MorphWeights.Capacity).Select(i => morph[i]));
    }

    [Case]
    public static void A_skinned_mesh_whose_skeleton_has_no_palette_is_drawn_in_its_bind_pose_and_one_whose_skin_is_not_loaded_is_left_out()
    {
        var models = Fixtures.SkinnedScene();
        var world = new World();
        var skeleton = world.Create();
        AddSkinnedMesh(world, models, skeleton);
        var plain = world.Create();
        world.Add(plain, MeshInstance.Create(models.Mesh("Steel")));
        world.Add(plain, Fixtures.Identity);
        world.Add(plain, new SkinnedMesh());
        var unloaded = world.Create();
        world.Add(unloaded, MeshInstance.Create(models.Mesh("Glass")));
        world.Add(unloaded, Fixtures.Identity);
        world.Add(unloaded, new SkinnedMesh { Skin = new AssetRef<SkinAsset>(AssetId.FromPath("models/nothing.skin")), Skeleton = skeleton });
        var (cameras, meshes, lights) = Lists();

        MeshSystems.Gather(world, models.Assets, 0f, cameras, meshes, lights);

        Assert.Equal(2, meshes.Count, "the unloaded skin's mesh is left out");
        Assert.True(meshes[0].Deformation is { Joints: null }, "no palette: the joints are not there, the skin still is");
        Assert.True(meshes[1].Deformation is null, "a skinned mesh Component without a skin names nothing to deform by");
    }

    [Case]
    public static void A_skinned_draw_makes_the_skinned_pipelines_on_first_use_and_a_plain_frame_makes_none()
    {
        var stage = Stage.Create(Fixtures.SkinnedScene(), skinned: true);
        var cameras = new[] { Fixtures.Input(Fixtures.Looking()) };
        var plain = Fixtures.Candidate(stage.Models, "Copper", 1, Middle.X, Middle.Y, Middle.Z);
        var sun = new[] { Fixtures.Sun(new Vector3(-1, -1, -1)) };

        stage.Draw(cameras, [plain], sun);
        Assert.Equal(3, stage.CountSinceStart(Opcode.CreateRenderPipeline), "the opaque, blending and shadow pipelines and no others for a frame with no skinned mesh");
        var createdAfterPlain = stage.CountSinceStart(Opcode.CreateBindGroupLayout);

        var skinned = Skinned(stage.Models, "Copper", 2, Middle.Z, Fixtures.Palette());
        var (first, _) = stage.Draw(cameras, [skinned], sun);
        Assert.Equal(6, stage.CountSinceStart(Opcode.CreateRenderPipeline), "the skinned opaque, blending and shadow pipelines are added");
        Assert.True(stage.CountSinceStart(Opcode.CreateBindGroupLayout) > createdAfterPlain, "with a layout for the skin data");
        Assert.True(first.Of(Opcode.CreateBuffer).Count >= 2, "the palette's buffer and the skin's");

        var (second, _) = stage.Draw(cameras, [skinned], sun);
        Assert.Equal(6, stage.CountSinceStart(Opcode.CreateRenderPipeline));
        Assert.Equal(0, second.Of(Opcode.CreateBuffer).Count, "the buffers are kept between frames");
        Assert.Equal(0, second.Of(Opcode.CreateBindGroup).Count, "and so are the bind groups");
    }

    [Case]
    public static void A_skinned_mesh_is_drawn_with_its_own_pipeline_and_a_skin_bind_group_after_the_frame_and_material_groups()
    {
        var stage = Stage.Create(Fixtures.SkinnedScene(), skinned: true);
        var cameras = new[] { Fixtures.Input(Fixtures.Looking()) };

        var (plain, _) = stage.Draw(cameras, [Fixtures.Candidate(stage.Models, "Copper", 1, Middle.X, Middle.Y, Middle.Z)]);
        var (frame, stats) = stage.Draw(cameras, [Skinned(stage.Models, "Copper", 1, Middle.Z, Fixtures.Palette())]);

        Assert.Equal(new MeshRenderStats(Passes: 1, Draws: 1, ShadowDraws: 0), stats);
        var pipeline = frame.Of(Opcode.SetPipeline).Single();
        Assert.True(pipeline.U64("pipeline") != plain.Of(Opcode.SetPipeline).Single().U64("pipeline"), "a skinned mesh does not use the plain pipeline");
        var groups = frame.Of(Opcode.SetBindGroup).Select(c => c.U32("index")).ToArray();
        Assert.SequenceEqual(new uint[] { 0, 1, 2 }, groups, "the frame, the material and the skin");
        Assert.Equal(0u, frame.Of(Opcode.DrawIndexed).Single().U32("firstInstance"), "the object index is the mesh's, as for a plain mesh");
    }

    [Case]
    public static void The_palette_block_holds_the_vertex_count_the_morph_weights_and_every_joint_matrix_and_the_object_names_it()
    {
        var stage = Stage.Create(Fixtures.SkinnedScene(), skinned: true);
        var palette = Fixtures.Palette();
        var morph = new MorphWeights { W0 = 0.5f, W1 = 0.25f, W5 = 0.75f };
        var mesh = Skinned(stage.Models, "Copper", 1, Middle.Z, palette, morph);

        var (frame, _) = stage.Draw([Fixtures.Input(Fixtures.Looking())], [mesh]);

        // Three joints make a block as long as the frame's constants, so the block is the one that starts with its header.
        var block = Writes(frame, (3 + (4 * palette.Length)) * Vec4).Single(b => b[0] == 4 && b[1] == 1 && b[2] == 8 && b[3] == 0);
        Assert.SequenceEqual(new float[] { 4, 1, 8, 0 }, block[..4], "the header: four vertices, with joints, the per-vertex morph data after eight vec4 of joints and weights");
        Assert.SequenceEqual(new[] { 0.5f, 0.25f, 0, 0, 0, 0, 0, 0 }, block[4..12], "the weights, with those past the skin's two targets zero: the 0.75 on the sixth is dropped");
        for (var j = 0; j < palette.Length; j++)
        {
            var m = palette[j];
            var expected = new[] { m.M11, m.M12, m.M13, m.M14, m.M21, m.M22, m.M23, m.M24, m.M31, m.M32, m.M33, m.M34, m.M41, m.M42, m.M43, m.M44 };
            Assert.SequenceEqual(expected, block[(12 + (16 * j))..(12 + (16 * (j + 1)))], $"joint {j}'s matrix as the Skin Palette has it, row by row");
        }

        var objects = Writes(frame, ObjectSize).Single();
        Assert.Equal(1f, objects[33], "the object points at the block that starts at vec4 0, as 1 (0 means not skinned)");
    }

    [Case]
    public static void The_skins_per_vertex_data_is_joints_and_weights_then_each_morph_targets_position_and_normal_deltas_in_one_buffer()
    {
        var stage = Stage.Create(Fixtures.SkinnedScene(), skinned: true);

        var (frame, _) = stage.Draw([Fixtures.Input(Fixtures.Looking())], [Skinned(stage.Models, "Copper", 1, Middle.Z, Fixtures.Palette())]);

        var data = Writes(frame, ((4 * 2) + (2 * 4 * 2)) * Vec4).Single();
        Assert.SequenceEqual(new float[] { 0, 1, 0, 0, 0.75f, 0.25f, 0, 0 }, data[..8], "vertex 0: its four joint indices as floats, then its four weights");
        Assert.SequenceEqual(new float[] { 0, 2, 1, 0, 0.5f, 0.25f, 0.25f, 0 }, data[24..32], "vertex 3");
        var morph = data[32..];
        var skin = Fixtures.Skin();
        float[] Vec(ReadOnlySpan<float> deltas, int target, int vertex) => [.. deltas.Slice(((target * 4) + vertex) * 3, 3), 0];
        Assert.SequenceEqual(Vec(skin.PositionDeltas, 0, 1), morph[8..12], "target 0, vertex 1: the position delta");
        Assert.SequenceEqual(Vec(skin.NormalDeltas, 0, 1), morph[12..16], "and the normal delta after it");
        Assert.SequenceEqual(Vec(skin.PositionDeltas, 1, 2), morph[48..52], "target 1, vertex 2: the entries are target by target, then vertex by vertex, two vec4 each");
        Assert.SequenceEqual(new float[] { 0, 0, -1, 0 }, morph[48..52], "which is the fixture's (0, 0, -1)");
    }

    [Case]
    public static void A_skeleton_with_too_few_joints_for_the_skin_leaves_the_vertices_where_the_bind_pose_has_them_and_still_applies_the_morph()
    {
        var stage = Stage.Create(Fixtures.SkinnedScene(), skinned: true);
        var tooShort = Fixtures.Palette()[..2];

        var (frame, _) = stage.Draw([Fixtures.Input(Fixtures.Looking())], [Skinned(stage.Models, "Copper", 1, Middle.Z, tooShort, new MorphWeights { W0 = 1 })]);

        var block = Writes(frame, 3 * Vec4).Single(b => b[0] == 4);
        Assert.SequenceEqual(new float[] { 4, 0, 8, 0, 1, 0, 0, 0, 0, 0, 0, 0 }, block, "no joints in the block, the weights are there");
        Assert.Equal(1, frame.Of(Opcode.SetBindGroup).Count(c => c.U32("index") == 2), "the mesh is still drawn by the skinned pipeline for its morph");
    }

    [Case]
    public static void A_skin_with_joints_and_no_morph_whose_skeleton_has_no_palette_is_drawn_by_the_plain_pipeline()
    {
        var joints = new SkinAsset(4, [0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0], [1, 0, 0, 0, 1, 0, 0, 0, 1, 0, 0, 0, 1, 0, 0, 0]);
        var stage = Stage.Create(Fixtures.SkinnedScene(), skinned: true);
        var plain = stage.Draw([Fixtures.Input(Fixtures.Looking())], [Fixtures.Candidate(stage.Models, "Copper", 1, Middle.X, Middle.Y, Middle.Z)]).Frame;

        var (frame, _) = stage.Draw([Fixtures.Input(Fixtures.Looking())], [Skinned(stage.Models, "Copper", 1, Middle.Z, null, skin: joints)]);

        Assert.Equal(plain.Of(Opcode.SetPipeline).Single().U64("pipeline"), frame.Of(Opcode.SetPipeline).Single().U64("pipeline"));
        Assert.Equal(0, frame.Of(Opcode.SetBindGroup).Count(c => c.U32("index") == 2));
    }

    [Case]
    public static void A_renderer_made_without_skinned_shaders_draws_a_deformed_mesh_in_its_bind_pose()
    {
        var stage = Stage.Create(Fixtures.SkinnedScene());
        var plain = stage.Draw([Fixtures.Input(Fixtures.Looking())], [Fixtures.Candidate(stage.Models, "Copper", 1, Middle.X, Middle.Y, Middle.Z)]).Frame;

        var (frame, stats) = stage.Draw([Fixtures.Input(Fixtures.Looking())], [Skinned(stage.Models, "Copper", 1, Middle.Z, Fixtures.Palette())]);

        Assert.Equal(1, stats.Draws);
        Assert.Equal(plain.Of(Opcode.SetPipeline).Single().U64("pipeline"), frame.Of(Opcode.SetPipeline).Single().U64("pipeline"));
        Assert.Equal(3, stage.CountSinceStart(Opcode.CreateRenderPipeline), "no skinned pipeline was made");
    }

    [Case]
    public static void The_shadow_pass_draws_a_skinned_caster_with_the_skinned_shadow_pipeline_and_the_skin_group_the_lit_pass_uses()
    {
        var stage = Stage.Create(Fixtures.SkinnedScene(), skinned: true);
        var meshes = new[]
        {
            Fixtures.Candidate(stage.Models, "Steel", 1, Middle.X, Middle.Y, Middle.Z),
            Skinned(stage.Models, "Copper", 2, Middle.Z - 1, Fixtures.Palette()),
        };

        var (frame, stats) = stage.Draw([Fixtures.Input(Fixtures.Looking())], meshes, [Fixtures.Sun(new Vector3(-1, -1, -1))]);

        Assert.Equal(new MeshRenderStats(Passes: 2, Draws: 2, ShadowDraws: 2), stats);
        var pipelines = frame.Of(Opcode.SetPipeline);
        var shadowSkin = frame.Of(Opcode.SetBindGroup).First(c => c.U32("index") == 1 && c.U32Array("dynamicOffsets").Length == 0);
        var litSkin = frame.Of(Opcode.SetBindGroup).Last(c => c.U32("index") == 2);
        Assert.Equal(4, pipelines.Count, "in the shadow pass the plain caster then the skinned one, in the lit pass the same");
        Assert.True(pipelines[0].U64("pipeline") != pipelines[1].U64("pipeline"), "the skinned caster has its own shadow pipeline");
        Assert.Equal(shadowSkin.U64("group"), litSkin.U64("group"), "one skin bind group serves both passes");
        var shadowDraws = frame.Of(Opcode.DrawIndexed).Take(2).ToArray();
        Assert.SequenceEqual(new uint[] { 0, 1 }, shadowDraws.Select(d => d.U32("firstInstance")));
    }

    [Case]
    public static void Plain_and_skinned_draws_in_one_pass_switch_pipelines_and_bind_the_frame_and_material_again_each_time()
    {
        var stage = Stage.Create(Fixtures.SkinnedScene(), skinned: true);
        var meshes = new[]
        {
            Fixtures.Candidate(stage.Models, "Copper", 1, Middle.X, Middle.Y, Middle.Z),
            Skinned(stage.Models, "Copper", 2, Middle.Z - 1, Fixtures.Palette()),
            Fixtures.Candidate(stage.Models, "Copper", 3, Middle.X, Middle.Y, Middle.Z - 2),
        };

        var (frame, stats) = stage.Draw([Fixtures.Input(Fixtures.Looking())], meshes);

        Assert.Equal(3, stats.Draws);
        var names = Stage.Encoded(frame).Select(c => c.Name).ToArray();
        Assert.Equal(3, names.Count(n => n == "SetPipeline"), "plain, skinned, plain");
        Assert.Equal(3, frame.Of(Opcode.SetBindGroup).Count(c => c.U32("index") == 0), "the frame constants are bound after every pipeline change, since a pipeline with another layout may drop them");
        Assert.Equal(3, frame.Of(Opcode.SetBindGroup).Count(c => c.U32("index") == 1), "and so is the material");
        Assert.SequenceEqual(new uint[] { 0, 1, 2 }, frame.Of(Opcode.DrawIndexed).Select(d => d.U32("firstInstance")));
    }

    [Case]
    public static void A_skin_nothing_has_drawn_for_a_while_gives_its_buffers_back()
    {
        var stage = Stage.Create(Fixtures.SkinnedScene(), skinned: true);
        var cameras = new[] { Fixtures.Input(Fixtures.Looking()) };
        stage.Draw(cameras, [Skinned(stage.Models, "Copper", 1, Middle.Z, Fixtures.Palette())]);
        var plain = new[] { Fixtures.Candidate(stage.Models, "Copper", 1, Middle.X, Middle.Y, Middle.Z) };

        for (var frame = 0; frame < 100; frame++)
        {
            stage.Draw(cameras, plain);
        }

        stage.Drain();
        var destroyedBefore = stage.CountSinceStart(Opcode.DestroyBuffer);
        for (var frame = 0; frame < 30; frame++)
        {
            stage.Draw(cameras, plain);
        }

        stage.Drain();
        Assert.True(stage.CountSinceStart(Opcode.DestroyBuffer) > destroyedBefore, "after 120 frames unused the skin's buffer and bind group are destroyed");
        var again = stage.Draw(cameras, [Skinned(stage.Models, "Copper", 1, Middle.Z, Fixtures.Palette())]).Frame;
        Assert.True(Writes(again, ((4 * 2) + (2 * 4 * 2)) * Vec4).Count() == 1, "and a skin that comes back is uploaded again");
    }
}
