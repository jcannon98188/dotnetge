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

    // The WGSL twin of Shaders/Basic.spvasm, for a Backend that consumes WGSL (the browser's WebGPU; the null Backend takes it as an opaque blob).
    private const string BasicWgsl = """
        @vertex fn vs(@builtin(vertex_index) index : u32) -> @builtin(position) vec4<f32> {
          let x = f32((index << 1u) & 2u) * 2.0 - 1.0;
          let y = f32(index & 2u) * 2.0 - 1.0;
          return vec4<f32>(x, y, 0.0, 1.0);
        }

        // WebGPU wants every color target to have a fragment output of its own (or a zero write mask), so the twin writes all eight Baseline attachments; a
        // pipeline with fewer targets ignores the extra outputs. SPIR-V's Basic.spvasm writes attachment 0 only, which Vulkan allows.
        struct Outputs {
          @location(0) c0 : vec4<f32>, @location(1) c1 : vec4<f32>, @location(2) c2 : vec4<f32>, @location(3) c3 : vec4<f32>,
          @location(4) c4 : vec4<f32>, @location(5) c5 : vec4<f32>, @location(6) c6 : vec4<f32>, @location(7) c7 : vec4<f32>,
        }

        @fragment fn fs() -> Outputs {
          let magenta = vec4<f32>(1.0, 0.0, 1.0, 1.0);
          return Outputs(magenta, magenta, magenta, magenta, magenta, magenta, magenta, magenta);
        }

        @compute @workgroup_size(1) fn main() {
        }
        """;

    // The WGSL twin of Shaders/Compute.spvasm.
    private const string ComputeWgsl = """
        @group(0) @binding(0) var<storage, read_write> data : array<u32>;

        @compute @workgroup_size(8) fn main(@builtin(global_invocation_id) id : vec3<u32>) {
          data[id.x] = data[id.x] * 2u + id.x;
        }
        """;

    // The WGSL twin of Shaders/State.spvasm: vs passes the vertex buffer's vec4 at location 0 through as the position, fs writes magenta.
    private const string StateWgsl = """
        @vertex fn vs(@location(0) position : vec4<f32>) -> @builtin(position) vec4<f32> {
          return position;
        }

        @fragment fn fs() -> @location(0) vec4<f32> {
          return vec4<f32>(1.0, 0.0, 1.0, 1.0);
        }
        """;

    // The WGSL twin of Shaders/Instance.spvasm: vs places the vertex buffer's vec2 corner in the cell of a 4 by 4 grid that instance_index names, fs writes magenta.
    private const string InstanceWgsl = """
        @vertex fn vs(@location(0) corner : vec2<f32>, @builtin(instance_index) instance : u32) -> @builtin(position) vec4<f32> {
          let cell = vec2<f32>(f32(instance & 3u), f32((instance >> 2u) & 3u));
          let at = (cell + corner) * 0.5 - vec2<f32>(1.0, 1.0);
          return vec4<f32>(at.x, at.y, 0.0, 1.0);
        }

        @fragment fn fs() -> @location(0) vec4<f32> {
          return vec4<f32>(1.0, 0.0, 1.0, 1.0);
        }
        """;

    public static BufferHandle Buffer(Device device, ulong size = 256, BufferUsage usage = BufferUsage.CopyDst | BufferUsage.Vertex, string? label = null) =>
        device.CreateBuffer(new BufferDescriptor(size, usage, label));

    public static TextureHandle Texture(Device device, TextureUsage usage = TextureUsage.RenderAttachment | TextureUsage.TextureBinding, TextureFormat format = TextureFormat.Rgba8Unorm, uint size = 16) =>
        device.CreateTexture(new TextureDescriptor(size, size, format, usage));

    /// <summary>
    /// A shader module with the entry points <c>vs</c> (vertex), <c>fs</c> (fragment) and <c>main</c> (compute), in the format the Device's Backend consumes. A SPIR-V
    /// Backend gets the real module assembled from <c>Shaders/Basic.spvasm</c>: <c>vs</c> draws one triangle over the whole viewport and <c>fs</c> writes
    /// <see cref="Magenta"/>. A WGSL Backend gets the same module in WGSL.
    /// </summary>
    public static ShaderModuleHandle Shader(Device device) =>
        device.CreateShaderModule(new ShaderModuleDescriptor(device.ShaderFormat, Code(device.ShaderFormat, SpirvModules.Basic, DxilModules.Basic, BasicWgsl)));

    /// <summary>
    /// The render state shader module <c>Shaders/State.spvasm</c>: <c>vs</c> passes the vec4 at vertex location 0 through as the clip-space position, so a Case chooses every vertex's depth,
    /// and <c>fs</c> writes <see cref="Magenta"/> to attachment 0.
    /// </summary>
    public static ShaderModuleHandle StateShader(Device device) =>
        device.CreateShaderModule(new ShaderModuleDescriptor(device.ShaderFormat, Code(device.ShaderFormat, SpirvModules.State, DxilModules.State, StateWgsl)));

    /// <summary>A pipeline over <see cref="StateShader"/> that draws to one Rgba8Unorm attachment and, with <paramref name="depth"/>, a Depth32Float one, reading one Float32x4 vertex buffer.</summary>
    public static RenderPipelineHandle StatePipeline(
        Device device,
        CullMode cull = CullMode.None,
        FrontFace frontFace = FrontFace.CounterClockwise,
        DepthBias bias = default,
        bool depthWrite = true,
        bool depth = true)
    {
        var shader = StateShader(device);
        return device.CreateRenderPipeline(new RenderPipelineDescriptor(PipelineLayout(device), new ProgrammableStage(shader, "vs"))
        {
            Fragment = new ProgrammableStage(shader, "fs"),
            ColorFormats = [TextureFormat.Rgba8Unorm],
            DepthFormat = depth ? TextureFormat.Depth32Float : TextureFormat.Undefined,
            VertexBuffers = MakeVertexBuffers(1),
            CullMode = cull,
            FrontFace = frontFace,
            DepthBias = bias,
            DepthWriteEnabled = depthWrite,
        });
    }

    /// <summary>Draws one triangle of the given clip-space vertices (x, y, z, w each) with <paramref name="pipeline"/> into a 16x16 Rgba8Unorm target and a Depth32Float one cleared to <paramref name="clearDepth"/>, and returns both.</summary>
    public static (TextureHandle Color, TextureHandle Depth) DrawTriangle(Device device, RenderPipelineHandle pipeline, ReadOnlySpan<float> vertices, float clearDepth = 1f)
    {
        var color = Texture(device, TextureUsage.RenderAttachment | TextureUsage.CopySrc, TextureFormat.Rgba8Unorm, 16);
        var depth = Texture(device, TextureUsage.RenderAttachment | TextureUsage.CopySrc, TextureFormat.Depth32Float, 16);
        var buffer = Buffer(device, (ulong)(vertices.Length * sizeof(float)), BufferUsage.CopyDst | BufferUsage.Vertex);
        device.Queue.WriteBuffer(buffer, 0, System.Runtime.InteropServices.MemoryMarshal.AsBytes(vertices));
        var encoder = device.CreateCommandEncoder();
        var pass = encoder.BeginRenderPass(new RenderPassDescriptor(
            [new RenderPassColorAttachment(color, LoadOp.Clear, StoreOp.Store, new Color(0, 0, 0, 1))],
            new RenderPassDepthAttachment(depth, LoadOp.Clear, StoreOp.Store, clearDepth)));
        pass.SetPipeline(pipeline);
        pass.SetVertexBuffer(0, buffer);
        pass.Draw((uint)(vertices.Length / 4), 1, 0, 0);
        pass.End();
        encoder.Finish();
        device.Queue.Submit(encoder);
        return (color, depth);
    }

    /// <summary>
    /// The instancing shader module <c>Shaders/Instance.spvasm</c>: <c>vs</c> places the vec2 at vertex location 0 (a corner, 0 to 1) in the cell of a 4 by 4 grid that the instance index names, and
    /// <c>fs</c> writes <see cref="Magenta"/> to attachment 0.
    /// </summary>
    public static ShaderModuleHandle InstanceShader(Device device) =>
        device.CreateShaderModule(new ShaderModuleDescriptor(device.ShaderFormat, Code(device.ShaderFormat, SpirvModules.Instance, DxilModules.Instance, InstanceWgsl)));

    /// <summary>
    /// Draws the quad of <see cref="InstanceShader"/> (four corners and six indices, indexed) once per entry of <paramref name="draws"/>, each with its instance count and first instance, into one
    /// 16 by 16 Rgba8Unorm target cleared to black, and returns the target. Cell (column, row) of the 4 by 4 grid covers the 4 by 4 texels that start at x = 4 * column and y = 4 * (3 - row).
    /// </summary>
    public static TextureHandle DrawInstances(Device device, params (uint InstanceCount, uint FirstInstance)[] draws)
    {
        var shader = InstanceShader(device);
        var pipeline = device.CreateRenderPipeline(new RenderPipelineDescriptor(PipelineLayout(device), new ProgrammableStage(shader, "vs"))
        {
            Fragment = new ProgrammableStage(shader, "fs"),
            ColorFormats = [TextureFormat.Rgba8Unorm],
            VertexBuffers = [new VertexBufferLayout(8, [new VertexAttribute(VertexFormat.Float32x2, 0, 0)])],
        });
        var color = Texture(device, TextureUsage.RenderAttachment | TextureUsage.CopySrc, TextureFormat.Rgba8Unorm, 16);
        var vertices = Buffer(device, 32, BufferUsage.CopyDst | BufferUsage.Vertex);
        device.Queue.WriteBuffer(vertices, 0, System.Runtime.InteropServices.MemoryMarshal.AsBytes<float>([0, 0, 1, 0, 1, 1, 0, 1]));
        var indices = Buffer(device, 12, BufferUsage.CopyDst | BufferUsage.Index);
        device.Queue.WriteBuffer(indices, 0, System.Runtime.InteropServices.MemoryMarshal.AsBytes<ushort>([0, 1, 2, 0, 2, 3]));
        var encoder = device.CreateCommandEncoder();
        var pass = encoder.BeginRenderPass(PassTo(color));
        pass.SetPipeline(pipeline);
        pass.SetVertexBuffer(0, vertices);
        pass.SetIndexBuffer(indices, IndexFormat.Uint16);
        foreach (var (instanceCount, firstInstance) in draws)
        {
            pass.DrawIndexed(6, instanceCount, 0, 0, firstInstance);
        }

        pass.End();
        encoder.Finish();
        device.Queue.Submit(encoder);
        return color;
    }

    /// <summary>The module in the format a Backend consumes: SPIR-V and DXIL are precompiled, anything else gets the WGSL.</summary>
    private static byte[] Code(ShaderFormat format, ReadOnlySpan<byte> spirv, ReadOnlySpan<byte> dxil, string wgsl) => format switch
    {
        ShaderFormat.SpirV => spirv.ToArray(),
        ShaderFormat.Dxil => dxil.ToArray(),
        _ => System.Text.Encoding.UTF8.GetBytes(wgsl),
    };

    /// <summary>The compute module <c>Shaders/Compute.spvasm</c>: <c>main</c> computes <c>data[i] = data[i] * 2 + i</c> over a read-write storage buffer at group 0, binding 0, 8 invocations per workgroup.</summary>
    public static ShaderModuleHandle DoubleAndAddIndexShader(Device device) =>
        device.CreateShaderModule(new ShaderModuleDescriptor(device.ShaderFormat, Code(device.ShaderFormat, SpirvModules.Compute, DxilModules.Compute, ComputeWgsl)));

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
