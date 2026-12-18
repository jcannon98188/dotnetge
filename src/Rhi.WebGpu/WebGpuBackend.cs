using System;
using System.Collections.Generic;
using DotNetGE.Rhi.CommandStream;

namespace DotNetGE.Rhi.WebGpu;

/// <summary>Options for the <see cref="WebGpuBackend"/>.</summary>
public sealed record WebGpuBackendOptions
{
    /// <summary>The limits the browser device was created with. Defaults to the Baseline.</summary>
    public Limits Limits { get; init; } = Limits.Baseline;

    /// <summary>The optional Features the browser device was created with.</summary>
    public IReadOnlyList<string> Features { get; init; } = [];

    /// <summary>
    /// True makes the Backend wait for the executor whenever it needs an answer: a pipeline that is not ready blocks <see cref="WebGpuBackend.IsPipelineReady(RenderPipelineHandle)"/>
    /// until it is, and <see cref="WebGpuBackend.EndFrame"/> waits for the Frame to finish. That is for the conformance host, where C# runs in a Worker that may block on
    /// the executor's Worker (ADR 0021). A game leaves it false: pipelines become ready when their Completion Record is drained, a Frame or more later.
    /// </summary>
    public bool Synchronous { get; init; }

    /// <summary>Buffer writes larger than this many bytes go through the upload arena instead of inline in the stream. Defaults to 16 KiB.</summary>
    public int ArenaThresholdBytes { get; init; } = 16 * 1024;
}

/// <summary>
/// The browser WebGPU Backend (ADR 0006, 0008, 0021): it records the Command Stream and hands each Frame to a JS executor in one call. The executor lives on
/// the main thread or a Worker, owns the <c>GPUDevice</c>, and reports everything WebGPU does asynchronously (pipeline creation, queue completion, readback)
/// as Completion Records that this Backend drains at Frame start.
/// </summary>
[UnstableApi]
public sealed class WebGpuBackend : IBackend, IPresentingBackend
{
    private readonly IGpuExecutor _executor;
    private readonly WebGpuBackendOptions _options;
    private readonly CommandStreamWriter _queue = new();
    private readonly CommandStreamWriter _reads = new();
    private readonly List<WebGpuEncoder> _submitted = [];
    private readonly HashSet<(PipelineKind Kind, uint Slot)> _pending = [];
    private readonly Dictionary<uint, Readback> _readbacks = [];
    private readonly List<string> _errors = [];
    private byte[] _arena = new byte[1024];
    private int _arenaLength;
    private byte[] _completions = new byte[16 * 1024];
    private uint _nextRequestId = 1;
    private ulong _completedFrames;
    private SurfaceTarget? _surface;

    /// <summary>Creates the Backend over an executor.</summary>
    public WebGpuBackend(IGpuExecutor executor, WebGpuBackendOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(executor);
        _executor = executor;
        _options = options ?? new WebGpuBackendOptions();
        Capabilities = new BackendCapabilities(_options.Limits, AdvertisedFeatures(_options, executor), ExecutesGpuWork: true) { ShaderFormat = ShaderFormat.Wgsl };
    }

    // What the options name, then what the executor's device was created with that the engine has a Feature for: a browser device lists every WebGPU feature it has, and the Feature enum is the
    // closed set a Backend may advertise (ADR 0022).
    private static List<string> AdvertisedFeatures(WebGpuBackendOptions options, IGpuExecutor executor)
    {
        var features = new List<string>(options.Features);
        foreach (var name in executor.Features)
        {
            if (FeatureNames.TryParse(name, out _) && !features.Contains(name))
            {
                features.Add(name);
            }
        }

        return features;
    }

    /// <inheritdoc />
    public string Name => "WebGPU";

    /// <inheritdoc />
    public BackendCapabilities Capabilities { get; }

    /// <inheritdoc />
    public ulong CompletedFrameCount => _completedFrames;

    /// <summary>Validation, out-of-memory and pipeline errors the executor reported, oldest first.</summary>
    public IReadOnlyList<string> Errors => _errors;

    /// <summary>The reason the device was lost, or null while it is not.</summary>
    public string? DeviceLostReason { get; private set; }

    /// <inheritdoc />
    public TextureFormat SurfaceFormat => TextureFormat.Bgra8Unorm;

