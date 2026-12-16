using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Runtime.InteropServices;
using DotNetGE.Graphics;
using DotNetGE.Rhi.CommandStream;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Renderer2D.Cases;

/// <summary>
/// The 2D Renderer's logic on the null Backend (ADR 0020): what it asks the RHI to do is the Command Stream the Backend records, so these Cases read the passes, binds and draws a frame made.
/// Whether the commands draw the right pixels is the image Cases' business.
/// </summary>
public static class SpriteRendererCases
{
    private const uint LoadOpLoad = 1;
    private const uint LoadOpClear = 2;
    private const uint StoreOpStore = 1;

    private static SpriteCameraInput Input(Camera camera, ulong entity = 1) => new(camera, Fixtures.Identity, entity);

    private static Camera Clearing(int order, float red)
    {
        var camera = Camera.Orthographic(5);
        camera.Order = order;
        camera.ClearColor = new Vector4(red, 0, 0, 1);
        return camera;
    }

    private static List<SpriteCandidate> Sprites(SpriteAsset asset, int count)
    {
        var sprites = new List<SpriteCandidate>();
        for (var i = 0; i < count; i++)
        {
            sprites.Add(Fixtures.Candidate(asset, (ulong)(i + 1), (i % 10) * 0.5f, (i / 10 % 5) * 0.5f, 0, i));
        }

        return sprites;
    }

    [Case]
    public static void One_camera_over_one_page_is_one_clearing_pass_with_one_instanced_draw()
    {
        var stage = Stage.Create(Fixtures.OnePage());
        var a = stage.Rig.Get("sprites/a");

        var (frame, stats) = stage.Draw([Input(Camera.Orthographic(5))], [Fixtures.Candidate(a, 1, 0, 0, 0, 1), Fixtures.Candidate(a, 2, 1, 0, 0, 2)]);

        Assert.Equal(new SpriteRenderStats(Passes: 1, Batches: 1, Sprites: 2), stats);
        var encoded = Stage.Encoded(frame);
        Assert.SequenceEqual(new[] { "BeginRenderPass", "SetPipeline", "SetBindGroup", "SetBindGroup", "Draw", "EndRenderPass" }, encoded.Select(c => c.Name));
        Assert.SequenceEqual(new[] { stage.Target.Texture.Value }, encoded[0].U64Array("colorTextures").ToArray(), "the pass draws into the target");
        Assert.SequenceEqual(new[] { LoadOpClear, StoreOpStore }, encoded[0].U32Array("colorOps").ToArray(), "a clearing camera clears and stores");
        Assert.SequenceEqual(new[] { 0f, 0f, 0f, 1f }, encoded[0].F32Array("clearColors").ToArray(), "the camera's colour is the clear colour");
        Assert.SequenceEqual(new uint[] { 0 }, encoded[2].U32Array("dynamicOffsets").ToArray(), "the first camera reads its matrix at offset 0");
        Assert.Equal(0u, encoded[2].U32("index"));
        Assert.Equal(1u, encoded[3].U32("index"));
        Assert.Equal(6u, encoded[4].U32("vertexCount"));
        Assert.Equal(2u, encoded[4].U32("instanceCount"));
        Assert.Equal(0u, encoded[4].U32("firstVertex"));
        Assert.Equal(0u, encoded[4].U32("firstInstance"));
    }

    [Case]
    public static void Cameras_draw_in_increasing_order_each_with_its_own_matrix_offset_and_range_of_instances()
    {
        var stage = Stage.Create(Fixtures.OnePage());
        var a = stage.Rig.Get("sprites/a");

        // The second camera in the list is the first in order, so the clear colour says which pass is which.
        var (frame, stats) = stage.Draw([Input(Clearing(order: 2, red: 0.75f), entity: 1), Input(Clearing(order: 1, red: 0.25f), entity: 2)], [Fixtures.Candidate(a, 1, 0, 0, 0, 1), Fixtures.Candidate(a, 2, 1, 0, 0, 2)]);

        Assert.Equal(new SpriteRenderStats(Passes: 2, Batches: 2, Sprites: 4), stats);
        var passes = frame.Of(Opcode.BeginRenderPass);
        Assert.SequenceEqual(new[] { 0.25f, 0.75f }, passes.Select(p => p.F32Array("clearColors")[0]), "the lower order draws first");
        var offsets = frame.Of(Opcode.SetBindGroup).Where(c => c.U32("index") == 0).Select(c => c.U32Array("dynamicOffsets")[0]);
        Assert.SequenceEqual(new uint[] { 0, 256 }, offsets, "each camera's matrix sits at its own 256-byte slot");
        var draws = frame.Of(Opcode.Draw);
        Assert.SequenceEqual(new uint[] { 0, 2 }, draws.Select(d => d.U32("firstInstance")), "the second camera's instances follow the first's in the one buffer");
        Assert.SequenceEqual(new uint[] { 2, 2 }, draws.Select(d => d.U32("instanceCount")));
        var cameraWrites = frame.Of(Opcode.WriteBuffer).Where(w => w.Bytes("data").Length == 80).Select(w => w.U64("offset"));
        Assert.SequenceEqual(new ulong[] { 0, 256 }, cameraWrites, "one write per camera at its slot");
    }

