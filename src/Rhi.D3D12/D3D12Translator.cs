using System;
using System.Collections.Generic;
using System.Numerics;
using System.Runtime.InteropServices;
using DotNetGE.Bindings.D3D12;
using Gfx = DotNetGE.Bindings.D3D12.GraphicsCommandList;
using Dev = DotNetGE.Bindings.D3D12.Device;

namespace DotNetGE.Rhi.D3D12;

/// <summary>
/// Turns a Frame's recorded work into one Direct3D 12 command list: the Queue's writes, the submitted encoders in order, then the readbacks. It owns what Direct3D makes the
/// application track. Resource states are kept on the entries and move only when a command needs a different one; transitions are batched and flushed before the command that
/// needs them. Bind groups are copied into the Frame's shader-visible rings when a draw or dispatch first needs them (so a bind group may be set before the pipeline whose
/// layout it binds against), with dynamic offsets applied by writing those descriptors in place.
/// </summary>
internal sealed unsafe class D3D12Translator
{
    /// <summary>The bind group set at one index of the pass, and the dynamic offsets it was set with. The object and its offsets array are the translator's and are reused by every <c>SetBindGroup</c>.</summary>
    private sealed class BoundGroup
    {
        public BindGroupRecord? Record;
        public uint[] Offsets = new uint[4];
        public int OffsetCount;
        public bool Bound;
    }

    private const ResourceStates WriteStates = ResourceStates.RenderTarget | ResourceStates.UnorderedAccess | ResourceStates.DepthWrite | ResourceStates.CopyDest;
    private const ResourceStates ShaderRead = ResourceStates.NonPixelShaderResource | ResourceStates.PixelShaderResource;

    private readonly D3D12Backend _owner;
    private readonly D3D12Context _cx;
    private readonly List<ResourceBarrier> _barriers = [];
    private void* _list;
    private DescriptorRing _views = null!;
    private DescriptorRing _samplers = null!;
    private int _viewGeneration = -1;
    private int _samplerGeneration = -1;

    private bool _inRender;
    private PipelineEntry? _pipeline;
    private void* _rootSignature;
    private CommandBlock _block = null!;
    private BoundGroup[] _groups = NewGroups(8);
    private (BufferEntry? Buffer, ulong Offset, ulong Size)[] _vertex = new (BufferEntry?, ulong, ulong)[16];
    private (BufferEntry? Buffer, IndexFormat Format, ulong Offset, ulong Size) _index;

    /// <summary>One translator serves every Frame (its state is cleared by <see cref="Begin"/>), so a Frame allocates none of the lists and arrays it works in.</summary>
    public D3D12Translator(D3D12Backend owner, D3D12Context cx)
    {
        _owner = owner;
        _cx = cx;
    }

    private static BoundGroup[] NewGroups(int count)
    {
        var groups = new BoundGroup[count];
        for (var i = 0; i < count; i++)
        {
            groups[i] = new BoundGroup();
        }

        return groups;
    }

    /// <summary>Starts a Frame's translation into <paramref name="list"/>.</summary>
    public void Begin(void* list, DescriptorRing views, DescriptorRing samplers)
    {
        _list = list;
        _views = views;
        _samplers = samplers;
        _barriers.Clear();
        ResetPassState();
        SetHeaps();
    }

    /// <summary>Ends the Frame's translation: nothing the translator holds refers to the Frame's list, rings or resources any more.</summary>
    public void End()
    {
        _list = null;
        _views = null!;
        _samplers = null!;
        _block = null!;
        _barriers.Clear();
        ResetPassState();
        Array.Clear(_vertex);
    }

    // ---- states and barriers ----

    private void Need(void* resource, ref ResourceStates state, ResourceStates wanted)
    {
        ResourceStates target;
        if ((wanted & WriteStates) != 0)
        {
            if (state == wanted)
            {
                return;
            }

            target = wanted;
        }
        else if (state == ResourceStates.Common || (state & WriteStates) != 0)
        {
            target = wanted;
        }
        else
        {
            if ((state & wanted) == wanted)
            {
                return;
            }

            target = state | wanted;
        }

        _barriers.Add(ResourceBarrier.Transition(resource, state, target));
        state = target;
    }

