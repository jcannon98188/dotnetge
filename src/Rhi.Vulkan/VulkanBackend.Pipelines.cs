using System;
using System.Linq;
using DotNetGE.Bindings.Vulkan;

namespace DotNetGE.Rhi.Vulkan;

public sealed unsafe partial class VulkanBackend
{
    /// <inheritdoc />
    public void CreateRenderPipeline(RenderPipelineHandle handle, RenderPipelineDescriptor descriptor)
    {
        _cx.ThrowIfLost();
        var layout = Get(_pipelineLayouts, descriptor.Layout.Value, "PipelineLayout");
        var vertexName = VulkanUtil.ZeroTerminated(descriptor.Vertex.EntryPoint);
        var fragmentName = descriptor.Fragment is { } f ? VulkanUtil.ZeroTerminated(f.EntryPoint) : [];

        var stages = new VkPipelineShaderStageCreateInfo[descriptor.Fragment is null ? 1 : 2];
        VkPipeline pipeline;
        fixed (byte* pVertexName = vertexName)
        fixed (byte* pFragmentName = fragmentName)
        {
            stages[0] = new VkPipelineShaderStageCreateInfo
            {
                sType = VkStructureType.VK_STRUCTURE_TYPE_PIPELINE_SHADER_STAGE_CREATE_INFO,
                stage = VkShaderStageFlagBits.VK_SHADER_STAGE_VERTEX_BIT,
                module = Get(_shaders, descriptor.Vertex.Module.Value, "ShaderModule").Module,
                pName = pVertexName,
            };
            if (descriptor.Fragment is { } fragment)
            {
                stages[1] = new VkPipelineShaderStageCreateInfo
                {
                    sType = VkStructureType.VK_STRUCTURE_TYPE_PIPELINE_SHADER_STAGE_CREATE_INFO,
                    stage = VkShaderStageFlagBits.VK_SHADER_STAGE_FRAGMENT_BIT,
                    module = Get(_shaders, fragment.Module.Value, "ShaderModule").Module,
                    pName = pFragmentName,
                };
            }

            // One vertex binding per slot, one attribute per declared attribute.
            var bindings = new VkVertexInputBindingDescription[descriptor.VertexBuffers.Count];
            var attributes = descriptor.VertexBuffers
                .SelectMany((buffer, slot) => buffer.Attributes.Select(a => new VkVertexInputAttributeDescription
                {
                    location = a.ShaderLocation,
                    binding = (uint)slot,
                    format = VulkanMapping.Vertex(a.Format),
                    offset = (uint)a.Offset,
                }))
                .ToArray();
            for (var slot = 0; slot < bindings.Length; slot++)
            {
                bindings[slot] = new VkVertexInputBindingDescription
                {
                    binding = (uint)slot,
                    stride = (uint)descriptor.VertexBuffers[slot].ArrayStride,
                    inputRate = VkVertexInputRate.VK_VERTEX_INPUT_RATE_VERTEX,
                };
            }

            var colorFormats = descriptor.ColorFormats.Select(VulkanMapping.Format).ToArray();
            var blends = new VkPipelineColorBlendAttachmentState[colorFormats.Length];
            for (var i = 0; i < blends.Length; i++)
            {
                blends[i] = BlendState(descriptor.Blend);
            }

            var hasDepth = descriptor.DepthFormat != TextureFormat.Undefined;
            var dynamicStates = stackalloc VkDynamicState[] { VkDynamicState.VK_DYNAMIC_STATE_VIEWPORT, VkDynamicState.VK_DYNAMIC_STATE_SCISSOR };

            fixed (VkVertexInputBindingDescription* pBindings = bindings)
            fixed (VkVertexInputAttributeDescription* pAttributes = attributes)
            fixed (VkFormat* pColorFormats = colorFormats)
            fixed (VkPipelineColorBlendAttachmentState* pBlends = blends)
            fixed (VkPipelineShaderStageCreateInfo* pStages = stages)
            {
                var vertexInput = new VkPipelineVertexInputStateCreateInfo
                {
                    sType = VkStructureType.VK_STRUCTURE_TYPE_PIPELINE_VERTEX_INPUT_STATE_CREATE_INFO,
                    vertexBindingDescriptionCount = (uint)bindings.Length,
                    pVertexBindingDescriptions = pBindings,
                    vertexAttributeDescriptionCount = (uint)attributes.Length,
                    pVertexAttributeDescriptions = pAttributes,
                };
                var inputAssembly = new VkPipelineInputAssemblyStateCreateInfo
                {
                    sType = VkStructureType.VK_STRUCTURE_TYPE_PIPELINE_INPUT_ASSEMBLY_STATE_CREATE_INFO,
                    topology = VulkanMapping.Topology(descriptor.Topology),
                };
                var viewport = new VkPipelineViewportStateCreateInfo
                {
                    sType = VkStructureType.VK_STRUCTURE_TYPE_PIPELINE_VIEWPORT_STATE_CREATE_INFO,
                    viewportCount = 1,
                    scissorCount = 1,
                };
                var raster = new VkPipelineRasterizationStateCreateInfo
                {
                    sType = VkStructureType.VK_STRUCTURE_TYPE_PIPELINE_RASTERIZATION_STATE_CREATE_INFO,
                    polygonMode = VkPolygonMode.VK_POLYGON_MODE_FILL,
                    cullMode = VulkanMapping.Cull(descriptor.CullMode),
                    // The viewport is flipped (see VulkanEncoder), so clip space has +Y up and Vulkan's winding is the one WebGPU's front face names.
                    frontFace = descriptor.FrontFace == FrontFace.Clockwise ? VkFrontFace.VK_FRONT_FACE_CLOCKWISE : VkFrontFace.VK_FRONT_FACE_COUNTER_CLOCKWISE,
                    depthBiasEnable = hasDepth && !descriptor.DepthBias.IsZero ? 1u : 0u,
                    depthBiasConstantFactor = descriptor.DepthBias.Constant,
                    depthBiasSlopeFactor = descriptor.DepthBias.SlopeScale,
                    depthBiasClamp = descriptor.DepthBias.Clamp,
                    lineWidth = 1f,
                };
                var multisample = new VkPipelineMultisampleStateCreateInfo
                {
                    sType = VkStructureType.VK_STRUCTURE_TYPE_PIPELINE_MULTISAMPLE_STATE_CREATE_INFO,
                    rasterizationSamples = VkSampleCountFlagBits.VK_SAMPLE_COUNT_1_BIT,
                };
                var depthStencil = new VkPipelineDepthStencilStateCreateInfo
                {
                    sType = VkStructureType.VK_STRUCTURE_TYPE_PIPELINE_DEPTH_STENCIL_STATE_CREATE_INFO,
                    depthTestEnable = hasDepth ? 1u : 0u,
                    depthWriteEnable = hasDepth && descriptor.DepthWriteEnabled ? 1u : 0u,
                    depthCompareOp = VkCompareOp.VK_COMPARE_OP_LESS,
                };
                var blend = new VkPipelineColorBlendStateCreateInfo
                {
                    sType = VkStructureType.VK_STRUCTURE_TYPE_PIPELINE_COLOR_BLEND_STATE_CREATE_INFO,
                    attachmentCount = (uint)blends.Length,
                    pAttachments = pBlends,
                };
                var dynamic = new VkPipelineDynamicStateCreateInfo
                {
                    sType = VkStructureType.VK_STRUCTURE_TYPE_PIPELINE_DYNAMIC_STATE_CREATE_INFO,
                    dynamicStateCount = 2,
                    pDynamicStates = dynamicStates,
                };
                var rendering = new VkPipelineRenderingCreateInfo
                {
                    sType = VkStructureType.VK_STRUCTURE_TYPE_PIPELINE_RENDERING_CREATE_INFO,
                    colorAttachmentCount = (uint)colorFormats.Length,
                    pColorAttachmentFormats = pColorFormats,
                    depthAttachmentFormat = hasDepth ? VulkanMapping.Format(descriptor.DepthFormat) : VkFormat.VK_FORMAT_UNDEFINED,
                };
                var info = new VkGraphicsPipelineCreateInfo
                {
                    sType = VkStructureType.VK_STRUCTURE_TYPE_GRAPHICS_PIPELINE_CREATE_INFO,
                    pNext = &rendering,
                    stageCount = (uint)stages.Length,
                    pStages = pStages,
                    pVertexInputState = &vertexInput,
                    pInputAssemblyState = &inputAssembly,
                    pViewportState = &viewport,
                    pRasterizationState = &raster,
                    pMultisampleState = &multisample,
                    pDepthStencilState = &depthStencil,
                    pColorBlendState = &blend,
                    pDynamicState = &dynamic,
                    layout = layout.Layout,
                };
                _cx.Check(Vk.vkCreateGraphicsPipelines(_cx.Device, default, 1, &info, null, &pipeline), "CreateRenderPipeline");
            }
        }

        _renderPipelines[handle.Value] = new PipelineEntry { Pipeline = pipeline, Layout = layout.Layout, GroupCount = layout.GroupCount };
    }

