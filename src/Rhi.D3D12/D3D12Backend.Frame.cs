using System;
using System.Collections.Generic;
using System.Threading;
using DotNetGE.Bindings.D3D12;
using Dev = DotNetGE.Bindings.D3D12.Device;
using Gfx = DotNetGE.Bindings.D3D12.GraphicsCommandList;

namespace DotNetGE.Rhi.D3D12;

/// <summary>A persistently mapped upload buffer that Queue writes are staged in.</summary>
internal sealed unsafe class StagingChunk
{
    public void* Resource;
    public byte* Mapped;
    public ulong Size;
    public ulong Used;
}

/// <summary>A Queue write, staged, waiting for its Frame's head to copy it. A struct, so a Frame's writes are the entries of one list and not an object each.</summary>
internal struct QueueWrite
{
    public BufferEntry? Buffer;
    public TextureEntry? Texture;
    public StagingChunk Chunk;
    public ulong SourceOffset;
    public ulong DestinationOffset;
    public ulong Size;
    public uint MipLevel;
    public uint OriginX;
    public uint OriginY;
    public uint Width;
    public uint Height;
    public uint RowPitch;
}

/// <summary>A readback in flight: the Backend-owned readback buffer the GPU copies into, and where the bytes came from.</summary>
internal sealed unsafe class PendingReadback
{
    public void* Resource;
    public ulong Size;
    public Readback Target = null!;
    public BufferEntry? SourceBuffer;
    public ulong SourceOffset;
    public TextureEntry? SourceTexture;
    public uint Mip;
    public PlacedSubresourceFootprint[] Footprints = [];
    public uint Rows;
    public ulong RowBytes;
}

/// <summary>One Frame's command allocator and list, and the shader-visible descriptor rings its bind groups are copied into.</summary>
internal sealed unsafe class FrameSlot
{
    public void* Allocator;
    public void* List;
    public DescriptorRing Views = null!;
    public DescriptorRing Samplers = null!;
}

internal sealed class FrameRecord
{
    public ulong Index;
    public ulong FenceValue;
    public FrameSlot Slot = null!;
    public List<PendingReadback> Readbacks = [];
    public List<StagingChunk> Chunks = [];
}

public sealed unsafe partial class D3D12Backend
{
    private const ulong MinimumChunkSize = 4UL * 1024 * 1024;
    private const ulong RetainedChunkSize = 16UL * 1024 * 1024;
    /// <summary>How many times a fence wait polls (yielding the time slice each time) before it blocks in the kernel.</summary>
    private const int DefaultSpinsBeforeBlocking = 200;

    private const ulong StagingAlignment = 512;
    private const uint ViewRingSize = 32768;
    private const uint SamplerRingSize = 2048;

    private readonly List<QueueWrite> _queueWrites = [];
    private readonly List<PendingReadback> _frameReadbacks = [];
    private readonly List<StagingChunk> _frameChunks = [];
    private readonly List<StagingChunk> _freeChunks = [];
    private readonly List<StagingChunk> _allChunks = [];
    private readonly List<D3D12Encoder> _submitted = [];

    // What a Frame's translation works in, kept from one Frame to the next: copies of the Queue's writes and the encoders, taken under the lock so recording threads are not held while the Frame is translated,
    // the one translator, the Frame records and the command blocks encoders record into. All but the blocks are used by the thread that ends the Frame only.
    private readonly List<QueueWrite> _headWrites = [];
    private readonly List<D3D12Encoder> _headEncoders = [];
    private readonly Stack<FrameRecord> _freeRecords = new();
    private readonly Stack<CommandBlock> _freeBlocks = new();
    private D3D12Translator? _translator;

    /// <summary>The number of commands a command block may keep room for between Frames (about 13 MB); a block that grew past it for one enormous Frame is trimmed when it is returned.</summary>
    private const int RetainedCommandsPerBlock = 1 << 17;

    private readonly Stack<FrameSlot> _freeSlots = new();
    private readonly List<FrameSlot> _allSlots = [];
    private readonly Queue<FrameRecord> _inFlight = new();
    private StagingChunk? _currentChunk;
    private long _completed;
    private long _fenceBlockedWaits;
    private ManualResetEvent? _fenceEvent;

