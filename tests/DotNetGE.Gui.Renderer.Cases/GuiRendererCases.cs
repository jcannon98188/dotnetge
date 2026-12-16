using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Runtime.InteropServices;
using DotNetGE.Assets;
using DotNetGE.Ecs;
using DotNetGE.Graphics;
using DotNetGE.Graphics.Cases;
using DotNetGE.Hosting;
using DotNetGE.Rhi;
using DotNetGE.Rhi.CommandStream;
using DotNetGE.Systems;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Gui.Renderer.Cases;

/// <summary>
/// The GUI Renderer's logic on the null Backend (ADR 0020): what it asks the RHI to do is the Command Stream the Backend records, so these Cases read the passes, binds, draws and buffer writes a frame
/// made. Whether the commands draw the right pixels is the image Cases' business.
/// </summary>
public static class GuiRendererCases
{
    private const uint LoadOpLoad = 1;
    private const uint LoadOpClear = 2;
    private const uint StoreOpStore = 1;
    private const uint ModeSolid = 0;
    private const uint ModeImage = 1;
    private const uint ModeGlyph = 2;

    private static readonly Vector4 Red = new(1f, 0.25f, 0.5f, 1f);
    private static readonly Vector4 Blue = new(0.25f, 0.5f, 1f, 0.5f);

    [Case]
    public static void Solid_rectangles_are_one_batch_of_quads_in_one_pass_that_keeps_what_the_target_holds()
    {
        var stage = Stage.Create(Fixtures.OnePage());
        using var world = new World();

        var (frame, stats) = stage.Draw(
            [Fixtures.Solid(new GuiPixelRect(10f, 20f, 40f, 40f), Red), Fixtures.Solid(new GuiPixelRect(0f, 0f, 8f, 4f), Blue), Fixtures.Solid(new GuiPixelRect(100f, 50f, 30f, 10f), Red)],
            world);

        Assert.Equal(new GuiRenderStats(Quads: 3, Batches: 1, MissingGlyphs: 0), stats);
        var encoded = Stage.Encoded(frame);
        Assert.SequenceEqual(new[] { "BeginRenderPass", "SetPipeline", "SetBindGroup", "SetBindGroup", "Draw", "EndRenderPass" }, encoded.Select(c => c.Name));
        Assert.SequenceEqual(new[] { stage.Target.Texture.Value }, encoded[0].U64Array("colorTextures").ToArray(), "the pass draws into the target");
        Assert.SequenceEqual(new[] { LoadOpLoad, StoreOpStore }, encoded[0].U32Array("colorOps").ToArray(), "the GUI is drawn over the frame, so the pass loads what is there");
        Assert.Equal(6u, encoded[4].U32("vertexCount"));
        Assert.Equal(3u, encoded[4].U32("instanceCount"));
        Assert.Equal(0u, encoded[4].U32("firstInstance"));
        var quads = Stage.Quads(frame);
        Assert.SequenceEqual(
            new[]
            {
                new WrittenQuad(new Vector4(10f, 20f, 50f, 60f), Vector4.Zero, Red, 0u),
                new WrittenQuad(new Vector4(0f, 0f, 8f, 4f), Vector4.Zero, Blue, 0u),
                new WrittenQuad(new Vector4(100f, 50f, 130f, 60f), Vector4.Zero, Red, 0u),
            },
            quads,
            "each quad is its corners, no texture coordinates, its colour and the solid mode");
        var view = frame.Of(Opcode.WriteBuffer).Single(w => w.Bytes("data").Length == 16).Bytes("data");
        Assert.SequenceEqual(new[] { 200f, 100f }, MemoryMarshal.Cast<byte, float>(view)[..2].ToArray(), "the shader maps pixels by the size of the target");
    }

