using System;
using DotNetGE.Bindings.Vulkan;

namespace DotNetGE.Rhi.Vulkan;

/// <summary>The translation tables between RHI enums and Vulkan's.</summary>
internal static class VulkanMapping
{
    /// <summary>The Vulkan format of a texture format. Both depth formats are 32-bit float depth: <see cref="TextureFormat.Depth24Plus"/> is "at least 24 bits".</summary>
    public static VkFormat Format(TextureFormat format) => format switch
    {
        TextureFormat.R8Unorm => VkFormat.VK_FORMAT_R8_UNORM,
        TextureFormat.Rg8Unorm => VkFormat.VK_FORMAT_R8G8_UNORM,
        TextureFormat.Rgba8Unorm => VkFormat.VK_FORMAT_R8G8B8A8_UNORM,
        TextureFormat.Rgba8UnormSrgb => VkFormat.VK_FORMAT_R8G8B8A8_SRGB,
        TextureFormat.Bgra8Unorm => VkFormat.VK_FORMAT_B8G8R8A8_UNORM,
        TextureFormat.Bgra8UnormSrgb => VkFormat.VK_FORMAT_B8G8R8A8_SRGB,
        TextureFormat.R16Float => VkFormat.VK_FORMAT_R16_SFLOAT,
        TextureFormat.Rgba16Float => VkFormat.VK_FORMAT_R16G16B16A16_SFLOAT,
        TextureFormat.R32Float => VkFormat.VK_FORMAT_R32_SFLOAT,
        TextureFormat.Rgba32Float => VkFormat.VK_FORMAT_R32G32B32A32_SFLOAT,
        TextureFormat.Depth24Plus or TextureFormat.Depth32Float => VkFormat.VK_FORMAT_D32_SFLOAT,
        TextureFormat.Bc1RgbaUnorm => VkFormat.VK_FORMAT_BC1_RGBA_UNORM_BLOCK,
        TextureFormat.Bc1RgbaUnormSrgb => VkFormat.VK_FORMAT_BC1_RGBA_SRGB_BLOCK,
        TextureFormat.Bc3RgbaUnorm => VkFormat.VK_FORMAT_BC3_UNORM_BLOCK,
        TextureFormat.Bc3RgbaUnormSrgb => VkFormat.VK_FORMAT_BC3_SRGB_BLOCK,
        TextureFormat.Bc4RUnorm => VkFormat.VK_FORMAT_BC4_UNORM_BLOCK,
        TextureFormat.Bc5RgUnorm => VkFormat.VK_FORMAT_BC5_UNORM_BLOCK,
        TextureFormat.Bc7RgbaUnorm => VkFormat.VK_FORMAT_BC7_UNORM_BLOCK,
        TextureFormat.Bc7RgbaUnormSrgb => VkFormat.VK_FORMAT_BC7_SRGB_BLOCK,
        _ => throw new ArgumentOutOfRangeException(nameof(format), format, "Not a texture format the Vulkan Backend supports."),
    };

    /// <summary>The RHI format of a swapchain format, or <see cref="TextureFormat.Undefined"/> when the Backend cannot present in it.</summary>
    public static TextureFormat Presentable(VkFormat format) => format switch
    {
        VkFormat.VK_FORMAT_B8G8R8A8_UNORM => TextureFormat.Bgra8Unorm,
        VkFormat.VK_FORMAT_B8G8R8A8_SRGB => TextureFormat.Bgra8UnormSrgb,
        VkFormat.VK_FORMAT_R8G8B8A8_UNORM => TextureFormat.Rgba8Unorm,
        VkFormat.VK_FORMAT_R8G8B8A8_SRGB => TextureFormat.Rgba8UnormSrgb,
        _ => TextureFormat.Undefined,
    };

