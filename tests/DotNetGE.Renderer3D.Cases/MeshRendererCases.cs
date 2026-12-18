using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Runtime.InteropServices;
using DotNetGE.Graphics;
using DotNetGE.Graphics.Cases;
using DotNetGE.Rhi;
using DotNetGE.Rhi.CommandStream;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Renderer3D.Cases;

/// <summary>
/// The 3D Renderer's logic on the null Backend (ADR 0020): what it asks the RHI to do is the Command Stream the Backend records, so these Cases read the passes, binds and draws a frame made.
/// Whether the commands draw the right pixels is the image Cases' business.
/// </summary>
public static class MeshRendererCases
{
    private const uint LoadOpLoad = 1;
    private const uint LoadOpClear = 2;
    private const uint StoreOpStore = 1;
    private const int FrameConstantsSize = 240;
    private const int ObjectSize = 144;

    private static readonly Vector3 TowardsTheMiddle = new(0, 0, -1);

    private static MeshCandidate[] Middle(BakedModels models, params string[] meshes) =>
        meshes.Select((name, i) => Fixtures.Candidate(models, name, (ulong)(i + 1), -0.5f, -0.5f, -5 - i)).ToArray();

    private static float[] Floats(DecodedCommand write) => MemoryMarshal.Cast<byte, float>(write.Bytes("data")).ToArray();

    [Case]
    public static void One_camera_and_one_mesh_is_a_pass_into_a_floating_point_target_that_clears_color_and_depth_and_draws_the_mesh_with_its_object_index_and_a_resolve_into_the_target()
    {
        var stage = Stage.Create(Fixtures.Scene());

        var (frame, stats) = stage.Draw([Fixtures.Input(Fixtures.Looking())], Middle(stage.Models, "Copper"));

        Assert.Equal(new MeshRenderStats(Passes: 2, Draws: 1, ShadowDraws: 0, Instances: 1), stats);
        var encoded = Stage.Encoded(frame);
        Assert.SequenceEqual(
            new[] { "BeginRenderPass", "SetPipeline", "SetBindGroup", "SetVertexBuffer", "SetIndexBuffer", "SetBindGroup", "DrawIndexed", "EndRenderPass", "BeginRenderPass", "SetPipeline", "SetBindGroup", "Draw", "EndRenderPass" },
            encoded.Select(c => c.Name));
        var hdr = encoded[0].U64Array("colorTextures").ToArray();
        Assert.True(hdr.Length == 1 && hdr[0] != stage.Target.Texture.Value, "the meshes are drawn into a target of their own, not the presentation target");
        Assert.SequenceEqual(new[] { LoadOpClear, StoreOpStore }, encoded[0].U32Array("colorOps").ToArray(), "the floating-point target is cleared and stored for the resolve to read");
        Assert.SequenceEqual(new float[] { 0, 0, 0, 0 }, encoded[0].F32Array("clearColors").ToArray(), "it starts as nothing drawn, so what the camera did not draw can be told from what it did");
        Assert.True(encoded[0].U64("depthTexture") != 0, "the pass has a depth buffer");
        Assert.SequenceEqual(new[] { stage.Target.Texture.Value }, encoded[8].U64Array("colorTextures").ToArray(), "the resolve draws into the presentation target");
        Assert.SequenceEqual(new[] { LoadOpClear, StoreOpStore }, encoded[8].U32Array("colorOps").ToArray(), "a clearing camera clears the presentation target to its colour in the resolve pass and stores");
        Assert.Equal(3u, encoded[11].U32("vertexCount"), "one triangle covers the target");
        Assert.SequenceEqual(new uint[] { 0 }, encoded[2].U32Array("dynamicOffsets").ToArray(), "the first camera reads its constants at offset 0");
        Assert.Equal(0u, encoded[2].U32("index"));
        Assert.Equal(1u, encoded[5].U32("index"));
        Assert.Equal(6u, encoded[6].U32("indexCount"));
        Assert.Equal(1u, encoded[6].U32("instanceCount"));
        Assert.Equal(0u, encoded[6].U32("firstIndex"));
        Assert.Equal(0, (int)encoded[6].U32("baseVertex"));
        Assert.Equal(0u, encoded[6].U32("firstInstance"), "the first mesh is object 0");
    }

    [Case]
    public static void Each_draw_names_its_object_by_the_index_of_the_mesh_in_the_list_so_a_culled_mesh_leaves_a_gap()
    {
        var stage = Stage.Create(Fixtures.Scene());
        var meshes = new[]
        {
            Fixtures.Candidate(stage.Models, "Copper", 1, -0.5f, -0.5f, -5),
            Fixtures.Candidate(stage.Models, "Copper", 2, -0.5f, -0.5f, 5),
            Fixtures.Candidate(stage.Models, "Copper", 3, -0.5f, -0.5f, -6),
        };

        var (frame, stats) = stage.Draw([Fixtures.Input(Fixtures.Looking())], meshes);

        Assert.Equal(2, stats.Draws);
        Assert.SequenceEqual(new uint[] { 0, 2 }, frame.Of(Opcode.DrawIndexed).Select(d => d.U32("firstInstance")));
        var objects = frame.Of(Opcode.WriteBuffer).Single(w => w.Bytes("data").Length == 3 * ObjectSize);
        Assert.SequenceEqual(new[] { -5f, 5f, -6f }, Enumerable.Range(0, 3).Select(i => Floats(objects)[(i * 36) + 14]), "every mesh's matrix is uploaded once, in list order, whether or not it is drawn");
    }

