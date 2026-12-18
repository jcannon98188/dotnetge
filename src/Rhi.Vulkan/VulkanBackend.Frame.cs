using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using DotNetGE.Bindings.Vulkan;

namespace DotNetGE.Rhi.Vulkan;

public sealed unsafe partial class VulkanBackend
{
    private const ulong MinimumChunkSize = 4UL * 1024 * 1024;
    private const ulong RetainedChunkSize = 16UL * 1024 * 1024;
    private const ulong StagingAlignment = 16;

    private readonly List<TextureEntry> _uninitialized = [];
    private readonly List<(VkBuffer Source, VkBuffer Destination, VkBufferCopy Region)> _bufferWrites = [];
    private readonly List<(VkBuffer Source, VkImage Destination, VkBufferImageCopy Region)> _textureWrites = [];
    private readonly List<(VkBuffer Source, VkBuffer Destination, VkBufferCopy Region)> _bufferReads = [];
    private readonly List<(VkImage Source, VkBuffer Destination, VkBufferImageCopy Region)> _textureReads = [];
    private readonly List<PendingReadback> _frameReadbacks = [];
    private readonly List<VkCommandBuffer> _submitted = [];
    private readonly List<CommandSlot> _frameSlots = [];
    private readonly List<StagingChunk> _frameChunks = [];
    private readonly List<StagingChunk> _freeChunks = [];
    private readonly List<StagingChunk> _allChunks = [];
    private readonly ConcurrentBag<CommandSlot> _freeSlots = [];
    private readonly List<CommandSlot> _allSlots = [];
    private readonly Queue<FrameRecord> _inFlight = new();
    private readonly Stack<VkFence> _freeFences = new();
    private StagingChunk? _currentChunk;
    private long _completed;

    /// <inheritdoc />
    public ulong CompletedFrameCount => (ulong)System.Threading.Interlocked.Read(ref _completed);

    private void InitializeFrames()
    {
    }

    // ---- queue writes and readbacks ----

    /// <inheritdoc />
    public void WriteBuffer(BufferHandle buffer, ulong offset, ReadOnlySpan<byte> data)
    {
        _cx.ThrowIfLost();
        var destination = Get(_buffers, buffer.Value, "Buffer");
        if (data.IsEmpty)
        {
            return;
        }

        lock (_sync)
        {
            var chunk = Stage((ulong)data.Length, out var at);
            data.CopyTo(new Span<byte>(chunk.Mapped + at, data.Length));
            _bufferWrites.Add((chunk.Buffer, destination.Buffer, new VkBufferCopy { srcOffset = at, dstOffset = offset, size = (ulong)data.Length }));
        }
    }

    /// <inheritdoc />
    public void WriteTexture(TextureHandle texture, TextureWriteRegion region, ReadOnlySpan<byte> data)
    {
        _cx.ThrowIfLost();
        var destination = Get(_textures, texture.Value, "Texture");
        // A row is a row of texels, or of 4x4 blocks for a BC format (the Device has checked the region is whole blocks or reaches the mip edge, where the last block is partial but stored whole).
        var rowBytes = (int)TextureFormats.RowBytes(destination.Format, region.Width);
        var rows = (int)TextureFormats.BlockRows(destination.Format, region.Height);
        var total = rowBytes * rows;
        if (total == 0)
        {
            return;
        }

        lock (_sync)
        {
            // The Game's rows may be padded; the copy takes them tightly packed.
            var chunk = Stage((ulong)total, out var at);
            var target = new Span<byte>(chunk.Mapped + at, total);
            for (var row = 0; row < rows; row++)
            {
                data.Slice(row * (int)region.BytesPerRow, rowBytes).CopyTo(target.Slice(row * rowBytes, rowBytes));
            }

            _textureWrites.Add((chunk.Buffer, destination.Image, new VkBufferImageCopy
            {
                bufferOffset = at,
                imageSubresource = new VkImageSubresourceLayers { aspectMask = VulkanMapping.Aspect(destination.IsDepth), mipLevel = region.MipLevel, baseArrayLayer = 0, layerCount = 1 },
                imageOffset = new VkOffset3D { x = (int)region.OriginX, y = (int)region.OriginY, z = 0 },
                imageExtent = new VkExtent3D { width = region.Width, height = region.Height, depth = 1 },
            }));
        }
    }

