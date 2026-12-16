using System;
using DotNetGE.Rhi;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Conformance.Rhi;

/// <summary>
/// Result Cases: the work a Backend that executes GPU work does, read back and compared with literal expected bytes (ADR 0008, ADR 0033). Clears, loads, copies, Queue
/// writes, compute with readback and a draw. Every expectation is a literal worked out by hand, never recomputed the way the Backend computes it.
/// </summary>
public static class ResultCases
{
    private static readonly byte[] s_green = [0, 255, 0, 255];
    private static readonly byte[] s_red = [255, 0, 0, 255];

    [Case(RhiCapabilities.Results)]
    public static void A_clear_fills_every_texel_of_the_attachment()
    {
        var device = RhiConformance.NewDevice();
        var target = Gpu.Texture(device, TextureUsage.RenderAttachment | TextureUsage.CopySrc, TextureFormat.Rgba8Unorm, 16);

        ClearAndSubmit(device, target, new Color(0, 1, 0, 1));
        var bytes = Gpu.Await(device, device.Queue.ReadTexture(target, 0));

        Assert.Equal(16 * 16 * 4, bytes.Length, "the readback is 16x16 tightly packed Rgba8Unorm texels");
        Gpu.EveryTexel(bytes.Span, s_green, "the cleared attachment");
        RhiConformance.Clean(device);
    }

    [Case(RhiCapabilities.Results)]
    public static void LoadOp_Load_keeps_what_an_earlier_pass_wrote()
    {
        var device = RhiConformance.NewDevice();
        var target = Gpu.Texture(device, TextureUsage.RenderAttachment | TextureUsage.CopySrc, TextureFormat.Rgba8Unorm, 8);
        var encoder = device.CreateCommandEncoder();
        encoder.BeginRenderPass(new RenderPassDescriptor([new RenderPassColorAttachment(target, LoadOp.Clear, StoreOp.Store, new Color(1, 0, 0, 1))])).End();
        // The second pass would clear to green if it cleared; Load must leave the red.
        encoder.BeginRenderPass(new RenderPassDescriptor([new RenderPassColorAttachment(target, LoadOp.Load, StoreOp.Store, new Color(0, 1, 0, 1))])).End();
        encoder.Finish();
        device.Queue.Submit(encoder);

        Gpu.EveryTexel(Gpu.Await(device, device.Queue.ReadTexture(target, 0)).Span, s_red, "the attachment after a Load pass");
        RhiConformance.Clean(device);
    }

    [Case(RhiCapabilities.Results)]
    public static void A_queue_write_is_visible_to_a_readback_in_the_same_Frame()
    {
        var device = RhiConformance.NewDevice();
        var buffer = Gpu.Buffer(device, 64, BufferUsage.CopyDst | BufferUsage.CopySrc);
        byte[] data = [1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16];

        device.Queue.WriteBuffer(buffer, 16, data);
        var readback = device.Queue.ReadBuffer(buffer, 16, 16);

        Gpu.SameBytes(data, Gpu.Await(device, readback).Span, "the bytes written at offset 16");
        RhiConformance.Clean(device);
    }

    [Case(RhiCapabilities.Results)]
    public static void A_later_Queue_write_replaces_an_earlier_one()
    {
        var device = RhiConformance.NewDevice();
        var buffer = Gpu.Buffer(device, 16, BufferUsage.CopyDst | BufferUsage.CopySrc);

        device.Queue.WriteBuffer(buffer, 0, [1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1]);
        device.EndFrame();
        device.Queue.WriteBuffer(buffer, 4, [2, 2, 2, 2]);

        Gpu.SameBytes([1, 1, 1, 1, 2, 2, 2, 2, 1, 1, 1, 1, 1, 1, 1, 1], Gpu.Await(device, device.Queue.ReadBuffer(buffer, 0, 16)).Span, "the buffer after two writes in two Frames");
        RhiConformance.Clean(device);
    }

    [Case(RhiCapabilities.Results)]
    public static void A_buffer_copy_moves_exactly_the_requested_range()
    {
        var device = RhiConformance.NewDevice();
        var source = Gpu.Buffer(device, 32, BufferUsage.CopyDst | BufferUsage.CopySrc);
        var destination = Gpu.Buffer(device, 32, BufferUsage.CopyDst | BufferUsage.CopySrc);
        byte[] ascending = new byte[32];
        for (var i = 0; i < ascending.Length; i++)
        {
            ascending[i] = (byte)(i + 1);
        }

        device.Queue.WriteBuffer(source, 0, ascending);
        device.Queue.WriteBuffer(destination, 0, new byte[32]);
        var encoder = device.CreateCommandEncoder();
        encoder.CopyBufferToBuffer(source, 8, destination, 20, 8);
        encoder.Finish();
        device.Queue.Submit(encoder);

        byte[] expected = new byte[32];
        for (var i = 0; i < 8; i++)
        {
            expected[20 + i] = (byte)(9 + i);
        }

        Gpu.SameBytes(expected, Gpu.Await(device, device.Queue.ReadBuffer(destination, 0, 32)).Span, "the destination after copying source bytes 8..15 to offset 20");
        RhiConformance.Clean(device);
    }