    /// <inheritdoc />
    public ulong CompletedFrameCount => (ulong)Interlocked.Read(ref _completed);

    /// <summary>How many fence waits went past the spin and blocked in the kernel on a fence the GPU had not yet signalled (a test seam for the pacing fix; a wait on a Frame already finished does not count).</summary>
    internal long FenceBlockedWaits => Interlocked.Read(ref _fenceBlockedWaits);

    /// <summary>How long a blocked fence wait lasts before it gives up on the GPU (a test seam: a test shortens it to prove the wait is bounded).</summary>
    internal TimeSpan FenceWaitTimeout { get; set; } = TimeSpan.FromSeconds(60);

    /// <summary>How many polls a fence wait makes before it blocks in the kernel (a test seam: a test sets 0 so the wait goes straight to the fence however fast the GPU is, instead of racing the spin).</summary>
    internal int SpinsBeforeBlocking { get; set; } = DefaultSpinsBeforeBlocking;

    internal CpuDescriptorHandle AttachmentHandle(TextureEntry texture) => (texture.IsDepth ? _dsv : _rtv).Handle(texture.AttachmentBlock);

    internal CpuDescriptorHandle ViewHandle(DescriptorBlock block) => _views.Handle(block);

    internal CpuDescriptorHandle SamplerHandle(DescriptorBlock block) => _samplerBlocks.Handle(block);

    // ---- queue writes and readbacks ----

    /// <inheritdoc />
    public void WriteBuffer(BufferHandle buffer, ulong offset, ReadOnlySpan<byte> data)
    {
        _cx.ThrowIfLost();
        var destination = Buffer(buffer);
        if (data.IsEmpty)
        {
            return;
        }

        lock (_sync)
        {
            var chunk = Stage((ulong)data.Length, out var at);
            data.CopyTo(new Span<byte>(chunk.Mapped + at, data.Length));
            _queueWrites.Add(new QueueWrite { Buffer = destination, Chunk = chunk, SourceOffset = at, DestinationOffset = offset, Size = (ulong)data.Length });
        }
    }

    /// <inheritdoc />
    public void WriteTexture(TextureHandle texture, TextureWriteRegion region, ReadOnlySpan<byte> data)
    {
        _cx.ThrowIfLost();
        var destination = Texture(texture);
        // A row is a row of texels, or of 4x4 blocks for a BC format; the footprint of a BC copy is whole blocks, so a region that reaches a mip edge short of a block (a 2x2 level) is copied as the one block that holds it.
        var compressed = TextureFormats.IsCompressed(destination.RhiFormat);
        var rowBytes = compressed ? (int)TextureFormats.RowBytes(destination.RhiFormat, region.Width) : (int)(region.Width * destination.BytesPerTexel);
        var rows = compressed ? TextureFormats.BlockRows(destination.RhiFormat, region.Height) : region.Height;
        if (rowBytes == 0 || rows == 0)
        {
            return;
        }

        var footprintWidth = compressed ? (uint)D3D12Mapping.AlignUp(region.Width, TextureFormats.BlockWidth(destination.RhiFormat)) : region.Width;
        var footprintHeight = compressed ? (uint)D3D12Mapping.AlignUp(region.Height, TextureFormats.BlockHeight(destination.RhiFormat)) : region.Height;

        // The copy wants rows padded to 256 bytes, which the Game's rows need not be.
        var pitch = (uint)D3D12Mapping.AlignUp((ulong)rowBytes, 256);
        lock (_sync)
        {
            var chunk = Stage((ulong)pitch * rows, out var at);
            var target = new Span<byte>(chunk.Mapped + at, (int)(pitch * rows));
            for (var row = 0; row < rows; row++)
            {
                data.Slice(row * (int)region.BytesPerRow, rowBytes).CopyTo(target.Slice(row * (int)pitch, rowBytes));
            }

            _queueWrites.Add(new QueueWrite
            {
                Texture = destination,
                Chunk = chunk,
                SourceOffset = at,
                MipLevel = region.MipLevel,
                OriginX = region.OriginX,
                OriginY = region.OriginY,
                Width = footprintWidth,
                Height = footprintHeight,
                RowPitch = pitch,
            });
        }
    }