    [Case]
    public static void The_pass_clears_the_target_only_when_asked_and_no_commands_draw_nothing()
    {
        var stage = Stage.Create(Fixtures.OnePage());
        using var world = new World();

        var (empty, emptyStats) = stage.Draw([], world);
        Assert.Equal(0, Stage.Encoded(empty).Count, "nothing to draw and nothing to clear is no pass at all");
        Assert.Equal(new GuiRenderStats(0, 0, 0), emptyStats);

        var (cleared, _) = stage.Draw([], world, new Color(0.25f, 0.5f, 0.75f, 1f));
        Assert.SequenceEqual(new[] { "BeginRenderPass", "EndRenderPass" }, Stage.Encoded(cleared).Select(c => c.Name), "a clear without quads is a pass without draws");

        var (drawn, _) = stage.Draw([Fixtures.Solid(new GuiPixelRect(0f, 0f, 10f, 10f), Red)], world, new Color(0.25f, 0.5f, 0.75f, 1f));
        var pass = drawn.Of(Opcode.BeginRenderPass).Single();
        Assert.SequenceEqual(new[] { LoadOpClear, StoreOpStore }, pass.U32Array("colorOps").ToArray());
        Assert.SequenceEqual(new[] { 0.25f, 0.5f, 0.75f, 1f }, pass.F32Array("clearColors").ToArray());
    }

    [Case]
    public static void An_image_is_a_quad_over_its_sprites_frame_and_a_change_of_texture_starts_a_new_batch()
    {
        var stage = Stage.Create(Fixtures.OnePage());
        using var world = new World();
        var a = stage.Rig.Get("sprites/a").Frame;
        var b = stage.Rig.Get("sprites/b").Frame;

        var (frame, stats) = stage.Draw(
            [
                Fixtures.Solid(new GuiPixelRect(0f, 0f, 5f, 5f), Red),
                Fixtures.Picture(Fixtures.SpriteId("sprites/a"), new GuiPixelRect(10f, 10f, 40f, 24f), Blue),
                Fixtures.Picture(Fixtures.SpriteId("sprites/b"), new GuiPixelRect(60f, 10f, 18f, 34f), Red),
                Fixtures.Solid(new GuiPixelRect(0f, 50f, 5f, 5f), Blue),
            ],
            world);

        Assert.Equal(new GuiRenderStats(Quads: 4, Batches: 3, MissingGlyphs: 0), stats);
        var draws = frame.Of(Opcode.Draw);
        Assert.SequenceEqual(new uint[] { 0, 1, 3 }, draws.Select(d => d.U32("firstInstance")), "solid, the two images that share a page, solid");
        Assert.SequenceEqual(new uint[] { 1, 2, 1 }, draws.Select(d => d.U32("instanceCount")));
        var pages = frame.Of(Opcode.SetBindGroup).Where(c => c.U32("index") == 1).Select(c => c.U64("group")).ToArray();
        Assert.Equal(pages[0], pages[2], "both solid batches use the white texture");
        Assert.NotEqual(pages[0], pages[1], "the images use the atlas page");
        var quads = Stage.Quads(frame);
        Assert.SequenceEqual(new[] { ModeSolid, ModeImage, ModeImage, ModeSolid }, quads.Select(q => q.Mode));
        Assert.Equal(new Vector4(a.U0, a.V0, a.U1, a.V1), quads[1].Uv, "an image shows its whole frame");
        Assert.Equal(new Vector4(b.U0, b.V0, b.U1, b.V1), quads[2].Uv);
        Assert.Equal(new Vector4(10f, 10f, 50f, 34f), quads[1].Rect);
        Assert.Equal(Blue, quads[1].Color, "the tint of the command");
    }

