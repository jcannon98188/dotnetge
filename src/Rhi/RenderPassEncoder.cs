using System;
using System.Collections.Generic;

namespace DotNetGE.Rhi;

/// <summary>
/// Records the commands of one render pass. It is dead after <see cref="End"/>; a pass that failed to begin hands back an inert encoder
/// whose commands are ignored without further reports.
/// </summary>
public sealed class RenderPassEncoder
{
    private readonly CommandEncoder _encoder;
    private readonly IReadOnlyList<TextureFormat> _colorFormats;
    private readonly TextureFormat _depthFormat;
    private readonly bool _inert;
    private readonly BindingState? _bindings;
    private readonly ulong[] _vertexBound;
    private readonly bool[] _vertexSet;
    private bool _ended;
    private RenderPipelineInfo? _pipeline;
    private RenderPipelineHandle _pipelineHandle;
    private bool _pipelineFailed;
    private bool _indexSet;
    private ulong _indexBound;
    private IndexFormat _indexFormat;

    internal RenderPassEncoder(CommandEncoder encoder, IReadOnlyList<TextureFormat> colorFormats, TextureFormat depthFormat, bool inert)
    {
        _encoder = encoder;
        _colorFormats = colorFormats;
        _depthFormat = depthFormat;
        _inert = inert;
        if (encoder.Device.Validating && !inert)
        {
            _bindings = new BindingState(encoder);
        }

        var slots = (int)encoder.Device.Limits.MaxVertexBuffers;
        _vertexBound = new ulong[slots];
        _vertexSet = new bool[slots];
    }

    /// <summary>Sets the render pipeline. Its attachment formats must match the pass's.</summary>
    public void SetPipeline(RenderPipelineHandle pipeline)
    {
        if (!Enter("setPipeline"))
        {
            return;
        }

        if (_encoder.Device.Validating)
        {
            _pipeline = null;
            _pipelineFailed = true;
            if (!_encoder.Resolve(_encoder.Device.RenderPipelines, pipeline.Value, "setPipeline", out var info) || !CheckAttachments(info))
            {
                return;
            }

            _pipeline = info;
            _pipelineHandle = pipeline;
            _pipelineFailed = false;
        }

        _encoder.Backend.SetPipeline(pipeline);
    }

    /// <summary>Sets the bind group of slot <paramref name="index"/>, with one offset per dynamic binding of its layout.</summary>
    public void SetBindGroup(uint index, BindGroupHandle group, ReadOnlySpan<uint> dynamicOffsets = default)
    {
        if (!Enter("setBindGroup"))
        {
            return;
        }

        if (_bindings is not null && !_bindings.TrySet(index, group, dynamicOffsets, _pipeline?.Layout))
        {
            return;
        }

        _encoder.Backend.SetBindGroup(index, group, dynamicOffsets);
    }

    /// <summary>Binds a vertex buffer range to a slot. A <paramref name="size"/> of 0 means the rest of the buffer.</summary>
    public void SetVertexBuffer(uint slot, BufferHandle buffer, ulong offset = 0, ulong size = 0)
    {
        if (!Enter("setVertexBuffer"))
        {
            return;
        }

        if (_encoder.Device.Validating)
        {
            if (slot >= _encoder.Device.Limits.MaxVertexBuffers)
            {
                _encoder.Fail(ValidationError.VertexBufferSlotOutOfRange, $"setVertexBuffer: slot {slot} is at or above the maxVertexBuffers limit {_encoder.Device.Limits.MaxVertexBuffers}.");
                return;
            }

            if (!TryBindRange(buffer, offset, size, BufferUsage.Vertex, "setVertexBuffer", out var bound))
            {
                return;
            }

            _vertexSet[slot] = true;
            _vertexBound[slot] = bound;
        }

        _encoder.Backend.SetVertexBuffer(slot, buffer, offset, size);
    }

    /// <summary>Binds the index buffer range. A <paramref name="size"/> of 0 means the rest of the buffer.</summary>
    public void SetIndexBuffer(BufferHandle buffer, IndexFormat format, ulong offset = 0, ulong size = 0)
    {
        if (!Enter("setIndexBuffer"))
        {
            return;
        }

        if (_encoder.Device.Validating)
        {
            if (!Enum.IsDefined(format))
            {
                _encoder.Fail(ValidationError.IndexBufferNotSet, "setIndexBuffer: the index format is not a defined value.");
                return;
            }

            if (!TryBindRange(buffer, offset, size, BufferUsage.Index, "setIndexBuffer", out var bound))
            {
                return;
            }

            _indexSet = true;
            _indexBound = bound;
            _indexFormat = format;
        }

        _encoder.Backend.SetIndexBuffer(buffer, format, offset, size);
    }

    /// <summary>Draws.</summary>
    public void Draw(uint vertexCount, uint instanceCount = 1, uint firstVertex = 0, uint firstInstance = 0)
    {
        if (!Enter("draw"))
        {
            return;
        }

        if (_encoder.Device.Validating && !CheckDraw("draw", (ulong)firstVertex + vertexCount))
        {
            return;
        }

        _encoder.Backend.Draw(vertexCount, instanceCount, firstVertex, firstInstance);
    }

