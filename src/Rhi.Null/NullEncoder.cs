using System;
using DotNetGE.Rhi.CommandStream;

namespace DotNetGE.Rhi.Null;

/// <summary>The null Backend's recorder for one Command Encoder: it writes the encoder's segment of the Frame's Command Stream.</summary>
internal sealed class NullEncoder : IBackendEncoder
{
    private readonly CommandStreamWriter _segment = new();
    private readonly string? _label;

    public NullEncoder(string? label)
    {
        _label = label;
    }

    /// <summary>This encoder's label, as given at creation.</summary>
    public string? Label => _label;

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
        _segment.Begin(Opcode.BeginRenderPass).Utf8(descriptor.Label).U64Array(textures).U32Array(ops).F32Array(clears)
            .U64(depth?.Texture.Value ?? 0).U32((uint)(depth?.LoadOp ?? 0)).U32((uint)(depth?.StoreOp ?? 0)).F32(depth?.ClearDepth ?? 0f).End();
    }

    public void EndRenderPass() => _segment.Begin(Opcode.EndRenderPass).End();

    public void BeginComputePass(string? label) => _segment.Begin(Opcode.BeginComputePass).Utf8(label).End();

    public void EndComputePass() => _segment.Begin(Opcode.EndComputePass).End();

    public void SetPipeline(RenderPipelineHandle pipeline) => _segment.Begin(Opcode.SetPipeline).U64(pipeline.Value).End();

    public void SetPipeline(ComputePipelineHandle pipeline) => _segment.Begin(Opcode.SetPipeline).U64(pipeline.Value).End();

    public void SetBindGroup(uint index, BindGroupHandle group, ReadOnlySpan<uint> dynamicOffsets) =>
        _segment.Begin(Opcode.SetBindGroup).U32(index).U64(group.Value).U32Array(dynamicOffsets).End();

    public void SetVertexBuffer(uint slot, BufferHandle buffer, ulong offset, ulong size) =>
        _segment.Begin(Opcode.SetVertexBuffer).U32(slot).U64(buffer.Value).U64(offset).U64(size).End();

    public void SetIndexBuffer(BufferHandle buffer, IndexFormat format, ulong offset, ulong size) =>
        _segment.Begin(Opcode.SetIndexBuffer).U64(buffer.Value).U32((uint)format).U64(offset).U64(size).End();

    public void Draw(uint vertexCount, uint instanceCount, uint firstVertex, uint firstInstance) =>
        _segment.Begin(Opcode.Draw).U32(vertexCount).U32(instanceCount).U32(firstVertex).U32(firstInstance).End();

    public void DrawIndexed(uint indexCount, uint instanceCount, uint firstIndex, int baseVertex, uint firstInstance) =>
        _segment.Begin(Opcode.DrawIndexed).U32(indexCount).U32(instanceCount).U32(firstIndex).U32(unchecked((uint)baseVertex)).U32(firstInstance).End();

    public void Dispatch(uint x, uint y, uint z) => _segment.Begin(Opcode.Dispatch).U32(x).U32(y).U32(z).End();

    public void CopyBufferToBuffer(BufferHandle source, ulong sourceOffset, BufferHandle destination, ulong destinationOffset, ulong size) =>
        _segment.Begin(Opcode.CopyBufferToBuffer).U64(source.Value).U64(sourceOffset).U64(destination.Value).U64(destinationOffset).U64(size).End();

    public void Finish()
    {
        // Nothing to write: a Finish is not a record. The encoder's segment is complete when recording stops.
    }
}