    /// <inheritdoc />
    public void ReadBuffer(BufferHandle buffer, ulong offset, ulong size, Readback readback)
    {
        _cx.ThrowIfLost();
        var source = Buffer(buffer);
        var resource = CreateCommittedBuffer(HeapType.Readback, Math.Max(size, 1), ResourceFlags.None, ResourceStates.CopyDest, "ReadBuffer");
        var pending = new PendingReadback { Resource = resource, Size = size, Target = readback, SourceBuffer = source, SourceOffset = offset };
        lock (_sync)
        {
            _frameReadbacks.Add(pending);
        }
    }

    /// <inheritdoc />
    public void ReadTexture(TextureHandle texture, uint mipLevel, Readback readback)
    {
        _cx.ThrowIfLost();
        var source = Texture(texture);
        var footprints = new PlacedSubresourceFootprint[source.Layers];
        var desc = source.Desc;
        ulong total = 0;
        uint rows = 0;
        ulong rowBytes = 0;

        // One footprint per layer, each at a 512-byte aligned offset in the one readback buffer.
        for (var layer = 0; layer < source.Layers; layer++)
        {
            var offset = D3D12Mapping.AlignUp(total, 512);
            PlacedSubresourceFootprint footprint;
            ulong bytes;
            Dev.GetCopyableFootprints(_cx.Device, &desc, mipLevel + (uint)layer * source.Mips, 1, offset, &footprint, &rows, &rowBytes, &bytes);
            footprint.Footprint.Format = source.CopyFormat;
            footprints[layer] = footprint;
            total = offset + bytes;
        }

        var resource = CreateCommittedBuffer(HeapType.Readback, Math.Max(total, 1), ResourceFlags.None, ResourceStates.CopyDest, "ReadTexture");
        var pending = new PendingReadback
        {
            Resource = resource,
            Size = total,
            Target = readback,
            SourceTexture = source,
            Mip = mipLevel,
            Footprints = footprints,
            Rows = rows,
            RowBytes = rowBytes,
        };
        lock (_sync)
        {
            _frameReadbacks.Add(pending);
        }
    }

    // ---- staging ----

    private StagingChunk Stage(ulong size, out ulong offset)
    {
        var padded = D3D12Mapping.AlignUp(size, StagingAlignment);
        if (_currentChunk is null || _currentChunk.Used + padded > _currentChunk.Size)
        {
            _currentChunk = TakeChunk(padded);
            _frameChunks.Add(_currentChunk);
        }

        offset = _currentChunk.Used;
        _currentChunk.Used += padded;
        return _currentChunk;
    }

    private StagingChunk TakeChunk(ulong minimum)
    {
        for (var i = 0; i < _freeChunks.Count; i++)
        {
            if (_freeChunks[i].Size >= minimum)
            {
                var reused = _freeChunks[i];
                _freeChunks.RemoveAt(i);
                reused.Used = 0;
                return reused;
            }
        }

        var size = Math.Max(MinimumChunkSize, minimum);
        var resource = CreateCommittedBuffer(HeapType.Upload, size, ResourceFlags.None, ResourceStates.GenericRead, "Staging");
        void* mapped = null;
        var none = new Bindings.D3D12.Range();
        _cx.Check(Resource.Map(resource, 0, &none, &mapped), "mapping a staging buffer");
        var chunk = new StagingChunk { Resource = resource, Mapped = (byte*)mapped, Size = size };
        _allChunks.Add(chunk);
        return chunk;
    }

    private void DestroyChunk(StagingChunk chunk)
    {
        Com.Release(chunk.Resource);
        _allChunks.Remove(chunk);
    }

    // ---- command lists ----

    private FrameSlot TakeSlot()
    {
        if (_freeSlots.TryPop(out var reused))
        {
            _cx.Check(CommandAllocator.Reset(reused.Allocator), "resetting a command allocator");
            _cx.Check(Gfx.Reset(reused.List, reused.Allocator, null), "resetting a command list");
            reused.Views.Reset();
            reused.Samplers.Reset();
            return reused;
        }

        var slot = new FrameSlot();
        var iidAllocator = Iid.CommandAllocator;
        void* allocator = null;
        _cx.Check(Dev.CreateCommandAllocator(_cx.Device, CommandListType.Direct, &iidAllocator, &allocator), "creating a command allocator");
        slot.Allocator = allocator;
        var iidList = Iid.GraphicsCommandList;
        void* list = null;
        _cx.Check(Dev.CreateCommandList(_cx.Device, 0, CommandListType.Direct, allocator, null, &iidList, &list), "creating a command list");
        slot.List = list;
        slot.Views = new DescriptorRing(_cx, DescriptorHeapType.CbvSrvUav, ViewRingSize);
        slot.Samplers = new DescriptorRing(_cx, DescriptorHeapType.Sampler, SamplerRingSize);
        _allSlots.Add(slot);
        return slot;
    }