    [Case(RhiCapabilities.Results)]
    public static void A_texture_write_with_padded_rows_reads_back_tightly_packed()
    {
        var device = RhiConformance.NewDevice();
        var texture = Gpu.Texture(device, TextureUsage.CopyDst | TextureUsage.CopySrc, TextureFormat.Rgba8Unorm, 4);

        // 4 texels (16 bytes) per row, but the source rows are 24 bytes apart; the 8 pad bytes (0xEE) must not appear in the readback.
        byte[] source = new byte[24 * 3 + 16];
        Array.Fill(source, (byte)0xEE);
        byte[] expected = new byte[4 * 4 * 4];
        for (var row = 0; row < 4; row++)
        {
            for (var i = 0; i < 16; i++)
            {
                var value = (byte)(row * 16 + i);
                source[row * 24 + i] = value;
                expected[row * 16 + i] = value;
            }
        }

        device.Queue.WriteTexture(texture, new TextureWriteRegion(0, 0, 0, 4, 4, 24), source);

        Gpu.SameBytes(expected, Gpu.Await(device, device.Queue.ReadTexture(texture, 0)).Span, "the texture after a padded-row write");
        RhiConformance.Clean(device);
    }

    [Case(RhiCapabilities.Results)]
    public static void A_texture_write_can_target_a_sub_region_of_a_mip_level()
    {
        var device = RhiConformance.NewDevice();
        // 4x4 with two mip levels; mip 1 is 2x2 (16 bytes). Fill it, then overwrite the bottom-right texel only.
        var texture = device.CreateTexture(new TextureDescriptor(4, 4, TextureFormat.Rgba8Unorm, TextureUsage.CopyDst | TextureUsage.CopySrc, MipLevelCount: 2));
        byte[] fill = [10, 10, 10, 10, 20, 20, 20, 20, 30, 30, 30, 30, 40, 40, 40, 40];

        device.Queue.WriteTexture(texture, new TextureWriteRegion(1, 0, 0, 2, 2, 8), fill);
        device.Queue.WriteTexture(texture, new TextureWriteRegion(1, 1, 1, 1, 1, 4), [99, 98, 97, 96]);

        Gpu.SameBytes(
            [10, 10, 10, 10, 20, 20, 20, 20, 30, 30, 30, 30, 99, 98, 97, 96],
            Gpu.Await(device, device.Queue.ReadTexture(texture, 1)).Span,
            "mip level 1 after a sub-region write");
        RhiConformance.Clean(device);
    }

    [Case(RhiCapabilities.Results)]
    public static void A_readback_completes_in_a_later_Frame_and_never_at_the_call()
    {
        var device = RhiConformance.NewDevice();
        var buffer = Gpu.Buffer(device, 16, BufferUsage.CopyDst | BufferUsage.CopySrc);
        device.Queue.WriteBuffer(buffer, 0, [1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16]);

        var readback = device.Queue.ReadBuffer(buffer, 0, 16);

        Assert.False(readback.IsComplete, "the readback is not complete at the call");
        Assert.False(readback.IsFailed, "the readback has not failed");
        Gpu.Await(device, readback);
        Assert.True(readback.IsComplete, "the readback completes after Frames end");
        Assert.Equal(16, readback.Size, "the readback reports the requested size");
    }

    [Case(RhiCapabilities.Results)]
    public static void Compute_doubles_and_indexes_a_storage_buffer_and_reads_it_back()
    {
        var device = RhiConformance.NewDevice();
        Gpu.RequireSpirV(device);
        var buffer = Gpu.Buffer(device, 128, BufferUsage.Storage | BufferUsage.CopyDst | BufferUsage.CopySrc);
        var layout = Gpu.Layout(device, new BindGroupLayoutEntry(0, ShaderStage.Compute, BindingKind.StorageBuffer));
        var pipeline = ComputePipeline(device, layout);
        var group = device.CreateBindGroup(new BindGroupDescriptor(layout, [BindGroupEntry.ForBuffer(0, buffer, 0, 128)]));
        byte[] input = new byte[128];
        for (var i = 0; i < 32; i++)
        {
            System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(input.AsSpan(i * 4), (uint)(i * 10));
        }

        device.Queue.WriteBuffer(buffer, 0, input);
        var encoder = device.CreateCommandEncoder();
        var pass = encoder.BeginComputePass();
        pass.SetPipeline(pipeline);
        pass.SetBindGroup(0, group, []);
        pass.Dispatch(4, 1, 1);
        pass.End();
        encoder.Finish();
        device.Queue.Submit(encoder);

        // data[i] = data[i] * 2 + i with data[i] = i * 10 is i * 21 (worked out: 0, 21, 42, ..., 651).
        var result = Gpu.Await(device, device.Queue.ReadBuffer(buffer, 0, 128)).Span;
        for (var i = 0; i < 32; i++)
        {
            Assert.Equal((uint)(i * 21), BitConverter.ToUInt32(result.Slice(i * 4, 4)), "element " + i);
        }

        RhiConformance.Clean(device);
    }

