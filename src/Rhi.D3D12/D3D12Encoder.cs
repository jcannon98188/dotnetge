using System;
using System.Collections.Generic;
using System.Numerics;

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

/// <summary>A render pass with its attachments resolved to the Backend's entries. The arrays are as long as a pass can have colour attachments and <see cref="ColorCount"/> says how many are in use, so a pass is recorded without allocating.</summary>
internal sealed class PassInfo
{
    public const int MaxColors = 8;

    public readonly TextureEntry?[] Colors = new TextureEntry?[MaxColors];
    public readonly LoadOp[] ColorLoads = new LoadOp[MaxColors];
    public readonly Vector4[] ClearColors = new Vector4[MaxColors];
    public int ColorCount;
    public TextureEntry? Depth;
    public LoadOp DepthLoad;
    public float ClearDepth;

    public void Reset()
    {
        Array.Clear(Colors);
        ColorCount = 0;
        Depth = null;
        DepthLoad = default;
        ClearDepth = 0;
    }
}

/// <summary>
/// One recorded command. A Command Encoder only records; every translation to Direct3D happens serially when the Frame ends, so recording in parallel is safe. A bind group's dynamic offsets are not in the
/// command: <see cref="U1"/> and <see cref="U2"/> of a <see cref="CmdKind.SetBindGroup"/> are where they start and how many there are in the encoder's <see cref="CommandBlock.Offsets"/>.
/// </summary>
internal struct Cmd
{
    public CmdKind Kind;
    public PassInfo? Pass;
    public PipelineEntry? Pipeline;
    public BindGroupRecord? Group;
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
/// Everything one Command Encoder records, in storage the Backend reuses from one Frame to the next: the commands, the dynamic offsets they refer to and the render passes. A Frame that makes thousands of
/// draws grows the command list once, to its high-water mark, and never again; a new list for every Frame would be regrown by doubling every Frame (the whole of the Direct3D 12 Backend's per-draw allocation).
/// </summary>
internal sealed class CommandBlock
{
    private readonly List<PassInfo> _passes = [];
    private int _passCount;

    public List<Cmd> Commands { get; } = [];

    public List<uint> Offsets { get; } = [];

    /// <summary>The next pass of this recording, cleared, from the ones the last use left.</summary>
    public PassInfo NextPass()
    {
        if (_passCount == _passes.Count)
        {
            _passes.Add(new PassInfo());
        }

        var pass = _passes[_passCount++];
        pass.Reset();
        return pass;
    }

    /// <summary>Empties the block for its next use, keeping its capacity, and drops what it referred to.</summary>
    public void Reset(int retainedCommands)
    {
        if (Commands.Capacity > retainedCommands)
        {
            // A rare enormous Frame is not kept: the list goes back to nothing and regrows if it happens again.
            Commands.Clear();
            Commands.TrimExcess();
        }
        else
        {
            Commands.Clear();
        }

        Offsets.Clear();
        for (var i = 0; i < _passCount; i++)
        {
            _passes[i].Reset();
        }

        _passCount = 0;
    }
}

/// <summary>
/// Records one Command Encoder as a list of commands. Direct3D 12 needs resource states and descriptor tables that depend on the whole Frame, which a parallel recorder
/// cannot know, so the Backend turns the commands into one command list when the Frame ends (<see cref="D3D12Translator"/>).
/// </summary>
internal sealed class D3D12Encoder : IBackendEncoder
{
    private CommandBlock? _block;

    public D3D12Encoder(D3D12Backend owner)
    {
        Owner = owner;
    }

    public D3D12Backend Owner { get; }

    /// <summary>What the encoder has recorded; rented from the Backend on the first command and handed back by <see cref="Detach"/> once the Frame has been translated.</summary>
    public CommandBlock Block => _block ??= Owner.RentCommandBlock();

    public List<Cmd> Commands => Block.Commands;

    /// <summary>Gives the block up (the Backend resets it and reuses it); an encoder that records again afterwards rents another.</summary>
    public CommandBlock? Detach()
    {
        var block = _block;
        _block = null;
        return block;
    }

    public void BeginRenderPass(RenderPassDescriptor descriptor)
    {
        var block = Block;
        var count = descriptor.ColorAttachments.Count;
        if (count > PassInfo.MaxColors)
        {
            throw new InvalidOperationException($"A render pass with {count} colour attachments is above the Direct3D 12 Backend's {PassInfo.MaxColors}.");
        }

        var pass = block.NextPass();
        pass.ColorCount = count;
        for (var i = 0; i < count; i++)
        {
            var attachment = descriptor.ColorAttachments[i];
            pass.Colors[i] = Owner.Texture(attachment.Texture);
            pass.ColorLoads[i] = attachment.LoadOp;
            pass.ClearColors[i] = new Vector4(attachment.ClearValue.R, attachment.ClearValue.G, attachment.ClearValue.B, attachment.ClearValue.A);
        }

        if (descriptor.Depth is { } depth)
        {
            pass.Depth = Owner.Texture(depth.Texture);
            pass.DepthLoad = depth.LoadOp;
            pass.ClearDepth = depth.ClearDepth;
        }

        block.Commands.Add(new Cmd { Kind = CmdKind.BeginRender, Pass = pass });
    }

    public void EndRenderPass() => Commands.Add(new Cmd { Kind = CmdKind.EndRender });

    public void BeginComputePass(string? label) => Commands.Add(new Cmd { Kind = CmdKind.BeginCompute });

    public void EndComputePass() => Commands.Add(new Cmd { Kind = CmdKind.EndCompute });

    public void SetPipeline(RenderPipelineHandle pipeline) =>
        Commands.Add(new Cmd { Kind = CmdKind.SetRenderPipeline, Pipeline = Owner.RenderPipeline(pipeline) });

    public void SetPipeline(ComputePipelineHandle pipeline) =>
        Commands.Add(new Cmd { Kind = CmdKind.SetComputePipeline, Pipeline = Owner.ComputePipeline(pipeline) });

    public void SetBindGroup(uint index, BindGroupHandle group, ReadOnlySpan<uint> dynamicOffsets)
    {
        var block = Block;
        var start = (uint)block.Offsets.Count;
        foreach (var offset in dynamicOffsets)
        {
            block.Offsets.Add(offset);
        }

        block.Commands.Add(new Cmd { Kind = CmdKind.SetBindGroup, U0 = index, U1 = start, U2 = (uint)dynamicOffsets.Length, Group = Owner.BindGroup(group) });
    }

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