    [Case]
    public static void Meshes_of_one_material_share_a_single_bind_of_it_and_a_second_material_binds_again()
    {
        var stage = Stage.Create(Fixtures.Scene());

        var (frame, _) = stage.Draw([Fixtures.Input(Fixtures.Looking())], Middle(stage.Models, "Copper", "Copper", "Steel"));

        var binds = frame.Of(Opcode.SetBindGroup).Where(c => c.U32("index") == 1).ToArray();
        Assert.Equal(2, binds.Length);
        Assert.True(binds[0].U64("group") != binds[1].U64("group"), "copper and steel have bind groups of their own");
        Assert.Equal(2, frame.Of(Opcode.DrawIndexed).Count, "the two copper quads are one instanced draw (ADR 0037) and the steel one is another");
        Assert.SequenceEqual(new uint[] { 2, 1 }, frame.Of(Opcode.DrawIndexed).Select(d => d.U32("instanceCount")));
        Assert.Equal(2, frame.Of(Opcode.SetVertexBuffer).Count, "the second copper quad shares the first's vertex buffer, so the buffer is set once for copper and once for steel");
    }

    [Case]
    public static void Material_bind_groups_and_buffers_are_made_once_and_kept_between_frames()
    {
        var stage = Stage.Create(Fixtures.Scene());
        var cameras = new[] { Fixtures.Input(Fixtures.Looking()) };
        var meshes = Middle(stage.Models, "Copper", "Steel");

        var (first, _) = stage.Draw(cameras, meshes);
        var (second, _) = stage.Draw(cameras, meshes);

        Assert.True(first.Of(Opcode.CreateBindGroup).Count >= 3, "a frame group and a group for each material");
        Assert.Equal(0, second.Of(Opcode.CreateBindGroup).Count, "the groups are reused");
        Assert.Equal(0, second.Of(Opcode.CreateBuffer).Count, "the buffers are reused");
        Assert.Equal(0, second.Of(Opcode.CreateTexture).Count, "the default textures are kept");
    }

    [Case]
    public static void A_blended_mesh_switches_to_the_blending_pipeline_after_the_opaque_ones()
    {
        var stage = Stage.Create(Fixtures.Scene());

        var (opaque, _) = stage.Draw([Fixtures.Input(Fixtures.Looking())], Middle(stage.Models, "Copper"));
        var (mixed, _) = stage.Draw([Fixtures.Input(Fixtures.Looking())], Middle(stage.Models, "Glass", "Copper"));

        var opaquePipelines = stage.MeshPipelines(opaque);
        var mixedPipelines = stage.MeshPipelines(mixed);
        Assert.Equal(1, opaquePipelines.Count);
        Assert.Equal(2, mixedPipelines.Count);
        Assert.Equal(opaquePipelines[0].U64("pipeline"), mixedPipelines[0].U64("pipeline"), "opaque draws use the opaque pipeline");
        Assert.True(mixedPipelines[1].U64("pipeline") != mixedPipelines[0].U64("pipeline"), "the blended draw uses another");
        Assert.SequenceEqual(new uint[] { 1, 0 }, mixed.Of(Opcode.DrawIndexed).Select(d => d.U32("firstInstance")), "the copper is drawn before the glass in front of it");
    }

    [Case]
    public static void With_no_directional_light_there_is_no_shadow_pass_and_no_shadow_map()
    {
        var stage = Stage.Create(Fixtures.Scene());
        var point = new MeshLight(MeshLightKind.Point, new Vector3(0, 2, 0), Vector3.Zero, Vector3.One, 10, false);

        var (frame, stats) = stage.Draw([Fixtures.Input(Fixtures.Looking())], Middle(stage.Models, "Copper"), [point]);

        Assert.Equal(2, stats.Passes, "the camera's meshes and its resolve");
        Assert.Equal(0, stats.ShadowDraws);
        Assert.Equal(2, frame.Of(Opcode.BeginRenderPass).Count);
        Assert.True(frame.Of(Opcode.CreateTexture).All(t => t.U32("width") != Stage.ShadowMapSize), "no shadow map is made");
    }

