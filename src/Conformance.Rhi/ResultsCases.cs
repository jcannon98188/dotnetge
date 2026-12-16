using System;
using DotNetGE.Rhi;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Conformance.Rhi;

/// <summary>
/// Result Cases (ADR 0020): what a Backend that executes GPU work actually produces. Each Case submits work, ends the Frame, reads the result back
/// through <see cref="IReadbackBackend"/> and compares bytes. They run only where the Backend advertises <see cref="RhiCapabilities.Results"/>.
/// </summary>
public static class ResultsCases
{
    private const uint Size = 16;

    [Case(RhiCapabilities.Results)]
    public static void A_buffer_write_reads_back_unchanged()
    {
        var device = RhiConformance.NewDevice();
        var buffer = Gpu.Buffer(device, 64, BufferUsage.CopySrc | BufferUsage.CopyDst);
        var pattern = Pattern(32);

        device.Queue.WriteBuffer(buffer, 16, pattern);
        device.EndFrame();

        var read = RhiConformance.Readback.ReadBuffer(buffer, 16, 32);
        Assert.SequenceEqual(pattern, read);
        RhiConformance.Clean(device);
    }

    [Case(RhiCapabilities.Results)]
    public static void A_write_larger_than_the_inline_limit_reads_back_unchanged()
    {
        var device = RhiConformance.NewDevice();
        var size = 100 * 1024;
        var buffer = Gpu.Buffer(device, (ulong)size, BufferUsage.CopySrc | BufferUsage.CopyDst);
        var pattern = Pattern(size);

        device.Queue.WriteBuffer(buffer, 0, pattern);
        device.EndFrame();

        var read = RhiConformance.Readback.ReadBuffer(buffer, 0, (ulong)size);
        Assert.Equal(size, read.Length);
        Assert.True(pattern.AsSpan().SequenceEqual(read), "the bytes read back differ from the bytes written");
        RhiConformance.Clean(device);
    }

    [Case(RhiCapabilities.Results)]
    public static void A_buffer_to_buffer_copy_moves_exactly_the_requested_bytes()
    {
        var device = RhiConformance.NewDevice();
        var source = Gpu.Buffer(device, 64, BufferUsage.CopySrc | BufferUsage.CopyDst);
        var target = Gpu.Buffer(device, 64, BufferUsage.CopySrc | BufferUsage.CopyDst);
        var pattern = Pattern(64);
        device.Queue.WriteBuffer(source, 0, pattern);
        device.Queue.WriteBuffer(target, 0, new byte[64]);

        var encoder = device.CreateCommandEncoder("copy");
        encoder.CopyBufferToBuffer(source, 8, target, 16, 24);
        encoder.Finish();
        device.Queue.Submit(encoder);
        device.EndFrame();

        var expected = new byte[64];
        Array.Copy(pattern, 8, expected, 16, 24);
        Assert.SequenceEqual(expected, RhiConformance.Readback.ReadBuffer(target, 0, 64));
        RhiConformance.Clean(device);
    }

    [Case(RhiCapabilities.Results)]
    public static void A_texture_write_reads_back_unchanged()
    {
        var device = RhiConformance.NewDevice();
        var texture = Gpu.Texture(device, TextureUsage.CopySrc | TextureUsage.CopyDst, TextureFormat.Rgba8Unorm, 4);
        var texels = Pattern(4 * 4 * 4);

        device.Queue.WriteTexture(texture, new TextureWriteRegion(0, 0, 0, 4, 4, 16), texels);
        device.EndFrame();

        Assert.SequenceEqual(texels, RhiConformance.Readback.ReadTexture(texture));
        RhiConformance.Clean(device);
    }

    [Case(RhiCapabilities.Results)]
    public static void A_clear_pass_fills_the_target_with_the_clear_colour()
    {
        var device = RhiConformance.NewDevice();
        var target = Target(device);

        var encoder = device.CreateCommandEncoder("clear");
        encoder.BeginRenderPass(new RenderPassDescriptor([new RenderPassColorAttachment(target, LoadOp.Clear, StoreOp.Store, new Color(0, 1, 0, 1))])).End();
        encoder.Finish();
        device.Queue.Submit(encoder);
        device.EndFrame();

        var pixels = RhiConformance.Readback.ReadTexture(target);
        Assert.Equal((int)(Size * Size * 4), pixels.Length);
        for (var i = 0; i < pixels.Length; i += 4)
        {
            Assert.SequenceEqual(new byte[] { 0, 255, 0, 255 }, pixels[i..(i + 4)], $"pixel {i / 4}");
        }

        RhiConformance.Clean(device);
    }