    [Case]
    public static void A_clip_cuts_a_quad_and_its_texture_coordinates_by_the_same_fractions()
    {
        var stage = Stage.Create(Fixtures.OnePage());
        using var world = new World();
        var a = stage.Rig.Get("sprites/a").Frame;
        var tolerance = GuiRendererTolerances.Get("clipped-uv");

        // The image is 40 by 40 at the origin; the clip keeps x from 10 to 40 and y from 0 to 20: a quarter off the left, none off the right, none off the top and half off the bottom.
        var (frame, _) = stage.Draw(
            [
                Fixtures.Picture(Fixtures.SpriteId("sprites/a"), new GuiPixelRect(0f, 0f, 40f, 40f), Vector4.One, new GuiPixelRect(10f, 0f, 30f, 20f)),
                Fixtures.Solid(new GuiPixelRect(0f, 60f, 100f, 40f), Red, new GuiPixelRect(60f, 70f, 100f, 100f)),
            ],
            world);

        var quads = Stage.Quads(frame);
        Assert.Equal(2, quads.Count);
        Assert.Equal(new Vector4(10f, 0f, 40f, 20f), quads[0].Rect, "the quad is the part inside the clip");
        Assert.Near(a.U0 + ((a.U1 - a.U0) * 0.25f), quads[0].Uv.X, tolerance, "left");
        Assert.Near(a.V0, quads[0].Uv.Y, tolerance, "top");
        Assert.Near(a.U1, quads[0].Uv.Z, tolerance, "right");
        Assert.Near(a.V0 + ((a.V1 - a.V0) * 0.5f), quads[0].Uv.W, tolerance, "bottom");
        Assert.Equal(new Vector4(60f, 70f, 100f, 100f), quads[1].Rect, "a solid quad is cut the same way");
    }

    [Case]
    public static void What_the_clip_hides_entirely_and_an_image_that_is_not_loaded_make_no_quad()
    {
        var stage = Stage.Create(Fixtures.OnePage());
        using var world = new World();

        var (frame, stats) = stage.Draw(
            [
                Fixtures.Solid(new GuiPixelRect(0f, 0f, 10f, 10f), Red, new GuiPixelRect(50f, 50f, 10f, 10f)),
                Fixtures.Picture(AssetId.FromPath("nothing.atlas", "nothing"), new GuiPixelRect(0f, 0f, 10f, 10f), Vector4.One),
                Fixtures.Solid(new GuiPixelRect(0f, 0f, 0f, 10f), Red),
            ],
            world);

        Assert.Equal(new GuiRenderStats(0, 0, 0), stats);
        Assert.Equal(0, frame.Of(Opcode.Draw).Count);
    }

    [Case]
    public static void More_quads_than_the_buffer_holds_grow_it_and_a_frame_that_fits_keeps_it()
    {
        var stage = Stage.Create(Fixtures.OnePage());
        using var world = new World();
        List<GuiDrawCommand> Many(int count) => Enumerable.Range(0, count).Select(i => Fixtures.Solid(new GuiPixelRect(i % 100, i / 100, 1f, 1f), Red)).ToList();

        var (small, _) = stage.Draw(Many(10), world);
        Assert.Equal(1, small.Of(Opcode.CreateBuffer).Count(b => b.U64("size") >= 10 * 64), "the first frame makes the quad buffer, big enough for its quads");
        var (big, bigStats) = stage.Draw(Many(1000), world);
        Assert.Equal(1000, bigStats.Quads);
        Assert.Equal(1, big.Of(Opcode.CreateBuffer).Count(), "1000 quads do not fit the first buffer, so a bigger one is made");
        var (again, _) = stage.Draw(Many(500), world);
        Assert.Equal(0, again.Of(Opcode.CreateBuffer).Count(), "a buffer that is big enough is kept");
    }