    /// <inheritdoc />
    public IBackendEncoder CreateEncoder(string? label)
    {
        _cx.ThrowIfLost();
        return new D3D12Encoder(this);
    }

    /// <summary>A command block for an encoder to record into: one a finished Frame handed back, or a new one the first time.</summary>
    internal CommandBlock RentCommandBlock()
    {
        lock (_freeBlocks)
        {
            return _freeBlocks.TryPop(out var block) ? block : new CommandBlock();
        }
    }

    private void ReturnCommandBlock(D3D12Encoder encoder)
    {
        if (encoder.Detach() is not { } block)
        {
            return;
        }

        block.Reset(RetainedCommandsPerBlock);
        lock (_freeBlocks)
        {
            _freeBlocks.Push(block);
        }
    }

    /// <inheritdoc />
    public void Submit(ReadOnlySpan<IBackendEncoder> encoders)
    {
        _cx.ThrowIfLost();
        lock (_sync)
        {
            foreach (var encoder in encoders)
            {
                if (encoder is not D3D12Encoder d3d12 || !ReferenceEquals(d3d12.Owner, this))
                {
                    throw new InvalidOperationException("A Command Encoder can only be submitted to the Backend that created it.");
                }

                _submitted.Add(d3d12);
            }
        }
    }

    // ---- ending a Frame ----

    /// <inheritdoc />
    public void EndFrame(ulong frameIndex)
    {
        _cx.ThrowIfLost();
        try
        {
            SubmitFrame(frameIndex);
            PollFrames(wait: false);
            while (_inFlight.Count > MaxFramesInFlight)
            {
                WaitForOldestFrame();
            }
        }
        catch (DeviceLostException)
        {
            FailAllReadbacks();
            throw;
        }
    }

    private void SubmitFrame(ulong frameIndex)
    {
        var frame = _freeRecords.TryPop(out var recycled) ? recycled : new FrameRecord();
        frame.Index = frameIndex;
        frame.FenceValue = 0;
        var writes = _headWrites;
        var encoders = _headEncoders;
        lock (_sync)
        {
            frame.Readbacks.AddRange(_frameReadbacks);
            frame.Chunks.AddRange(_frameChunks);
            writes.AddRange(_queueWrites);
            encoders.AddRange(_submitted);
            _frameReadbacks.Clear();
            _frameChunks.Clear();
            _queueWrites.Clear();
            _submitted.Clear();
            _currentChunk = null;
        }

        // The backbuffer this Frame rendered to, if any: it goes back to the present state after the Frame's last use and is presented once the Frame is on the queue.
        var backbuffer = TakeBackbuffer();
        frame.Slot = TakeSlot();
        var slot = frame.Slot;
        var translator = _translator ??= new D3D12Translator(this, _cx);
        try
        {
            translator.Begin(slot.List, slot.Views, slot.Samplers);
            translator.Head(writes);
            foreach (var encoder in encoders)
            {
                translator.Run(encoder);
            }

            translator.Tail(frame.Readbacks, backbuffer);
            _cx.Check(Gfx.Close(slot.List), "closing the Frame's command list");
        }
        catch
        {
            Discard(frame);
            throw;
        }
        finally
        {
            // What was recorded has been translated (or the Frame is lost): the blocks go back for the next Frame to record into.
            translator.End();
            foreach (var encoder in encoders)
            {
                ReturnCommandBlock(encoder);
            }

            writes.Clear();
            encoders.Clear();
        }

        var injected = _cx.Faults.TakeSubmit();
        if (injected is { } fault)
        {
            if (DxgiError.IsDeviceLost(fault))
            {
                // The Frame never ran, and never will: keep it so teardown reclaims what it holds.
                _inFlight.Enqueue(frame);
            }
            else
            {
                Discard(frame);
            }

            _cx.Check(fault, "submitting a Frame");
        }

        var lists = stackalloc void*[1];
        lists[0] = slot.List;
        CommandQueue.ExecuteCommandLists(_cx.Queue, 1, lists);
        frame.FenceValue = ++_cx.FenceValue;

        // Whatever happens next, the Frame is on the GPU's queue (or the device is lost, which is fatal): track it so teardown can reclaim its resources.
        _inFlight.Enqueue(frame);

        // The present is queued before the fence is signalled, so the Frame's fence covers the presentation too and a drained Backend can remake the swapchain. A failed present is
        // only acted on after the signal: the Frame must stay complete-able whatever the present said.
        var presented = backbuffer is null ? 0 : Present();
        _cx.Check(CommandQueue.Signal(_cx.Queue, _cx.Fence, frame.FenceValue), "submitting a Frame");
        HandlePresentResult(presented);
    }