    /// <inheritdoc />
    public void ReadBuffer(BufferHandle buffer, ulong offset, ulong size, Readback readback)
    {
        _cx.ThrowIfLost();
        var source = Get(_buffers, buffer.Value, "Buffer");
        var pending = NewReadback(size, readback);
        lock (_sync)
        {
            _frameReadbacks.Add(pending);
            _bufferReads.Add((source.Buffer, pending.Buffer, new VkBufferCopy { srcOffset = offset, dstOffset = 0, size = size }));
        }
    }

    /// <inheritdoc />
    public void ReadTexture(TextureHandle texture, uint mipLevel, Readback readback)
    {
        _cx.ThrowIfLost();
        var source = Get(_textures, texture.Value, "Texture");
        var width = VulkanMapping.MipSize(source.Width, mipLevel);
        var height = VulkanMapping.MipSize(source.Height, mipLevel);
        var pending = NewReadback(TextureFormats.RowBytes(source.Format, width) * TextureFormats.BlockRows(source.Format, height) * source.Layers, readback);
        lock (_sync)
        {
            _frameReadbacks.Add(pending);
            _textureReads.Add((source.Image, pending.Buffer, new VkBufferImageCopy
            {
                imageSubresource = new VkImageSubresourceLayers { aspectMask = VulkanMapping.Aspect(source.IsDepth), mipLevel = mipLevel, baseArrayLayer = 0, layerCount = source.Layers },
                imageExtent = new VkExtent3D { width = width, height = height, depth = 1 },
            }));
        }
    }

    private PendingReadback NewReadback(ulong size, Readback readback)
    {
        var (buffer, memory) = _cx.CreateBuffer(size, VkBufferUsageFlagBits.VK_BUFFER_USAGE_TRANSFER_DST_BIT, hostVisible: true, "Readback");
        return new PendingReadback { Buffer = buffer, Memory = memory, Mapped = _cx.Map(memory, "Readback"), Size = (int)size, Target = readback };
    }

    // ---- staging ----

    private StagingChunk Stage(ulong size, out ulong offset)
    {
        var padded = (size + StagingAlignment - 1) & ~(StagingAlignment - 1);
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
        var (buffer, memory) = _cx.CreateBuffer(size, VkBufferUsageFlagBits.VK_BUFFER_USAGE_TRANSFER_SRC_BIT, hostVisible: true, "Staging");
        var chunk = new StagingChunk { Buffer = buffer, Memory = memory, Mapped = _cx.Map(memory, "Staging"), Size = size };
        _allChunks.Add(chunk);
        return chunk;
    }

    private void DestroyChunk(StagingChunk chunk)
    {
        Vk.vkDestroyBuffer(_cx.Device, chunk.Buffer, null);
        Vk.vkFreeMemory(_cx.Device, chunk.Memory, null);
        _allChunks.Remove(chunk);
    }

    // ---- command buffers ----

