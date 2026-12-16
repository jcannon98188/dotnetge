using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using DotNetGE.Rhi;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Conformance.Rhi;

/// <summary>
/// Cases for the Baseline Limits (ADR 0008). The first checks every Limit a Device reports against the Baseline and runs on every Backend; the rest do real work at the Baseline
/// extremes on a Backend that executes GPU work. A Limit only the shader can exercise (for example the inter-stage variable count or the workgroup storage size) is covered by
/// the Backend's own tests, because the suite carries one fixed set of shaders.
/// </summary>
public static class LimitCases
{
    [Case(RhiCapabilities.ApiSemantics)]
    public static void Every_Limit_a_Device_reports_meets_the_Baseline()
    {
        var device = RhiConformance.NewDevice();

        foreach (var limit in LimitNames.All)
        {
            var required = Limits.Baseline.Get(limit);
            var actual = device.Limits.Get(limit);
            Assert.True(limit.IsMet(required, actual), $"{LimitNames.ToName(limit)} is {actual} but the Baseline is {required}");
        }
    }

    [Case(RhiCapabilities.Results)]
    public static void The_largest_Baseline_textures_work()
    {
        var device = RhiConformance.NewDevice();
        var limits = device.Limits;

        // A texture as wide as the 1D-style limit allows and one as tall as the 2D limit allows: written and read back byte for byte.
        var wide = device.CreateTexture(new TextureDescriptor(8192, 1, TextureFormat.R8Unorm, TextureUsage.CopyDst | TextureUsage.CopySrc));
        var tall = device.CreateTexture(new TextureDescriptor(1, 8192, TextureFormat.R8Unorm, TextureUsage.CopyDst | TextureUsage.CopySrc));
        var pattern = new byte[8192];
        for (var i = 0; i < pattern.Length; i++)
        {
            pattern[i] = (byte)(i * 7 + 3);
        }

        device.Queue.WriteTexture(wide, new TextureWriteRegion(0, 0, 0, 8192, 1, 8192), pattern);
        device.Queue.WriteTexture(tall, new TextureWriteRegion(0, 0, 0, 1, 8192, 1), pattern);
        Gpu.SameBytes(pattern, Gpu.Await(device, device.Queue.ReadTexture(wide, 0)).Span, "the 8192x1 texture");
        Gpu.SameBytes(pattern, Gpu.Await(device, device.Queue.ReadTexture(tall, 0)).Span, "the 1x8192 texture");

        // The array-layer limit: all layers exist and the readback covers every one of them.
        var layers = device.CreateTexture(new TextureDescriptor(4, 4, TextureFormat.R8Unorm, TextureUsage.CopyDst | TextureUsage.CopySrc, DepthOrArrayLayers: limits.MaxTextureArrayLayers));
        Assert.Equal((int)(16 * limits.MaxTextureArrayLayers), Gpu.Await(device, device.Queue.ReadTexture(layers, 0)).Length, "the readback covers every array layer");
        RhiConformance.Clean(device);
    }

    [Case(RhiCapabilities.Results)]
    public static void The_largest_2D_Baseline_texture_can_be_rendered_to()
    {
        var device = RhiConformance.NewDevice();
        var size = device.Limits.MaxTextureDimension2D;
        var target = Gpu.Texture(device, TextureUsage.RenderAttachment | TextureUsage.CopySrc, TextureFormat.R8Unorm, size);

        var encoder = device.CreateCommandEncoder();
        encoder.BeginRenderPass(new RenderPassDescriptor([new RenderPassColorAttachment(target, LoadOp.Clear, StoreOp.Store, new Color(1, 0, 0, 1))])).End();
        encoder.Finish();
        device.Queue.Submit(encoder);
        device.WaitIdle();
        Gpu.EndFrames(device, 3);

        RhiConformance.Clean(device);
    }

    [Case(RhiCapabilities.Results)]
    public static void A_buffer_of_the_Baseline_maximum_size_holds_data_at_both_ends()
    {
        var device = RhiConformance.NewDevice();
        var size = Limits.Baseline.MaxBufferSize;
        var buffer = Gpu.Buffer(device, size, BufferUsage.CopyDst | BufferUsage.CopySrc);
        byte[] head = [1, 2, 3, 4, 5, 6, 7, 8];
        byte[] tail = [9, 10, 11, 12, 13, 14, 15, 16];

        device.Queue.WriteBuffer(buffer, 0, head);
        device.Queue.WriteBuffer(buffer, size - 8, tail);
        var first = device.Queue.ReadBuffer(buffer, 0, 8);
        var last = device.Queue.ReadBuffer(buffer, size - 8, 8);

        Gpu.SameBytes(head, Gpu.Await(device, first).Span, "the first 8 bytes of the 256 MiB buffer");
        Gpu.SameBytes(tail, Gpu.Await(device, last).Span, "the last 8 bytes of the 256 MiB buffer");
        RhiConformance.Clean(device);
    }