    /// <summary>A Frame that never reached the GPU: its readbacks will never be answered, and what it holds goes back.</summary>
    private void Discard(FrameRecord frame)
    {
        foreach (var readback in frame.Readbacks)
        {
            readback.Target.Fail();
            Com.Release(readback.Resource);
        }

        frame.Readbacks.Clear();
        lock (_sync)
        {
            _freeChunks.AddRange(frame.Chunks);
        }

        // The list may or may not have been closed; closing a closed list is harmless, and TakeSlot resets it.
        Gfx.Close(frame.Slot.List);
        _freeSlots.Push(frame.Slot);
    }

    // ---- fences and completion ----

    private bool IsComplete(ulong value)
    {
        var completed = Fence.GetCompletedValue(_cx.Fence);
        if (completed == ulong.MaxValue)
        {
            // A fence returns the maximum value once its device has been removed.
            _cx.CheckRemoved("waiting for a Frame");
            throw new InvalidOperationException("The Direct3D 12 fence reported an invalid value.");
        }

        return completed >= value;
    }

    /// <summary>Retires every Frame whose fence has signalled, oldest first. With <paramref name="wait"/> it blocks until none is left.</summary>
    private void PollFrames(bool wait)
    {
        while (_inFlight.Count > 0)
        {
            var frame = _inFlight.Peek();
            if (wait)
            {
                WaitFence(frame.FenceValue);
            }
            else if (!IsComplete(frame.FenceValue))
            {
                return;
            }

            Retire(_inFlight.Dequeue());
        }
    }

    private void WaitForOldestFrame()
    {
        var frame = _inFlight.Peek();
        WaitFence(frame.FenceValue);
        Retire(_inFlight.Dequeue());
    }

    private void WaitFence(ulong value)
    {
        // A short spin catches a Frame the GPU is about to finish without a kernel wait.
        for (var spins = 0; spins < SpinsBeforeBlocking; spins++)
        {
            if (IsComplete(value))
            {
                return;
            }

            Thread.Sleep(0);
        }

        if (IsComplete(value))
        {
            return;
        }

        // Past that, block in the kernel until the fence reaches the value: the fence signals an event and the wait is on that event. Polling with Thread.Sleep(1) here overslept by up to a
        // whole timer tick (15.6 ms at the default Windows resolution), which showed as a p95/p99 tail in every GPU-bound Frame (showcase-demos ticket 11). The wait is bounded by
        // FenceWaitTimeout (a minute, as it was before that change): a GPU that never signals must not hang the process for good. A device that is removed signals the fence with the maximum
        // value and wakes the wait sooner, and IsComplete then reports the loss.
        var signalled = _fenceEvent ??= new ManualResetEvent(false);
        signalled.Reset();
        _cx.Check(Fence.SetEventOnCompletion(_cx.Fence, value, (void*)signalled.SafeWaitHandle.DangerousGetHandle()), "waiting for a Frame");
        Interlocked.Increment(ref _fenceBlockedWaits);
        if (!signalled.WaitOne(FenceWaitTimeout))
        {
            // The fence still holds a reference to the event, so it is not reused (nor disposed): a late signal must not be mistaken for the answer to a later wait.
            _fenceEvent = null;
            throw new InvalidOperationException($"The GPU did not finish a Frame within {FenceWaitTimeout.TotalSeconds:0.###} seconds.");
        }

        if (!IsComplete(value))
        {
            throw new InvalidOperationException("The Direct3D 12 fence woke before the GPU finished a Frame.");
        }
    }