    [Case]
    public static void A_shadow_casting_sun_adds_a_depth_pass_before_the_cameras_that_draws_every_caster()
    {
        var stage = Stage.Create(Fixtures.Scene());
        var meshes = Middle(stage.Models, "Copper", "Pair");

        var (frame, stats) = stage.Draw([Fixtures.Input(Fixtures.Looking())], meshes, [Fixtures.Sun(new Vector3(-1, -1, -1))]);

        Assert.Equal(new MeshRenderStats(Passes: 3, Draws: 3, ShadowDraws: 3, Instances: 3, ShadowInstances: 3), stats);
        var passes = frame.Of(Opcode.BeginRenderPass);
        Assert.Equal(3, passes.Count, "the shadow pass, the camera's meshes and its resolve");
        Assert.Equal(0, passes[0].U64Array("colorTextures").Length, "the shadow pass has no colour attachment: the shadow map is a depth texture");
        Assert.Equal(1f, passes[0].F32("depthClear"), "the shadow map starts at the far depth");
        Assert.Equal((uint)StoreOp.Store, passes[0].U32("depthStoreOp"), "the depth is kept for the lit pass to read");
        Assert.True(passes[1].U64Array("colorTextures")[0] != stage.Target.Texture.Value, "the second draws the meshes into the floating-point target");
        Assert.SequenceEqual(new[] { stage.Target.Texture.Value }, passes[2].U64Array("colorTextures").ToArray(), "the third resolves into the target");
        var shadowTexture = frame.Of(Opcode.CreateTexture).Single(t => t.U32("format") == (uint)TextureFormat.Depth32Float && t.U32("width") == Stage.ShadowMapSize);
        Assert.Equal(Stage.ShadowMapSize, shadowTexture.U32("height"));
        Assert.Equal(shadowTexture.U64("texture"), passes[0].U64("depthTexture"), "the first pass draws into the shadow map");
        var shadowDraws = frame.Of(Opcode.DrawIndexed).Take(3).ToArray();
        Assert.SequenceEqual(new uint[] { 0, 1, 1 }, shadowDraws.Select(d => d.U32("firstInstance")), "the shadow pass draws each submesh of each caster by object index");
    }

    [Case]
    public static void A_mesh_that_does_not_cast_shadows_is_left_out_of_the_shadow_pass_and_a_sun_that_does_not_cast_makes_none()
    {
        var stage = Stage.Create(Fixtures.Scene());
        var meshes = new[]
        {
            Fixtures.Candidate(stage.Models, "Copper", 1, -0.5f, -0.5f, -5, flags: MeshInstanceFlags.NoCastShadows),
            Fixtures.Candidate(stage.Models, "Steel", 2, -0.5f, -0.5f, -6),
        };

        var (shadowed, stats) = stage.Draw([Fixtures.Input(Fixtures.Looking())], meshes, [Fixtures.Sun(new Vector3(0, -1, 0))]);
        var (unshadowed, none) = stage.Draw([Fixtures.Input(Fixtures.Looking())], meshes, [Fixtures.Sun(new Vector3(0, -1, 0), shadows: false)]);

        Assert.Equal(1, stats.ShadowDraws);
        Assert.Equal(2, stats.Draws);
        Assert.SequenceEqual(new uint[] { 1 }, shadowed.Of(Opcode.DrawIndexed).Take(1).Select(d => d.U32("firstInstance")), "only the steel casts");
        Assert.Equal(2, none.Passes);
        Assert.Equal(2, unshadowed.Of(Opcode.DrawIndexed).Count);
    }

    [Case]
    public static void A_sun_with_nothing_to_cast_a_shadow_makes_no_shadow_pass()
    {
        var stage = Stage.Create(Fixtures.Scene());
        var mesh = Fixtures.Candidate(stage.Models, "Copper", 1, -0.5f, -0.5f, -5, flags: MeshInstanceFlags.NoCastShadows);

        var (_, stats) = stage.Draw([Fixtures.Input(Fixtures.Looking())], [mesh], [Fixtures.Sun(new Vector3(0, -1, 0))]);

        Assert.Equal(2, stats.Passes, "the camera's meshes and its resolve, and no shadow pass");
    }

    [Case]
    public static void The_shadow_pass_draws_with_a_depth_only_pipeline_that_biases_the_depth()
    {
        var stage = Stage.Create(Fixtures.Scene());

        var (frame, _) = stage.Draw([Fixtures.Input(Fixtures.Looking())], Middle(stage.Models, "Copper"), [Fixtures.Sun(new Vector3(-1, -1, -1))]);

        var created = stage.PipelineCreated(frame.Of(Opcode.SetPipeline).First().U64("pipeline"));
        Assert.Equal(0, created.U32Array("colorFormats").Length, "no colour target");
        Assert.Equal(0UL, created.U64("fragmentModule"), "and so no fragment stage");
        Assert.Equal((uint)TextureFormat.Depth32Float, created.U32("depthFormat"));
        Assert.Equal(1u, created.U32("depthWrite"));
        Assert.True(created.U32("depthBias") != 0 || created.F32("depthBiasSlopeScale") != 0f, "the pass biases the depth it writes, so a surface does not shadow itself");
        Assert.True(created.F32("depthBiasSlopeScale") > 0f, "by the steepness of the triangle too");
    }