    private void Need(BufferEntry buffer, ResourceStates wanted) => Need(buffer.Resource, ref buffer.State, wanted);

    private void Need(TextureEntry texture, ResourceStates wanted) => Need(texture.Resource, ref texture.State, wanted);

    private void Flush()
    {
        if (_barriers.Count == 0)
        {
            return;
        }

        var barriers = CollectionsMarshal.AsSpan(_barriers);
        fixed (ResourceBarrier* p = barriers)
        {
            Gfx.ResourceBarrier(_list, (uint)barriers.Length, p);
        }

        _barriers.Clear();
    }

    private void SetHeaps()
    {
        var heaps = stackalloc void*[2];
        heaps[0] = _views.Heap;
        heaps[1] = _samplers.Heap;
        Gfx.SetDescriptorHeaps(_list, 2, heaps);
        _viewGeneration = _views.Generation;
        _samplerGeneration = _samplers.Generation;
    }

    // ---- the Queue's writes ----

    public void Head(List<QueueWrite> writes)
    {
        foreach (var write in writes)
        {
            if (write.Buffer is { } buffer)
            {
                Need(buffer, ResourceStates.CopyDest);
                Flush();
                Gfx.CopyBufferRegion(_list, buffer.Resource, write.DestinationOffset, write.Chunk.Resource, write.SourceOffset, write.Size);
                continue;
            }

            var texture = write.Texture!;
            Need(texture, ResourceStates.CopyDest);
            Flush();
            var destination = new TextureCopyLocation { Resource = texture.Resource, Type = TextureCopyType.SubresourceIndex, SubresourceIndex = write.MipLevel };
            var source = new TextureCopyLocation { Resource = write.Chunk.Resource, Type = TextureCopyType.PlacedFootprint };
            source.PlacedFootprint = new PlacedSubresourceFootprint
            {
                Offset = write.SourceOffset,
                Footprint = new SubresourceFootprint { Format = texture.CopyFormat, Width = write.Width, Height = write.Height, Depth = 1, RowPitch = write.RowPitch },
            };
            Gfx.CopyTextureRegion(_list, &destination, write.OriginX, write.OriginY, 0, &source, null);
        }
    }

    // ---- the readbacks ----

    /// <summary>Runs the Frame's readbacks, then returns the Frame's backbuffer (if it rendered to one) to the state a swapchain buffer is presented from.</summary>
    public void Tail(List<PendingReadback> readbacks, TextureEntry? backbuffer)
    {
        Readbacks(readbacks);
        if (backbuffer is not null && backbuffer.State != ResourceStates.Common)
        {
            _barriers.Add(ResourceBarrier.Transition(backbuffer.Resource, backbuffer.State, ResourceStates.Common));
            backbuffer.State = ResourceStates.Common;
            Flush();
        }
    }

    private void Readbacks(List<PendingReadback> readbacks)
    {
        foreach (var readback in readbacks)
        {
            if (readback.SourceBuffer is { } buffer)
            {
                Need(buffer, ResourceStates.CopySource);
                Flush();
                Gfx.CopyBufferRegion(_list, readback.Resource, 0, buffer.Resource, readback.SourceOffset, readback.Size);
                continue;
            }

            var texture = readback.SourceTexture!;
            Need(texture, ResourceStates.CopySource);
            Flush();
            for (var layer = 0; layer < readback.Footprints.Length; layer++)
            {
                var destination = new TextureCopyLocation { Resource = readback.Resource, Type = TextureCopyType.PlacedFootprint };
                destination.PlacedFootprint = readback.Footprints[layer];
                var source = new TextureCopyLocation { Resource = texture.Resource, Type = TextureCopyType.SubresourceIndex, SubresourceIndex = readback.Mip + (uint)layer * texture.Mips };
                Gfx.CopyTextureRegion(_list, &destination, 0, 0, 0, &source, null);
            }
        }
    }

    // ---- encoders ----

    public void Run(D3D12Encoder encoder)
    {
        _block = encoder.Block;
        foreach (var command in CollectionsMarshal.AsSpan(_block.Commands))
        {
            Translate(in command);
        }
    }