    [Case]
    public static void Text_is_drawn_as_glyph_quads_in_the_command_colour_from_a_page_uploaded_once()
    {
        var fonts = Resources.Fonts();
        var stage = Stage.Create(Fixtures.OnePage(), fonts);
        using var world = new World();
        var text = world.Text.Create("Hi");
        var bounds = new GuiPixelRect(10f, 10f, 100f, 30f);
        var command = Fixtures.Words(text, bounds, Red, 20f);

        var (first, stats) = stage.Draw([command], world);

        Assert.Equal(new GuiRenderStats(Quads: 2, Batches: 1, MissingGlyphs: 0), stats, "H and i; the glyphs were generated in the frame that needed them");
        var quads = Stage.Quads(first);
        Assert.SequenceEqual(new[] { ModeGlyph, ModeGlyph }, quads.Select(q => q.Mode));
        Assert.True(quads.All(q => q.Color == Red), "a glyph is as the command colours it");
        Assert.True(quads[0].Rect.X < quads[1].Rect.X, "H comes before i");
        Assert.True(quads.All(q => q.Rect.X >= bounds.X - 2f && q.Rect.Z <= bounds.Right && q.Rect.Y >= bounds.Y - 2f && q.Rect.W <= bounds.Bottom + 2f), "the glyphs are inside the box they were laid out in");
        Assert.True(quads.All(q => q.Uv.X >= 0f && q.Uv.Z <= 1f && q.Uv.Y >= 0f && q.Uv.W <= 1f && q.Uv.X < q.Uv.Z && q.Uv.Y < q.Uv.W), "texture coordinates are inside the page");
        var upload = first.Of(Opcode.WriteTexture).Single();
        Assert.Equal(512u, upload.U32("bytesPerRow"), "whole rows of the 512-wide single-channel page");
        Assert.Equal(512u, upload.U32("width"));
        Assert.Equal(upload.U32("bytesPerRow") * upload.U32("height"), (uint)upload.Bytes("data").Length);
        Assert.True(upload.Bytes("data").ToArray().Any(b => b != 0), "the page holds glyph coverage");

        var (second, _) = stage.Draw([command], world);

        Assert.Equal(0, second.Of(Opcode.WriteTexture).Count, "glyphs already on the page are not uploaded again");
        Assert.Equal(0, second.Of(Opcode.CreateTexture).Count, "and the page is kept");
        Assert.SequenceEqual(quads, Stage.Quads(second), "the same text is the same quads");
    }

    [Case]
    public static void Text_is_centred_and_cut_by_its_clip_like_any_other_quad()
    {
        var fonts = Resources.Fonts();
        var stage = Stage.Create(Fixtures.OnePage(), fonts);
        using var world = new World();
        var text = world.Text.Create("Hi");
        var left = Fixtures.Words(text, new GuiPixelRect(0f, 0f, 100f, 30f), Red, 20f);
        var centred = Fixtures.Words(text, new GuiPixelRect(0f, 0f, 100f, 30f), Red, 20f, placement: GuiTextPlacement.Center);
        var clipped = Fixtures.Words(text, new GuiPixelRect(0f, 0f, 100f, 30f), Red, 20f, clip: new GuiPixelRect(0f, 0f, 3f, 30f));

        var plain = Stage.Quads(stage.Draw([left], world).Frame);
        var middle = Stage.Quads(stage.Draw([centred], world).Frame);
        var cut = Stage.Quads(stage.Draw([clipped], world).Frame);

        var plainSpan = (Left: plain.Min(q => q.Rect.X), Right: plain.Max(q => q.Rect.Z));
        var middleSpan = (Left: middle.Min(q => q.Rect.X), Right: middle.Max(q => q.Rect.Z));
        Assert.Near(50f, (middleSpan.Left + middleSpan.Right) * 0.5f, 3f, "centred text is about the middle of its box (the ink is a little off the advance width)");
        Assert.True(middleSpan.Left > plainSpan.Left + 20f, "and further right than the same text at the left");
        Assert.True(cut.Count < plain.Count && cut.All(q => q.Rect.Z <= 3f), "a clip at x = 3 leaves only the part of H that is inside it");
    }