    /// <summary>Waits for a fence value, as a Frame's wait does. A test seam: a value nothing will ever signal exercises the bounded wait without a hung GPU.</summary>
    internal void WaitFenceValueForTest(ulong value) => WaitFence(value);

    /// <summary>A Frame has finished on the GPU: answer its readbacks, recycle its command list, rings and staging memory, and count it complete.</summary>
    private void Retire(FrameRecord frame)
    {
        foreach (var readback in frame.Readbacks)
        {
            Complete(readback);
            Com.Release(readback.Resource);
        }

        _freeSlots.Push(frame.Slot);
        foreach (var chunk in frame.Chunks)
        {
            if (chunk.Size > RetainedChunkSize)
            {
                DestroyChunk(chunk);
            }
            else
            {
                lock (_sync)
                {
                    _freeChunks.Add(chunk);
                }
            }
        }

        Interlocked.Exchange(ref _completed, (long)frame.Index + 1);

        // The record and its lists are reused by the next Frame.
        frame.Readbacks.Clear();
        frame.Chunks.Clear();
        frame.Slot = null!;
        _freeRecords.Push(frame);
    }

    private void Complete(PendingReadback readback)
    {
        void* mapped = null;
        var range = new Bindings.D3D12.Range { Begin = 0, End = (nuint)readback.Size };
        _cx.Check(Resource.Map(readback.Resource, 0, &range, &mapped), "mapping a readback buffer");
        try
        {
            if (readback.SourceBuffer is not null)
            {
                readback.Target.Complete(new ReadOnlySpan<byte>(mapped, (int)readback.Size));
                return;
            }

            // Take the row padding out and lay the layers out one after the other, tightly packed.
            var rowBytes = (int)readback.RowBytes;
            var layers = readback.Footprints.Length;
            var data = new byte[layers * (int)readback.Rows * rowBytes];
            for (var layer = 0; layer < layers; layer++)
            {
                var footprint = readback.Footprints[layer];
                for (var row = 0; row < readback.Rows; row++)
                {
                    var from = new ReadOnlySpan<byte>((byte*)mapped + footprint.Offset + (ulong)row * footprint.Footprint.RowPitch, rowBytes);
                    from.CopyTo(data.AsSpan((layer * (int)readback.Rows + row) * rowBytes, rowBytes));
                }
            }

            readback.Target.Complete(data);
        }
        finally
        {
            var none = new Bindings.D3D12.Range();
            Resource.Unmap(readback.Resource, 0, &none);
        }
    }

    private void FailAllReadbacks()
    {
        foreach (var frame in _inFlight)
        {
            foreach (var readback in frame.Readbacks)
            {
                readback.Target.Fail();
            }
        }

        lock (_sync)
        {
            foreach (var readback in _frameReadbacks)
            {
                readback.Target.Fail();
            }
        }
    }

    /// <inheritdoc />
    public void WaitIdle()
    {
        _cx.ThrowIfLost();
        try
        {
            PollFrames(wait: true);
        }
        catch (DeviceLostException)
        {
            FailAllReadbacks();
            throw;
        }
    }

    // ---- teardown ----

    private void TearDownFrames()
    {
        // Readbacks that never finished will never be answered.
        FailAllReadbacks();
        foreach (var frame in _inFlight)
        {
            foreach (var readback in frame.Readbacks)
            {
                Com.Release(readback.Resource);
            }
        }

        _inFlight.Clear();
        _fenceEvent?.Dispose();
        _fenceEvent = null;
        foreach (var readback in _frameReadbacks)
        {
            Com.Release(readback.Resource);
        }

        _frameReadbacks.Clear();
        foreach (var slot in _allSlots)
        {
            slot.Views.Dispose();
            slot.Samplers.Dispose();
            Com.Release(slot.List);
            Com.Release(slot.Allocator);
        }

        _allSlots.Clear();
        _freeSlots.Clear();
        foreach (var chunk in _allChunks.ToArray())
        {
            DestroyChunk(chunk);
        }
    }
}
