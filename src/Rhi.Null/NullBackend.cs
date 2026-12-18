using System;
using System.Collections.Generic;
using DotNetGE.Rhi.CommandStream;

namespace DotNetGE.Rhi.Null;

/// <summary>Options for the <see cref="NullBackend"/>.</summary>
public sealed record NullBackendOptions
{
    /// <summary>
    /// How many Frames a pipeline stays not ready after creation, to exercise asynchronous pipeline creation (ADR 0008). Zero, the default,
    /// matches Vulkan and D3D12: ready at creation.
    /// </summary>
    public int PipelineReadyDelayFrames { get; init; }

    /// <summary>The Features the Backend pretends to advertise, so Requirement checks and per-Feature Cases can be tested against it.</summary>
    public IReadOnlyList<string> Features { get; init; } = [];

    /// <summary>The limits the Backend pretends to have. Defaults to the Baseline.</summary>
    public Limits Limits { get; init; } = Limits.Baseline;

    /// <summary>
    /// The fake adapter profile the start-up check sees (ADR 0022): which adapters the pretend machine lists. Null, the default, lists one integrated
    /// adapter named <c>Null</c> that has every Feature the null Backend publishes and <see cref="Limits"/>.
    /// </summary>
    public IReadOnlyList<AdapterInfo>? Adapters { get; init; }

    /// <summary>The shader format the Backend pretends to consume. The default is WGSL, as the browser Backend does; set <see cref="ShaderFormat.SpirV"/> to run a Vulkan-shaped Renderer against it.</summary>
    public ShaderFormat ShaderFormat { get; init; } = ShaderFormat.Wgsl;

    /// <summary>False pretends the machine has no graphics API at all (the <c>no-gpu-api</c> Reason Code). The default is true.</summary>
    public bool GraphicsApiAvailable { get; init; } = true;
}

/// <summary>
/// The first-class null Backend (ADR 0008): it accepts every call, draws nothing and records the Command Stream (ADR 0021) of each
/// Frame, the same packed form the browser Backend replays, so Renderer logic and the RHI's API semantics are tested without a GPU.
/// Work "completes" the moment its Frame ends.
/// </summary>
public sealed class NullBackend : IBackend, IAdapterSource
{
    private readonly NullBackendOptions _options;
    private readonly CommandStreamWriter _queue = new();
    private readonly CommandStreamWriter _reads = new();
    private readonly List<Readback> _pendingReads = [];
    private readonly List<NullEncoder> _submitted = [];
    private readonly List<RecordedFrame> _frames = [];
    private readonly Dictionary<ulong, int> _pipelineCreatedAt = [];
    private int _endedFrames;

    /// <summary>Creates a null Backend.</summary>
    public NullBackend(NullBackendOptions? options = null)
    {
        _options = options ?? new NullBackendOptions();
        Capabilities = new BackendCapabilities(_options.Limits, _options.Features, ExecutesGpuWork: false) { ShaderFormat = _options.ShaderFormat };
    }

    /// <inheritdoc />
    public string Name => "Null";

    /// <inheritdoc />
    public BackendCapabilities Capabilities { get; }

    /// <inheritdoc />
    public bool GraphicsApiAvailable => _options.GraphicsApiAvailable;

    /// <inheritdoc />
    public IReadOnlyList<AdapterInfo> EnumerateAdapters() => _options.Adapters ?? [new AdapterInfo("Null", AdapterKind.Integrated, new FeatureSet(FeatureNames.V1), _options.Limits)];

    /// <inheritdoc />
    public ulong CompletedFrameCount => (ulong)_endedFrames;

    /// <summary>Every Frame ended so far, oldest first.</summary>
    public IReadOnlyList<RecordedFrame> Frames => _frames;

    /// <summary>The most recently ended Frame.</summary>
    public RecordedFrame LastFrame => _frames.Count > 0 ? _frames[^1] : throw new InvalidOperationException("No Frame has ended yet: call Device.EndFrame().");

    /// <summary>Total Command Encoders submitted so far.</summary>
    public int SubmittedEncoderCount { get; private set; }