    [Case]
    public static void An_alpha_masked_caster_is_drawn_by_a_shadow_pipeline_that_reads_its_material_and_the_uv_and_still_writes_depth_only()
    {
        var stage = Stage.Create(Fixtures.Scene());

        var (frame, stats) = stage.Draw([Fixtures.Input(Fixtures.Looking())], Middle(stage.Models, "Leaf"), [Fixtures.Sun(new Vector3(-1, -1, -1))]);

        Assert.Equal(1, stats.ShadowDraws);
        var created = stage.PipelineCreated(frame.Of(Opcode.SetPipeline).First().U64("pipeline"));
        Assert.True(created.U64("fragmentModule") != 0UL, "the masked shadow pipeline has a fragment stage to discard in");
        Assert.Equal(0, created.U32Array("colorFormats").Length, "and still no colour target");
        Assert.Equal((uint)TextureFormat.Depth32Float, created.U32("depthFormat"));
        Assert.True(created.U32("depthBias") != 0 || created.F32("depthBiasSlopeScale") != 0f, "and the same depth bias as the opaque pipeline");
        Assert.Equal(0u, created.U32("cullMode"), "and no culling, as the opaque one");
        var attributes = created.U32Array("vertexAttributes");
        var locations = new List<uint>();
        for (var i = 0; i < attributes.Length; i += 4)
        {
            locations.Add(attributes[i + 3]);
        }

        Assert.SequenceEqual(new uint[] { 0, 1 }, locations, "it reads the position and the uv, where the alpha texture is sampled");

        // The shadow pass binds the material the lit pass binds, in the slot after the light's group.
        var shadowMaterial = frame.Of(Opcode.SetBindGroup).First(c => c.U32("index") == 1);
        var litMaterial = frame.Of(Opcode.SetBindGroup).Last(c => c.U32("index") == 1);
        Assert.Equal(litMaterial.U64("group"), shadowMaterial.U64("group"), "one material bind group serves both passes");
    }

    [Case]
    public static void An_opaque_caster_keeps_the_depth_only_pipeline_and_the_masked_one_is_made_the_first_time_a_masked_caster_is_drawn()
    {
        var stage = Stage.Create(Fixtures.Scene());
        var sun = new[] { Fixtures.Sun(new Vector3(-1, -1, -1)) };
        var cameras = new[] { Fixtures.Input(Fixtures.Looking()) };

        var (opaque, _) = stage.Draw(cameras, Middle(stage.Models, "Copper", "Steel"), sun);
        var withoutMasked = stage.CountSinceStart(Opcode.CreateRenderPipeline);
        var (mixed, stats) = stage.Draw(cameras, Middle(stage.Models, "Copper", "Leaf", "Steel"), sun);
        var (again, _) = stage.Draw(cameras, Middle(stage.Models, "Copper", "Leaf", "Steel"), sun);

        var opaqueShadow = stage.PipelineCreated(opaque.Of(Opcode.SetPipeline).First().U64("pipeline"));
        Assert.Equal(0UL, opaqueShadow.U64("fragmentModule"), "opaque casters are drawn with no fragment stage, so nothing is sampled for them");
        Assert.Equal(4, withoutMasked, "the opaque, blending, shadow and tone-map resolve pipelines and no masked one while no masked caster has been drawn");
        Assert.Equal(1, mixed.Of(Opcode.CreateRenderPipeline).Count, "the masked shadow pipeline is made once, on first use");
        Assert.Equal(0, again.Of(Opcode.CreateRenderPipeline).Count);
        Assert.Equal(3, stats.ShadowDraws);

        // The shadow pass runs copper (opaque), leaf (masked), steel (opaque): three pipeline switches, the light's group bound after each.
        var shadowPipelines = mixed.Of(Opcode.SetPipeline).Take(3).Select(c => c.U64("pipeline")).ToArray();
        Assert.Equal(shadowPipelines[0], shadowPipelines[2], "the two opaque casters share the depth-only pipeline");
        Assert.True(shadowPipelines[0] != shadowPipelines[1], "the masked caster has its own");
        Assert.Equal(0UL, stage.PipelineCreated(shadowPipelines[0]).U64("fragmentModule"));
        Assert.True(stage.PipelineCreated(shadowPipelines[1]).U64("fragmentModule") != 0UL);
        Assert.SequenceEqual(new uint[] { 0, 1, 2 }, mixed.Of(Opcode.DrawIndexed).Take(3).Select(d => d.U32("firstInstance")), "the casters are still drawn in order, by object index");
    }

    [Case]
    public static void A_material_override_decides_whether_a_caster_is_masked_not_the_mesh_the_override_replaces()
    {
        var stage = Stage.Create(Fixtures.Scene());
        var sun = new[] { Fixtures.Sun(new Vector3(-1, -1, -1)) };
        var cameras = new[] { Fixtures.Input(Fixtures.Looking()) };
        var leaf = stage.Models.GetMaterial("Leaf");
        var copper = stage.Models.GetMaterial("Copper");

        var (masked, _) = stage.Draw(cameras, [Fixtures.Candidate(stage.Models, "Copper", 1, -0.5f, -0.5f, -5, material: leaf)], sun);
        var (opaque, _) = stage.Draw(cameras, [Fixtures.Candidate(stage.Models, "Leaf", 1, -0.5f, -0.5f, -5, material: copper)], sun);

        Assert.True(stage.PipelineCreated(masked.Of(Opcode.SetPipeline).First().U64("pipeline")).U64("fragmentModule") != 0UL, "an opaque mesh drawn with a masked material casts a masked shadow");
        Assert.Equal(0UL, stage.PipelineCreated(opaque.Of(Opcode.SetPipeline).First().U64("pipeline")).U64("fragmentModule"), "a masked mesh drawn with an opaque material casts an opaque one");
    }

