using System;
using System.Collections.Generic;

namespace DotNetGE.Rhi.D3D12;

internal enum CmdKind : byte
{
    BeginRender,
    EndRender,
    BeginCompute,
    EndCompute,
    SetRenderPipeline,
    SetComputePipeline,
    SetBindGroup,
    SetVertexBuffer,
    SetIndexBuffer,
    Draw,
    DrawIndexed,
    Dispatch,
    CopyBuffer,
}

/// <summary>A render pass with its attachments resolved to the Backend's entries.</summary>
internal sealed class PassInfo
{
    public TextureEntry[] Colors = [];
    public LoadOp[] ColorLoads = [];
    public float[][] ClearColors = [];
    public TextureEntry? Depth;
    public LoadOp DepthLoad;
    public float ClearDepth;
}

/// <summary>One recorded command. A Command Encoder only records; every translation to Direct3D happens serially when the Frame ends, so recording in parallel is safe.</summary>
internal struct Cmd
{
    public CmdKind Kind;
    public PassInfo? Pass;
    public PipelineEntry? Pipeline;
    public BindGroupRecord? Group;
    public uint[]? Offsets;
    public BufferEntry? Buffer;
    public BufferEntry? Buffer2;
    public IndexFormat IndexFormat;
    public ulong N0;
    public ulong N1;
    public ulong N2;
    public uint U0;
    public uint U1;
    public uint U2;
    public uint U3;
    public int I0;
}

/// <summary>
/// Records one Command Encoder as a list of commands. Direct3D 12 needs resource states and descriptor tables that depend on the whole Frame, which a parallel recorder
/// cannot know, so the Backend turns the commands into one command list when the Frame ends (<see cref="D3D12Translator"/>).
/// </summary>
internal sealed class D3D12Encoder : IBackendEncoder
{
    public D3D12Encoder(D3D12Backend owner)
    {
        Owner = owner;
    }

    public D3D12Backend Owner { get; }

    public List<Cmd> Commands { get; } = [];

    public void BeginRenderPass(RenderPassDescriptor descriptor)
    {
        var count = descriptor.ColorAttachments.Count;
        var pass = new PassInfo
        {
            Colors = new TextureEntry[count],
            ColorLoads = new LoadOp[count],
            ClearColors = new float[count][],
        };
        for (var i = 0; i < count; i++)
        {
            var attachment = descriptor.ColorAttachments[i];
            pass.Colors[i] = Owner.Texture(attachment.Texture);
            pass.ColorLoads[i] = attachment.LoadOp;
            pass.ClearColors[i] = [attachment.ClearValue.R, attachment.ClearValue.G, attachment.ClearValue.B, attachment.ClearValue.A];
        }

        if (descriptor.Depth is { } depth)
        {
            pass.Depth = Owner.Texture(depth.Texture);
            pass.DepthLoad = depth.LoadOp;
            pass.ClearDepth = depth.ClearDepth;
        }

        Commands.Add(new Cmd { Kind = CmdKind.BeginRender, Pass = pass });
    }

    public void EndRenderPass() => Commands.Add(new Cmd { Kind = CmdKind.EndRender });

    public void BeginComputePass(string? label) => Commands.Add(new Cmd { Kind = CmdKind.BeginCompute });

    public void EndComputePass() => Commands.Add(new Cmd { Kind = CmdKind.EndCompute });

    public void SetPipeline(RenderPipelineHandle pipeline) =>
        Commands.Add(new Cmd { Kind = CmdKind.SetRenderPipeline, Pipeline = Owner.RenderPipeline(pipeline) });

    public void SetPipeline(ComputePipelineHandle pipeline) =>
        Commands.Add(new Cmd { Kind = CmdKind.SetComputePipeline, Pipeline = Owner.ComputePipeline(pipeline) });

    public void SetBindGroup(uint index, BindGroupHandle group, ReadOnlySpan<uint> dynamicOffsets) =>
        Commands.Add(new Cmd { Kind = CmdKind.SetBindGroup, U0 = index, Group = Owner.BindGroup(group), Offsets = dynamicOffsets.ToArray() });

    public void SetVertexBuffer(uint slot, BufferHandle buffer, ulong offset, ulong size) =>
        Commands.Add(new Cmd { Kind = CmdKind.SetVertexBuffer, U0 = slot, Buffer = Owner.Buffer(buffer), N0 = offset, N1 = size });

    public void SetIndexBuffer(BufferHandle buffer, IndexFormat format, ulong offset, ulong size) =>
        Commands.Add(new Cmd { Kind = CmdKind.SetIndexBuffer, Buffer = Owner.Buffer(buffer), IndexFormat = format, N0 = offset, N1 = size });

    public void Draw(uint vertexCount, uint instanceCount, uint firstVertex, uint firstInstance) =>
        Commands.Add(new Cmd { Kind = CmdKind.Draw, U0 = vertexCount, U1 = instanceCount, U2 = firstVertex, U3 = firstInstance });

    public void DrawIndexed(uint indexCount, uint instanceCount, uint firstIndex, int baseVertex, uint firstInstance) =>
        Commands.Add(new Cmd { Kind = CmdKind.DrawIndexed, U0 = indexCount, U1 = instanceCount, U2 = firstIndex, U3 = firstInstance, I0 = baseVertex });

    public void Dispatch(uint x, uint y, uint z) =>
        Commands.Add(new Cmd { Kind = CmdKind.Dispatch, U0 = x, U1 = y, U2 = z });

    public void CopyBufferToBuffer(BufferHandle source, ulong sourceOffset, BufferHandle destination, ulong destinationOffset, ulong size) =>
        Commands.Add(new Cmd { Kind = CmdKind.CopyBuffer, Buffer = Owner.Buffer(source), Buffer2 = Owner.Buffer(destination), N0 = sourceOffset, N1 = destinationOffset, N2 = size });

    public void Finish()
    {
    }
}