    /// <inheritdoc />
    public void CreateBuffer(BufferHandle handle, BufferDescriptor descriptor) =>
        _queue.Begin(Opcode.CreateBuffer).U64(handle.Value).U64(descriptor.Size).U32((uint)descriptor.Usage).Utf8(descriptor.Label).End();

    /// <inheritdoc />
    public void DestroyBuffer(BufferHandle handle) => _queue.Begin(Opcode.DestroyBuffer).U64(handle.Value).End();

    /// <inheritdoc />
    public void CreateTexture(TextureHandle handle, TextureDescriptor descriptor) =>
        _queue.Begin(Opcode.CreateTexture).U64(handle.Value).U32(descriptor.Width).U32(descriptor.Height).U32(descriptor.DepthOrArrayLayers)
            .U32(descriptor.MipLevelCount).U32((uint)descriptor.Format).U32((uint)descriptor.Usage).Utf8(descriptor.Label).End();

    /// <inheritdoc />
    public void DestroyTexture(TextureHandle handle) => _queue.Begin(Opcode.DestroyTexture).U64(handle.Value).End();

    /// <inheritdoc />
    public void CreateSampler(SamplerHandle handle, SamplerDescriptor descriptor) =>
        _queue.Begin(Opcode.CreateSampler).U64(handle.Value).U32((uint)descriptor.AddressModeU).U32((uint)descriptor.AddressModeV).U32((uint)descriptor.AddressModeW)
            .U32((uint)descriptor.MagFilter).U32((uint)descriptor.MinFilter).U32((uint)descriptor.MipmapFilter).Utf8(descriptor.Label).End();

    /// <inheritdoc />
    public void DestroySampler(SamplerHandle handle) => _queue.Begin(Opcode.DestroySampler).U64(handle.Value).End();

    /// <inheritdoc />
    public void CreateShaderModule(ShaderModuleHandle handle, ShaderModuleDescriptor descriptor) =>
        _queue.Begin(Opcode.CreateShaderModule).U64(handle.Value).U32((uint)descriptor.Format).Bytes(descriptor.Code.Span).Utf8(descriptor.Label).End();

    /// <inheritdoc />
    public void DestroyShaderModule(ShaderModuleHandle handle) => _queue.Begin(Opcode.DestroyShaderModule).U64(handle.Value).End();

    /// <inheritdoc />
    public void CreateBindGroupLayout(BindGroupLayoutHandle handle, BindGroupLayoutDescriptor descriptor)
    {
        var entries = new ulong[descriptor.Entries.Count * 6];
        for (var i = 0; i < descriptor.Entries.Count; i++)
        {
            var e = descriptor.Entries[i];
            entries[i * 6] = e.Binding;
            entries[(i * 6) + 1] = (ulong)e.Visibility;
            entries[(i * 6) + 2] = (ulong)e.Kind;
            entries[(i * 6) + 3] = e.HasDynamicOffset ? 1UL : 0UL;
            entries[(i * 6) + 4] = e.MinBindingSize;
            entries[(i * 6) + 5] = (ulong)e.SampleType;
        }

        _queue.Begin(Opcode.CreateBindGroupLayout).U64(handle.Value).U64Array(entries).Utf8(descriptor.Label).End();
    }

    /// <inheritdoc />
    public void DestroyBindGroupLayout(BindGroupLayoutHandle handle) => _queue.Begin(Opcode.DestroyBindGroupLayout).U64(handle.Value).End();

    /// <inheritdoc />
    public void CreatePipelineLayout(PipelineLayoutHandle handle, PipelineLayoutDescriptor descriptor)
    {
        var layouts = new ulong[descriptor.BindGroupLayouts.Count];
        for (var i = 0; i < layouts.Length; i++)
        {
            layouts[i] = descriptor.BindGroupLayouts[i].Value;
        }

        _queue.Begin(Opcode.CreatePipelineLayout).U64(handle.Value).U64Array(layouts).Utf8(descriptor.Label).End();
    }

    /// <inheritdoc />
    public void DestroyPipelineLayout(PipelineLayoutHandle handle) => _queue.Begin(Opcode.DestroyPipelineLayout).U64(handle.Value).End();