    [Case]
    public static void The_lit_pipelines_cull_back_faces_and_a_double_sided_material_draws_with_a_pipeline_that_does_not()
    {
        var stage = Stage.Create(Fixtures.Scene());

        var (single, _) = stage.Draw([Fixtures.Input(Fixtures.Looking())], Middle(stage.Models, "Copper"));
        var (both, _) = stage.Draw([Fixtures.Input(Fixtures.Looking())], Middle(stage.Models, "Copper", "Sheet"));
        var (again, _) = stage.Draw([Fixtures.Input(Fixtures.Looking())], Middle(stage.Models, "Copper", "Sheet"));

        var copper = stage.MeshPipelines(single).Single().U64("pipeline");
        Assert.Equal(2u, stage.PipelineCreated(copper).U32("cullMode"), "a surface that is not double sided is drawn with back faces culled");
        Assert.Equal(0u, stage.PipelineCreated(copper).U32("frontFace"), "counterclockwise is the front, as in glTF");
        var pipelines = stage.MeshPipelines(both);
        Assert.Equal(2, pipelines.Count);
        Assert.Equal(copper, pipelines[0].U64("pipeline"));
        Assert.True(pipelines[1].U64("pipeline") != copper, "the double sided sheet has a pipeline of its own");
        Assert.Equal(0u, stage.PipelineCreated(pipelines[1].U64("pipeline")).U32("cullMode"), "which does not cull");
        Assert.Equal(0, again.Of(Opcode.CreateRenderPipeline).Count, "the two sided pipeline is made once");
    }

    [Case]
    public static void A_mirrored_instance_is_drawn_with_a_pipeline_whose_front_face_is_clockwise_and_is_not_merged_with_an_unmirrored_instance_of_the_same_mesh()
    {
        var stage = Stage.Create(Fixtures.Scene());
        var plain = Middle(stage.Models, "Copper", "Copper", "Steel", "Steel");
        var mirrored = new[]
        {
            plain[0],
            plain[1] with { World = Matrix4x4.CreateScale(-1, 1, 1) * plain[1].World },
            plain[2],
            plain[3] with { World = Matrix4x4.CreateScale(1, -1, 1) * plain[3].World },
        };

        var (single, _) = stage.Draw([Fixtures.Input(Fixtures.Looking())], [plain[0]]);
        var (frame, _) = stage.Draw([Fixtures.Input(Fixtures.Looking())], mirrored);

        var unmirroredPipeline = stage.MeshPipelines(single).Single().U64("pipeline");
        Assert.Equal(0u, stage.PipelineCreated(unmirroredPipeline).U32("frontFace"));
        var draws = frame.Of(Opcode.DrawIndexed);
        Assert.SequenceEqual(new uint[] { 1, 1, 1, 1 }, draws.Select(d => d.U32("instanceCount")), "a mirrored instance is a draw of its own: it is drawn with another winding, so it cannot be one instance of the unmirrored mesh's draw");
        var pipelines = stage.MeshPipelines(frame).Select(c => stage.PipelineCreated(c.U64("pipeline"))).ToArray();
        Assert.SequenceEqual(new uint[] { 0, 1, 0, 1 }, pipelines.Select(p => p.U32("frontFace")), "an instance whose transform reverses the winding is drawn with the clockwise front face, so its outside is still the front");
        Assert.SequenceEqual(new uint[] { 2, 2, 2, 2 }, pipelines.Select(p => p.U32("cullMode")), "and back faces are still culled");
    }

    [Case]
    public static void The_shadow_map_the_depth_buffer_and_the_floating_point_target_are_rented_from_the_pool_and_given_back_each_frame()
    {
        var stage = Stage.Create(Fixtures.Scene());
        var cameras = new[] { Fixtures.Input(Fixtures.Looking()) };
        var meshes = Middle(stage.Models, "Copper");
        var sun = new[] { Fixtures.Sun(new Vector3(-1, -1, -1)) };

        var (first, _) = stage.Draw(cameras, meshes, sun);
        var created = first.Of(Opcode.CreateTexture).Where(t => t.U32("width") == Stage.ShadowMapSize || t.U32("width") == Stage.TargetWidth).Count();
        var (second, _) = stage.Draw(cameras, meshes, sun);

        Assert.Equal(0, stage.Pool.RentedCount, "everything rented is returned by the time Record returns");
        Assert.Equal(3, stage.Pool.Count, "the shadow map, which is its own depth buffer, the depth buffer of the target and the floating-point target");
        Assert.Equal(3, created);
        Assert.Equal(0, second.Of(Opcode.CreateTexture).Count, "the second frame finds them in the pool");
        var hdr = first.Of(Opcode.CreateTexture).Single(t => t.U32("format") == (uint)TextureFormat.Rgba16Float);
        Assert.Equal(Stage.TargetWidth, hdr.U32("width"), "the floating-point target is as large as the presentation target");
        Assert.Equal(Stage.TargetHeight, hdr.U32("height"));
        Assert.Equal((uint)(TextureUsage.RenderAttachment | TextureUsage.TextureBinding), hdr.U32("usage"), "it is drawn into, then sampled by the resolve");
    }