    [Case]
    public static void Cameras_of_the_same_order_go_by_entity()
    {
        var stage = Stage.Create(Fixtures.OnePage());
        var a = stage.Rig.Get("sprites/a");

        var (frame, _) = stage.Draw([Input(Clearing(order: 0, red: 0.5f), entity: 9), Input(Clearing(order: 0, red: 0.25f), entity: 3)], [Fixtures.Candidate(a, 1, 0, 0, 0, 1)]);

        Assert.SequenceEqual(new[] { 0.25f, 0.5f }, frame.Of(Opcode.BeginRenderPass).Select(p => p.F32Array("clearColors")[0]));
    }

    [Case]
    public static void A_camera_that_does_not_clear_keeps_what_is_in_the_target()
    {
        var stage = Stage.Create(Fixtures.OnePage());
        var a = stage.Rig.Get("sprites/a");
        var overlay = Camera.Orthographic(5);
        overlay.Flags = CameraFlags.None;

        var (frame, _) = stage.Draw([Input(overlay)], [Fixtures.Candidate(a, 1, 0, 0, 0, 1)]);

        Assert.SequenceEqual(new[] { LoadOpLoad, StoreOpStore }, frame.Of(Opcode.BeginRenderPass).Single().U32Array("colorOps").ToArray());
    }

    [Case]
    public static void A_camera_over_part_of_the_target_draws_there_and_does_not_clear()
    {
        var stage = Stage.Create(Fixtures.OnePage());
        var a = stage.Rig.Get("sprites/a");
        var right = Camera.Orthographic(5);
        right.ViewportX = 0.5f;
        right.ViewportWidth = 0.5f;

        var (frame, stats) = stage.Draw([Input(right)], [Fixtures.Candidate(a, 1, 0, 0, 0, 1)]);

        Assert.Equal(1, stats.Sprites);
        Assert.SequenceEqual(new[] { LoadOpLoad, StoreOpStore }, frame.Of(Opcode.BeginRenderPass).Single().U32Array("colorOps").ToArray(), "the RHI has no scissor, so a partial viewport cannot clear its part alone");
        var camera = frame.Of(Opcode.WriteBuffer).Single(w => w.Bytes("data").Length == 80).Bytes("data");
        var viewport = MemoryMarshal.Cast<byte, float>(camera[64..]).ToArray();
        Assert.SequenceEqual(new[] { 100f, 0f, 200f, 100f }, viewport, "the viewport rectangle in target pixels goes to the shader with the matrix");
    }

    [Case]
    public static void A_camera_with_an_empty_viewport_is_skipped()
    {
        var stage = Stage.Create(Fixtures.OnePage());
        var a = stage.Rig.Get("sprites/a");
        var none = Camera.Orthographic(5);
        none.ViewportWidth = 0;

        var (frame, stats) = stage.Draw([Input(none)], [Fixtures.Candidate(a, 1, 0, 0, 0, 1)]);

        Assert.Equal(new SpriteRenderStats(0, 0, 0), stats);
        Assert.Equal(0, Stage.Encoded(frame).Count);
    }

    [Case]
    public static void A_clearing_camera_with_nothing_to_draw_records_just_the_clear()
    {
        var stage = Stage.Create(Fixtures.OnePage());
        var a = stage.Rig.Get("sprites/a");
        var hidden = Fixtures.Candidate(a, 1, 0, 0, 0, 1, renderLayer: 3);
        var camera = Camera.Orthographic(5);
        camera.LayerMask = 1;

        var (frame, stats) = stage.Draw([Input(camera)], [hidden]);

        Assert.Equal(new SpriteRenderStats(Passes: 1, Batches: 0, Sprites: 0), stats);
        Assert.SequenceEqual(new[] { "BeginRenderPass", "EndRenderPass" }, Stage.Encoded(frame).Select(c => c.Name));
        Assert.SequenceEqual(new[] { LoadOpClear, StoreOpStore }, frame.Of(Opcode.BeginRenderPass).Single().U32Array("colorOps").ToArray());
    }