    /// <inheritdoc />
    public void CreateBindGroup(BindGroupHandle handle, BindGroupDescriptor descriptor)
    {
        var entries = new ulong[descriptor.Entries.Count * 5];
        for (var i = 0; i < descriptor.Entries.Count; i++)
        {
            var e = descriptor.Entries[i];
            entries[i * 5] = e.Binding;
            (entries[(i * 5) + 1], entries[(i * 5) + 2]) = !e.Buffer.IsNull ? (1UL, e.Buffer.Value) : !e.Texture.IsNull ? (2UL, e.Texture.Value) : (3UL, e.Sampler.Value);
            entries[(i * 5) + 3] = e.Offset;
            entries[(i * 5) + 4] = e.Size;
        }

        _queue.Begin(Opcode.CreateBindGroup).U64(handle.Value).U64(descriptor.Layout.Value).U64Array(entries).Utf8(descriptor.Label).End();
    }

    /// <inheritdoc />
    public void DestroyBindGroup(BindGroupHandle handle) => _queue.Begin(Opcode.DestroyBindGroup).U64(handle.Value).End();

    /// <inheritdoc />
    public void CreateRenderPipeline(RenderPipelineHandle handle, RenderPipelineDescriptor descriptor)
    {
        var colorFormats = new uint[descriptor.ColorFormats.Count];
        for (var i = 0; i < colorFormats.Length; i++)
        {
            colorFormats[i] = (uint)descriptor.ColorFormats[i];
        }

        var strides = new ulong[descriptor.VertexBuffers.Count];
        var attributes = new List<uint>();
        for (var slot = 0; slot < strides.Length; slot++)
        {
            strides[slot] = descriptor.VertexBuffers[slot].ArrayStride;
            foreach (var a in descriptor.VertexBuffers[slot].Attributes)
            {
                attributes.AddRange([(uint)slot, (uint)a.Format, (uint)a.Offset, a.ShaderLocation]);
            }
        }

        var fragment = descriptor.Fragment;
        _queue.Begin(Opcode.CreateRenderPipeline).U64(handle.Value).U64(descriptor.Layout.Value)
            .U64(descriptor.Vertex.Module.Value).Utf8(descriptor.Vertex.EntryPoint)
            .U64(fragment?.Module.Value ?? 0).Utf8(fragment?.EntryPoint)
            .U32Array(colorFormats).U32((uint)descriptor.DepthFormat).U32((uint)descriptor.Topology).U32((uint)descriptor.Blend)
            .U32((uint)descriptor.CullMode).U32((uint)descriptor.FrontFace).U32(descriptor.DepthWriteEnabled ? 1u : 0u)
            .U32(unchecked((uint)descriptor.DepthBias.Constant)).F32(descriptor.DepthBias.SlopeScale).F32(descriptor.DepthBias.Clamp)
            .U64Array(strides).U32Array(attributes.ToArray()).Utf8(descriptor.Label).End();
        _pipelineCreatedAt[handle.Value] = _endedFrames;
    }

    /// <inheritdoc />
    public void DestroyRenderPipeline(RenderPipelineHandle handle)
    {
        _queue.Begin(Opcode.DestroyRenderPipeline).U64(handle.Value).End();
        _pipelineCreatedAt.Remove(handle.Value);
    }

    /// <inheritdoc />
    public void CreateComputePipeline(ComputePipelineHandle handle, ComputePipelineDescriptor descriptor)
    {
        _queue.Begin(Opcode.CreateComputePipeline).U64(handle.Value).U64(descriptor.Layout.Value).U64(descriptor.Compute.Module.Value)
            .Utf8(descriptor.Compute.EntryPoint).Utf8(descriptor.Label).End();
        _pipelineCreatedAt[handle.Value] = _endedFrames;
    }

    /// <inheritdoc />
    public void DestroyComputePipeline(ComputePipelineHandle handle)
    {
        _queue.Begin(Opcode.DestroyComputePipeline).U64(handle.Value).End();
        _pipelineCreatedAt.Remove(handle.Value);
    }

