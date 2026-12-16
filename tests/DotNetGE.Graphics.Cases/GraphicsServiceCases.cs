using System;
using System.Collections.Generic;
using System.Linq;
using DotNetGE.Systems;
using DotNetGE.Hosting;
using DotNetGE.Rhi;
using DotNetGE.Rhi.CommandStream;
using DotNetGE.Rhi.Null;
using DotNetGE.Testing.Cases;
using TextureUsage = DotNetGE.Rhi.TextureUsage;

namespace DotNetGE.Graphics.Cases;

/// <summary>
/// The Graphics Service on the null Backend (ADR 0008, ADR 0010): what it hands out and submits is read back from the Command Stream the Backend recorded, so the Cases
/// say what the GPU would have been told, in what order, without a GPU.
/// </summary>
public static class GraphicsServiceCases
{
    private static (Device Device, NullBackend Backend) Make()
    {
        var backend = new NullBackend();
        return (DeviceFactory.Create(backend), backend);
    }

    private static FrameRequest Frame(int width = 0, int height = 0, uint generation = 1, LifecycleState lifecycle = LifecycleState.Active) =>
        new(TimeSpan.Zero, new SurfaceDescription(width, height, 1f, generation), lifecycle);

    /// <summary>Records one copy of <paramref name="size"/> bytes, the mark a Case reads back to tell the encoders apart.</summary>
    private static void Mark(CommandEncoder encoder, BufferHandle source, BufferHandle destination, ulong size) =>
        encoder.CopyBufferToBuffer(source, 0, destination, 0, size);

    [Case]
    public static void Command_Encoders_are_submitted_in_the_order_they_were_handed_out_at_the_end_of_the_frame_whichever_finished_first()
    {
        var (device, backend) = Make();
        using var graphics = new GraphicsService(device);
        var source = device.CreateBuffer(new BufferDescriptor(256, BufferUsage.CopySrc));
        var destination = device.CreateBuffer(new BufferDescriptor(256, BufferUsage.CopyDst));

        graphics.BeginRender(Frame());
        var first = graphics.CreateCommandEncoder("first");
        var second = graphics.CreateCommandEncoder("second");
        var third = graphics.CreateCommandEncoder("third");
        Mark(first, source, destination, 4);
        Mark(second, source, destination, 8);
        Mark(third, source, destination, 12);
        third.Finish();
        first.Finish();
        second.Finish();
        Assert.Equal(0, backend.SubmittedEncoderCount);

        graphics.EndRender();

        Assert.Equal(3, backend.SubmittedEncoderCount);
        Assert.SequenceEqual([4UL, 8UL, 12UL], backend.LastFrame.Of(Opcode.CopyBufferToBuffer).Select(c => c.U64("size")));
    }

    [Case]
    public static void A_transient_texture_rented_in_one_frame_is_the_next_frames_renters_with_no_new_texture_made()
    {
        var (device, backend) = Make();
        using var graphics = new GraphicsService(device);
        const TextureUsage Target = TextureUsage.RenderAttachment | TextureUsage.TextureBinding;

        graphics.BeginRender(Frame());
        var shadow = graphics.TransientTextures.Rent(512, 512, TextureFormat.Depth32Float, Target, "shadow");
        graphics.TransientTextures.Return(shadow);
        graphics.EndRender();
        graphics.BeginRender(Frame());
        var again = graphics.TransientTextures.Rent(512, 512, TextureFormat.Depth32Float, Target, "shadow");
        graphics.TransientTextures.Return(again);
        graphics.EndRender();

        Assert.Equal(shadow, again);
        Assert.Equal(1, backend.Frames.SelectMany(f => f.Of(Opcode.CreateTexture)).Count());
        Assert.Equal(0, backend.Frames.SelectMany(f => f.Of(Opcode.DestroyTexture)).Count());
    }

    [Case]
    public static void On_a_Device_that_cannot_present_the_backbuffer_is_an_offscreen_texture_of_the_Surface_size_kept_while_the_size_holds()
    {
        var (device, backend) = Make();
        using var graphics = new GraphicsService(device);

        graphics.BeginRender(Frame(640, 360));
        var first = graphics.Backbuffer;
        Assert.True(graphics.HasBackbuffer);
        Assert.Equal(640u, graphics.BackbufferWidth);
        Assert.Equal(360u, graphics.BackbufferHeight);
        Assert.Equal(TextureFormat.Rgba8Unorm, graphics.BackbufferFormat);
        graphics.EndRender();
        graphics.BeginRender(Frame(640, 360));
        Assert.Equal(first, graphics.Backbuffer);
        graphics.EndRender();
        graphics.BeginRender(Frame(800, 600, generation: 2));
        Assert.True(graphics.Backbuffer != first, "a new size is a new backbuffer");
        Assert.Equal(800u, graphics.BackbufferWidth);
        graphics.EndRender();

        var created = backend.Frames.SelectMany(f => f.Of(Opcode.CreateTexture)).Select(c => (c.U32("width"), c.U32("height"))).ToArray();
        Assert.SequenceEqual([(640u, 360u), (800u, 600u)], created);
    }

