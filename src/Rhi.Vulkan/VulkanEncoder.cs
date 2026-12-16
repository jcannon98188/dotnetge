using System;
using DotNetGE.Bindings.Vulkan;

namespace DotNetGE.Rhi.Vulkan;

/// <summary>
/// Records one Command Encoder's work into its own command buffer. Passes use dynamic rendering with every image in the <c>GENERAL</c> layout; every copy, dispatch
/// and pass ends with a full memory barrier, so each command sees all the writes before it. Bind groups are bound lazily, on the first draw or dispatch after they
/// or the pipeline changed, because a bind group may be set before the pipeline whose layout it binds against.
/// </summary>
internal sealed unsafe class VulkanEncoder : IBackendEncoder
{
    private sealed class PendingGroup
    {
        public VkDescriptorSet Set;
        public uint[] DynamicOffsets = [];
        public bool Bound;
    }

    private readonly VkCommandBuffer _commands;
    private PendingGroup?[] _groups = new PendingGroup?[8];
    private PipelineEntry? _pipeline;
    private VkPipelineBindPoint _bindPoint;

    public VulkanEncoder(VulkanBackend owner, CommandSlot slot)
    {
        Owner = owner;
        Slot = slot;
        _commands = slot.Buffer;
    }

    public VulkanBackend Owner { get; }

    public CommandSlot Slot { get; }

    public void BeginRenderPass(RenderPassDescriptor descriptor)
    {
        var count = descriptor.ColorAttachments.Count;
        var colors = new VkRenderingAttachmentInfo[count];
        uint width = 0;
        uint height = 0;
        for (var i = 0; i < count; i++)
        {
            var attachment = descriptor.ColorAttachments[i];
            var texture = Owner.Texture(attachment.Texture);
            width = texture.Width;
            height = texture.Height;
            var clear = new VkClearValue();
            clear.color.float32[0] = attachment.ClearValue.R;
            clear.color.float32[1] = attachment.ClearValue.G;
            clear.color.float32[2] = attachment.ClearValue.B;
            clear.color.float32[3] = attachment.ClearValue.A;
            colors[i] = Attachment(texture, attachment.LoadOp, attachment.StoreOp, clear);
        }

        VkRenderingAttachmentInfo depthInfo = default;
        if (descriptor.Depth is { } depth)
        {
            var texture = Owner.Texture(depth.Texture);
            width = texture.Width;
            height = texture.Height;
            var clear = new VkClearValue();
            clear.depthStencil.depth = depth.ClearDepth;
            depthInfo = Attachment(texture, depth.LoadOp, depth.StoreOp, clear);
        }

        fixed (VkRenderingAttachmentInfo* pColors = colors)
        {
            var info = new VkRenderingInfo
            {
                sType = VkStructureType.VK_STRUCTURE_TYPE_RENDERING_INFO,
                renderArea = new VkRect2D { extent = new VkExtent2D { width = width, height = height } },
                layerCount = 1,
                colorAttachmentCount = (uint)count,
                pColorAttachments = pColors,
                pDepthAttachment = descriptor.Depth is null ? null : &depthInfo,
            };
            Vk.vkCmdBeginRendering(_commands, &info);
        }

        // The viewport is flipped (a negative height) so clip space has +Y up, as in WebGPU, whatever the pipeline's shaders were written against.
        var viewport = new VkViewport { x = 0, y = height, width = width, height = -(float)height, minDepth = 0, maxDepth = 1 };
        Vk.vkCmdSetViewport(_commands, 0, 1, &viewport);
        var scissor = new VkRect2D { extent = new VkExtent2D { width = width, height = height } };
        Vk.vkCmdSetScissor(_commands, 0, 1, &scissor);
    }

    private static VkRenderingAttachmentInfo Attachment(TextureEntry texture, LoadOp load, StoreOp store, VkClearValue clear) => new()
    {
        sType = VkStructureType.VK_STRUCTURE_TYPE_RENDERING_ATTACHMENT_INFO,
        imageView = texture.AttachView,
        imageLayout = VkImageLayout.VK_IMAGE_LAYOUT_GENERAL,
        loadOp = load == LoadOp.Clear ? VkAttachmentLoadOp.VK_ATTACHMENT_LOAD_OP_CLEAR : VkAttachmentLoadOp.VK_ATTACHMENT_LOAD_OP_LOAD,
        storeOp = store == StoreOp.Store ? VkAttachmentStoreOp.VK_ATTACHMENT_STORE_OP_STORE : VkAttachmentStoreOp.VK_ATTACHMENT_STORE_OP_DONT_CARE,
        clearValue = clear,
    };