    [Case]
    public static void The_lit_pipelines_draw_into_the_floating_point_format_and_the_resolve_pipeline_blends_premultiplied_into_the_target_format_with_no_depth()
    {
        var stage = Stage.Create(Fixtures.Scene());

        var (frame, _) = stage.Draw([Fixtures.Input(Fixtures.Looking())], Middle(stage.Models, "Copper", "Glass"));

        foreach (var pipeline in stage.MeshPipelines(frame))
        {
            Assert.SequenceEqual(new[] { (uint)TextureFormat.Rgba16Float }, stage.PipelineCreated(pipeline.U64("pipeline")).U32Array("colorFormats").ToArray(), "a lit pipeline draws into the floating-point format, which holds light above 1");
        }

        var resolve = stage.PipelineCreated(frame.Of(Opcode.SetPipeline).Single(stage.IsResolve).U64("pipeline"));
        Assert.SequenceEqual(new[] { (uint)TextureFormat.Rgba8UnormSrgb }, resolve.U32Array("colorFormats").ToArray(), "the resolve draws into the format of the presentation target");
        Assert.Equal((uint)BlendMode.Premultiplied, resolve.U32("blend"), "the resolve leaves what it did not draw as it was, and a partly covered texel blends in over it");
        Assert.Equal(0u, resolve.U32("depthFormat"), "and has no depth");
        Assert.True(resolve.U64("fragmentModule") != 0, "it has a fragment stage");
    }

    [Case]
    public static void A_cameras_exposure_in_stops_is_written_as_two_to_that_power_into_the_slot_its_resolve_reads_every_frame()
    {
        var stage = Stage.Create(Fixtures.Scene());
        var dark = Fixtures.Looking();
        dark.Order = 1;
        dark.ExposureStops = -2;
        var plain = Fixtures.Looking();
        plain.Order = 2;
        var bright = Fixtures.Looking();
        bright.Order = 3;
        bright.ExposureStops = 3;
        var cameras = new[] { Fixtures.Input(bright, entity: 3), Fixtures.Input(dark, entity: 1), Fixtures.Input(plain, entity: 2) };

        var (frame, _) = stage.Draw(cameras, Middle(stage.Models, "Copper"));

        var exposure = frame.Of(Opcode.WriteBuffer).Where(w => w.Bytes("data").Length == 16).ToArray();
        Assert.SequenceEqual(new ulong[] { 0, 256, 512 }, exposure.Select(w => w.U64("offset")), "one slot for each camera, in the order they draw");
        Assert.SequenceEqual(new[] { 0.25f, 1f, 8f }, exposure.Select(w => Floats(w)[0]), "the multiplier is 2 to the power of the stops, and a camera that sets none leaves the light as it was");

        plain.ExposureStops = 1;
        var (again, _) = stage.Draw([Fixtures.Input(plain)], Middle(stage.Models, "Copper"));
        Assert.Equal(2f, Floats(again.Of(Opcode.WriteBuffer).Single(w => w.Bytes("data").Length == 16))[0], "a changed exposure is written again each frame");
    }

    [Case]
    public static void A_camera_with_an_exposure_that_is_not_a_number_is_resolved_as_if_it_had_none()
    {
        var stage = Stage.Create(Fixtures.Scene());
        var broken = Fixtures.Looking();
        broken.ExposureStops = float.NaN;

        var (frame, _) = stage.Draw([Fixtures.Input(broken)], Middle(stage.Models, "Copper"));

        Assert.Equal(1f, Floats(frame.Of(Opcode.WriteBuffer).Single(w => w.Bytes("data").Length == 16))[0]);
    }

    [Case]
    public static void The_floating_point_target_the_resolve_group_and_the_exposure_buffer_are_made_once_and_not_again_in_later_frames()
    {
        var stage = Stage.Create(Fixtures.Scene());
        var cameras = new[] { Fixtures.Input(Fixtures.Looking()) };
        var meshes = Middle(stage.Models, "Copper");

        var (first, _) = stage.Draw(cameras, meshes);
        var targets = new List<ulong> { stage.HdrPasses(first).Single().U64Array("colorTextures")[0] };
        var created = 0;
        for (var i = 0; i < 20; i++)
        {
            var (frame, _) = stage.Draw(cameras, meshes);
            targets.Add(stage.HdrPasses(frame).Single().U64Array("colorTextures")[0]);
            created += frame.Of(Opcode.CreateTexture).Count + frame.Of(Opcode.CreateBindGroup).Count + frame.Of(Opcode.CreateBuffer).Count;
        }

        Assert.Equal(1, first.Of(Opcode.CreateTexture).Count(t => t.U32("format") == (uint)TextureFormat.Rgba16Float), "the first frame makes the floating-point target");
        Assert.Equal(0, created, "and no frame after it makes a texture, bind group or buffer");
        Assert.Equal(1, targets.Distinct().Count(), "every frame draws into the same texture, the one the pool kept");
        Assert.Equal(0, stage.Pool.RentedCount);
    }