    /// <inheritdoc />
    public SurfaceStatus ConfigureSurface(SurfaceTarget? target)
    {
        // Only a canvas with a size can be presented to; anything else drops the configuration (told to the executor once, so a lost surface and a missing one cost the same).
        var presentable = target is { Window.Kind: NativeWindowKind.Canvas, Width: > 0, Height: > 0 } ? target : null;
        if (presentable == _surface)
        {
            return _surface is null ? SurfaceStatus.Unavailable : SurfaceStatus.Ready;
        }

        _surface = presentable;
        _queue.ConfigureSurface(presentable?.Width ?? 0, presentable?.Height ?? 0, (uint)SurfaceFormat, presentable?.Generation ?? 0);
        return presentable is null ? SurfaceStatus.Unavailable : SurfaceStatus.Ready;
    }

    /// <inheritdoc />
    public bool TryAcquireBackbuffer(out uint width, out uint height)
    {
        // The executor takes the texture from the canvas when it replays BindBackbuffer, so acquiring is knowing the canvas is configured and how big it is.
        (width, height) = _surface is { } surface ? (surface.Width, surface.Height) : (0u, 0u);
        return _surface is not null;
    }

    /// <inheritdoc />
    public void BindBackbuffer(TextureHandle backbuffer) => _queue.BindBackbuffer(backbuffer.Value);

    /// <inheritdoc />
    public void CreateBuffer(BufferHandle handle, BufferDescriptor descriptor) =>
        _queue.CreateBuffer(handle.Value, descriptor.Size, (uint)descriptor.Usage, descriptor.Label);

    /// <inheritdoc />
    public void DestroyBuffer(BufferHandle handle) => _queue.DestroyBuffer(handle.Value);

    /// <inheritdoc />
    public void CreateTexture(TextureHandle handle, TextureDescriptor descriptor) =>
        _queue.CreateTexture(handle.Value, descriptor.Width, descriptor.Height, descriptor.DepthOrArrayLayers, descriptor.MipLevelCount, (uint)descriptor.Format, (uint)descriptor.Usage, descriptor.Label);

    /// <inheritdoc />
    public void DestroyTexture(TextureHandle handle) => _queue.DestroyTexture(handle.Value);

    /// <inheritdoc />
    public void CreateSampler(SamplerHandle handle, SamplerDescriptor descriptor) =>
        _queue.CreateSampler(handle.Value, (uint)descriptor.AddressModeU, (uint)descriptor.AddressModeV, (uint)descriptor.AddressModeW,
            (uint)descriptor.MagFilter, (uint)descriptor.MinFilter, (uint)descriptor.MipmapFilter, descriptor.Label);

    /// <inheritdoc />
    public void DestroySampler(SamplerHandle handle) => _queue.DestroySampler(handle.Value);

    /// <inheritdoc />
    public void CreateShaderModule(ShaderModuleHandle handle, ShaderModuleDescriptor descriptor) =>
        _queue.CreateShaderModule(handle.Value, (uint)descriptor.Format, descriptor.Code.Span, descriptor.Label);

    /// <inheritdoc />
    public void DestroyShaderModule(ShaderModuleHandle handle) => _queue.DestroyShaderModule(handle.Value);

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