    public static VkFormat Vertex(VertexFormat format) => format switch
    {
        VertexFormat.Float32 => VkFormat.VK_FORMAT_R32_SFLOAT,
        VertexFormat.Float32x2 => VkFormat.VK_FORMAT_R32G32_SFLOAT,
        VertexFormat.Float32x3 => VkFormat.VK_FORMAT_R32G32B32_SFLOAT,
        VertexFormat.Float32x4 => VkFormat.VK_FORMAT_R32G32B32A32_SFLOAT,
        VertexFormat.Uint32 => VkFormat.VK_FORMAT_R32_UINT,
        VertexFormat.Unorm8x4 => VkFormat.VK_FORMAT_R8G8B8A8_UNORM,
        _ => throw new ArgumentOutOfRangeException(nameof(format), format, "Not a vertex format the Vulkan Backend supports."),
    };

    public static VkCullModeFlagBits Cull(CullMode mode) => mode switch
    {
        CullMode.Front => VkCullModeFlagBits.VK_CULL_MODE_FRONT_BIT,
        CullMode.Back => VkCullModeFlagBits.VK_CULL_MODE_BACK_BIT,
        _ => VkCullModeFlagBits.VK_CULL_MODE_NONE,
    };

    public static VkPrimitiveTopology Topology(PrimitiveTopology topology) => topology switch
    {
        PrimitiveTopology.TriangleList => VkPrimitiveTopology.VK_PRIMITIVE_TOPOLOGY_TRIANGLE_LIST,
        PrimitiveTopology.TriangleStrip => VkPrimitiveTopology.VK_PRIMITIVE_TOPOLOGY_TRIANGLE_STRIP,
        PrimitiveTopology.LineList => VkPrimitiveTopology.VK_PRIMITIVE_TOPOLOGY_LINE_LIST,
        PrimitiveTopology.LineStrip => VkPrimitiveTopology.VK_PRIMITIVE_TOPOLOGY_LINE_STRIP,
        PrimitiveTopology.PointList => VkPrimitiveTopology.VK_PRIMITIVE_TOPOLOGY_POINT_LIST,
        _ => throw new ArgumentOutOfRangeException(nameof(topology), topology, "Not a primitive topology."),
    };

    public static VkSamplerAddressMode Address(AddressMode mode) => mode switch
    {
        AddressMode.Repeat => VkSamplerAddressMode.VK_SAMPLER_ADDRESS_MODE_REPEAT,
        AddressMode.MirrorRepeat => VkSamplerAddressMode.VK_SAMPLER_ADDRESS_MODE_MIRRORED_REPEAT,
        _ => VkSamplerAddressMode.VK_SAMPLER_ADDRESS_MODE_CLAMP_TO_EDGE,
    };

    public static VkFilter Filter(FilterMode mode) => mode == FilterMode.Linear ? VkFilter.VK_FILTER_LINEAR : VkFilter.VK_FILTER_NEAREST;

    public static VkSamplerMipmapMode MipmapMode(FilterMode mode) =>
        mode == FilterMode.Linear ? VkSamplerMipmapMode.VK_SAMPLER_MIPMAP_MODE_LINEAR : VkSamplerMipmapMode.VK_SAMPLER_MIPMAP_MODE_NEAREST;

    /// <summary>Buffer usage. Every buffer is also a copy source and destination, so a Queue write or a readback on a buffer the Game did not mark never reaches an invalid Vulkan call.</summary>
    public static VkBufferUsageFlagBits BufferUsage(BufferUsage usage)
    {
        var flags = VkBufferUsageFlagBits.VK_BUFFER_USAGE_TRANSFER_SRC_BIT | VkBufferUsageFlagBits.VK_BUFFER_USAGE_TRANSFER_DST_BIT;
        if ((usage & Rhi.BufferUsage.Index) != 0)
        {
            flags |= VkBufferUsageFlagBits.VK_BUFFER_USAGE_INDEX_BUFFER_BIT;
        }

        if ((usage & Rhi.BufferUsage.Vertex) != 0)
        {
            flags |= VkBufferUsageFlagBits.VK_BUFFER_USAGE_VERTEX_BUFFER_BIT;
        }

        if ((usage & Rhi.BufferUsage.Uniform) != 0)
        {
            flags |= VkBufferUsageFlagBits.VK_BUFFER_USAGE_UNIFORM_BUFFER_BIT;
        }

        if ((usage & Rhi.BufferUsage.Storage) != 0)
        {
            flags |= VkBufferUsageFlagBits.VK_BUFFER_USAGE_STORAGE_BUFFER_BIT;
        }

        return flags;
    }