    [Case(RhiCapabilities.Results)]
    public static void A_pipeline_can_use_the_Baseline_bind_group_limits_at_once()
    {
        var device = RhiConformance.NewDevice();
        Gpu.RequireSpirV(device);
        var baseline = Limits.Baseline;
        const ShaderStage Stage = ShaderStage.Compute;

        // Group 0: the buffer the shader works on (one plain storage buffer, the compute shader's binding 0).
        // Group 1: the Baseline's 8 dynamic uniform buffers, each bound over the largest uniform range (65536 bytes).
        // Group 2: the Baseline's 4 dynamic storage buffers (the first over the largest storage range, 128 MiB) and 4 more uniform buffers (12 uniform buffers in all).
        // Group 3: 16 sampled textures and 16 samplers, the per-stage maxima.
        var layout0 = Gpu.Layout(device, new BindGroupLayoutEntry(0, Stage, BindingKind.StorageBuffer));
        var layout1Entries = new List<BindGroupLayoutEntry>();
        for (uint b = 0; b < baseline.MaxDynamicUniformBuffersPerPipelineLayout; b++)
        {
            layout1Entries.Add(new BindGroupLayoutEntry(b, Stage, BindingKind.UniformBuffer, HasDynamicOffset: true));
        }

        var layout2Entries = new List<BindGroupLayoutEntry>();
        for (uint b = 0; b < baseline.MaxDynamicStorageBuffersPerPipelineLayout; b++)
        {
            layout2Entries.Add(new BindGroupLayoutEntry(b, Stage, BindingKind.StorageBuffer, HasDynamicOffset: true));
        }

        for (uint b = 4; b < 8; b++)
        {
            layout2Entries.Add(new BindGroupLayoutEntry(b, Stage, BindingKind.UniformBuffer));
        }

        var layout3Entries = new List<BindGroupLayoutEntry>();
        for (uint b = 0; b < baseline.MaxSampledTexturesPerShaderStage; b++)
        {
            layout3Entries.Add(new BindGroupLayoutEntry(b, Stage, BindingKind.SampledTexture));
        }

        for (uint b = 0; b < baseline.MaxSamplersPerShaderStage; b++)
        {
            layout3Entries.Add(new BindGroupLayoutEntry(100 + b, Stage, BindingKind.Sampler));
        }

        var layout1 = Gpu.Layout(device, [.. layout1Entries]);
        var layout2 = Gpu.Layout(device, [.. layout2Entries]);
        var layout3 = Gpu.Layout(device, [.. layout3Entries]);
        var pipeline = device.CreateComputePipeline(new ComputePipelineDescriptor(
            Gpu.PipelineLayout(device, layout0, layout1, layout2, layout3),
            new ProgrammableStage(Gpu.DoubleAndAddIndexShader(device), "main")));

        var work = Gpu.Buffer(device, 128, BufferUsage.Storage | BufferUsage.CopyDst | BufferUsage.CopySrc);
        var uniform = Gpu.Buffer(device, baseline.MaxUniformBufferBindingSize + 8 * 256, BufferUsage.Uniform);
        var bigStorage = Gpu.Buffer(device, baseline.MaxStorageBufferBindingSize, BufferUsage.Storage);
        var smallStorage = Gpu.Buffer(device, 1024, BufferUsage.Storage);
        var sampler = device.CreateSampler(new SamplerDescriptor());
        var texture = Gpu.Texture(device, TextureUsage.TextureBinding | TextureUsage.CopyDst, TextureFormat.Rgba8Unorm, 4);

        var entries1 = new List<BindGroupEntry>();
        for (uint b = 0; b < baseline.MaxDynamicUniformBuffersPerPipelineLayout; b++)
        {
            entries1.Add(BindGroupEntry.ForBuffer(b, uniform, 0, baseline.MaxUniformBufferBindingSize));
        }

        var entries2 = new List<BindGroupEntry> { BindGroupEntry.ForBuffer(0, bigStorage, 0, baseline.MaxStorageBufferBindingSize) };
        for (uint b = 1; b < baseline.MaxDynamicStorageBuffersPerPipelineLayout; b++)
        {
            entries2.Add(BindGroupEntry.ForBuffer(b, smallStorage, 0, 256));
        }

        for (uint b = 4; b < 8; b++)
        {
            entries2.Add(BindGroupEntry.ForBuffer(b, uniform, 0, 256));
        }

        var entries3 = new List<BindGroupEntry>();
        for (uint b = 0; b < baseline.MaxSampledTexturesPerShaderStage; b++)
        {
            entries3.Add(BindGroupEntry.ForTexture(b, texture));
        }

        for (uint b = 0; b < baseline.MaxSamplersPerShaderStage; b++)
        {
            entries3.Add(BindGroupEntry.ForSampler(100 + b, sampler));
        }

        var group0 = device.CreateBindGroup(new BindGroupDescriptor(layout0, [BindGroupEntry.ForBuffer(0, work, 0, 128)]));
        var group1 = device.CreateBindGroup(new BindGroupDescriptor(layout1, entries1));
        var group2 = device.CreateBindGroup(new BindGroupDescriptor(layout2, entries2));
        var group3 = device.CreateBindGroup(new BindGroupDescriptor(layout3, entries3));
        byte[] input = new byte[128];
        for (var i = 0; i < 32; i++)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(input.AsSpan(i * 4), (uint)i);
        }

