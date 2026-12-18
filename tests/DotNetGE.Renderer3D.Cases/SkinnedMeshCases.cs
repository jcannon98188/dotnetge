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

    /// <summary>Far enough down the view that the fixture's palette, which carries the quad up to nine metres off along every axis, leaves it in view (a mesh is culled by where its joints carry it).</summary>
    private const float FarZ = -40;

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
        Assert.Equal(4, stage.CountSinceStart(Opcode.CreateRenderPipeline), "the opaque, blending, shadow and resolve pipelines and no others for a frame with no skinned mesh");
        var createdAfterPlain = stage.CountSinceStart(Opcode.CreateBindGroupLayout);

        var skinned = Skinned(stage.Models, "Copper", 2, Middle.Z, Fixtures.Palette());
        var (first, _) = stage.Draw(cameras, [skinned], sun);
        Assert.Equal(7, stage.CountSinceStart(Opcode.CreateRenderPipeline), "the skinned opaque, blending and shadow pipelines are added");
        Assert.True(stage.CountSinceStart(Opcode.CreateBindGroupLayout) > createdAfterPlain, "with a layout for the skin data");
        Assert.True(first.Of(Opcode.CreateBuffer).Count >= 2, "the palette's buffer and the skin's");

        var (second, _) = stage.Draw(cameras, [skinned], sun);
        Assert.Equal(7, stage.CountSinceStart(Opcode.CreateRenderPipeline));
        Assert.Equal(0, second.Of(Opcode.CreateBuffer).Count, "the buffers are kept between frames");
        Assert.Equal(0, second.Of(Opcode.CreateBindGroup).Count, "and so are the bind groups");
    }

    [Case]
    public static void A_skinned_mesh_is_drawn_with_its_own_pipeline_and_a_skin_bind_group_after_the_frame_and_material_groups()
    {
        var stage = Stage.Create(Fixtures.SkinnedScene(), skinned: true);
        var cameras = new[] { Fixtures.Input(Fixtures.Looking()) };

        var (plain, _) = stage.Draw(cameras, [Fixtures.Candidate(stage.Models, "Copper", 1, Middle.X, Middle.Y, Middle.Z)]);
        var (frame, stats) = stage.Draw(cameras, [Skinned(stage.Models, "Copper", 1, FarZ, Fixtures.Palette())]);

        Assert.Equal(new MeshRenderStats(Passes: 2, Draws: 1, ShadowDraws: 0, Instances: 1), stats);
        var pipeline = stage.MeshPipelines(frame).Single();
        Assert.True(pipeline.U64("pipeline") != stage.MeshPipelines(plain).Single().U64("pipeline"), "a skinned mesh does not use the plain pipeline");
        var groups = frame.Of(Opcode.SetBindGroup).Select(c => c.U32("index")).ToArray();
        Assert.SequenceEqual(new uint[] { 0, 1, 2, 0 }, groups, "the frame, the material and the skin, then the resolve's exposure");
        Assert.Equal(0u, frame.Of(Opcode.DrawIndexed).Single().U32("firstInstance"), "the object index is the mesh's, as for a plain mesh");
    }

    [Case]
    public static void Deformed_instances_of_one_mesh_are_never_batched_because_each_has_its_own_palette_block()
    {
        var stage = Stage.Create(Fixtures.SkinnedScene(), skinned: true);
        var meshes = new[]
        {
            Skinned(stage.Models, "Copper", 1, FarZ, Fixtures.Palette()),
            Skinned(stage.Models, "Copper", 2, FarZ - 1, Fixtures.Palette()),
            Fixtures.Candidate(stage.Models, "Copper", 3, Middle.X, Middle.Y, Middle.Z),
            Fixtures.Candidate(stage.Models, "Copper", 4, Middle.X, Middle.Y, Middle.Z - 1),
        };

        var (frame, stats) = stage.Draw([Fixtures.Input(Fixtures.Looking())], meshes, [Fixtures.Sun(new Vector3(-1, -1, -1))]);

        Assert.Equal(new MeshRenderStats(Passes: 3, Draws: 3, ShadowDraws: 3, Instances: 4, ShadowInstances: 4), stats);
        var draws = frame.Of(Opcode.DrawIndexed).Select(d => (d.U32("instanceCount"), d.U32("firstInstance"))).ToArray();
        Assert.SequenceEqual(new[] { (1u, 0u), (1u, 1u), (2u, 2u) }, draws.Take(3), "the shadow pass: the two deformed ones singly, then the two plain ones together");
        Assert.SequenceEqual(new[] { (1u, 0u), (1u, 1u), (2u, 2u) }, draws.Skip(3), "the lit pass: the same");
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

        Assert.Equal(stage.MeshPipelines(plain).Single().U64("pipeline"), stage.MeshPipelines(frame).Single().U64("pipeline"));
        Assert.Equal(0, frame.Of(Opcode.SetBindGroup).Count(c => c.U32("index") == 2));
    }

    [Case]
    public static void A_renderer_made_without_skinned_shaders_draws_a_deformed_mesh_in_its_bind_pose()
    {
        var stage = Stage.Create(Fixtures.SkinnedScene());
        var plain = stage.Draw([Fixtures.Input(Fixtures.Looking())], [Fixtures.Candidate(stage.Models, "Copper", 1, Middle.X, Middle.Y, Middle.Z)]).Frame;

        var (frame, stats) = stage.Draw([Fixtures.Input(Fixtures.Looking())], [Skinned(stage.Models, "Copper", 1, FarZ, Fixtures.Palette())]);

        Assert.Equal(1, stats.Draws);
        Assert.Equal(stage.MeshPipelines(plain).Single().U64("pipeline"), stage.MeshPipelines(frame).Single().U64("pipeline"));
        Assert.Equal(4, stage.CountSinceStart(Opcode.CreateRenderPipeline), "no skinned pipeline was made: the opaque, blending, shadow and resolve pipelines");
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

        Assert.Equal(new MeshRenderStats(Passes: 3, Draws: 2, ShadowDraws: 2, Instances: 2, ShadowInstances: 2), stats);
        var pipelines = stage.MeshPipelines(frame);
        var shadowSkin = frame.Of(Opcode.SetBindGroup).First(c => c.U32("index") == 1 && c.U32Array("dynamicOffsets").Length == 0);
        var litSkin = frame.Of(Opcode.SetBindGroup).Last(c => c.U32("index") == 2);
        Assert.Equal(4, pipelines.Count, "in the shadow pass the plain caster then the skinned one, in the lit pass the same");
        Assert.True(pipelines[0].U64("pipeline") != pipelines[1].U64("pipeline"), "the skinned caster has its own shadow pipeline");
        Assert.Equal(shadowSkin.U64("group"), litSkin.U64("group"), "one skin bind group serves both passes");
        var shadowDraws = frame.Of(Opcode.DrawIndexed).Take(2).ToArray();
        Assert.SequenceEqual(new uint[] { 0, 1 }, shadowDraws.Select(d => d.U32("firstInstance")));
    }

    [Case]
    public static void An_alpha_masked_skinned_caster_has_a_shadow_pipeline_of_its_own_with_the_skin_group_then_the_material_group()
    {
        var stage = Stage.Create(Fixtures.SkinnedScene(), skinned: true);
        var leaf = stage.Models.GetMaterial("Leaf");
        var sun = new[] { Fixtures.Sun(new Vector3(-1, -1, -1)) };
        var cameras = new[] { Fixtures.Input(Fixtures.Looking()) };
        var plain = Skinned(stage.Models, "Copper", 1, Middle.Z, Fixtures.Palette());
        var masked = Skinned(stage.Models, "Copper", 2, Middle.Z - 1, Fixtures.Palette()) with { MaterialOverride = leaf };

        var (first, stats) = stage.Draw(cameras, [plain, masked], sun);
        var (second, _) = stage.Draw(cameras, [plain, masked], sun);

        Assert.Equal(2, stats.ShadowDraws);
        var shadow = first.Of(Opcode.SetPipeline).Take(2).Select(c => c.U64("pipeline")).ToArray();
        Assert.True(shadow[0] != shadow[1], "the masked skinned caster is not drawn by the opaque skinned shadow pipeline");
        Assert.Equal(0UL, stage.PipelineCreated(shadow[0]).U64("fragmentModule"), "the opaque skinned caster keeps the depth-only pipeline");
        Assert.True(stage.PipelineCreated(shadow[1]).U64("fragmentModule") != 0UL, "the masked one has a fragment stage");
        var shadowGroups = first.Of(Opcode.SetBindGroup).Take(5).Select(c => c.U32("index")).ToArray();
        Assert.SequenceEqual(new uint[] { 0, 1, 0, 1, 2 }, shadowGroups, "light and skin for the opaque one, then light, skin and material for the masked one");
        Assert.Equal(0, second.Of(Opcode.CreateRenderPipeline).Count, "the masked skinned pipeline is made once");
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
        Assert.Equal(3, stage.MeshPipelines(frame).Count, "plain, skinned, plain");
        Assert.Equal(4, names.Count(n => n == "SetPipeline"), "and the resolve's");
        Assert.Equal(4, frame.Of(Opcode.SetBindGroup).Count(c => c.U32("index") == 0), "the frame constants are bound after every pipeline change, since a pipeline with another layout may drop them");
        Assert.Equal(3, frame.Of(Opcode.SetBindGroup).Count(c => c.U32("index") == 1), "and so is the material");
        Assert.SequenceEqual(new uint[] { 0, 1, 2 }, frame.Of(Opcode.DrawIndexed).Select(d => d.U32("firstInstance")));
    }

    /// <summary>
    /// Skinned meshes are not batched (ADR 0036): the renderer makes one draw call for each instance of a mesh, plain or skinned, never one instanced draw for several (the batcher only orders draws to save state changes),
    /// and a skinned instance carries a palette of its own, so two instances of one mesh and one skin in two poses are two draws whose objects point at two palette blocks, each with its own joint matrices, over the one
    /// skin bind group that holds their shared per-vertex data.
    /// </summary>
    [Case]
    public static void Two_instances_of_one_skinned_mesh_are_two_draws_with_a_palette_block_each_over_one_skin_group()
    {
        var stage = Stage.Create(Fixtures.SkinnedScene(), skinned: true);
        var first = Fixtures.Palette();
        var second = new[] { first[2], first[0], first[1] };
        var meshes = new[]
        {
            Skinned(stage.Models, "Copper", 1, FarZ, first),
            Skinned(stage.Models, "Copper", 2, FarZ - 1, second),
        };

        var (frame, stats) = stage.Draw([Fixtures.Input(Fixtures.Looking())], meshes);

        Assert.Equal(new MeshRenderStats(Passes: 2, Draws: 2, ShadowDraws: 0, Instances: 2), stats);
        var draws = frame.Of(Opcode.DrawIndexed).ToArray();
        Assert.Equal(2, draws.Length, "one draw call for each instance");
        Assert.True(draws.All(d => d.U32("instanceCount") == 1), "none of them is instanced");
        Assert.SequenceEqual(new uint[] { 0, 1 }, draws.Select(d => d.U32("firstInstance")).OrderBy(i => i).ToArray(), "each names its own object");
        Assert.Equal(1, frame.Of(Opcode.SetBindGroup).Count(c => c.U32("index") == 2), "the two instances share the skin's per-vertex group, bound once");

        // Both palettes are in the frame's palette storage, one block of a header, two weight vec4 and three matrices each, and each object names the block that holds its own.
        var blockSize = (3 + (4 * first.Length)) * Vec4;
        var blocks = Writes(frame, 2 * blockSize).Single();
        float[] Matrices(int block) => blocks[((block * blockSize / sizeof(float)) + 12)..((block + 1) * blockSize / sizeof(float))];
        float[] Flat(Matrix4x4[] palette) => palette.SelectMany(m => new[] { m.M11, m.M12, m.M13, m.M14, m.M21, m.M22, m.M23, m.M24, m.M31, m.M32, m.M33, m.M34, m.M41, m.M42, m.M43, m.M44 }).ToArray();
        Assert.SequenceEqual(Flat(first), Matrices(0), "the first instance's palette");
        Assert.SequenceEqual(Flat(second), Matrices(1), "the second instance's palette");
        var objects = Writes(frame, 2 * ObjectSize).Single();
        var firstBlock = objects[33];
        var secondBlock = objects[(ObjectSize / sizeof(float)) + 33];
        Assert.True(firstBlock != secondBlock && firstBlock > 0 && secondBlock > 0, $"the objects name two different palette blocks: {firstBlock} and {secondBlock}");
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

    /// <summary>A skin of the unit quad's four vertices that hang on joint 0 alone, with one morph target that moves every vertex by (2, 0, 0).</summary>
    private static SkinAsset OnJoint0()
    {
        ushort[] joints = [0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0];
        float[] weights = [1, 0, 0, 0, 1, 0, 0, 0, 1, 0, 0, 0, 1, 0, 0, 0];
        float[] deltas = [2, 0, 0, 2, 0, 0, 2, 0, 0, 2, 0, 0];
        return new SkinAsset(4, joints, weights, 1, deltas);
    }

    private static MeshCandidate Deformed(BakedModels models, float x, Matrix4x4[]? joints, MorphWeights morph = default) =>
        Fixtures.Candidate(models, "Copper", 1, x, 0, -5) with { Deformation = new MeshDeformation(OnJoint0(), joints, morph) };

    private static void AssertBounds(Vector3 min, Vector3 max, in MeshCandidate candidate, string what)
    {
        MeshBatcher.LocalBounds(candidate, out var lo, out var hi);
        Assert.True(Vector3.Distance(min, lo) < 1e-5f && Vector3.Distance(max, hi) < 1e-5f, $"{what}: bounds {lo}..{hi}, not {min}..{max}");
    }

    [Case]
    public static void The_bounds_of_a_mesh_drawn_as_it_is_are_the_meshs_own()
    {
        var models = Fixtures.SkinnedScene();

        AssertBounds(Vector3.Zero, new Vector3(1, 1, 0), Fixtures.Candidate(models, "Copper", 1, 0, 0, 0), "a mesh with no deformation");
    }

    [Case]
    public static void The_bounds_of_a_deformed_mesh_hold_the_mesh_after_its_morph_weights_and_joints()
    {
        var models = Fixtures.SkinnedScene();
        var move = new[] { Matrix4x4.CreateTranslation(10, 0, 0) };

        // The unit quad is 0 to 1 on x and y. Half of a target that moves every vertex two metres along x widens the box by one metre each way; the joint then carries the box ten metres along x.
        AssertBounds(new Vector3(-1, 0, 0), new Vector3(2, 1, 0), Deformed(models, 0, null, new MorphWeights { W0 = 0.5f }), "morph only: the weight reaches both ways");
        AssertBounds(new Vector3(-1, 0, 0), new Vector3(2, 1, 0), Deformed(models, 0, null, new MorphWeights { W0 = -0.5f }), "a negative weight reaches as far");
        AssertBounds(new Vector3(10, 0, 0), new Vector3(11, 1, 0), Deformed(models, 0, move), "joint only");
        AssertBounds(new Vector3(9, 0, 0), new Vector3(12, 1, 0), Deformed(models, 0, move, new MorphWeights { W0 = 0.5f }), "joint and morph: the morph acts first, so the joint carries the widened box");
        AssertBounds(new Vector3(0, 0, 0), new Vector3(1, 1, 0), Deformed(models, 0, move, default) with { Deformation = new MeshDeformation(OnJoint0(), [], default) }, "a palette without the skin's joint leaves the bind pose");
    }

    [Case]
    public static void The_bounds_of_a_mesh_on_two_joints_hold_the_mesh_at_each_of_them()
    {
        var models = Fixtures.SkinnedScene();
        Matrix4x4[] apart = [Matrix4x4.CreateTranslation(-10, 0, 0), Matrix4x4.CreateTranslation(0, 0, 0), Matrix4x4.CreateTranslation(0, 5, 0)];
        var candidate = Skinned(models, "Copper", 1, Middle.Z, apart);

        MeshBatcher.LocalBounds(candidate, out var lo, out var hi);

        // The quad's vertices hang on joints 0, 1 and 2 in the fixture's skin, so wherever a blend of them puts a vertex it is inside the box of the three: -10 to 1 on x and 0 to 6 on y.
        Assert.True(lo.X <= -10 && hi.X >= 1 && lo.Y <= 0 && hi.Y >= 6, $"the box {lo}..{hi} covers the quad at each of the three joints");
    }

    [Case]
    public static void A_mesh_deformed_into_view_is_drawn_and_one_deformed_out_of_view_is_not()
    {
        var models = Fixtures.SkinnedScene();
        var batcher = new MeshBatcher();
        var meshes = new[]
        {
            Deformed(models, -100.5f, [Matrix4x4.CreateTranslation(100, 0, 0)]),
            Deformed(models, -0.5f, [Matrix4x4.CreateTranslation(1000, 0, 0)]),
            Deformed(models, -0.5f, null),
        };

        batcher.Build(Fixtures.View(Fixtures.Looking()), meshes);

        Assert.SequenceEqual(new[] { 0, 2 }, batcher.Draws.ToArray().Select(d => d.Candidate), "the first is brought to the middle of the view by its joint, the second is carried far out of it");
    }

    [Case]
    public static void The_world_corners_of_a_deformed_mesh_are_those_of_its_deformed_bounds()
    {
        var models = Fixtures.SkinnedScene();
        var candidate = Deformed(models, 3, [Matrix4x4.CreateTranslation(10, 0, 0)]);
        Span<Vector3> corners = stackalloc Vector3[8];

        MeshBatcher.WorldCorners(candidate, corners);

        // The candidate is placed at (3, 0, -5) and the joint carries the quad ten metres along x first, so x runs 13 to 14.
        Assert.True(corners.ToArray().All(c => Math.Abs(c.X - 13) < 1e-5f || Math.Abs(c.X - 14) < 1e-5f), "the corners are over 13 to 14, where the deformed quad is");
        Assert.True(corners.ToArray().All(c => Math.Abs(c.Z + 5) < 1e-5f), "and in the plane of the quad");
    }

    [Case]
    public static void The_shadow_map_of_a_deformed_caster_fits_where_the_caster_is_drawn_and_not_where_its_bind_pose_is()
    {
        var stage = Stage.Create(Fixtures.SkinnedScene(), skinned: true);
        var cameras = new[] { Fixtures.Input(Fixtures.Looking()) };
        var sun = new[] { Fixtures.Sun(new Vector3(0, -1, 0)) };
        var carried = Deformed(stage.Models, -0.5f, [Matrix4x4.CreateTranslation(0, 0, 50)]);
        var moved = Fixtures.Candidate(stage.Models, "Copper", 1, -0.5f, 0, 45);

        var (viaJoint, _) = stage.Draw(cameras, [carried], sun);
        var (placed, _) = stage.Draw(cameras, [moved], sun);

        Assert.SequenceEqual(LightMatrix(placed), LightMatrix(viaJoint), "a caster the joint carried fifty metres is fitted as one placed fifty metres away");
    }

    /// <summary>The light's matrix of a frame with one camera: the first sixteen floats of the constants the shadow pass reads, in the slot after the camera's (256 bytes on).</summary>
    private static float[] LightMatrix(RecordedFrame frame) =>
        frame.Of(Opcode.WriteBuffer).Where(w => w.Bytes("data").Length == 240 && w.U64("offset") == 256).Select(Floats).Single().Take(16).ToArray();
}