    private CommandSlot TakeSlot()
    {
        if (_freeSlots.TryTake(out var slot))
        {
            return slot;
        }

        var poolInfo = new VkCommandPoolCreateInfo { sType = VkStructureType.VK_STRUCTURE_TYPE_COMMAND_POOL_CREATE_INFO, queueFamilyIndex = _cx.QueueFamily };
        VkCommandPool pool;
        _cx.Check(Vk.vkCreateCommandPool(_cx.Device, &poolInfo, null, &pool), "creating a command pool");
        var allocate = new VkCommandBufferAllocateInfo
        {
            sType = VkStructureType.VK_STRUCTURE_TYPE_COMMAND_BUFFER_ALLOCATE_INFO,
            commandPool = pool,
            level = VkCommandBufferLevel.VK_COMMAND_BUFFER_LEVEL_PRIMARY,
            commandBufferCount = 1,
        };
        VkCommandBuffer buffer;
        _cx.Check(Vk.vkAllocateCommandBuffers(_cx.Device, &allocate, &buffer), "allocating a command buffer");
        slot = new CommandSlot { Pool = pool, Buffer = buffer };
        lock (_allSlots)
        {
            _allSlots.Add(slot);
        }

        return slot;
    }

    private void Begin(CommandSlot slot)
    {
        var begin = new VkCommandBufferBeginInfo
        {
            sType = VkStructureType.VK_STRUCTURE_TYPE_COMMAND_BUFFER_BEGIN_INFO,
            flags = VkCommandBufferUsageFlagBits.VK_COMMAND_BUFFER_USAGE_ONE_TIME_SUBMIT_BIT,
        };
        _cx.Check(Vk.vkBeginCommandBuffer(slot.Buffer, &begin), "beginning a command buffer");
    }

    /// <inheritdoc />
    public IBackendEncoder CreateEncoder(string? label)
    {
        _cx.ThrowIfLost();
        var slot = TakeSlot();
        Begin(slot);
        return new VulkanEncoder(this, slot);
    }

    /// <inheritdoc />
    public void Submit(ReadOnlySpan<IBackendEncoder> encoders)
    {
        _cx.ThrowIfLost();
        lock (_sync)
        {
            foreach (var encoder in encoders)
            {
                if (encoder is not VulkanEncoder vulkan || !ReferenceEquals(vulkan.Owner, this))
                {
                    throw new InvalidOperationException("A Command Encoder can only be submitted to the Backend that created it.");
                }

                _submitted.Add(vulkan.Slot.Buffer);
                _frameSlots.Add(vulkan.Slot);
            }
        }
    }

    internal static void FullBarrier(VkCommandBuffer commands) => Barrier(commands, null, 0);

    /// <summary>A full memory and execution dependency between everything before and everything after, optionally with image layout transitions.</summary>
    internal static void Barrier(VkCommandBuffer commands, VkImageMemoryBarrier2* images, int imageCount)
    {
        var memory = new VkMemoryBarrier2
        {
            sType = VkStructureType.VK_STRUCTURE_TYPE_MEMORY_BARRIER_2,
            srcStageMask = VkPipelineStageFlagBits2.VK_PIPELINE_STAGE_2_ALL_COMMANDS_BIT,
            srcAccessMask = VkAccessFlagBits2.VK_ACCESS_2_MEMORY_READ_BIT | VkAccessFlagBits2.VK_ACCESS_2_MEMORY_WRITE_BIT,
            dstStageMask = VkPipelineStageFlagBits2.VK_PIPELINE_STAGE_2_ALL_COMMANDS_BIT,
            dstAccessMask = VkAccessFlagBits2.VK_ACCESS_2_MEMORY_READ_BIT | VkAccessFlagBits2.VK_ACCESS_2_MEMORY_WRITE_BIT,
        };
        var dependency = new VkDependencyInfo
        {
            sType = VkStructureType.VK_STRUCTURE_TYPE_DEPENDENCY_INFO,
            memoryBarrierCount = 1,
            pMemoryBarriers = &memory,
            imageMemoryBarrierCount = (uint)imageCount,
            pImageMemoryBarriers = images,
        };
        Vk.vkCmdPipelineBarrier2(commands, &dependency);
    }