    public void EndRenderPass()
    {
        Vk.vkCmdEndRendering(_commands);
        VulkanBackend.FullBarrier(_commands);
        _pipeline = null;
    }

    public void BeginComputePass(string? label)
    {
    }

    public void EndComputePass()
    {
        VulkanBackend.FullBarrier(_commands);
        _pipeline = null;
    }

    public void SetPipeline(RenderPipelineHandle pipeline)
    {
        SetPipeline(Owner.RenderPipeline(pipeline), VkPipelineBindPoint.VK_PIPELINE_BIND_POINT_GRAPHICS);
    }

    public void SetPipeline(ComputePipelineHandle pipeline)
    {
        SetPipeline(Owner.ComputePipeline(pipeline), VkPipelineBindPoint.VK_PIPELINE_BIND_POINT_COMPUTE);
    }

    private void SetPipeline(PipelineEntry entry, VkPipelineBindPoint bindPoint)
    {
        if (_pipeline is null || _pipeline.Layout.Handle != entry.Layout.Handle)
        {
            foreach (var group in _groups)
            {
                if (group is not null)
                {
                    group.Bound = false;
                }
            }
        }

        _pipeline = entry;
        _bindPoint = bindPoint;
        Vk.vkCmdBindPipeline(_commands, bindPoint, entry.Pipeline);
    }

    public void SetBindGroup(uint index, BindGroupHandle group, ReadOnlySpan<uint> dynamicOffsets)
    {
        if (index >= _groups.Length)
        {
            Array.Resize(ref _groups, (int)index + 1);
        }

        _groups[index] = new PendingGroup { Set = Owner.BindGroupSet(group), DynamicOffsets = dynamicOffsets.ToArray() };
    }

    public void SetVertexBuffer(uint slot, BufferHandle buffer, ulong offset, ulong size)
    {
        var vulkanBuffer = Owner.Buffer(buffer).Buffer;
        Vk.vkCmdBindVertexBuffers(_commands, slot, 1, &vulkanBuffer, &offset);
    }

    public void SetIndexBuffer(BufferHandle buffer, IndexFormat format, ulong offset, ulong size) =>
        Vk.vkCmdBindIndexBuffer(_commands, Owner.Buffer(buffer).Buffer, offset, VulkanMapping.Index(format));

    // With the validation layer off a draw or dispatch can arrive without a pipeline (the Device forwards commands unchecked): there is nothing to run, so it is skipped.
    public void Draw(uint vertexCount, uint instanceCount, uint firstVertex, uint firstInstance)
    {
        if (BindPending())
        {
            Vk.vkCmdDraw(_commands, vertexCount, instanceCount, firstVertex, firstInstance);
        }
    }

    public void DrawIndexed(uint indexCount, uint instanceCount, uint firstIndex, int baseVertex, uint firstInstance)
    {
        if (BindPending())
        {
            Vk.vkCmdDrawIndexed(_commands, indexCount, instanceCount, firstIndex, baseVertex, firstInstance);
        }
    }

    public void Dispatch(uint x, uint y, uint z)
    {
        if (!BindPending())
        {
            return;
        }

        Vk.vkCmdDispatch(_commands, x, y, z);

        // WebGPU orders the dispatches of one pass: each sees the storage writes of the one before.
        VulkanBackend.FullBarrier(_commands);
    }

    public void CopyBufferToBuffer(BufferHandle source, ulong sourceOffset, BufferHandle destination, ulong destinationOffset, ulong size)
    {
        var region = new VkBufferCopy { srcOffset = sourceOffset, dstOffset = destinationOffset, size = size };
        Vk.vkCmdCopyBuffer(_commands, Owner.Buffer(source).Buffer, Owner.Buffer(destination).Buffer, 1, &region);
        VulkanBackend.FullBarrier(_commands);
    }

    public void Finish() => Owner.Context.Check(Vk.vkEndCommandBuffer(_commands), "finishing a Command Encoder");

    /// <summary>Binds the bind groups that were set, or invalidated by a pipeline change, since the last draw or dispatch.</summary>
    private bool BindPending()
    {
        if (_pipeline is not { } pipeline)
        {
            return false;
        }

        var count = Math.Min(pipeline.GroupCount, _groups.Length);
        for (var i = 0; i < count; i++)
        {
            var group = _groups[i];
            if (group is null || group.Bound)
            {
                continue;
            }

            var set = group.Set;
            fixed (uint* offsets = group.DynamicOffsets)
            {
                Vk.vkCmdBindDescriptorSets(_commands, _bindPoint, pipeline.Layout, (uint)i, 1, &set, (uint)group.DynamicOffsets.Length, offsets);
            }

            group.Bound = true;
        }

        return true;
    }
}