    [Case]
    public static void Cameras_draw_in_increasing_order_each_with_its_own_constants_offset_and_the_shadow_pass_has_the_slot_after_them()
    {
        var stage = Stage.Create(Fixtures.Scene());
        var late = Fixtures.Looking();
        late.Order = 2;
        late.ClearColor = new Vector4(0.75f, 0, 0, 1);
        var early = Fixtures.Looking();
        early.Order = 1;
        early.ClearColor = new Vector4(0.25f, 0, 0, 1);

        var (frame, stats) = stage.Draw([Fixtures.Input(late, entity: 1), Fixtures.Input(early, entity: 2)], Middle(stage.Models, "Copper"), [Fixtures.Sun(new Vector3(0, -1, 0))]);

        Assert.Equal(new MeshRenderStats(Passes: 5, Draws: 2, ShadowDraws: 1, Instances: 2, ShadowInstances: 1), stats);
        Assert.SequenceEqual(new[] { 0.25f, 0.75f }, stage.TargetPasses(frame).Select(p => p.F32Array("clearColors")[0]), "the lower order draws first, after the shadow pass");
        var offsets = frame.Of(Opcode.SetBindGroup).Where(c => c.U32("index") == 0).Select(c => c.U32Array("dynamicOffsets")[0]);
        Assert.SequenceEqual(new uint[] { 512, 0, 0, 256, 256 }, offsets, "the shadow pass reads the slot after the two cameras', and each camera's resolve reads its exposure from the slot its constants are in");
        var writes = frame.Of(Opcode.WriteBuffer).Where(w => w.Bytes("data").Length == FrameConstantsSize).Select(w => w.U64("offset"));
        Assert.SequenceEqual(new ulong[] { 512, 0, 256 }, writes);
    }

    [Case]
    public static void Cameras_of_the_same_order_go_by_entity()
    {
        var stage = Stage.Create(Fixtures.Scene());
        var a = Fixtures.Looking();
        a.ClearColor = new Vector4(0.5f, 0, 0, 1);
        var b = Fixtures.Looking();
        b.ClearColor = new Vector4(0.25f, 0, 0, 1);

        var (frame, _) = stage.Draw([Fixtures.Input(a, entity: 9), Fixtures.Input(b, entity: 3)], Middle(stage.Models, "Copper"));

        Assert.SequenceEqual(new[] { 0.25f, 0.5f }, stage.TargetPasses(frame).Select(p => p.F32Array("clearColors")[0]));
    }

    [Case]
    public static void A_camera_that_does_not_clear_or_covers_part_of_the_target_keeps_what_is_there_and_an_empty_viewport_is_skipped()
    {
        var stage = Stage.Create(Fixtures.Scene());
        var overlay = Fixtures.Looking();
        overlay.Flags = CameraFlags.None;
        var right = Fixtures.Looking();
        right.ViewportX = 0.5f;
        right.ViewportWidth = 0.5f;
        var empty = Fixtures.Looking();
        empty.ViewportWidth = 0;

        var (frame, stats) = stage.Draw([Fixtures.Input(overlay, 1), Fixtures.Input(right, 2), Fixtures.Input(empty, 3)], Middle(stage.Models, "Copper"));

        Assert.Equal(4, stats.Passes, "the meshes and the resolve of each of the two cameras that have a viewport");
        var passes = stage.TargetPasses(frame);
        Assert.Equal(2, passes.Count);
        Assert.True(passes.All(p => p.U32Array("colorOps")[0] == LoadOpLoad), "neither clears: the RHI has no scissor, so a partial viewport cannot clear its part alone");
        Assert.True(stage.HdrPasses(frame).All(p => p.U32Array("colorOps")[0] == LoadOpClear), "the floating-point target is cleared whatever the camera does, so the resolve can tell what it drew");
        var constants = frame.Of(Opcode.WriteBuffer).Where(w => w.Bytes("data").Length == FrameConstantsSize).Select(Floats).ToArray();
        Assert.SequenceEqual(new[] { 100f, 0f, 200f, 100f }, constants[1][36..40], "the viewport rectangle in target pixels goes to the shader with the matrix");
    }

    [Case]
    public static void A_camera_with_nothing_to_draw_still_clears_but_one_that_does_not_clear_records_nothing()
    {
        var stage = Stage.Create(Fixtures.Scene());
        var overlay = Fixtures.Looking();
        overlay.Flags = CameraFlags.None;

        var (cleared, clearedStats) = stage.Draw([Fixtures.Input(Fixtures.Looking())], []);
        var (kept, keptStats) = stage.Draw([Fixtures.Input(overlay)], []);

        Assert.Equal(1, clearedStats.Passes);
        Assert.Equal(0, cleared.Of(Opcode.DrawIndexed).Count);
        Assert.Equal(0, keptStats.Passes);
        Assert.Equal(0, kept.Of(Opcode.BeginRenderPass).Count);
    }

