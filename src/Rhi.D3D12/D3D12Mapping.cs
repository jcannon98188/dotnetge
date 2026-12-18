using System;
using DotNetGE.Bindings.D3D12;
using D3dTopology = DotNetGE.Bindings.D3D12.PrimitiveTopology;

namespace DotNetGE.Rhi.D3D12;

/// <summary>Maps RHI enums onto Direct3D 12's.</summary>
internal static class D3D12Mapping
{
    /// <summary>The format of the resource. A depth texture that is also sampled is typeless so a depth view and a shader view can both be made of it.</summary>
    public static Format ResourceFormat(TextureFormat format, bool sampledDepth) => format switch
    {
        TextureFormat.R8Unorm => Format.R8Unorm,
        TextureFormat.Rg8Unorm => Format.R8G8Unorm,
        TextureFormat.Rgba8Unorm => Format.R8G8B8A8Unorm,
        TextureFormat.Rgba8UnormSrgb => Format.R8G8B8A8UnormSrgb,
        TextureFormat.Bgra8Unorm => Format.B8G8R8A8Unorm,
        TextureFormat.Bgra8UnormSrgb => Format.B8G8R8A8UnormSrgb,
        TextureFormat.R16Float => Format.R16Float,
        TextureFormat.Rgba16Float => Format.R16G16B16A16Float,
        TextureFormat.R32Float => Format.R32Float,
        TextureFormat.Rgba32Float => Format.R32G32B32A32Float,
        TextureFormat.Depth24Plus or TextureFormat.Depth32Float => sampledDepth ? Format.R32Typeless : Format.D32Float,
        TextureFormat.Bc1RgbaUnorm => Format.Bc1Unorm,
        TextureFormat.Bc1RgbaUnormSrgb => Format.Bc1UnormSrgb,
        TextureFormat.Bc3RgbaUnorm => Format.Bc3Unorm,
        TextureFormat.Bc3RgbaUnormSrgb => Format.Bc3UnormSrgb,
        TextureFormat.Bc4RUnorm => Format.Bc4Unorm,
        TextureFormat.Bc5RgUnorm => Format.Bc5Unorm,
        TextureFormat.Bc7RgbaUnorm => Format.Bc7Unorm,
        TextureFormat.Bc7RgbaUnormSrgb => Format.Bc7UnormSrgb,
        _ => throw new InvalidOperationException($"The D3D12 Backend has no format for {format}."),
    };

    /// <summary>The format a depth texture's shader view and copies use.</summary>
    public static Format DepthShaderFormat => Format.R32Float;

    public static Format Vertex(VertexFormat format) => format switch
    {
        VertexFormat.Float32 => Format.R32Float,
        VertexFormat.Float32x2 => Format.R32G32Float,
        VertexFormat.Float32x3 => Format.R32G32B32Float,
        VertexFormat.Float32x4 => Format.R32G32B32A32Float,
        VertexFormat.Uint32 => Format.R32Uint,
        VertexFormat.Unorm8x4 => Format.R8G8B8A8Unorm,
        _ => throw new InvalidOperationException($"The D3D12 Backend has no vertex format for {format}."),
    };

    /// <summary>
    /// The blend state of one render target for <paramref name="mode"/>, with the same factors as the Vulkan Backend's: straight alpha blends by the source alpha and keeps the destination's alpha scaled by its
    /// complement, premultiplied adds the source and scales the destination by the source alpha's complement, additive adds the source scaled by its alpha. Opaque writes the source as it is.
    /// </summary>
    public static RenderTargetBlendDesc BlendTarget(BlendMode mode)
    {
        var target = new RenderTargetBlendDesc
        {
            SrcBlend = Blend.One,
            DestBlend = Blend.Zero,
            BlendOp = BlendOp.Add,
            SrcBlendAlpha = Blend.One,
            DestBlendAlpha = Blend.Zero,
            BlendOpAlpha = BlendOp.Add,
            LogicOp = LogicOp.Noop,
            RenderTargetWriteMask = 15,
        };
        switch (mode)
        {
            case BlendMode.Alpha:
                target.BlendEnable = 1;
                target.SrcBlend = Blend.SrcAlpha;
                target.DestBlend = Blend.InvSrcAlpha;
                target.SrcBlendAlpha = Blend.One;
                target.DestBlendAlpha = Blend.InvSrcAlpha;
                break;
            case BlendMode.Premultiplied:
                target.BlendEnable = 1;
                target.SrcBlend = Blend.One;
                target.DestBlend = Blend.InvSrcAlpha;
                target.SrcBlendAlpha = Blend.One;
                target.DestBlendAlpha = Blend.InvSrcAlpha;
                break;
            case BlendMode.Additive:
                target.BlendEnable = 1;
                target.SrcBlend = Blend.SrcAlpha;
                target.DestBlend = Blend.One;
                target.SrcBlendAlpha = Blend.Zero;
                target.DestBlendAlpha = Blend.One;
                break;
        }

        return target;
    }

    public static Format Index(IndexFormat format) => format == IndexFormat.Uint16 ? Format.R16Uint : Format.R32Uint;

    public static Bindings.D3D12.CullMode Cull(CullMode mode) => mode switch
    {
        CullMode.Front => Bindings.D3D12.CullMode.Front,
        CullMode.Back => Bindings.D3D12.CullMode.Back,
        _ => Bindings.D3D12.CullMode.None,
    };

    public static D3dTopology Topology(PrimitiveTopology topology) => topology switch
    {
        PrimitiveTopology.TriangleList => D3dTopology.TriangleList,
        PrimitiveTopology.TriangleStrip => D3dTopology.TriangleStrip,
        PrimitiveTopology.LineList => D3dTopology.LineList,
        PrimitiveTopology.LineStrip => D3dTopology.LineStrip,
        _ => D3dTopology.PointList,
    };

    public static PrimitiveTopologyType TopologyType(PrimitiveTopology topology) => topology switch
    {
        PrimitiveTopology.LineList or PrimitiveTopology.LineStrip => PrimitiveTopologyType.Line,
        PrimitiveTopology.PointList => PrimitiveTopologyType.Point,
        _ => PrimitiveTopologyType.Triangle,
    };

    public static TextureAddressMode Address(AddressMode mode) => mode switch
    {
        AddressMode.Repeat => TextureAddressMode.Wrap,
        AddressMode.MirrorRepeat => TextureAddressMode.Mirror,
        _ => TextureAddressMode.Clamp,
    };

    /// <summary>The Direct3D filter: bit 4 is a linear minification filter, bit 2 a linear magnification filter, bit 0 a linear mip filter.</summary>
    public static Filter Filter(FilterMode min, FilterMode mag, FilterMode mip) =>
        (Filter)((min == FilterMode.Linear ? 0x10 : 0) | (mag == FilterMode.Linear ? 0x4 : 0) | (mip == FilterMode.Linear ? 0x1 : 0));

    public static uint MipSize(uint size, uint mip) => Math.Max(1u, size >> (int)mip);

    public static ulong AlignUp(ulong value, ulong alignment) => (value + alignment - 1) & ~(alignment - 1);
}