    /// <inheritdoc />
    public void DestroyRenderPipeline(RenderPipelineHandle handle)
    {
        if (_renderPipelines.TryRemove(handle.Value, out var entry))
        {
            Vk.vkDestroyPipeline(_cx.Device, entry.Pipeline, null);
        }
    }

    /// <inheritdoc />
    public void CreateComputePipeline(ComputePipelineHandle handle, ComputePipelineDescriptor descriptor)
    {
        _cx.ThrowIfLost();
        var layout = Get(_pipelineLayouts, descriptor.Layout.Value, "PipelineLayout");
        var name = VulkanUtil.ZeroTerminated(descriptor.Compute.EntryPoint);
        VkPipeline pipeline;
        fixed (byte* pName = name)
        {
            var info = new VkComputePipelineCreateInfo
            {
                sType = VkStructureType.VK_STRUCTURE_TYPE_COMPUTE_PIPELINE_CREATE_INFO,
                stage = new VkPipelineShaderStageCreateInfo
                {
                    sType = VkStructureType.VK_STRUCTURE_TYPE_PIPELINE_SHADER_STAGE_CREATE_INFO,
                    stage = VkShaderStageFlagBits.VK_SHADER_STAGE_COMPUTE_BIT,
                    module = Get(_shaders, descriptor.Compute.Module.Value, "ShaderModule").Module,
                    pName = pName,
                },
                layout = layout.Layout,
            };
            _cx.Check(Vk.vkCreateComputePipelines(_cx.Device, default, 1, &info, null, &pipeline), "CreateComputePipeline");
        }

        _computePipelines[handle.Value] = new PipelineEntry { Pipeline = pipeline, Layout = layout.Layout, GroupCount = layout.GroupCount };
    }

