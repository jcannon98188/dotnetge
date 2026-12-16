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

    /// <summary>
    /// The one WGSL module every Case builds pipelines from. <c>vs</c> draws a triangle from the vertex index alone (so it works with any vertex buffer layout), <c>fs</c> paints it red,
    /// <c>main</c> does nothing, and <c>double</c> doubles each u32 of the storage buffer at group 0, binding 0.
    /// </summary>
    public const string Wgsl = """
        var<private> corners : array<vec2<f32>, 3> = array<vec2<f32>, 3>(vec2<f32>(-0.5, -0.5), vec2<f32>(0.5, -0.5), vec2<f32>(0.0, 0.5));

        @vertex fn vs(@builtin(vertex_index) index : u32) -> @builtin(position) vec4<f32> {
          return vec4<f32>(corners[index % 3u], 0.0, 1.0);
        }

        @fragment fn fs() -> @location(0) vec4<f32> {
          return vec4<f32>(1.0, 0.0, 0.0, 1.0);
        }

        @group(0) @binding(0) var<storage, read_write> values : array<u32>;

        @compute @workgroup_size(1) fn main() {
        }

        @compute @workgroup_size(64) fn double(@builtin(global_invocation_id) id : vec3<u32>) {
          values[id.x] = values[id.x] * 2u;
        }
        """;

    public static ShaderModuleHandle Shader(Device device) =>
        device.CreateShaderModule(new ShaderModuleDescriptor(ShaderFormat.Wgsl, System.Text.Encoding.UTF8.GetBytes(Wgsl)));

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