    private static VkImageMemoryBarrier2 Transition(VkImage image, VkImageAspectFlagBits aspect, uint mips, uint layers, VkImageLayout from, VkImageLayout to) => new()
    {
        sType = VkStructureType.VK_STRUCTURE_TYPE_IMAGE_MEMORY_BARRIER_2,
        srcStageMask = VkPipelineStageFlagBits2.VK_PIPELINE_STAGE_2_ALL_COMMANDS_BIT,
        srcAccessMask = VkAccessFlagBits2.VK_ACCESS_2_MEMORY_READ_BIT | VkAccessFlagBits2.VK_ACCESS_2_MEMORY_WRITE_BIT,
        dstStageMask = VkPipelineStageFlagBits2.VK_PIPELINE_STAGE_2_ALL_COMMANDS_BIT,
        dstAccessMask = VkAccessFlagBits2.VK_ACCESS_2_MEMORY_READ_BIT | VkAccessFlagBits2.VK_ACCESS_2_MEMORY_WRITE_BIT,
        oldLayout = from,
        newLayout = to,
        srcQueueFamilyIndex = Vk.VK_QUEUE_FAMILY_IGNORED,
        dstQueueFamilyIndex = Vk.VK_QUEUE_FAMILY_IGNORED,
        image = image,
        subresourceRange = new VkImageSubresourceRange { aspectMask = aspect, baseMipLevel = 0, levelCount = mips, baseArrayLayer = 0, layerCount = layers },
    };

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
        var frame = new FrameRecord { Index = frameIndex };
        var commands = new List<VkCommandBufferSubmitInfo>();
        lock (_sync)
        {
            frame.Readbacks.AddRange(_frameReadbacks);
            frame.Chunks.AddRange(_frameChunks);
            frame.Slots.AddRange(_frameSlots);
            _frameReadbacks.Clear();
            _frameChunks.Clear();
            _frameSlots.Clear();
            _currentChunk = null;

            var head = BuildHead(frame);
            if (head is { } h)
            {
                commands.Add(CommandInfo(h));
            }

            foreach (var buffer in _submitted)
            {
                commands.Add(CommandInfo(buffer));
            }

            _submitted.Clear();
            var tail = BuildTail(frame);
            if (tail is { } t)
            {
                commands.Add(CommandInfo(t));
            }
        }

        frame.Fence = TakeFence();
        var acquired = _acquired;
        var waitInfo = new VkSemaphoreSubmitInfo
        {
            sType = VkStructureType.VK_STRUCTURE_TYPE_SEMAPHORE_SUBMIT_INFO,
            stageMask = VkPipelineStageFlagBits2.VK_PIPELINE_STAGE_2_ALL_COMMANDS_BIT,
        };
        var signalInfo = waitInfo;
        if (acquired is { } image)
        {
            waitInfo.semaphore = image.AcquireSemaphore;
            signalInfo.semaphore = _renderFinished[image.Index];
        }

        var commandArray = commands.ToArray();
        VkResult result;
        fixed (VkCommandBufferSubmitInfo* pCommands = commandArray)
        {
            var submit = new VkSubmitInfo2
            {
                sType = VkStructureType.VK_STRUCTURE_TYPE_SUBMIT_INFO_2,
                commandBufferInfoCount = (uint)commandArray.Length,
                pCommandBufferInfos = pCommands,
                waitSemaphoreInfoCount = acquired is null ? 0u : 1u,
                pWaitSemaphoreInfos = &waitInfo,
                signalSemaphoreInfoCount = acquired is null ? 0u : 1u,
                pSignalSemaphoreInfos = &signalInfo,
            };
            result = _cx.Faults.TakeSubmit() ?? Vk.vkQueueSubmit2(_cx.Queue, 1, &submit, frame.Fence);
        }