    /// <inheritdoc />
    public bool IsPipelineReady(RenderPipelineHandle handle) => Ready(handle.Value);

    /// <inheritdoc />
    public bool IsPipelineReady(ComputePipelineHandle handle) => Ready(handle.Value);

    /// <inheritdoc />
    public void WriteBuffer(BufferHandle buffer, ulong offset, ReadOnlySpan<byte> data)
    {
        // One record holds a bounded blob, so a larger write becomes consecutive writes of consecutive ranges, which means the same thing.
        var written = 0;
        do
        {
            var chunk = Math.Min(data.Length - written, CommandStreamWriter.MaxInlineBytes);
            _queue.Begin(Opcode.WriteBuffer).U64(buffer.Value).U64(offset + (ulong)written).Bytes(data.Slice(written, chunk)).End();
            written += chunk;
        }
        while (written < data.Length);
    }

    /// <inheritdoc />
    public void WriteTexture(TextureHandle texture, TextureWriteRegion region, ReadOnlySpan<byte> data)
    {
        // Split by whole rows so each record is a valid region of its own.
        var rowsPerRecord = (uint)Math.Max(1, CommandStreamWriter.MaxInlineBytes / Math.Max(1, (int)region.BytesPerRow));
        var row = 0u;
        do
        {
            var rows = Math.Min(region.Height - row, rowsPerRecord);
            var start = (int)Math.Min((ulong)data.Length, (ulong)row * region.BytesPerRow);
            var length = (int)Math.Min((ulong)(data.Length - start), (ulong)rows * region.BytesPerRow);
            _queue.Begin(Opcode.WriteTexture).U64(texture.Value).U32(region.MipLevel).U32(region.OriginX).U32(region.OriginY + row)
                .U32(region.Width).U32(rows).U32(region.BytesPerRow).Bytes(data.Slice(start, length)).End();
            row += rows;
        }
        while (row < region.Height);
    }

    /// <inheritdoc />
    public void ReadBuffer(BufferHandle buffer, ulong offset, ulong size, Readback readback)
    {
        _reads.Begin(Opcode.ReadBuffer).U64(buffer.Value).U64(offset).U64(size).U32((uint)_pendingReads.Count).End();
        _pendingReads.Add(readback);
    }

    /// <inheritdoc />
    public void ReadTexture(TextureHandle texture, uint mipLevel, Readback readback)
    {
        _reads.Begin(Opcode.ReadTexture).U64(texture.Value).U32(mipLevel).U64((ulong)readback.Size).U32((uint)_pendingReads.Count).End();
        _pendingReads.Add(readback);
    }

    /// <inheritdoc />
    public void WaitIdle()
    {
        // Work "completes" the moment its Frame ends, so there is never anything to wait for.
    }

    /// <inheritdoc />
    public IBackendEncoder CreateEncoder(string? label) => new NullEncoder(label);

    /// <inheritdoc />
    public void Submit(ReadOnlySpan<IBackendEncoder> encoders)
    {
        foreach (var encoder in encoders)
        {
            _submitted.Add((NullEncoder)encoder);
            SubmittedEncoderCount++;
        }
    }

    /// <inheritdoc />
    public void EndFrame(ulong frameIndex)
    {
        // ADR 0021: the Queue segment first, then each submitted encoder's segment in System order, as one contiguous Frame stream.
        var frame = new CommandStreamWriter();
        frame.Append(_queue.Written);
        foreach (var encoder in _submitted)
        {
            frame.Append(encoder.Segment);
        }

        // Readbacks come last: they observe everything the Frame's encoders did. Nothing ran, so the answer is zeros.
        frame.Append(_reads.Written);
        foreach (var readback in _pendingReads)
        {
            readback.Complete(new byte[readback.Size]);
        }

        _frames.Add(new RecordedFrame(frameIndex, frame.Written.ToArray()));
        _queue.Clear();
        _reads.Clear();
        _pendingReads.Clear();
        _submitted.Clear();
        _endedFrames++;
    }

    private bool Ready(ulong handle) => !_pipelineCreatedAt.TryGetValue(handle, out var created) || _endedFrames - created >= _options.PipelineReadyDelayFrames;
}