    [Case]
    public static void Literal_text_is_drawn_as_the_same_quads_as_stored_text_and_adds_nothing_to_the_store()
    {
        var fonts = Resources.Fonts();
        var stage = Stage.Create(Fixtures.OnePage(), fonts);
        using var world = new World();
        var bounds = new GuiPixelRect(10f, 10f, 100f, 30f);
        var stored = Stage.Quads(stage.Draw([Fixtures.Words(world.Text.Create("Hi"), bounds, Red, 20f)], world).Frame);
        var held = world.Text.Count;

        var (frame, stats) = stage.Draw([Fixtures.Literal("Hi", bounds, Red, 20f)], world);

        Assert.Equal(2, stored.Count, "H and i, by the glyph count of the word rather than by the renderer under test");
        Assert.SequenceEqual(stored, Stage.Quads(frame), "text carried by the command is laid out and drawn exactly like text of the store");
        Assert.Equal(new GuiRenderStats(Quads: 2, Batches: 1, MissingGlyphs: 0), stats);
        Assert.Equal(held, world.Text.Count, "the Debug UI has no World to keep text in, so drawing it must not store anything");

        var (centred, _) = stage.Draw([Fixtures.Literal("Hi", new GuiPixelRect(0f, 0f, 100f, 30f), Red, 20f, placement: GuiTextPlacement.Center)], world);
        var span = Stage.Quads(centred);
        Assert.Near(50f, (span.Min(q => q.Rect.X) + span.Max(q => q.Rect.Z)) * 0.5f, 3f, "placement works for literal text too");
    }

    [Case]
    public static void A_command_with_neither_a_handle_nor_a_literal_draws_no_text()
    {
        var stage = Stage.Create(Fixtures.OnePage(), Resources.Fonts());
        using var world = new World();
        var nothing = new GuiDrawCommand(GuiDrawKind.Text, default, new GuiPixelRect(0f, 0f, 100f, 30f), Fixtures.Unclipped, Red, TextSize: 20f);

        var (_, stats) = stage.Draw([nothing], world);

        Assert.Equal(new GuiRenderStats(0, 0, 0), stats);
    }

    [Case]
    public static void A_command_source_adds_its_commands_after_the_GUIs_in_the_same_pass()
    {
        var stage = Stage.Create(Fixtures.OnePage());
        var themes = Fixtures.Themes();
        var (world, root) = Fixtures.Tree(200f, 100f);
        GuiNodes.Create(world, root, GuiRole.Button, Fixtures.Row(40f));
        Fixtures.Layout(world);
        var seen = new List<(World World, float Scale, int Before)>();
        var overlay = new FakeSource(
            (w, scale, into) =>
            {
                seen.Add((w, scale, into.Count));
                into.Add(Fixtures.Solid(new GuiPixelRect(5f, 5f, 10f, 10f), Red));
            });
        var system = GuiSystems.Create(stage.Renderer, themes, stage.Rig.Assets, () => (stage.Target, 2f), commandSources: [overlay]).Single();

        system.Run(world, null);
        stage.Device.EndFrame();

        var frame = stage.Rig.Backend.LastFrame;
        Assert.Equal(1, frame.Of(Opcode.BeginRenderPass).Count, "the GUI and the overlay are one pass, as ADR 0012 says");
        var quads = Stage.Quads(frame);
        Assert.Equal(3, quads.Count, "the root, the button and the overlay's rectangle");
        Assert.Equal(new Vector4(5f, 5f, 15f, 15f), quads[2].Rect, "the overlay is drawn over the GUI");
        Assert.Equal(Red, quads[2].Color);
        Assert.Equal(1, seen.Count, "the source is asked once a frame");
        var call = seen[0];
        Assert.True(ReferenceEquals(world, call.World), "the source is given the World being drawn");
        Assert.Equal(2f, call.Scale, "and the display scale of the target");
        Assert.Equal(2, call.Before, "and the list the GUI already filled");
        world.Dispose();
    }

    private sealed class FakeSource(Action<World, float, List<GuiDrawCommand>> append) : IGuiCommandSource
    {
        public void Append(World world, float displayScale, List<GuiDrawCommand> commands) => append(world, displayScale, commands);
    }