        _queue.CreateBindGroupLayout(handle.Value, entries, descriptor.Label);
    }

    /// <inheritdoc />
    public void DestroyBindGroupLayout(BindGroupLayoutHandle handle) => _queue.DestroyBindGroupLayout(handle.Value);

    /// <inheritdoc />
    public void CreatePipelineLayout(PipelineLayoutHandle handle, PipelineLayoutDescriptor descriptor)
    {
        var layouts = new ulong[descriptor.BindGroupLayouts.Count];
        for (var i = 0; i < layouts.Length; i++)
        {
            layouts[i] = descriptor.BindGroupLayouts[i].Value;
        }

        _queue.CreatePipelineLayout(handle.Value, layouts, descriptor.Label);
    }

    /// <inheritdoc />
    public void DestroyPipelineLayout(PipelineLayoutHandle handle) => _queue.DestroyPipelineLayout(handle.Value);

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

        _queue.CreateBindGroup(handle.Value, descriptor.Layout.Value, entries, descriptor.Label);
    }

    /// <inheritdoc />
    public void DestroyBindGroup(BindGroupHandle handle) => _queue.DestroyBindGroup(handle.Value);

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
        _queue.CreateRenderPipeline(handle.Value, descriptor.Layout.Value, descriptor.Vertex.Module.Value, descriptor.Vertex.EntryPoint,
            fragment?.Module.Value ?? 0, fragment?.EntryPoint, colorFormats, (uint)descriptor.DepthFormat, (uint)descriptor.Topology, (uint)descriptor.Blend,
            (uint)descriptor.CullMode, (uint)descriptor.FrontFace, descriptor.DepthWriteEnabled ? 1u : 0u, unchecked((uint)descriptor.DepthBias.Constant), descriptor.DepthBias.SlopeScale, descriptor.DepthBias.Clamp,
            strides, attributes.ToArray(), descriptor.Label);
        _pending.Add((PipelineKind.Render, Slot(handle.Value)));
    }

    /// <inheritdoc />
    public void DestroyRenderPipeline(RenderPipelineHandle handle)
    {
        _queue.DestroyRenderPipeline(handle.Value);
        _pending.Remove((PipelineKind.Render, Slot(handle.Value)));
    }

    /// <inheritdoc />
    public void CreateComputePipeline(ComputePipelineHandle handle, ComputePipelineDescriptor descriptor)
    {
        _queue.CreateComputePipeline(handle.Value, descriptor.Layout.Value, descriptor.Compute.Module.Value, descriptor.Compute.EntryPoint, descriptor.Label);
        _pending.Add((PipelineKind.Compute, Slot(handle.Value)));
    }

    /// <inheritdoc />
    public void DestroyComputePipeline(ComputePipelineHandle handle)
    {
        _queue.DestroyComputePipeline(handle.Value);
        _pending.Remove((PipelineKind.Compute, Slot(handle.Value)));
    }

    /// <inheritdoc />
    public bool IsPipelineReady(RenderPipelineHandle handle) => Ready(PipelineKind.Render, Slot(handle.Value));

    /// <inheritdoc />
    public bool IsPipelineReady(ComputePipelineHandle handle) => Ready(PipelineKind.Compute, Slot(handle.Value));

    /// <inheritdoc />
    public void WriteBuffer(BufferHandle buffer, ulong offset, ReadOnlySpan<byte> data)
    {
        if (data.Length > _options.ArenaThresholdBytes)
        {
            // A large write: the bytes go into the upload arena, which the executor reads in place, instead of being copied into the stream.
            var arenaOffset = AllocateArena(data);
            _queue.WriteBufferArena(buffer.Value, offset, (ulong)arenaOffset, (ulong)data.Length);
            return;
        }

        var written = 0;
        do
        {
            var chunk = Math.Min(data.Length - written, CommandStreamWriter.MaxInlineBytes);
            _queue.WriteBuffer(buffer.Value, offset + (ulong)written, data.Slice(written, chunk));
            written += chunk;
        }
        while (written < data.Length);
    }

    /// <inheritdoc />
    public void WriteTexture(TextureHandle texture, TextureWriteRegion region, ReadOnlySpan<byte> data)
    {
        var rowsPerRecord = (uint)Math.Max(1, CommandStreamWriter.MaxInlineBytes / Math.Max(1, (int)region.BytesPerRow));
        var row = 0u;
        do
        {
            var rows = Math.Min(region.Height - row, rowsPerRecord);
            var start = (int)Math.Min((ulong)data.Length, (ulong)row * region.BytesPerRow);
            var length = (int)Math.Min((ulong)(data.Length - start), (ulong)rows * region.BytesPerRow);
            _queue.WriteTexture(texture.Value, region.MipLevel, region.OriginX, region.OriginY + row, region.Width, rows, region.BytesPerRow, data.Slice(start, length));
            row += rows;
        }
        while (row < region.Height);
    }

    /// <inheritdoc />
    public IBackendEncoder CreateEncoder(string? label) => new WebGpuEncoder(label);

    /// <inheritdoc />
    public void Submit(ReadOnlySpan<IBackendEncoder> encoders)
    {
        foreach (var encoder in encoders)
        {
            _submitted.Add((WebGpuEncoder)encoder);
        }
    }

    /// <inheritdoc />
    public void EndFrame(ulong frameIndex)
    {
        // ADR 0021: completions first (they unblock this Frame's decisions), then the whole Frame as one stream: the Queue segment, each
        // encoder's segment in System order, the readback requests (they see everything the encoders did) and the EndFrame record, executed in one call.
        DrainCompletions();
        var frame = new CommandStreamWriter();
        frame.Append(_queue.Written);
        foreach (var encoder in _submitted)
        {
            frame.Append(encoder.Segment);
        }

        frame.Append(_reads.Written);
        frame.EndFrame(frameIndex);
        _executor.Execute(frame.Written, _arena.AsSpan(0, _arenaLength));
        _queue.Clear();
        _reads.Clear();
        _submitted.Clear();
        _arenaLength = 0;
        if (_options.Synchronous)
        {
            WaitIdle();
        }
    }

    /// <inheritdoc />
    public void ReadBuffer(BufferHandle buffer, ulong offset, ulong size, Readback readback)
    {
        var requestId = _nextRequestId++;
        _reads.ReadBuffer(buffer.Value, offset, size, requestId);
        _readbacks.Add(requestId, readback);
    }

    /// <inheritdoc />
    public void ReadTexture(TextureHandle texture, uint mipLevel, Readback readback)
    {
        var requestId = _nextRequestId++;
        _reads.ReadTexture(texture.Value, mipLevel, (ulong)readback.Size, requestId);
        _readbacks.Add(requestId, readback);
    }

    /// <inheritdoc />
    public void WaitIdle()
    {
        if (!_executor.TryWaitIdle())
        {
            if (!_options.Synchronous)
            {
                return;
            }

            throw new NotSupportedException("The executor cannot block: a Synchronous WebGpuBackend needs a host that can wait for the GPU (the conformance host's Worker bridge).");
        }

        DrainCompletions();
    }

    private static uint Slot(ulong handle) => (uint)(handle & 0xFFFF_FFFF);

    private bool Ready(PipelineKind kind, uint slot)
    {
        if (!_pending.Contains((kind, slot)))
        {
            return true;
        }

        DrainCompletions();
        if (_pending.Contains((kind, slot)) && _options.Synchronous)
        {
            // The pipeline's create record may still be in the Queue segment: send it now (queue-level work may run early, never late), then wait.
            FlushQueue();
        }

        return !_pending.Contains((kind, slot));
    }

    private int AllocateArena(ReadOnlySpan<byte> data)
    {
        var offset = (_arenaLength + 7) & ~7;
        var needed = offset + data.Length;
        if (needed > _arena.Length)
        {
            Array.Resize(ref _arena, Math.Max(needed, _arena.Length * 2));
        }

        data.CopyTo(_arena.AsSpan(offset));
        _arenaLength = needed;
        return offset;
    }

    /// <summary>Sends the Queue segment recorded so far to the executor now, then waits for it to go idle.</summary>
    private void FlushQueue()
    {
        _executor.Execute(_queue.Written, _arena.AsSpan(0, _arenaLength));
        _queue.Clear();
        _arenaLength = 0;
        WaitIdle();
    }

    private void DrainCompletions()
    {
        while (true)
        {
            var count = _executor.Drain(_completions);
            if (count < 0)
            {
                // A record larger than the buffer: the executor reports the size it needs.
                _completions = new byte[Math.Max(-count, _completions.Length * 2)];
                continue;
            }

            if (count == 0)
            {
                return;
            }

            foreach (var record in CompletionRecords.Decode(_completions.AsSpan(0, count)))
            {
                Apply(record);
            }
        }
    }

    private void Apply(CompletionRecord record)
    {
        switch (record.Kind)
        {
            case CompletionKind.PipelineReady:
                _pending.Remove((record.Pipeline, record.Slot));
                break;
            case CompletionKind.PipelineFailed:
                // A failed pipeline is resolved, not ready for use: the executor skips draws that use it, and the failure is surfaced here.
                _pending.Remove((record.Pipeline, record.Slot));
                _errors.Add($"{record.Pipeline} pipeline failed: {record.Message}");
                break;
            case CompletionKind.Readback:
                if (_readbacks.Remove(record.Ticket, out var readback))
                {
                    var data = record.Data ?? [];
                    if (data.Length == readback.Size)
                    {
                        readback.Complete(data);
                    }
                    else
                    {
                        // The executor could not read the bytes (it reported why as an Error record), so the request is lost.
                        readback.Fail();
                    }
                }

                break;
            case CompletionKind.FrameDone:
                _completedFrames = Math.Max(_completedFrames, record.Frame + 1);
                break;
            case CompletionKind.Error:
                _errors.Add(record.Message ?? "unknown WebGPU error");
                break;
            case CompletionKind.DeviceLost:
                DeviceLostReason = record.Message ?? "unknown";
                _errors.Add($"device lost: {record.Message} {record.Detail}");
                foreach (var lost in _readbacks.Values)
                {
                    lost.Fail();
                }

                _readbacks.Clear();
                break;
        }
    }
}