        // Whatever happens next, the Frame is on the GPU's queue (or the device is lost, which is fatal): track it so teardown can reclaim its resources.
        _inFlight.Enqueue(frame);
        _cx.Check(result, "submitting a Frame");
        if (acquired is not null)
        {
            Present();
        }
    }

    private static VkCommandBufferSubmitInfo CommandInfo(VkCommandBuffer buffer) =>
        new() { sType = VkStructureType.VK_STRUCTURE_TYPE_COMMAND_BUFFER_SUBMIT_INFO, commandBuffer = buffer };

    /// <summary>The first command buffer of a Frame: a dependency on earlier Frames, the first-use layout transitions, and the staged Queue writes in call order. Null when the Frame has none.</summary>
    private VkCommandBuffer? BuildHead(FrameRecord frame)
    {
        var acquired = _acquired;
        if (_uninitialized.Count == 0 && _bufferWrites.Count == 0 && _textureWrites.Count == 0 && acquired is null)
        {
            return null;
        }

        var slot = TakeSlot();
        frame.Slots.Add(slot);
        Begin(slot);
        var transitions = new List<VkImageMemoryBarrier2>();
        foreach (var texture in _uninitialized)
        {
            transitions.Add(Transition(texture.Image, VulkanMapping.Aspect(texture.IsDepth), texture.Mips, texture.Layers, VkImageLayout.VK_IMAGE_LAYOUT_UNDEFINED, VkImageLayout.VK_IMAGE_LAYOUT_GENERAL));
        }

        _uninitialized.Clear();
        if (acquired is { } image)
        {
            transitions.Add(Transition(_swapchainImages[image.Index], VkImageAspectFlagBits.VK_IMAGE_ASPECT_COLOR_BIT, 1, 1, VkImageLayout.VK_IMAGE_LAYOUT_UNDEFINED, VkImageLayout.VK_IMAGE_LAYOUT_GENERAL));
        }

        var transitionArray = transitions.ToArray();
        fixed (VkImageMemoryBarrier2* pTransitions = transitionArray)
        {
            Barrier(slot.Buffer, pTransitions, transitionArray.Length);
        }

        foreach (var (source, destination, region) in _bufferWrites)
        {
            var copy = region;
            Vk.vkCmdCopyBuffer(slot.Buffer, source, destination, 1, &copy);
            FullBarrier(slot.Buffer);
        }

        foreach (var (source, destination, region) in _textureWrites)
        {
            var copy = region;
            Vk.vkCmdCopyBufferToImage(slot.Buffer, source, destination, VkImageLayout.VK_IMAGE_LAYOUT_GENERAL, 1, &copy);
            FullBarrier(slot.Buffer);
        }

        _bufferWrites.Clear();
        _textureWrites.Clear();
        _cx.Check(Vk.vkEndCommandBuffer(slot.Buffer), "ending the head command buffer");
        return slot.Buffer;
    }

    /// <summary>The last command buffer of a Frame: the readback copies, then the swapchain image's move to the presentable layout. Null when the Frame has neither.</summary>
    private VkCommandBuffer? BuildTail(FrameRecord frame)
    {
        var acquired = _acquired;
        if (_bufferReads.Count == 0 && _textureReads.Count == 0 && acquired is null)
        {
            return null;
        }

        var slot = TakeSlot();
        frame.Slots.Add(slot);
        Begin(slot);
        FullBarrier(slot.Buffer);
        foreach (var (source, destination, region) in _bufferReads)
        {
            var copy = region;
            Vk.vkCmdCopyBuffer(slot.Buffer, source, destination, 1, &copy);
        }

        foreach (var (source, destination, region) in _textureReads)
        {
            var copy = region;
            Vk.vkCmdCopyImageToBuffer(slot.Buffer, source, VkImageLayout.VK_IMAGE_LAYOUT_GENERAL, destination, 1, &copy);
        }

        _bufferReads.Clear();
        _textureReads.Clear();
        if (acquired is { } image)
        {
            var present = Transition(_swapchainImages[image.Index], VkImageAspectFlagBits.VK_IMAGE_ASPECT_COLOR_BIT, 1, 1, VkImageLayout.VK_IMAGE_LAYOUT_GENERAL, VkImageLayout.VK_IMAGE_LAYOUT_PRESENT_SRC_KHR);
            Barrier(slot.Buffer, &present, 1);
        }
        else
        {
            FullBarrier(slot.Buffer);
        }

        _cx.Check(Vk.vkEndCommandBuffer(slot.Buffer), "ending the tail command buffer");
        return slot.Buffer;
    }

    // ---- fences and completion ----

    private VkFence TakeFence()
    {
        if (_freeFences.Count > 0)
        {
            return _freeFences.Pop();
        }

        var info = new VkFenceCreateInfo { sType = VkStructureType.VK_STRUCTURE_TYPE_FENCE_CREATE_INFO };
        VkFence fence;
        _cx.Check(Vk.vkCreateFence(_cx.Device, &info, null, &fence), "creating a fence");
        return fence;
    }

    /// <summary>Retires every Frame whose fence has signalled, oldest first. With <paramref name="wait"/> it blocks until none is left.</summary>
    private void PollFrames(bool wait)
    {
        while (_inFlight.Count > 0)
        {
            var frame = _inFlight.Peek();
            if (wait)
            {
                WaitFence(frame.Fence);
            }
            else
            {
                var status = Vk.vkGetFenceStatus(_cx.Device, frame.Fence);
                if (status == VkResult.VK_NOT_READY)
                {
                    return;
                }

                _cx.Check(status, "polling a Frame's fence");
            }

            Retire(_inFlight.Dequeue());
        }
    }

    private void WaitForOldestFrame()
    {
        var frame = _inFlight.Peek();
        WaitFence(frame.Fence);
        Retire(_inFlight.Dequeue());
    }

    private void WaitFence(VkFence fence)
    {
        const ulong OneSecond = 1_000_000_000;
        for (var attempt = 0; attempt < 60; attempt++)
        {
            var fenceCopy = fence;
            var result = Vk.vkWaitForFences(_cx.Device, 1, &fenceCopy, 1, OneSecond);
            if (result != VkResult.VK_TIMEOUT)
            {
                _cx.Check(result, "waiting for a Frame");
                return;
            }
        }

        throw new InvalidOperationException("The GPU did not finish a Frame within a minute.");
    }

    /// <summary>A Frame has finished on the GPU: answer its readbacks, recycle its command pools, staging memory and fence, and count it complete.</summary>
    private void Retire(FrameRecord frame)
    {
        foreach (var readback in frame.Readbacks)
        {
            readback.Target.Complete(new ReadOnlySpan<byte>(readback.Mapped, readback.Size));
            DestroyReadbackBuffer(readback);
        }

        foreach (var slot in frame.Slots)
        {
            Vk.vkResetCommandPool(_cx.Device, slot.Pool, 0);
            _freeSlots.Add(slot);
        }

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

        var fence = frame.Fence;
        Vk.vkResetFences(_cx.Device, 1, &fence);
        _freeFences.Push(frame.Fence);
        System.Threading.Interlocked.Exchange(ref _completed, (long)frame.Index + 1);
    }

    private void DestroyReadbackBuffer(PendingReadback readback)
    {
        Vk.vkDestroyBuffer(_cx.Device, readback.Buffer, null);
        Vk.vkFreeMemory(_cx.Device, readback.Memory, null);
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
                DestroyReadbackBuffer(readback);
            }

            Vk.vkDestroyFence(_cx.Device, frame.Fence, null);
        }

        _inFlight.Clear();
        foreach (var readback in _frameReadbacks)
        {
            DestroyReadbackBuffer(readback);
        }

        _frameReadbacks.Clear();
        foreach (var fence in _freeFences)
        {
            Vk.vkDestroyFence(_cx.Device, fence, null);
        }

        _freeFences.Clear();
        foreach (var slot in _allSlots)
        {
            Vk.vkDestroyCommandPool(_cx.Device, slot.Pool, null);
        }

        _allSlots.Clear();
        foreach (var chunk in _allChunks.ToArray())
        {
            DestroyChunk(chunk);
        }
    }
}
