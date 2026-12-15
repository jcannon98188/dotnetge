using System;
using System.Collections.Generic;
using DotNetGE.Rhi;

namespace DotNetGE.Conformance.Rhi;

/// <summary>Small builders the Cases share, so each Case reads as the behaviour it checks.</summary>
internal static class Gpu
{
    public static readonly byte[] Blob = [1, 2, 3, 4, 5, 6, 7, 8];

    public static BufferHandle Buffer(Device device, ulong size = 256, BufferUsage usage = BufferUsage.CopyDst | BufferUsage.Vertex, string? label = null) =>
        device.CreateBuffer(new BufferDescriptor(size, usage, label));

    public static TextureHandle Texture(Device device, TextureUsage usage = TextureUsage.RenderAttachment | TextureUsage.TextureBinding, TextureFormat format = TextureFormat.Rgba8Unorm, uint size = 16) =>
        device.CreateTexture(new TextureDescriptor(size, size, format, usage));

    public static ShaderModuleHandle Shader(Device device) =>
        device.CreateShaderModule(new ShaderModuleDescriptor(ShaderFormat.Wgsl, new byte[] { 0x40, 0x76, 0x65, 0x72, 0x74, 0x65, 0x78 }));

    public static BindGroupLayoutHandle Layout(Device device, params BindGroupLayoutEntry[] entries) =>
        device.CreateBindGroupLayout(new BindGroupLayoutDescriptor(entries));

    public static BindGroupLayoutEntry Uniform(uint binding, bool dynamic = false) =>
        new(binding, ShaderStage.Vertex | ShaderStage.Fragment, BindingKind.UniformBuffer, dynamic);

    public static PipelineLayoutHandle PipelineLayout(Device device, params BindGroupLayoutHandle[] layouts) =>
        device.CreatePipelineLayout(new PipelineLayoutDescriptor(layouts));

    /// <summary>A render pipeline that draws to one Rgba8Unorm attachment and reads one vertex buffer slot.</summary>
    public static RenderPipelineHandle RenderPipeline(Device device, PipelineLayoutHandle layout, int vertexBuffers = 1) =>
        device.CreateRenderPipeline(new RenderPipelineDescriptor(layout, new ProgrammableStage(Shader(device), "vs"))
        {
            Fragment = new ProgrammableStage(Shader(device), "fs"),
            ColorFormats = [TextureFormat.Rgba8Unorm],
            VertexBuffers = MakeVertexBuffers(vertexBuffers),
        });

    public static ComputePipelineHandle ComputePipeline(Device device, PipelineLayoutHandle layout) =>
        device.CreateComputePipeline(new ComputePipelineDescriptor(layout, new ProgrammableStage(Shader(device), "main")));

    public static RenderPassDescriptor PassTo(TextureHandle target) =>
        new([new RenderPassColorAttachment(target, LoadOp.Clear, StoreOp.Store, new Color(0, 0, 0, 1))]);

    /// <summary>Ends <paramref name="frames"/> Frames.</summary>
    public static void EndFrames(Device device, int frames)
    {
        for (var i = 0; i < frames; i++)
        {
            device.EndFrame();
        }
    }

    private static IReadOnlyList<VertexBufferLayout> MakeVertexBuffers(int count)
    {
        var buffers = new List<VertexBufferLayout>();
        for (var slot = 0; slot < count; slot++)
        {
            buffers.Add(new VertexBufferLayout(16, [new VertexAttribute(VertexFormat.Float32x4, 0, (uint)slot)]));
        }

        return buffers;
    }
}