    private void ResetPassState()
    {
        _inRender = false;
        _pipeline = null;
        _rootSignature = null;
        foreach (var group in _groups)
        {
            group.Record = null;
            group.OffsetCount = 0;
            group.Bound = false;
        }

        Array.Clear(_vertex);
        _index = default;
    }

    private void Translate(in Cmd command)
    {
        switch (command.Kind)
        {
            case CmdKind.BeginRender:
                ResetPassState();
                BeginRender(command.Pass!);
                break;
            case CmdKind.EndRender:
            case CmdKind.EndCompute:
                ResetPassState();
                break;
            case CmdKind.BeginCompute:
                ResetPassState();
                break;
            case CmdKind.SetRenderPipeline:
            {
                var pipeline = command.Pipeline!;
                SetRootSignature(pipeline.Layout, compute: false);
                _pipeline = pipeline;
                Gfx.SetPipelineState(_list, pipeline.State);
                Gfx.IASetPrimitiveTopology(_list, pipeline.Topology);
                break;
            }

            case CmdKind.SetComputePipeline:
            {
                var pipeline = command.Pipeline!;
                SetRootSignature(pipeline.Layout, compute: true);
                _pipeline = pipeline;
                Gfx.SetPipelineState(_list, pipeline.State);
                break;
            }

            case CmdKind.SetBindGroup:
            {
                var index = (int)command.U0;
                if (index >= _groups.Length)
                {
                    var grown = NewGroups(index + 1);
                    Array.Copy(_groups, grown, _groups.Length);
                    _groups = grown;
                }

                var group = _groups[index];
                group.Record = command.Group!;
                group.Bound = false;
                group.OffsetCount = (int)command.U2;
                if (group.Offsets.Length < group.OffsetCount)
                {
                    group.Offsets = new uint[group.OffsetCount];
                }

                CollectionsMarshal.AsSpan(_block.Offsets).Slice((int)command.U1, group.OffsetCount).CopyTo(group.Offsets);
                break;
            }

            case CmdKind.SetVertexBuffer:
            {
                var slot = (int)command.U0;
                if (slot >= _vertex.Length)
                {
                    Array.Resize(ref _vertex, slot + 1);
                }

                _vertex[slot] = (command.Buffer, command.N0, command.N1);
                break;
            }

            case CmdKind.SetIndexBuffer:
                _index = (command.Buffer, command.IndexFormat, command.N0, command.N1);
                break;
            case CmdKind.Draw:
                if (PrepareDraw(indexed: false, command.U3))
                {
                    Gfx.DrawInstanced(_list, command.U0, command.U1, command.U2, command.U3);
                    AfterWork();
                }

                break;
            case CmdKind.DrawIndexed:
                if (PrepareDraw(indexed: true, command.U3))
                {
                    Gfx.DrawIndexedInstanced(_list, command.U0, command.U1, command.U2, command.I0, command.U3);
                    AfterWork();
                }

                break;
            case CmdKind.Dispatch:
                if (_pipeline is { IsCompute: true })
                {
                    BindGroups(compute: true);
                    Flush();
                    Gfx.Dispatch(_list, command.U0, command.U1, command.U2);

                    // WebGPU orders the dispatches of one pass: each sees the storage writes of the one before.
                    AfterWork();
                }

                break;
            case CmdKind.CopyBuffer:
                Need(command.Buffer!, ResourceStates.CopySource);
                Need(command.Buffer2!, ResourceStates.CopyDest);
                Flush();
                Gfx.CopyBufferRegion(_list, command.Buffer2!.Resource, command.N1, command.Buffer!.Resource, command.N0, command.N2);
                break;
        }
    }

    private void AfterWork()
    {
        if (_pipeline!.Layout.UsesUav)
        {
            _barriers.Add(ResourceBarrier.UnorderedAccess(null));
            Flush();
        }
    }