    [Case]
    public static void Every_mesh_is_uploaded_with_its_matrix_its_normal_matrix_and_whether_it_receives_shadows()
    {
        var stage = Stage.Create(Fixtures.Scene());
        var scaled = Fixtures.Candidate(stage.Models, "Copper", 1, -0.5f, -0.5f, -5) with { World = Matrix4x4.CreateScale(2, 1, 1) * Matrix4x4.CreateTranslation(-0.5f, -0.5f, -5) };
        var bare = Fixtures.Candidate(stage.Models, "Steel", 2, -0.5f, -0.5f, -6, flags: MeshInstanceFlags.NoReceiveShadows);

        var (frame, _) = stage.Draw([Fixtures.Input(Fixtures.Looking())], [scaled, bare]);

        var objects = Floats(frame.Of(Opcode.WriteBuffer).Single(w => w.Bytes("data").Length == 2 * ObjectSize));
        Assert.SequenceEqual(new[] { 2f, 0f, 0f, 0f, 0f, 1f, 0f, 0f, 0f, 0f, 1f, 0f, -0.5f, -0.5f, -5f, 1f }, objects[..16], "the model matrix as it is");
        Assert.SequenceEqual(new[] { 0.5f, 0f, 0f }, objects[16..19], "the normal matrix is the inverse transpose: a stretch along x shortens x for normals");
        Assert.Equal(1f, objects[32], "the first mesh receives shadows");
        Assert.Equal(0f, objects[36 + 32], "the second does not");
    }

    [Case]
    public static void The_frame_constants_carry_the_camera_the_ambient_light_the_sun_toward_the_light_and_at_most_eight_point_lights()
    {
        var stage = Stage.Create(Fixtures.Scene());
        var lights = new List<MeshLight>
        {
            new(MeshLightKind.Ambient, Vector3.Zero, Vector3.Zero, new Vector3(0.25f, 0.5f, 0.125f), 0, false),
            new(MeshLightKind.Ambient, Vector3.Zero, Vector3.Zero, new Vector3(0.25f, 0.25f, 0.25f), 0, false),
            new(MeshLightKind.Directional, Vector3.Zero, new Vector3(0, -1, 0), new Vector3(2, 3, 4), 0, false),
            new(MeshLightKind.Directional, Vector3.Zero, new Vector3(1, 0, 0), new Vector3(9, 9, 9), 0, false),
        };
        for (var i = 0; i < 10; i++)
        {
            lights.Add(new MeshLight(MeshLightKind.Point, new Vector3(i, 1, 2), Vector3.Zero, new Vector3(i + 1, 0, 0), 5 + i, false));
        }

        var (frame, _) = stage.Draw([Fixtures.Input(Fixtures.Looking())], Middle(stage.Models, "Copper"), lights);

        var constants = Floats(frame.Of(Opcode.WriteBuffer).Single(w => w.Bytes("data").Length == FrameConstantsSize));
        Assert.SequenceEqual(new[] { 0.5f, 0.75f, 0.375f }, constants[40..43], "ambient lights add up");
        Assert.SequenceEqual(new[] { 0f, 1f, 0f, 1f }, constants[44..48], "the sun's direction points toward the light, and the first directional light is the only one");
        Assert.SequenceEqual(new[] { 2f, 3f, 4f }, constants[48..51]);
        Assert.Equal(8f, constants[56], "the first eight point lights count");
        var pointLights = Floats(frame.Of(Opcode.WriteBuffer).Single(w => w.Bytes("data").Length == 256));
        Assert.SequenceEqual(new[] { 0f, 1f, 2f, 5f, 1f, 0f, 0f, 0f }, pointLights[..8], "a point light is its position and range, then its colour");
        Assert.SequenceEqual(new[] { 7f, 1f, 2f, 12f, 8f, 0f, 0f, 0f }, pointLights[56..64], "the eighth is the last one kept");
    }

    [Case]
    public static void Disposing_the_renderer_destroys_everything_it_made()
    {
        var stage = Stage.Create(Fixtures.Scene());
        stage.Draw([Fixtures.Input(Fixtures.Looking())], Middle(stage.Models, "Copper", "Glass"), [Fixtures.Sun(new Vector3(0, -1, 0))]);

        stage.Renderer.Dispose();
        stage.Pool.Dispose();
        stage.Drain();

        foreach (var (made, destroyed) in new[]
        {
            (Opcode.CreateBuffer, Opcode.DestroyBuffer),
            (Opcode.CreateTexture, Opcode.DestroyTexture),
            (Opcode.CreateSampler, Opcode.DestroySampler),
            (Opcode.CreateBindGroup, Opcode.DestroyBindGroup),
            (Opcode.CreateBindGroupLayout, Opcode.DestroyBindGroupLayout),
            (Opcode.CreatePipelineLayout, Opcode.DestroyPipelineLayout),
            (Opcode.CreateShaderModule, Opcode.DestroyShaderModule),
            (Opcode.CreateRenderPipeline, Opcode.DestroyRenderPipeline),
        })
        {
            // The target texture is the Case's own, so it is the one texture that outlives the renderer.
            var expected = stage.CountSinceStart(made) - (made == Opcode.CreateTexture ? 1 : 0);
            Assert.Equal(expected, stage.CountSinceStart(destroyed), $"{made} against {destroyed}");
        }
    }

    [Case]
    public static void Recording_after_Dispose_is_refused()
    {
        var stage = Stage.Create(Fixtures.Scene());
        stage.Renderer.Dispose();
        var encoder = stage.Device.CreateCommandEncoder("late");

        var threw = false;
        try
        {
            stage.Renderer.Record(encoder, stage.Target, [], [], []);
        }
        catch (ObjectDisposedException)
        {
            threw = true;
        }

        Assert.True(threw, "a disposed renderer must not record");
    }
}