    [Case]
    public static void A_small_glyph_budget_spreads_the_glyphs_over_frames_and_reports_what_is_missing()
    {
        var fonts = Resources.Fonts();
        var stage = Stage.Create(Fixtures.OnePage(), fonts, glyphBudget: 1);
        using var world = new World();
        var command = Fixtures.Words(world.Text.Create("Hello"), new GuiPixelRect(0f, 0f, 200f, 30f), Red, 20f);

        var drawn = new List<int>();
        var missing = new List<int>();
        for (var frame = 0; frame < 20 && (missing.Count == 0 || missing[^1] > 0); frame++)
        {
            var (_, stats) = stage.Draw([command], world);
            drawn.Add(stats.Quads);
            missing.Add(stats.MissingGlyphs);
        }

        Assert.True(missing[0] > 0, "one glyph a frame is not enough for Hello");
        Assert.Equal(0, missing[^1], "the glyphs all arrive in the end");
        Assert.Equal(5, drawn[^1], "H, e, l, l and o: the two l share one image on the page but are two quads");
        Assert.True(drawn[0] < 5, "the first frame draws only the glyphs it had");
    }

    [Case]
    public static void The_System_is_an_Exclusive_Render_System_that_draws_a_World_and_with_no_target_does_nothing()
    {
        var stage = Stage.Create(Fixtures.OnePage());
        var themes = Fixtures.Themes();
        var (world, root) = Fixtures.Tree(200f, 100f);
        GuiNodes.Create(world, root, GuiRole.Button, Fixtures.Row(40f));
        Fixtures.Layout(world);
        var hasTarget = false;

        var system = GuiSystems.Create(stage.Renderer, themes, stage.Rig.Assets, () => hasTarget ? (stage.Target, 1f) : null, ["Other"]).Single();

        Assert.Equal(GuiSystems.DrawSystemName, system.Name);
        Assert.Equal(Phase.Render, system.Phase);
        Assert.True(system.IsExclusive, "it records into the Device, which one System at a time may use");
        Assert.True(system.Reads.Contains(GuiNode.Descriptor) && system.Reads.Contains(GuiRect.Descriptor), "it reads the nodes and their rectangles");
        Assert.Equal(0, system.Writes.Count);
        Assert.SequenceEqual(new[] { "Other" }, system.After, "a Game orders it after the Renderers that draw first");

        system.Run(world, null);
        stage.Device.EndFrame();
        Assert.Equal(0, Stage.Encoded(stage.Rig.Backend.LastFrame).Count, "a minimized window has no target to draw into");

        hasTarget = true;
        system.Run(world, null);
        stage.Device.EndFrame();
        var frame = stage.Rig.Backend.LastFrame;
        Assert.Equal(1, frame.Of(Opcode.BeginRenderPass).Count);
        var quads = Stage.Quads(frame);
        Assert.Equal(2, quads.Count, "the root's background and the button's");
        Assert.Equal(new Vector4(0f, 0f, 200f, 100f), quads[0].Rect, "the root fills the surface; it is drawn first");
        Assert.Equal(new Vector4(0f, 0f, 200f, 40f), quads[1].Rect, "the button's rectangle from layout");
        Assert.Equal(Fixtures.Idle, quads[1].Color, "in the look of the Theme");
        world.Dispose();
    }