    private void BeginRender(PassInfo pass)
    {
        var count = pass.ColorCount;
        var rtvs = stackalloc CpuDescriptorHandle[PassInfo.MaxColors];
        uint width = 0;
        uint height = 0;
        for (var i = 0; i < count; i++)
        {
            var color = pass.Colors[i]!;
            Need(color, ResourceStates.RenderTarget);
            rtvs[i] = _owner.AttachmentHandle(color);
            width = color.Width;
            height = color.Height;
        }

        CpuDescriptorHandle dsv = default;
        if (pass.Depth is { } depth)
        {
            Need(depth, ResourceStates.DepthWrite);
            dsv = _owner.AttachmentHandle(depth);
            width = depth.Width;
            height = depth.Height;
        }

        Flush();
        Gfx.OMSetRenderTargets(_list, (uint)count, count == 0 ? null : rtvs, 0, pass.Depth is null ? null : &dsv);
        for (var i = 0; i < count; i++)
        {
            if (pass.ColorLoads[i] == LoadOp.Clear)
            {
                fixed (Vector4* color = &pass.ClearColors[i])
                {
                    Gfx.ClearRenderTargetView(_list, rtvs[i], (float*)color, 0, null);
                }
            }
        }

        if (pass.Depth is not null && pass.DepthLoad == LoadOp.Clear)
        {
            Gfx.ClearDepthStencilView(_list, dsv, ClearFlags.Depth, pass.ClearDepth, 0, 0, null);
        }

        // Direct3D's clip space has +Y up, as WebGPU's does, so the viewport is the plain one.
        var viewport = new Viewport { TopLeftX = 0, TopLeftY = 0, Width = width, Height = height, MinDepth = 0, MaxDepth = 1 };
        var scissor = new Rect { Left = 0, Top = 0, Right = (int)width, Bottom = (int)height };
        Gfx.RSSetViewports(_list, 1, &viewport);
        Gfx.RSSetScissorRects(_list, 1, &scissor);
        _inRender = true;
    }

    private void SetRootSignature(PipelineLayoutEntry layout, bool compute)
    {
        if (_rootSignature == layout.RootSignature)
        {
            return;
        }

        _rootSignature = layout.RootSignature;
        if (compute)
        {
            Gfx.SetComputeRootSignature(_list, layout.RootSignature);
        }
        else
        {
            Gfx.SetGraphicsRootSignature(_list, layout.RootSignature);
        }

        // Setting a root signature drops every table bound under the old one.
        foreach (var group in _groups)
        {
            group.Bound = false;
        }
    }

    // With the validation layer off a draw or dispatch can arrive without a pipeline (the Device forwards commands unchecked): there is nothing to run, so it is skipped.
    private bool PrepareDraw(bool indexed, uint firstInstance)
    {
        if (!_inRender || _pipeline is not { IsCompute: false } pipeline)
        {
            return false;
        }

        if (indexed && _index.Buffer is null)
        {
            return false;
        }

        BindGroups(compute: false);
        Gfx.SetGraphicsRoot32BitConstant(_list, (uint)pipeline.Layout.FirstInstanceParameter, firstInstance, 0);

        var strides = pipeline.VertexStrides;
        if (strides.Length > 0)
        {
            var views = stackalloc VertexBufferView[strides.Length];
            for (var slot = 0; slot < strides.Length; slot++)
            {
                views[slot] = default;
                if (slot < _vertex.Length && _vertex[slot].Buffer is { } buffer)
                {
                    Need(buffer, ResourceStates.VertexAndConstantBuffer);
                    var offset = _vertex[slot].Offset;
                    var size = _vertex[slot].Size != 0 ? _vertex[slot].Size : buffer.Size - Math.Min(offset, buffer.Size);
                    views[slot] = new VertexBufferView { BufferLocation = buffer.Address + offset, SizeInBytes = (uint)Math.Min(size, uint.MaxValue), StrideInBytes = strides[slot] };
                }
            }

            Flush();
            Gfx.IASetVertexBuffers(_list, 0, (uint)strides.Length, views);
        }

        if (indexed)
        {
            var buffer = _index.Buffer!;
            Need(buffer, ResourceStates.IndexBuffer);
            Flush();
            var size = _index.Size != 0 ? _index.Size : buffer.Size - Math.Min(_index.Offset, buffer.Size);
            var view = new IndexBufferView { BufferLocation = buffer.Address + _index.Offset, SizeInBytes = (uint)Math.Min(size, uint.MaxValue), Format = D3D12Mapping.Index(_index.Format) };
            Gfx.IASetIndexBuffer(_list, &view);
        }

        Flush();
        return true;
    }