    [Case]
    public static void A_non_clearing_camera_with_nothing_to_draw_records_nothing_at_all()
    {
        var stage = Stage.Create(Fixtures.OnePage());
        var overlay = Camera.Orthographic(5);
        overlay.Flags = CameraFlags.None;

        var (frame, stats) = stage.Draw([Input(overlay)], []);

        Assert.Equal(new SpriteRenderStats(0, 0, 0), stats);
        Assert.Equal(0, Stage.Encoded(frame).Count);
    }

    [Case]
    public static void A_sprite_off_the_screen_costs_no_draw()
    {
        var stage = Stage.Create(Fixtures.OnePage());
        var a = stage.Rig.Get("sprites/a");

        var (frame, stats) = stage.Draw([Input(Camera.Orthographic(5))], [Fixtures.Candidate(a, 1, 500, 0, 0, 1)]);

        Assert.Equal(0, stats.Sprites);
        Assert.Equal(0, frame.Of(Opcode.Draw).Count);
    }

    [Case]
    public static void A_page_change_breaks_the_batch_and_binds_that_pages_group()
    {
        var stage = Stage.Create(Fixtures.ThreePages());
        var a = stage.Rig.Get("pages/a");
        var b = stage.Rig.Get("pages/b");

        // a, b, a at one depth go by entity, so they cannot be merged into one draw per page.
        var (frame, stats) = stage.Draw([Input(Camera.Orthographic(5))], [Fixtures.Candidate(a, 1, 0, 0, 0, 1), Fixtures.Candidate(b, 2, 0, 0, 0, 2), Fixtures.Candidate(a, 3, 0, 0, 0, 3)]);

        Assert.Equal(new SpriteRenderStats(Passes: 1, Batches: 3, Sprites: 3), stats);
        Assert.Equal(1, frame.Of(Opcode.SetPipeline).Count);
        var pages = frame.Of(Opcode.SetBindGroup).Where(c => c.U32("index") == 1).Select(c => c.U64("group")).ToArray();
        Assert.Equal(3, pages.Length);
        Assert.Equal(pages[0], pages[2], "the same page is the same group");
        Assert.NotEqual(pages[0], pages[1]);
        Assert.SequenceEqual(new uint[] { 0, 1, 2 }, frame.Of(Opcode.Draw).Select(d => d.U32("firstInstance")));
        Assert.SequenceEqual(new uint[] { 1, 1, 1 }, frame.Of(Opcode.Draw).Select(d => d.U32("instanceCount")));
    }

    [Case]
    public static void Page_bind_groups_are_made_once_and_reused_by_later_frames()
    {
        var stage = Stage.Create(Fixtures.OnePage());
        var a = stage.Rig.Get("sprites/a");
        var cameras = new[] { Input(Camera.Orthographic(5)) };
        var sprites = new[] { Fixtures.Candidate(a, 1, 0, 0, 0, 1) };

        var (first, _) = stage.Draw(cameras, sprites);
        var (second, _) = stage.Draw(cameras, sprites);

        Assert.Equal(2, first.Of(Opcode.CreateBindGroup).Count, "the frame's group and the page's group");
        Assert.Equal(0, second.Of(Opcode.CreateBindGroup).Count, "nothing is made again for the same sprites");
        Assert.Equal(0, second.Of(Opcode.CreateBuffer).Count);
        Assert.SequenceEqual(first.Of(Opcode.SetBindGroup).Select(c => c.U64("group")), second.Of(Opcode.SetBindGroup).Select(c => c.U64("group")), "the same groups are bound");
    }

    [Case]
    public static void A_page_group_unused_for_a_long_while_is_destroyed_and_made_again_when_needed()
    {
        var stage = Stage.Create(Fixtures.OnePage());
        var a = stage.Rig.Get("sprites/a");
        var cameras = new[] { Input(Camera.Orthographic(5)) };
        stage.Draw(cameras, [Fixtures.Candidate(a, 1, 0, 0, 0, 1)]);
        var before = stage.CountEver(Opcode.DestroyBindGroup);

        for (var i = 0; i < 130; i++)
        {
            stage.Draw(cameras, []);
        }

        stage.Drain();
        Assert.Equal(before + 1, stage.CountEver(Opcode.DestroyBindGroup), "the idle page's group is released");
        var (frame, _) = stage.Draw(cameras, [Fixtures.Candidate(a, 1, 0, 0, 0, 1)]);
        Assert.Equal(1, frame.Of(Opcode.CreateBindGroup).Count, "and the page's group is made again");
    }

