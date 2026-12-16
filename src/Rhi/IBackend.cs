using System;

namespace DotNetGE.Rhi;

/// <summary>
/// The Backend SPI (ADR 0008): the internal, non-generic interface a <see cref="Device"/> drives. It is documented but explicitly
/// unstable (ADR 0030), so console and community Backends can live outside this repo and pin an exact Engine Version.
/// </summary>
/// <remarks>
/// <para>
/// The Device validates and allocates: handles are issued managed-side (ADR 0021), so a Backend is only told "create this object
/// under this handle" and never has to answer. By the time a call reaches a Backend its arguments have passed the validation layer
/// (when it is on), but a Backend must still be memory-safe against a handle it does not know.
/// </para>
/// <para>
/// Queue-level calls (creation, destruction, writes) must take effect in call order before the Frame's submitted encoders run,
/// whatever order they were recorded in (ADR 0008 as amended by ADR 0021). Pipelines may be created asynchronously;
/// <see cref="IsPipelineReady(RenderPipelineHandle)"/> reports readiness.
/// </para>
/// </remarks>
[UnstableApi]
public interface IBackend
{
    /// <summary>A short name for diagnostics, such as <c>Null</c> or <c>Vulkan</c>.</summary>
    string Name { get; }

    /// <summary>What this Backend can do.</summary>
    BackendCapabilities Capabilities { get; }

    /// <summary>How many Frames have finished on the GPU. Frame <c>n</c> has finished when this is above <c>n</c>. Real destruction waits for it.</summary>
    ulong CompletedFrameCount { get; }

    /// <summary>Creates a buffer under <paramref name="handle"/>.</summary>
    void CreateBuffer(BufferHandle handle, BufferDescriptor descriptor);

    /// <summary>Destroys a buffer. Called only once no in-flight Frame can use it.</summary>
    void DestroyBuffer(BufferHandle handle);

    /// <summary>Creates a texture.</summary>
    void CreateTexture(TextureHandle handle, TextureDescriptor descriptor);

    /// <summary>Destroys a texture.</summary>
    void DestroyTexture(TextureHandle handle);

    /// <summary>Creates a sampler.</summary>
    void CreateSampler(SamplerHandle handle, SamplerDescriptor descriptor);

    /// <summary>Destroys a sampler.</summary>
    void DestroySampler(SamplerHandle handle);

    /// <summary>Creates a shader module from a precompiled blob.</summary>
    void CreateShaderModule(ShaderModuleHandle handle, ShaderModuleDescriptor descriptor);

    /// <summary>Destroys a shader module.</summary>
    void DestroyShaderModule(ShaderModuleHandle handle);

    /// <summary>Creates a bind group layout.</summary>
    void CreateBindGroupLayout(BindGroupLayoutHandle handle, BindGroupLayoutDescriptor descriptor);

    /// <summary>Destroys a bind group layout.</summary>
    void DestroyBindGroupLayout(BindGroupLayoutHandle handle);

    /// <summary>Creates a pipeline layout.</summary>
    void CreatePipelineLayout(PipelineLayoutHandle handle, PipelineLayoutDescriptor descriptor);

    /// <summary>Destroys a pipeline layout.</summary>
    void DestroyPipelineLayout(PipelineLayoutHandle handle);

    /// <summary>Creates a bind group.</summary>
    void CreateBindGroup(BindGroupHandle handle, BindGroupDescriptor descriptor);

    /// <summary>Destroys a bind group.</summary>
    void DestroyBindGroup(BindGroupHandle handle);

    /// <summary>Creates a render pipeline. Returns at once; readiness is reported by <see cref="IsPipelineReady(RenderPipelineHandle)"/>.</summary>
    void CreateRenderPipeline(RenderPipelineHandle handle, RenderPipelineDescriptor descriptor);

    /// <summary>Destroys a render pipeline.</summary>
    void DestroyRenderPipeline(RenderPipelineHandle handle);

    /// <summary>Creates a compute pipeline. Returns at once; readiness is reported by <see cref="IsPipelineReady(ComputePipelineHandle)"/>.</summary>
    void CreateComputePipeline(ComputePipelineHandle handle, ComputePipelineDescriptor descriptor);

    /// <summary>Destroys a compute pipeline.</summary>
    void DestroyComputePipeline(ComputePipelineHandle handle);

    /// <summary>True once the pipeline can be used. Vulkan, D3D12 and null are ready at creation; the browser Backend is ready when its completion record arrives.</summary>
    bool IsPipelineReady(RenderPipelineHandle handle);

