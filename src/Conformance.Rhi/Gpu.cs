using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using DotNetGE.Rhi;

namespace DotNetGE.Conformance.Rhi;

/// <summary>Small builders the Cases share, so each Case reads as the behaviour it checks.</summary>
internal static class Gpu
{
    public static readonly byte[] Blob = [1, 2, 3, 4, 5, 6, 7, 8];

    // Not a real shader: a Backend that consumes WGSL here (the null Backend) never compiles it, and the API-semantics Cases only need a handle.
    private static readonly byte[] s_wgslStandIn = [0x40, 0x76, 0x65, 0x72, 0x74, 0x65, 0x78];

    public static BufferHandle Buffer(Device device, ulong size = 256, BufferUsage usage = BufferUsage.CopyDst | BufferUsage.Vertex, string? label = null) =>
        device.CreateBuffer(new BufferDescriptor(size, usage, label));

    public static TextureHandle Texture(Device device, TextureUsage usage = TextureUsage.RenderAttachment | TextureUsage.TextureBinding, TextureFormat format = TextureFormat.Rgba8Unorm, uint size = 16) =>
        device.CreateTexture(new TextureDescriptor(size, size, format, usage));

    /// <summary>
    /// A shader module with the entry points <c>vs</c> (vertex), <c>fs</c> (fragment) and <c>main</c> (compute), in the format the Device's Backend consumes. A SPIR-V
    /// Backend gets the real module assembled from <c>Shaders/Basic.spvasm</c>: <c>vs</c> draws one triangle over the whole viewport and <c>fs</c> writes
    /// <see cref="Magenta"/>. A WGSL Backend gets a stand-in blob, which is all a Backend that does not execute work needs.
    /// </summary>
    public static ShaderModuleHandle Shader(Device device) =>
        device.CreateShaderModule(new ShaderModuleDescriptor(device.ShaderFormat, device.ShaderFormat == ShaderFormat.SpirV ? SpirvModules.Basic.ToArray() : s_wgslStandIn));

    /// <summary>The compute module <c>Shaders/Compute.spvasm</c>: <c>main</c> computes <c>data[i] = data[i] * 2 + i</c> over a read-write storage buffer at group 0, binding 0, 8 invocations per workgroup.</summary>
    public static ShaderModuleHandle DoubleAndAddIndexShader(Device device) =>
        device.CreateShaderModule(new ShaderModuleDescriptor(ShaderFormat.SpirV, SpirvModules.Compute.ToArray()));

    /// <summary>The color <c>Shader</c>'s <c>fs</c> writes, as Rgba8Unorm bytes.</summary>
    public static readonly byte[] Magenta = [255, 0, 255, 255];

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

    /// <summary>
    /// Ends <paramref name="frames"/> Frames and waits for the GPU to finish them: a Backend that executes work asynchronously reports a Frame complete some time after it ends,
    /// and a destroyed resource is really destroyed only once its Frames have completed.
    /// </summary>
    public static void EndFrames(Device device, int frames)
    {
        for (var i = 0; i < frames; i++)
        {
            device.EndFrame();
        }

        device.WaitIdle();
    }

    /// <summary>
    /// Ends Frames until <paramref name="readback"/> completes, as a Game does while it keeps ticking: the bytes arrive some Frames after the request and never at the call.
    /// Gives up (and fails the Case) after a bounded number of Frames, so a Backend that never answers cannot hang the run.
    /// </summary>
    public static ReadOnlyMemory<byte> Await(Device device, Readback readback)
    {
        for (var frame = 0; frame < 600 && !readback.IsComplete; frame++)
        {
            if (readback.IsFailed)
            {
                DotNetGE.Testing.Cases.Assert.Fail("The readback failed: " + string.Join(" | ", device.TakeDiagnostics()));
            }

            device.EndFrame();
            if (!readback.IsComplete)
            {
                System.Threading.Thread.Sleep(1);
            }
        }

        DotNetGE.Testing.Cases.Assert.True(readback.IsComplete, "the readback did not complete within 600 Frames");
        return readback.Data;
    }

    /// <summary>
    /// Skips the Case on a Backend that does not consume SPIR-V: the suite carries SPIR-V shaders only, so a Backend that consumes another format (WebGPU's WGSL)
    /// runs the shader-free result Cases and supplies its own shader Cases.
    /// </summary>
    public static void RequireSpirV(Device device)
    {
        if (device.ShaderFormat != ShaderFormat.SpirV)
        {
            DotNetGE.Testing.Cases.Assert.Skip($"the suite's result shaders are SPIR-V and this Backend consumes {device.ShaderFormat}");
        }
    }

    /// <summary>Asserts that <paramref name="actual"/> is <paramref name="texel"/> repeated, so every texel of a cleared texture is checked and a wrong one is named.</summary>
    public static void EveryTexel(ReadOnlySpan<byte> actual, ReadOnlySpan<byte> texel, string what)
    {
        DotNetGE.Testing.Cases.Assert.True(actual.Length > 0 && actual.Length % texel.Length == 0, $"{what}: {actual.Length} bytes is not a whole number of {texel.Length}-byte texels");
        for (var i = 0; i < actual.Length; i += texel.Length)
        {
            if (!actual.Slice(i, texel.Length).SequenceEqual(texel))
            {
                DotNetGE.Testing.Cases.Assert.Fail($"{what}: texel {i / texel.Length} is [{Hex(actual.Slice(i, texel.Length))}] but every texel should be [{Hex(texel)}]");
            }
        }
    }

    /// <summary>Asserts two byte sequences are equal, naming the first difference.</summary>
    public static void SameBytes(ReadOnlySpan<byte> expected, ReadOnlySpan<byte> actual, string what)
    {
        DotNetGE.Testing.Cases.Assert.Equal(expected.Length, actual.Length, what + ": length");
        for (var i = 0; i < expected.Length; i++)
        {
            if (expected[i] != actual[i])
            {
                DotNetGE.Testing.Cases.Assert.Fail($"{what}: byte {i} is {actual[i]} but should be {expected[i]}");
            }
        }
    }

    /// <summary>Renders <paramref name="bytes"/> as hex for a failure message.</summary>
    public static string Hex(ReadOnlySpan<byte> bytes) => Convert.ToHexString(bytes);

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