    [Case]
    public static void A_Game_begins_the_graphics_frame_before_its_Render_Systems_and_ends_it_after_them()
    {
        var (device, backend) = Make();
        using var graphics = new GraphicsService(device);
        var drewInto = new List<(uint Width, uint Height)>();
        var draw = new SystemDescriptor(
            "Cases.Draw",
            Phase.Render,
            (_, _) =>
            {
                drewInto.Add((graphics.BackbufferWidth, graphics.BackbufferHeight));
                var encoder = graphics.CreateCommandEncoder("draw");
                encoder.CopyBufferToBuffer(graphics.Device.CreateBuffer(new BufferDescriptor(16, BufferUsage.CopySrc)), 0, graphics.Device.CreateBuffer(new BufferDescriptor(16, BufferUsage.CopyDst)), 0, 16);
                encoder.Finish();
            },
            isExclusive: true);
        using var game = new Game([draw]);
        game.Services.Add(graphics);

        game.Frame(Frame(320, 200), default);

        Assert.SequenceEqual([(320u, 200u)], drewInto);
        Assert.Equal(1, backend.Frames.Count);
        Assert.Equal(1, backend.Frames[0].Of(Opcode.CopyBufferToBuffer).Count);
    }

    [Case]
    public static void A_Surface_with_no_area_has_no_backbuffer_so_Renderers_draw_nothing()
    {
        var (device, backend) = Make();
        using var graphics = new GraphicsService(device);

        graphics.BeginRender(Frame(0, 0, lifecycle: LifecycleState.Hidden));

        Assert.False(graphics.HasBackbuffer);
        Assert.Equal(0u, graphics.BackbufferWidth);
        graphics.EndRender();
        Assert.Equal(0, backend.Frames.SelectMany(f => f.Of(Opcode.CreateTexture)).Count());
        Assert.Equal(0, backend.Frames.SelectMany(f => f.Of(Opcode.BeginRenderPass)).Count());
    }

    [Case]
    public static void The_backbuffer_is_cleared_before_any_Renderer_draws_so_a_frame_with_no_clearing_Camera_is_defined()
    {
        var (device, backend) = Make();
        using var graphics = new GraphicsService(device, new GraphicsOptions { ClearColor = new Color(0.25f, 0.5f, 0.75f, 1f) });

        graphics.BeginRender(Frame(64, 64));
        var backbuffer = graphics.Backbuffer;
        var renderer = graphics.CreateCommandEncoder("renderer");
        renderer.BeginRenderPass(new RenderPassDescriptor([new RenderPassColorAttachment(graphics.Backbuffer, LoadOp.Load, StoreOp.Store)])).End();
        renderer.Finish();
        graphics.EndRender();

        var passes = backend.LastFrame.Of(Opcode.BeginRenderPass);
        Assert.Equal(2, passes.Count);
        Assert.SequenceEqual([backbuffer.Value], passes[0].U64Array("colorTextures").ToArray());
        Assert.SequenceEqual([0.25f, 0.5f, 0.75f, 1f], passes[0].F32Array("clearColors").ToArray());
        Assert.Equal((uint)LoadOp.Load, passes[1].U32Array("colorOps")[0]);
    }

    [Case]
    public static void A_Game_that_asks_for_no_clear_gets_no_clearing_pass()
    {
        var (device, backend) = Make();
        using var graphics = new GraphicsService(device, new GraphicsOptions { ClearColor = null });

        graphics.BeginRender(Frame(64, 64));
        graphics.EndRender();

        Assert.Equal(0, backend.LastFrame.Of(Opcode.BeginRenderPass).Count);
    }

    [Case]
    public static void A_transient_texture_nobody_rents_for_the_configured_frames_is_destroyed_by_the_services_frames()
    {
        var (device, backend) = Make();
        using var graphics = new GraphicsService(device, new GraphicsOptions { TransientFramesBeforeEviction = 1 });

        graphics.BeginRender(Frame());
        var texture = graphics.TransientTextures.Rent(64, 64, TextureFormat.Rgba8Unorm, TextureUsage.RenderAttachment);
        graphics.TransientTextures.Return(texture);
        graphics.EndRender();
        for (var i = 0; i < 2 + device.FramesInFlight; i++)
        {
            graphics.BeginRender(Frame());
            graphics.EndRender();
        }

        Assert.Equal(0, graphics.TransientTextures.Count);
        Assert.Equal(1, backend.Frames.SelectMany(f => f.Of(Opcode.DestroyTexture)).Count());
    }
}