    [Case(RhiCapabilities.Results)]
    public static void A_dynamic_offset_selects_which_part_of_a_buffer_a_compute_pass_writes()
    {
        var device = RhiConformance.NewDevice();
        Gpu.RequireSpirV(device);
        // Baseline storage offset alignment is 256, so the second window starts at 256.
        var buffer = Gpu.Buffer(device, 512, BufferUsage.Storage | BufferUsage.CopyDst | BufferUsage.CopySrc);
        var layout = Gpu.Layout(device, new BindGroupLayoutEntry(0, ShaderStage.Compute, BindingKind.StorageBuffer, HasDynamicOffset: true));
        var pipeline = ComputePipeline(device, layout);
        var group = device.CreateBindGroup(new BindGroupDescriptor(layout, [BindGroupEntry.ForBuffer(0, buffer, 0, 128)]));
        byte[] input = new byte[512];
        for (var i = 0; i < 128; i++)
        {
            System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(input.AsSpan(i * 4), (uint)i);
        }

        device.Queue.WriteBuffer(buffer, 0, input);
        var encoder = device.CreateCommandEncoder();
        var pass = encoder.BeginComputePass();
        pass.SetPipeline(pipeline);
        pass.SetBindGroup(0, group, [256u]);
        pass.Dispatch(4, 1, 1);
        pass.End();
        encoder.Finish();
        device.Queue.Submit(encoder);

        var result = Gpu.Await(device, device.Queue.ReadBuffer(buffer, 0, 512)).Span;
        for (var i = 0; i < 32; i++)
        {
            Assert.Equal((uint)i, BitConverter.ToUInt32(result.Slice(i * 4, 4)), "element " + i + " below the dynamic offset is untouched");
        }

        // Elements 64..95 start the second window (byte 256): value v = 64 + k at window index k becomes v * 2 + k = 128 + 3k.
        for (var k = 0; k < 32; k++)
        {
            Assert.Equal((uint)(128 + 3 * k), BitConverter.ToUInt32(result.Slice(256 + k * 4, 4)), "window element " + k);
        }

        RhiConformance.Clean(device);
    }

    [Case(RhiCapabilities.Results)]
    public static void A_draw_covers_the_viewport_with_the_fragment_color()
    {
        var device = RhiConformance.NewDevice();
        Gpu.RequireSpirV(device);
        var target = Gpu.Texture(device, TextureUsage.RenderAttachment | TextureUsage.CopySrc, TextureFormat.Rgba8Unorm, 4);
        var pipeline = Gpu.RenderPipeline(device, Gpu.PipelineLayout(device), vertexBuffers: 0);

        var encoder = device.CreateCommandEncoder();
        var pass = encoder.BeginRenderPass(new RenderPassDescriptor([new RenderPassColorAttachment(target, LoadOp.Clear, StoreOp.Store, new Color(0, 0, 1, 1))]));
        pass.SetPipeline(pipeline);
        pass.Draw(3, 1, 0, 0);
        pass.End();
        encoder.Finish();
        device.Queue.Submit(encoder);

        Gpu.EveryTexel(Gpu.Await(device, device.Queue.ReadTexture(target, 0)).Span, Gpu.Magenta, "the drawn attachment (blue clear, magenta triangle over the whole viewport)");
        RhiConformance.Clean(device);
    }

    [Case(RhiCapabilities.Results)]
    public static void A_pass_that_draws_nothing_leaves_the_clear_color()
    {
        var device = RhiConformance.NewDevice();
        Gpu.RequireSpirV(device);
        var target = Gpu.Texture(device, TextureUsage.RenderAttachment | TextureUsage.CopySrc, TextureFormat.Rgba8Unorm, 4);
        var pipeline = Gpu.RenderPipeline(device, Gpu.PipelineLayout(device), vertexBuffers: 0);

        var encoder = device.CreateCommandEncoder();
        var pass = encoder.BeginRenderPass(new RenderPassDescriptor([new RenderPassColorAttachment(target, LoadOp.Clear, StoreOp.Store, new Color(0, 0, 1, 1))]));
        pass.SetPipeline(pipeline);
        pass.Draw(0, 1, 0, 0);
        pass.End();
        encoder.Finish();
        device.Queue.Submit(encoder);

        Gpu.EveryTexel(Gpu.Await(device, device.Queue.ReadTexture(target, 0)).Span, [0, 0, 255, 255], "the attachment after a zero-vertex draw");
        RhiConformance.Clean(device);
    }

    private static ComputePipelineHandle ComputePipeline(Device device, BindGroupLayoutHandle layout) =>
        device.CreateComputePipeline(new ComputePipelineDescriptor(Gpu.PipelineLayout(device, layout), new ProgrammableStage(Gpu.DoubleAndAddIndexShader(device), "main")));

    private static void ClearAndSubmit(Device device, TextureHandle target, Color color)
    {
        var encoder = device.CreateCommandEncoder();
        encoder.BeginRenderPass(new RenderPassDescriptor([new RenderPassColorAttachment(target, LoadOp.Clear, StoreOp.Store, color)])).End();
        encoder.Finish();
        device.Queue.Submit(encoder);
    }
}