    [Case(RhiCapabilities.Results)]
    public static void A_triangle_covers_the_centre_and_leaves_the_corners_clear()
    {
        var device = RhiConformance.NewDevice();
        var target = Target(device);
        var pipeline = Gpu.RenderPipeline(device, Gpu.PipelineLayout(device), vertexBuffers: 0);

        var encoder = device.CreateCommandEncoder("triangle");
        var pass = encoder.BeginRenderPass(new RenderPassDescriptor([new RenderPassColorAttachment(target, LoadOp.Clear, StoreOp.Store, new Color(0, 0, 1, 1))]));
        pass.SetPipeline(pipeline);
        pass.Draw(3);
        pass.End();
        encoder.Finish();
        device.Queue.Submit(encoder);
        device.EndFrame();

        var pixels = RhiConformance.Readback.ReadTexture(target);
        Assert.SequenceEqual(new byte[] { 255, 0, 0, 255 }, Pixel(pixels, Size / 2, Size / 2), "the centre pixel");
        foreach (var (x, y) in new[] { (0u, 0u), (Size - 1, 0u), (0u, Size - 1), (Size - 1, Size - 1) })
        {
            Assert.SequenceEqual(new byte[] { 0, 0, 255, 255 }, Pixel(pixels, x, y), $"the corner pixel ({x}, {y})");
        }

        RhiConformance.Clean(device);
    }

    [Case(RhiCapabilities.Results)]
    public static void A_compute_pass_doubles_every_value_of_a_storage_buffer()
    {
        var device = RhiConformance.NewDevice();
        const int Count = 64;
        var buffer = Gpu.Buffer(device, Count * 4, BufferUsage.Storage | BufferUsage.CopySrc | BufferUsage.CopyDst);
        var layout = Gpu.Layout(device, new BindGroupLayoutEntry(0, ShaderStage.Compute, BindingKind.StorageBuffer));
        var group = device.CreateBindGroup(new BindGroupDescriptor(layout, [BindGroupEntry.ForBuffer(0, buffer)]));
        var pipeline = device.CreateComputePipeline(new ComputePipelineDescriptor(Gpu.PipelineLayout(device, layout), new ProgrammableStage(Gpu.Shader(device), "double")));
        var input = new byte[Count * 4];
        for (var i = 0; i < Count; i++)
        {
            BitConverter.TryWriteBytes(input.AsSpan(i * 4), (uint)(i + 1));
        }

        device.Queue.WriteBuffer(buffer, 0, input);
        var encoder = device.CreateCommandEncoder("double");
        var pass = encoder.BeginComputePass();
        pass.SetPipeline(pipeline);
        pass.SetBindGroup(0, group);
        pass.Dispatch(1);
        pass.End();
        encoder.Finish();
        device.Queue.Submit(encoder);
        device.EndFrame();

        var read = RhiConformance.Readback.ReadBuffer(buffer, 0, Count * 4);
        for (var i = 0; i < Count; i++)
        {
            Assert.Equal((uint)((i + 1) * 2), BitConverter.ToUInt32(read, i * 4), $"value {i}");
        }

        RhiConformance.Clean(device);
    }

    [Case(RhiCapabilities.Results)]
    public static void Work_recorded_in_two_frames_runs_in_order()
    {
        var device = RhiConformance.NewDevice();
        var buffer = Gpu.Buffer(device, 16, BufferUsage.CopySrc | BufferUsage.CopyDst);

        device.Queue.WriteBuffer(buffer, 0, [1, 1, 1, 1]);
        device.EndFrame();
        device.Queue.WriteBuffer(buffer, 0, [2, 2, 2, 2]);
        device.EndFrame();

        Assert.SequenceEqual(new byte[] { 2, 2, 2, 2 }, RhiConformance.Readback.ReadBuffer(buffer, 0, 4));
        RhiConformance.Clean(device);
    }

    private static TextureHandle Target(Device device) =>
        Gpu.Texture(device, TextureUsage.RenderAttachment | TextureUsage.CopySrc, TextureFormat.Rgba8Unorm, Size);

    private static byte[] Pixel(byte[] pixels, uint x, uint y)
    {
        var at = (int)(((y * Size) + x) * 4);
        return pixels[at..(at + 4)];
    }

    private static byte[] Pattern(int length)
    {
        var bytes = new byte[length];
        for (var i = 0; i < length; i++)
        {
            bytes[i] = (byte)((i * 7) + 3);
        }

        return bytes;
    }
}