    [Case]
    public static void What_the_gpu_reads_is_what_the_batcher_built()
    {
        var stage = Stage.Create(Fixtures.OnePage());
        var a = stage.Rig.Get("sprites/a");
        var b = stage.Rig.Get("sprites/b");
        var camera = Camera.Orthographic(5);
        var sprites = new[] { Fixtures.Candidate(a, 1, 1, 2, 0, 1), Fixtures.Candidate(b, 2, -3, 0.5f, 0, 2, pixelsPerUnit: 8), Fixtures.Candidate(a, 3, 4, -1, 0, 3, flags: SpriteFlags.FlipX) };

        var (frame, _) = stage.Draw([Input(camera)], sprites);

        var batcher = new SpriteBatcher();
        batcher.Build(SpriteCameraView.Create(camera, Fixtures.Identity, Stage.TargetWidth, Stage.TargetHeight), sprites);
        var writes = frame.Of(Opcode.WriteBuffer);
        var instances = writes.Single(w => w.Bytes("data").Length == 3 * SpriteInstance.Size).Bytes("data").ToArray();
        Assert.SequenceEqual(MemoryMarshal.AsBytes(batcher.Instances).ToArray(), instances, "the instance buffer holds the batcher's instances, in its order");
        var cameraData = writes.Single(w => w.Bytes("data").Length == 80).Bytes("data").ToArray();
        var clip = SpriteBatcher.ClipMatrix(camera, Fixtures.Identity, Stage.TargetWidth, Stage.TargetHeight);
        var expected = MemoryMarshal.AsBytes(new[] { clip }.AsSpan()).ToArray().Concat(MemoryMarshal.AsBytes(new[] { new Vector4(0, 0, Stage.TargetWidth, Stage.TargetHeight) }.AsSpan()).ToArray());
        Assert.SequenceEqual(expected, cameraData, "the camera slot holds the clip matrix and the viewport rectangle in pixels");
    }

    [Case]
    public static void The_instance_buffer_grows_when_a_frame_needs_more_and_the_old_one_is_released()
    {
        var stage = Stage.Create(Fixtures.OnePage());
        var a = stage.Rig.Get("sprites/a");
        var cameras = new[] { Input(Camera.Orthographic(5)) };

        var (first, _) = stage.Draw(cameras, Sprites(a, 4));
        var small = first.Of(Opcode.CreateBuffer).Single(c => c.Utf8("label") == "sprite instances").U64("size");
        var (second, stats) = stage.Draw(cameras, Sprites(a, 300));

        Assert.Equal(300, stats.Sprites);
        var large = second.Of(Opcode.CreateBuffer).Single(c => c.Utf8("label") == "sprite instances").U64("size");
        Assert.True(large >= 300UL * SpriteInstance.Size, "the new buffer holds every sprite");
        Assert.True(large > small);
        Assert.Equal(1, second.Of(Opcode.CreateBindGroup).Count, "the frame's group is made again over the new buffer");
        Assert.Equal(300u, second.Of(Opcode.Draw).Single().U32("instanceCount"));
        var destroyedBefore = stage.CountEver(Opcode.DestroyBuffer);
        stage.Drain();
        Assert.Equal(destroyedBefore + 1, stage.CountEver(Opcode.DestroyBuffer), "the small buffer is released once the frames in flight are done with it");

        var (third, _) = stage.Draw(cameras, Sprites(a, 300));
        Assert.Equal(0, third.Of(Opcode.CreateBuffer).Count, "a buffer that is big enough is kept");
    }

    [Case]
    public static void Dispose_destroys_everything_the_renderer_made()
    {
        var stage = Stage.Create(Fixtures.OnePage());
        var a = stage.Rig.Get("sprites/a");
        stage.Draw([Input(Camera.Orthographic(5)), Input(Clearing(1, 0.5f), 2)], [Fixtures.Candidate(a, 1, 0, 0, 0, 1)]);

        stage.Renderer.Dispose();
        stage.Renderer.Dispose();
        stage.Drain();

        // The atlas and the target are textures and samplers; everything else on the Device is the renderer's.
        foreach (var (made, destroyed) in new[]
        {
            (Opcode.CreateBuffer, Opcode.DestroyBuffer),
            (Opcode.CreateBindGroup, Opcode.DestroyBindGroup),
            (Opcode.CreateBindGroupLayout, Opcode.DestroyBindGroupLayout),
            (Opcode.CreatePipelineLayout, Opcode.DestroyPipelineLayout),
            (Opcode.CreateShaderModule, Opcode.DestroyShaderModule),
            (Opcode.CreateRenderPipeline, Opcode.DestroyRenderPipeline),
        })
        {
            Assert.True(stage.CountEver(made) > 0, $"{made} was recorded");
            Assert.Equal(stage.CountEver(made), stage.CountEver(destroyed), $"every {made} is matched by a {destroyed}");
        }
    }
}