    /// <inheritdoc />
    public void DestroyComputePipeline(ComputePipelineHandle handle)
    {
        if (_computePipelines.TryRemove(handle.Value, out var entry))
        {
            Vk.vkDestroyPipeline(_cx.Device, entry.Pipeline, null);
        }
    }

    /// <inheritdoc />
    public bool IsPipelineReady(RenderPipelineHandle handle) => _renderPipelines.ContainsKey(handle.Value);

    /// <inheritdoc />
    public bool IsPipelineReady(ComputePipelineHandle handle) => _computePipelines.ContainsKey(handle.Value);

    /// <summary>The Vulkan blend state of a <see cref="BlendMode"/>, the same factors the WebGPU Backend's executor uses so both draw the same pixels.</summary>
    private static VkPipelineColorBlendAttachmentState BlendState(BlendMode mode)
    {
        const VkColorComponentFlagBits all = VkColorComponentFlagBits.VK_COLOR_COMPONENT_R_BIT | VkColorComponentFlagBits.VK_COLOR_COMPONENT_G_BIT
            | VkColorComponentFlagBits.VK_COLOR_COMPONENT_B_BIT | VkColorComponentFlagBits.VK_COLOR_COMPONENT_A_BIT;
        const VkBlendFactor one = VkBlendFactor.VK_BLEND_FACTOR_ONE;
        const VkBlendFactor zero = VkBlendFactor.VK_BLEND_FACTOR_ZERO;
        const VkBlendFactor srcAlpha = VkBlendFactor.VK_BLEND_FACTOR_SRC_ALPHA;
        const VkBlendFactor oneMinusSrcAlpha = VkBlendFactor.VK_BLEND_FACTOR_ONE_MINUS_SRC_ALPHA;
        var state = new VkPipelineColorBlendAttachmentState { colorWriteMask = all, colorBlendOp = VkBlendOp.VK_BLEND_OP_ADD, alphaBlendOp = VkBlendOp.VK_BLEND_OP_ADD };
        switch (mode)
        {
            case BlendMode.Alpha:
                state.blendEnable = 1;
                (state.srcColorBlendFactor, state.dstColorBlendFactor, state.srcAlphaBlendFactor, state.dstAlphaBlendFactor) = (srcAlpha, oneMinusSrcAlpha, one, oneMinusSrcAlpha);
                break;
            case BlendMode.Premultiplied:
                state.blendEnable = 1;
                (state.srcColorBlendFactor, state.dstColorBlendFactor, state.srcAlphaBlendFactor, state.dstAlphaBlendFactor) = (one, oneMinusSrcAlpha, one, oneMinusSrcAlpha);
                break;
            case BlendMode.Additive:
                state.blendEnable = 1;
                (state.srcColorBlendFactor, state.dstColorBlendFactor, state.srcAlphaBlendFactor, state.dstAlphaBlendFactor) = (srcAlpha, one, zero, one);
                break;
        }

        return state;
    }

    internal TextureEntry Texture(TextureHandle handle) => Get(_textures, handle.Value, "Texture");

    internal BufferEntry Buffer(BufferHandle handle) => Get(_buffers, handle.Value, "Buffer");

    internal VkDescriptorSet BindGroupSet(BindGroupHandle handle) => Get(_bindGroups, handle.Value, "BindGroup").Set;

    internal PipelineEntry RenderPipeline(RenderPipelineHandle handle) => Get(_renderPipelines, handle.Value, "RenderPipeline");

    internal PipelineEntry ComputePipeline(ComputePipelineHandle handle) => Get(_computePipelines, handle.Value, "ComputePipeline");
}