    /// <summary>Draws indexed.</summary>
    public void DrawIndexed(uint indexCount, uint instanceCount = 1, uint firstIndex = 0, int baseVertex = 0, uint firstInstance = 0)
    {
        if (!Enter("drawIndexed"))
        {
            return;
        }

        if (_encoder.Device.Validating)
        {
            if (!_indexSet)
            {
                if (CheckDraw("drawIndexed", 0))
                {
                    _encoder.Fail(ValidationError.IndexBufferNotSet, "drawIndexed: no index buffer is set.");
                }

                return;
            }

            var indexSize = _indexFormat == IndexFormat.Uint16 ? 2UL : 4UL;
            if (((ulong)firstIndex + indexCount) * indexSize > _indexBound)
            {
                _encoder.Fail(ValidationError.IndexBufferNotSet, $"drawIndexed: indices {firstIndex}..{(ulong)firstIndex + indexCount} reach past the {_indexBound}-byte index buffer.");
                return;
            }

            if (!CheckDraw("drawIndexed", 0))
            {
                return;
            }
        }

        _encoder.Backend.DrawIndexed(indexCount, instanceCount, firstIndex, baseVertex, firstInstance);
    }

    /// <summary>Ends the pass. The pass encoder is dead afterwards.</summary>
    public void End()
    {
        if (_inert)
        {
            return;
        }

        if (_encoder.Device.Validating && _ended)
        {
            _encoder.Fail(ValidationError.PassEnded, "end: the render pass already ended.");
            return;
        }

        _ended = true;
        _encoder.PassEnded();
        _encoder.Backend.EndRenderPass();
    }

    private bool Enter(string command)
    {
        if (!_encoder.Device.Validating)
        {
            return true;
        }

        if (_inert)
        {
            return false;
        }

        if (_ended)
        {
            _encoder.Fail(ValidationError.PassEnded, $"{command}: the render pass already ended.");
            return false;
        }

        return true;
    }

    private bool CheckAttachments(RenderPipelineInfo info)
    {
        var formats = info.Descriptor.ColorFormats;
        var matches = formats.Count == _colorFormats.Count && info.Descriptor.DepthFormat == _depthFormat;
        for (var i = 0; matches && i < formats.Count; i++)
        {
            matches = formats[i] == _colorFormats[i];
        }

        if (!matches)
        {
            _encoder.Fail(ValidationError.PipelineAttachmentMismatch, $"setPipeline: the pipeline renders to {formats.Count} color attachment(s) and depth {info.Descriptor.DepthFormat}, which does not match the pass's {_colorFormats.Count} and {_depthFormat}.");
        }

        return matches;
    }

    private bool TryBindRange(BufferHandle buffer, ulong offset, ulong size, BufferUsage usage, string command, out ulong bound)
    {
        bound = 0;
        if (!_encoder.Resolve(_encoder.Device.Buffers, buffer.Value, command, out var info))
        {
            return false;
        }

        if ((info.Usage & usage) == 0)
        {
            _encoder.Fail(ValidationError.BufferUsageMismatch, $"{command}: the buffer has usage {info.Usage} and needs {usage}.");
            return false;
        }

        if (offset > info.Size || (size != 0 && size > info.Size - offset))
        {
            _encoder.Fail(ValidationError.BufferOutOfBounds, $"{command}: the range {offset}+{size} reaches past the end of the {info.Size}-byte buffer.");
            return false;
        }

        bound = size == 0 ? info.Size - offset : size;
        return true;
    }

    /// <summary>The checks a draw shares: a ready pipeline, its bind groups and its vertex buffers, with <paramref name="vertexEnd"/> as the last vertex read (0 for an indexed draw, which cannot be bounded here).</summary>
    private bool CheckDraw(string command, ulong vertexEnd)
    {
        if (_pipelineFailed)
        {
            return false;
        }

        if (_pipeline is not { } pipeline)
        {
            _encoder.Fail(ValidationError.PipelineNotSet, $"{command}: no render pipeline is set.");
            return false;
        }

        if (!_encoder.Device.Backend.IsPipelineReady(_pipelineHandle))
        {
            _encoder.Fail(ValidationError.PipelineNotReady, $"{command}: the pipeline {_pipelineHandle} is still being created; wait until it is ready.");
            return false;
        }

        if (!_bindings!.CheckAgainst(pipeline.Layout, command))
        {
            return false;
        }

        var buffers = pipeline.Descriptor.VertexBuffers;
        for (var slot = 0; slot < buffers.Count; slot++)
        {
            if (!_vertexSet[slot])
            {
                _encoder.Fail(ValidationError.VertexBufferNotSet, $"{command}: vertex buffer slot {slot} is read by the pipeline but was never set.");
                return false;
            }

            if (buffers[slot].ArrayStride * vertexEnd > _vertexBound[slot])
            {
                _encoder.Fail(ValidationError.BufferOutOfBounds, $"{command}: reading {vertexEnd} vertices of stride {buffers[slot].ArrayStride} reaches past the {_vertexBound[slot]}-byte vertex buffer in slot {slot}.");
                return false;
            }
        }

        return true;
    }
}