    /// <summary>Binds the bind groups that were set, or invalidated by a root signature change, since the last draw or dispatch.</summary>
    private void BindGroups(bool compute)
    {
        var layout = _pipeline!.Layout;
        for (var attempt = 0; attempt < 4; attempt++)
        {
            var count = Math.Min(layout.Groups.Length, _groups.Length);
            for (var i = 0; i < count; i++)
            {
                var group = _groups[i];
                if (group.Record is null || group.Bound)
                {
                    continue;
                }

                BindGroup(i, group, layout, compute);
                group.Bound = true;
            }

            if (_viewGeneration == _views.Generation && _samplerGeneration == _samplers.Generation)
            {
                return;
            }

            // A ring moved to a new heap while the groups were allocated: the heaps set on the list changed, so every table bound so far points at a heap that is no longer set.
            SetHeaps();
            foreach (var group in _groups)
            {
                group.Bound = false;
            }
        }
    }

    private void BindGroup(int index, BoundGroup group, PipelineLayoutEntry layout, bool compute)
    {
        var record = group.Record!;
        foreach (var view in record.Views)
        {
            switch (view.Kind)
            {
                case BindingKind.UniformBuffer:
                    Need(view.Buffer!, ResourceStates.VertexAndConstantBuffer);
                    break;
                case BindingKind.ReadOnlyStorageBuffer:
                    Need(view.Buffer!, ShaderRead);
                    break;
                case BindingKind.StorageBuffer:
                    Need(view.Buffer!, ResourceStates.UnorderedAccess);
                    break;
                case BindingKind.SampledTexture:
                    Need(view.Texture!, ShaderRead);
                    break;
                default:
                    Need(view.Texture!, ResourceStates.UnorderedAccess);
                    break;
            }
        }

        Flush();
        var viewParameter = index < layout.ViewParameter.Length ? layout.ViewParameter[index] : -1;
        if (record.Layout.ViewCount > 0 && viewParameter >= 0)
        {
            var (cpu, gpu) = _views.Allocate(record.Layout.ViewCount);
            Dev.CopyDescriptorsSimple(_cx.Device, record.Layout.ViewCount, cpu, _owner.ViewHandle(record.ViewBlock), DescriptorHeapType.CbvSrvUav);
            if (record.Layout.DynamicCount > 0)
            {
                var dynamic = 0;
                foreach (var slot in record.Layout.Slots)
                {
                    if (slot.IsSampler || !slot.Entry.HasDynamicOffset)
                    {
                        continue;
                    }

                    var offset = dynamic < group.OffsetCount ? group.Offsets[dynamic] : 0;
                    dynamic++;
                    _owner.WriteView(record.Views[slot.Index], new CpuDescriptorHandle { Ptr = cpu.Ptr + (nuint)(slot.Index * _cx.ViewIncrement) }, offset);
                }
            }

            if (compute)
            {
                Gfx.SetComputeRootDescriptorTable(_list, (uint)viewParameter, gpu);
            }
            else
            {
                Gfx.SetGraphicsRootDescriptorTable(_list, (uint)viewParameter, gpu);
            }
        }

        var samplerParameter = index < layout.SamplerParameter.Length ? layout.SamplerParameter[index] : -1;
        if (record.Layout.SamplerCount > 0 && samplerParameter >= 0)
        {
            var (cpu, gpu) = _samplers.Allocate(record.Layout.SamplerCount);
            Dev.CopyDescriptorsSimple(_cx.Device, record.Layout.SamplerCount, cpu, _owner.SamplerHandle(record.SamplerBlock), DescriptorHeapType.Sampler);
            if (compute)
            {
                Gfx.SetComputeRootDescriptorTable(_list, (uint)samplerParameter, gpu);
            }
            else
            {
                Gfx.SetGraphicsRootDescriptorTable(_list, (uint)samplerParameter, gpu);
            }
        }
    }
}