/// <summary>The browser Backend's recorder for one Command Encoder: it writes the encoder's segment of the Frame's Command Stream.</summary>
internal sealed class WebGpuEncoder : IBackendEncoder
{
    private readonly CommandStreamWriter _segment = new();

    public WebGpuEncoder(string? label)
    {
        Label = label;
    }

    public string? Label { get; }

    public ReadOnlySpan<byte> Segment => _segment.Written;

    public void BeginRenderPass(RenderPassDescriptor descriptor)
    {
        var textures = new ulong[descriptor.ColorAttachments.Count];
        var ops = new uint[textures.Length * 2];
        var clears = new float[textures.Length * 4];
        for (var i = 0; i < textures.Length; i++)
        {
            var a = descriptor.ColorAttachments[i];
            textures[i] = a.Texture.Value;
            ops[i * 2] = (uint)a.LoadOp;
            ops[(i * 2) + 1] = (uint)a.StoreOp;
            clears[i * 4] = a.ClearValue.R;
            clears[(i * 4) + 1] = a.ClearValue.G;
            clears[(i * 4) + 2] = a.ClearValue.B;
            clears[(i * 4) + 3] = a.ClearValue.A;
        }

        var depth = descriptor.Depth;
        _segment.BeginRenderPass(descriptor.Label, textures, ops, clears, depth?.Texture.Value ?? 0, (uint)(depth?.LoadOp ?? 0), (uint)(depth?.StoreOp ?? 0), depth?.ClearDepth ?? 0f);
    }