    [Case]
    public static void Made_over_the_Graphics_Service_the_System_draws_into_its_backbuffer_at_its_display_scale_and_leaves_the_submitting_to_the_Service()
    {
        var stage = Stage.Create(Fixtures.OnePage());
        var themes = Fixtures.Themes();
        var (world, root) = Fixtures.Tree(200f, 100f);
        GuiNodes.Create(world, root, GuiRole.Button, Fixtures.Row(40f));
        Fixtures.Layout(world);
        var scales = new List<float>();
        var overlay = new FakeSource((_, scale, _) => scales.Add(scale));
        using var graphics = new GraphicsService(stage.Device, new GraphicsOptions { OffscreenFormat = TextureFormat.Rgba8UnormSrgb, ClearColor = null });
        var system = GuiSystems.Create(stage.Renderer, themes, stage.Rig.Assets, graphics, commandSources: [overlay]).Single();

        graphics.BeginRender(new FrameRequest(TimeSpan.Zero, new SurfaceDescription(200, 100, 1.5f, 1)));
        var backbuffer = graphics.Backbuffer;
        var submittedBefore = stage.Rig.Backend.SubmittedEncoderCount;
        system.Run(world, null);

        Assert.Equal(submittedBefore, stage.Rig.Backend.SubmittedEncoderCount, "the System only records");
        graphics.EndRender();
        Assert.Equal(submittedBefore + 1, stage.Rig.Backend.SubmittedEncoderCount, "the Service submits at the end of the Render Phase");
        var frame = stage.Rig.Backend.LastFrame;
        Assert.SequenceEqual([backbuffer.Value], frame.Of(Opcode.BeginRenderPass).Single().U64Array("colorTextures").ToArray());
        Assert.Equal(2, Stage.Quads(frame).Count, "the root's background and the button's");
        Assert.SequenceEqual([1.5f], scales, "the display scale is the Surface's");
        world.Dispose();
    }

    [Case]
    public static void Made_over_the_Graphics_Service_the_System_draws_nothing_in_a_frame_with_no_backbuffer()
    {
        var stage = Stage.Create(Fixtures.OnePage());
        var themes = Fixtures.Themes();
        var (world, root) = Fixtures.Tree(200f, 100f);
        GuiNodes.Create(world, root, GuiRole.Button, Fixtures.Row(40f));
        Fixtures.Layout(world);
        using var graphics = new GraphicsService(stage.Device, new GraphicsOptions { OffscreenFormat = TextureFormat.Rgba8UnormSrgb });
        var system = GuiSystems.Create(stage.Renderer, themes, stage.Rig.Assets, graphics).Single();

        graphics.BeginRender(new FrameRequest(TimeSpan.Zero, new SurfaceDescription(0, 0, 1f, 2), LifecycleState.Hidden));
        system.Run(world, null);
        graphics.EndRender();

        Assert.Equal(0, stage.Rig.Backend.LastFrame.Of(Opcode.BeginRenderPass).Count);
        world.Dispose();
    }

    [Case]
    public static void A_System_made_over_a_Graphics_Service_of_another_Device_is_refused()
    {
        var stage = Stage.Create(Fixtures.OnePage());
        using var other = new GraphicsService(DeviceFactory.Create(new Rhi.Null.NullBackend()));

        Assert.Throws<ArgumentException>(() => GuiSystems.Create(stage.Renderer, Fixtures.Themes(), stage.Rig.Assets, other));
    }

    [Case]
    public static void A_System_made_over_a_Graphics_Service_whose_backbuffer_is_of_another_format_is_refused()
    {
        var stage = Stage.Create(Fixtures.OnePage());
        using var graphics = new GraphicsService(stage.Device, new GraphicsOptions { OffscreenFormat = TextureFormat.Rgba8Unorm });

        Assert.Throws<ArgumentException>(() => GuiSystems.Create(stage.Renderer, Fixtures.Themes(), stage.Rig.Assets, graphics));
    }

    [Case]
    public static void Dispose_destroys_everything_the_renderer_made()
    {
        var stage = Stage.Create(Fixtures.OnePage());
        using var world = new World();
        var a = Fixtures.SpriteId("sprites/a");
        stage.Draw([Fixtures.Solid(new GuiPixelRect(0f, 0f, 10f, 10f), Red), Fixtures.Picture(a, new GuiPixelRect(10f, 0f, 10f, 10f), Vector4.One)], world);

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