    /// <summary>True once the pipeline can be used.</summary>
    bool IsPipelineReady(ComputePipelineHandle handle);

    /// <summary>Copies <paramref name="data"/> into a buffer. The Backend stages it internally.</summary>
    void WriteBuffer(BufferHandle buffer, ulong offset, ReadOnlySpan<byte> data);

    /// <summary>Copies <paramref name="data"/> into a region of a texture.</summary>
    void WriteTexture(TextureHandle texture, TextureWriteRegion region, ReadOnlySpan<byte> data);

    /// <summary>
    /// Reads <paramref name="size"/> bytes of a buffer after everything written and submitted in the current Frame has run, and completes
    /// <paramref name="readback"/> with them once the GPU has finished that Frame, which the Backend learns no later than a later <see cref="EndFrame"/>.
    /// The Device has validated the range and that the buffer has <see cref="BufferUsage.CopySrc"/>.
    /// </summary>
    void ReadBuffer(BufferHandle buffer, ulong offset, ulong size, Readback readback);

    /// <summary>
    /// Reads one whole mip level of a texture as tightly packed rows, with the timing of <see cref="ReadBuffer"/>. The Device has validated the
    /// mip level and that the texture has <see cref="TextureUsage.CopySrc"/>.
    /// </summary>
    void ReadTexture(TextureHandle texture, uint mipLevel, Readback readback);

    /// <summary>
    /// Blocks until every Frame ended so far has finished on the GPU and every readback of those Frames is complete. A Backend that cannot block (the browser)
    /// returns at once and leaves <see cref="CompletedFrameCount"/> to catch up as completion records arrive.
    /// </summary>
    void WaitIdle();

    /// <summary>Starts recording a Command Encoder. Encoders are recorded in parallel, so recording must not touch shared state.</summary>
    IBackendEncoder CreateEncoder(string? label);

    /// <summary>Submits finished encoders, in the order given (the serial System order).</summary>
    void Submit(ReadOnlySpan<IBackendEncoder> encoders);

    /// <summary>Ends Frame <paramref name="frameIndex"/>: everything queued and submitted since the previous call belongs to it.</summary>
    void EndFrame(ulong frameIndex);
}

/// <summary>A Backend's recorder for one Command Encoder. Calls arrive already validated and in recording order.</summary>
[UnstableApi]
public interface IBackendEncoder
{
    /// <summary>Begins a render pass.</summary>
    void BeginRenderPass(RenderPassDescriptor descriptor);

    /// <summary>Ends the open render pass.</summary>
    void EndRenderPass();

    /// <summary>Begins a compute pass.</summary>
    void BeginComputePass(string? label);

    /// <summary>Ends the open compute pass.</summary>
    void EndComputePass();

    /// <summary>Sets the render pipeline of the open render pass.</summary>
    void SetPipeline(RenderPipelineHandle pipeline);

    /// <summary>Sets the compute pipeline of the open compute pass.</summary>
    void SetPipeline(ComputePipelineHandle pipeline);

    /// <summary>Binds a bind group with its dynamic offsets in the open pass.</summary>
    void SetBindGroup(uint index, BindGroupHandle group, ReadOnlySpan<uint> dynamicOffsets);

    /// <summary>Binds a vertex buffer range. A <paramref name="size"/> of 0 means the rest of the buffer.</summary>
    void SetVertexBuffer(uint slot, BufferHandle buffer, ulong offset, ulong size);

    /// <summary>Binds an index buffer range. A <paramref name="size"/> of 0 means the rest of the buffer.</summary>
    void SetIndexBuffer(BufferHandle buffer, IndexFormat format, ulong offset, ulong size);

    /// <summary>Draws.</summary>
    void Draw(uint vertexCount, uint instanceCount, uint firstVertex, uint firstInstance);

    /// <summary>Draws indexed.</summary>
    void DrawIndexed(uint indexCount, uint instanceCount, uint firstIndex, int baseVertex, uint firstInstance);

    /// <summary>Dispatches compute workgroups.</summary>
    void Dispatch(uint x, uint y, uint z);

    /// <summary>Copies between buffers.</summary>
    void CopyBufferToBuffer(BufferHandle source, ulong sourceOffset, BufferHandle destination, ulong destinationOffset, ulong size);

    /// <summary>Finishes recording. The encoder is then ready to submit, once.</summary>
    void Finish();
}