    public void EndRenderPass() => _segment.EndRenderPass();

    public void BeginComputePass(string? label) => _segment.BeginComputePass(label);

    public void EndComputePass() => _segment.EndComputePass();

    public void SetPipeline(RenderPipelineHandle pipeline) => _segment.SetPipeline(pipeline.Value);

    public void SetPipeline(ComputePipelineHandle pipeline) => _segment.SetPipeline(pipeline.Value);

    public void SetBindGroup(uint index, BindGroupHandle group, ReadOnlySpan<uint> dynamicOffsets) => _segment.SetBindGroup(index, group.Value, dynamicOffsets);

    public void SetVertexBuffer(uint slot, BufferHandle buffer, ulong offset, ulong size) => _segment.SetVertexBuffer(slot, buffer.Value, offset, size);

    public void SetIndexBuffer(BufferHandle buffer, IndexFormat format, ulong offset, ulong size) => _segment.SetIndexBuffer(buffer.Value, (uint)format, offset, size);

    public void Draw(uint vertexCount, uint instanceCount, uint firstVertex, uint firstInstance) => _segment.Draw(vertexCount, instanceCount, firstVertex, firstInstance);

    public void DrawIndexed(uint indexCount, uint instanceCount, uint firstIndex, int baseVertex, uint firstInstance) =>
        _segment.DrawIndexed(indexCount, instanceCount, firstIndex, unchecked((uint)baseVertex), firstInstance);

    public void Dispatch(uint x, uint y, uint z) => _segment.Dispatch(x, y, z);

    public void CopyBufferToBuffer(BufferHandle source, ulong sourceOffset, BufferHandle destination, ulong destinationOffset, ulong size) =>
        _segment.CopyBufferToBuffer(source.Value, sourceOffset, destination.Value, destinationOffset, size);

    public void Finish()
    {
        // Nothing to write: the encoder's segment is complete when recording stops.
    }
}