    /// <summary>Image usage. Every texture is also a copy source and destination, for the same reason as buffers.</summary>
    public static VkImageUsageFlagBits ImageUsage(TextureUsage usage, bool depth)
    {
        var flags = VkImageUsageFlagBits.VK_IMAGE_USAGE_TRANSFER_SRC_BIT | VkImageUsageFlagBits.VK_IMAGE_USAGE_TRANSFER_DST_BIT;
        if ((usage & TextureUsage.TextureBinding) != 0)
        {
            flags |= VkImageUsageFlagBits.VK_IMAGE_USAGE_SAMPLED_BIT;
        }

        if ((usage & TextureUsage.StorageBinding) != 0)
        {
            flags |= VkImageUsageFlagBits.VK_IMAGE_USAGE_STORAGE_BIT;
        }

        if ((usage & TextureUsage.RenderAttachment) != 0)
        {
            flags |= depth ? VkImageUsageFlagBits.VK_IMAGE_USAGE_DEPTH_STENCIL_ATTACHMENT_BIT : VkImageUsageFlagBits.VK_IMAGE_USAGE_COLOR_ATTACHMENT_BIT;
        }

        return flags;
    }

    public static VkImageAspectFlagBits Aspect(bool depth) =>
        depth ? VkImageAspectFlagBits.VK_IMAGE_ASPECT_DEPTH_BIT : VkImageAspectFlagBits.VK_IMAGE_ASPECT_COLOR_BIT;

    public static VkShaderStageFlagBits Stages(ShaderStage visibility)
    {
        VkShaderStageFlagBits flags = 0;
        if ((visibility & ShaderStage.Vertex) != 0)
        {
            flags |= VkShaderStageFlagBits.VK_SHADER_STAGE_VERTEX_BIT;
        }

        if ((visibility & ShaderStage.Fragment) != 0)
        {
            flags |= VkShaderStageFlagBits.VK_SHADER_STAGE_FRAGMENT_BIT;
        }

        if ((visibility & ShaderStage.Compute) != 0)
        {
            flags |= VkShaderStageFlagBits.VK_SHADER_STAGE_COMPUTE_BIT;
        }

        return flags;
    }

    public static VkDescriptorType Descriptor(BindingKind kind, bool dynamicOffset) => kind switch
    {
        BindingKind.UniformBuffer => dynamicOffset ? VkDescriptorType.VK_DESCRIPTOR_TYPE_UNIFORM_BUFFER_DYNAMIC : VkDescriptorType.VK_DESCRIPTOR_TYPE_UNIFORM_BUFFER,
        BindingKind.StorageBuffer or BindingKind.ReadOnlyStorageBuffer =>
            dynamicOffset ? VkDescriptorType.VK_DESCRIPTOR_TYPE_STORAGE_BUFFER_DYNAMIC : VkDescriptorType.VK_DESCRIPTOR_TYPE_STORAGE_BUFFER,
        BindingKind.Sampler => VkDescriptorType.VK_DESCRIPTOR_TYPE_SAMPLER,
        BindingKind.SampledTexture => VkDescriptorType.VK_DESCRIPTOR_TYPE_SAMPLED_IMAGE,
        BindingKind.StorageTexture => VkDescriptorType.VK_DESCRIPTOR_TYPE_STORAGE_IMAGE,
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Not a binding kind."),
    };

    public static VkIndexType Index(IndexFormat format) =>
        format == IndexFormat.Uint16 ? VkIndexType.VK_INDEX_TYPE_UINT16 : VkIndexType.VK_INDEX_TYPE_UINT32;

    /// <summary>The size of mip level <paramref name="level"/> of a dimension that is <paramref name="size"/> at level 0.</summary>
    public static uint MipSize(uint size, uint level) => Math.Max(1, size >> (int)level);
}