        device.Queue.WriteBuffer(work, 0, input);
        var encoder = device.CreateCommandEncoder();
        var pass = encoder.BeginComputePass();
        pass.SetPipeline(pipeline);
        pass.SetBindGroup(0, group0, []);
        pass.SetBindGroup(1, group1, [0u, 256u, 512u, 768u, 1024u, 1280u, 1536u, 1792u]);
        pass.SetBindGroup(2, group2, [0u, 0u, 256u, 512u]);
        pass.SetBindGroup(3, group3, []);
        pass.Dispatch(4, 1, 1);
        pass.End();
        encoder.Finish();
        device.Queue.Submit(encoder);

        // data[i] = i * 2 + i = 3i: the shader ran with four bind groups, 12 dynamic offsets and the Baseline-sized bindings all bound.
        var result = Gpu.Await(device, device.Queue.ReadBuffer(work, 0, 128)).Span;
        for (var i = 0; i < 32; i++)
        {
            Assert.Equal((uint)(3 * i), BinaryPrimitives.ReadUInt32LittleEndian(result.Slice(i * 4, 4)), "element " + i);
        }

        RhiConformance.Clean(device);
    }

    [Case(RhiCapabilities.Results)]
    public static void Eight_color_attachments_clear_independently()
    {
        var device = RhiConformance.NewDevice();
        var count = (int)Limits.Baseline.MaxColorAttachments;
        var targets = new TextureHandle[count];
        var attachments = new RenderPassColorAttachment[count];
        for (var i = 0; i < count; i++)
        {
            targets[i] = Gpu.Texture(device, TextureUsage.RenderAttachment | TextureUsage.CopySrc, TextureFormat.Rgba8Unorm, 4);
            // Attachment i is cleared to a color whose red, green and blue are bits 0, 1 and 2 of i, so every attachment differs from every other.
            attachments[i] = new RenderPassColorAttachment(targets[i], LoadOp.Clear, StoreOp.Store, new Color(i & 1, (i >> 1) & 1, (i >> 2) & 1, 1));
        }

        var encoder = device.CreateCommandEncoder();
        encoder.BeginRenderPass(new RenderPassDescriptor(attachments)).End();
        encoder.Finish();
        device.Queue.Submit(encoder);

        for (var i = 0; i < count; i++)
        {
            byte[] expected = [(byte)((i & 1) * 255), (byte)(((i >> 1) & 1) * 255), (byte)(((i >> 2) & 1) * 255), 255];
            Gpu.EveryTexel(Gpu.Await(device, device.Queue.ReadTexture(targets[i], 0)).Span, expected, "color attachment " + i);
        }

        RhiConformance.Clean(device);
    }

    [Case(RhiCapabilities.Results)]
    public static void A_draw_can_bind_the_Baseline_number_of_vertex_buffers_and_color_attachments()
    {
        var device = RhiConformance.NewDevice();
        Gpu.RequireSpirV(device);
        var count = (int)Limits.Baseline.MaxVertexBuffers;
        var formats = new TextureFormat[count];
        var attachments = new RenderPassColorAttachment[count];
        var targets = new TextureHandle[count];
        for (var i = 0; i < count; i++)
        {
            formats[i] = TextureFormat.Rgba8Unorm;
            targets[i] = Gpu.Texture(device, TextureUsage.RenderAttachment | TextureUsage.CopySrc, TextureFormat.Rgba8Unorm, 4);
            attachments[i] = new RenderPassColorAttachment(targets[i], LoadOp.Clear, StoreOp.Store, new Color(0, 0, 1, 1));
        }

        var vertexBuffers = new List<VertexBufferLayout>();
        for (uint slot = 0; slot < count; slot++)
        {
            vertexBuffers.Add(new VertexBufferLayout(16, [new VertexAttribute(VertexFormat.Float32x4, 0, slot)]));
        }

        var shader = Gpu.Shader(device);
        var pipeline = device.CreateRenderPipeline(new RenderPipelineDescriptor(Gpu.PipelineLayout(device), new ProgrammableStage(shader, "vs"))
        {
            Fragment = new ProgrammableStage(shader, "fs"),
            ColorFormats = formats,
            VertexBuffers = vertexBuffers,
        });
        var vertices = Gpu.Buffer(device, 64, BufferUsage.CopyDst | BufferUsage.Vertex);

        var encoder = device.CreateCommandEncoder();
        var pass = encoder.BeginRenderPass(new RenderPassDescriptor(attachments));
        pass.SetPipeline(pipeline);
        for (uint slot = 0; slot < count; slot++)
        {
            pass.SetVertexBuffer(slot, vertices, 0, 64);
        }

        pass.Draw(3, 1, 0, 0);
        pass.End();
        encoder.Finish();
        device.Queue.Submit(encoder);

        // The shader writes attachment 0 only; what the other seven hold after the draw is undefined, so only attachment 0 is checked.
        Gpu.EveryTexel(Gpu.Await(device, device.Queue.ReadTexture(targets[0], 0)).Span, Gpu.Magenta, "color attachment 0");
        RhiConformance.Clean(device);
    }

    [Case(RhiCapabilities.Results)]
    public static void A_dispatch_can_use_the_Baseline_maximum_workgroup_count_in_each_dimension()
    {
        var device = RhiConformance.NewDevice();
        Gpu.RequireSpirV(device);
        var max = Limits.Baseline.MaxComputeWorkgroupsPerDimension;

        // X: 65535 workgroups of 8 invocations each index a 2 MiB buffer (zero-initialised by a write), and element i must end up as i.
        var elements = (int)(max * 8);
        var data = Gpu.Buffer(device, (ulong)elements * 4, BufferUsage.Storage | BufferUsage.CopyDst | BufferUsage.CopySrc);
        var layout = Gpu.Layout(device, new BindGroupLayoutEntry(0, ShaderStage.Compute, BindingKind.StorageBuffer));
        var work = device.CreateComputePipeline(new ComputePipelineDescriptor(Gpu.PipelineLayout(device, layout), new ProgrammableStage(Gpu.DoubleAndAddIndexShader(device), "main")));
        var group = device.CreateBindGroup(new BindGroupDescriptor(layout, [BindGroupEntry.ForBuffer(0, data, 0, (ulong)elements * 4)]));
        device.Queue.WriteBuffer(data, 0, new byte[elements * 4]);

        // Y and Z: the do-nothing entry point of the Basic module, dispatched at the limit in each of the other two dimensions.
        var idle = Gpu.ComputePipeline(device, Gpu.PipelineLayout(device));

        var encoder = device.CreateCommandEncoder();
        var pass = encoder.BeginComputePass();
        pass.SetPipeline(work);
        pass.SetBindGroup(0, group, []);
        pass.Dispatch(max, 1, 1);
        pass.SetPipeline(idle);
        pass.Dispatch(1, max, 1);
        pass.Dispatch(1, 1, max);
        pass.End();
        encoder.Finish();
        device.Queue.Submit(encoder);

        var result = Gpu.Await(device, device.Queue.ReadBuffer(data, 0, (ulong)elements * 4)).Span;
        for (var i = 0; i < elements; i++)
        {
            if (BinaryPrimitives.ReadUInt32LittleEndian(result.Slice(i * 4, 4)) != (uint)i)
            {
                Assert.Fail($"element {i} is {BinaryPrimitives.ReadUInt32LittleEndian(result.Slice(i * 4, 4))} but every invocation of the {max}-workgroup dispatch should have written its own index");
            }
        }

        RhiConformance.Clean(device);
    }
}
