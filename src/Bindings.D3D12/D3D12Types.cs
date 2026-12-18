using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace DotNetGE.Bindings.D3D12;

// The Direct3D 12 and DXGI types the D3D12 Backend uses, laid out as the Windows SDK headers lay them out on x64. Enum members carry the header's values. The names drop the
// D3D12_ prefix; the layouts are pinned by tests/DotNetGE.Bindings.D3D12.Tests.

/// <summary>The feature level a device is created for (<c>D3D_FEATURE_LEVEL</c>).</summary>
public enum FeatureLevel
{
    Level11_0 = 0xB000,
    Level11_1 = 0xB100,
    Level12_0 = 0xC000,
}

/// <summary>A DXGI format (<c>DXGI_FORMAT</c>), the members the Backend maps the RHI's formats and vertex formats to.</summary>
public enum Format
{
    Unknown = 0,
    R32G32B32A32Float = 2,
    R32G32B32Float = 6,
    R16G16B16A16Float = 10,
    R32G32Float = 16,
    R8G8B8A8Unorm = 28,
    R8G8B8A8UnormSrgb = 29,
    R16G16Float = 34,
    D32Float = 40,
    R32Float = 41,
    R32Uint = 42,
    R24G8Typeless = 44,
    D24UnormS8Uint = 45,
    R24UnormX8Typeless = 46,
    R8G8Unorm = 49,
    R16Float = 54,
    R16Uint = 57,
    R8Unorm = 61,
    B8G8R8A8Unorm = 87,
    B8G8R8A8UnormSrgb = 91,
    R32Typeless = 39,
    Bc1Unorm = 71,
    Bc1UnormSrgb = 72,
    Bc3Unorm = 77,
    Bc3UnormSrgb = 78,
    Bc4Unorm = 80,
    Bc5Unorm = 83,
    Bc7Unorm = 98,
    Bc7UnormSrgb = 99,
}

/// <summary>The kind of memory a heap is in (<c>D3D12_HEAP_TYPE</c>).</summary>
public enum HeapType
{
    Default = 1,
    Upload = 2,
    Readback = 3,
    Custom = 4,
}

/// <summary>The CPU page property of a custom heap (<c>D3D12_CPU_PAGE_PROPERTY</c>).</summary>
public enum CpuPageProperty
{
    Unknown = 0,
}

/// <summary>The memory pool of a custom heap (<c>D3D12_MEMORY_POOL</c>).</summary>
public enum MemoryPool
{
    Unknown = 0,
}

/// <summary>What a resource is (<c>D3D12_RESOURCE_DIMENSION</c>).</summary>
public enum ResourceDimension
{
    Unknown = 0,
    Buffer = 1,
    Texture1D = 2,
    Texture2D = 3,
    Texture3D = 4,
}

/// <summary>How a resource's memory is arranged (<c>D3D12_TEXTURE_LAYOUT</c>).</summary>
public enum TextureLayout
{
    Unknown = 0,
    RowMajor = 1,
}

/// <summary>What a resource may be used for (<c>D3D12_RESOURCE_FLAGS</c>).</summary>
[Flags]
public enum ResourceFlags
{
    None = 0,
    AllowRenderTarget = 0x1,
    AllowDepthStencil = 0x2,
    AllowUnorderedAccess = 0x4,
    DenyShaderResource = 0x8,
    AllowCrossAdapter = 0x10,
    AllowSimultaneousAccess = 0x20,
}

/// <summary>A resource's state for barriers (<c>D3D12_RESOURCE_STATES</c>).</summary>
[Flags]
public enum ResourceStates
{
    Common = 0,
    VertexAndConstantBuffer = 0x1,
    IndexBuffer = 0x2,
    RenderTarget = 0x4,
    UnorderedAccess = 0x8,
    DepthWrite = 0x10,
    DepthRead = 0x20,
    NonPixelShaderResource = 0x40,
    PixelShaderResource = 0x80,
    CopyDest = 0x400,
    CopySource = 0x800,
    GenericRead = 0xAC3,
}

/// <summary>The kind of a resource barrier (<c>D3D12_RESOURCE_BARRIER_TYPE</c>).</summary>
public enum ResourceBarrierType
{
    Transition = 0,
    Aliasing = 1,
    UnorderedAccess = 2,
}

/// <summary>The kind of a command queue or list (<c>D3D12_COMMAND_LIST_TYPE</c>).</summary>
public enum CommandListType
{
    Direct = 0,
    Bundle = 1,
    Compute = 2,
    Copy = 3,
}

/// <summary>The kind of a descriptor heap (<c>D3D12_DESCRIPTOR_HEAP_TYPE</c>).</summary>
public enum DescriptorHeapType
{
    CbvSrvUav = 0,
    Sampler = 1,
    Rtv = 2,
    Dsv = 3,
}

/// <summary>Descriptor heap flags (<c>D3D12_DESCRIPTOR_HEAP_FLAGS</c>).</summary>
[Flags]
public enum DescriptorHeapFlags
{
    None = 0,
    ShaderVisible = 1,
}

/// <summary>The type of a root parameter (<c>D3D12_ROOT_PARAMETER_TYPE</c>).</summary>
public enum RootParameterType
{
    DescriptorTable = 0,
    Constants32Bit = 1,
    Cbv = 2,
    Srv = 3,
    Uav = 4,
}

/// <summary>The type of a descriptor range (<c>D3D12_DESCRIPTOR_RANGE_TYPE</c>).</summary>
public enum DescriptorRangeType
{
    Srv = 0,
    Uav = 1,
    Cbv = 2,
    Sampler = 3,
}

/// <summary>Which shader stages see a root parameter (<c>D3D12_SHADER_VISIBILITY</c>).</summary>
public enum ShaderVisibility
{
    All = 0,
    Vertex = 1,
    Pixel = 5,
}

/// <summary>Root signature flags (<c>D3D12_ROOT_SIGNATURE_FLAGS</c>).</summary>
[Flags]
public enum RootSignatureFlags
{
    None = 0,
    AllowInputAssemblerInputLayout = 1,
}

/// <summary>The root signature version a description is serialised as (<c>D3D_ROOT_SIGNATURE_VERSION</c>).</summary>
public enum RootSignatureVersion
{
    Version1_0 = 1,
}

/// <summary>A primitive topology (<c>D3D_PRIMITIVE_TOPOLOGY</c>).</summary>
public enum PrimitiveTopology
{
    PointList = 1,
    LineList = 2,
    LineStrip = 3,
    TriangleList = 4,
    TriangleStrip = 5,
}

/// <summary>The class of topology a pipeline renders (<c>D3D12_PRIMITIVE_TOPOLOGY_TYPE</c>).</summary>
public enum PrimitiveTopologyType
{
    Undefined = 0,
    Point = 1,
    Line = 2,
    Triangle = 3,
}

/// <summary>The kind of a shader resource view (<c>D3D12_SRV_DIMENSION</c>).</summary>
public enum SrvDimension
{
    Unknown = 0,
    Buffer = 1,
    Texture2D = 4,
    Texture2DArray = 5,
}

/// <summary>The kind of an unordered access view (<c>D3D12_UAV_DIMENSION</c>).</summary>
public enum UavDimension
{
    Unknown = 0,
    Buffer = 1,
    Texture2D = 4,
    Texture2DArray = 5,
}

/// <summary>The kind of a render target view (<c>D3D12_RTV_DIMENSION</c>).</summary>
public enum RtvDimension
{
    Unknown = 0,
    Buffer = 1,
    Texture2D = 4,
}

/// <summary>The kind of a depth-stencil view (<c>D3D12_DSV_DIMENSION</c>).</summary>
public enum DsvDimension
{
    Unknown = 0,
    Texture2D = 3,
}

/// <summary>Buffer view flags (<c>D3D12_BUFFER_SRV_FLAGS</c> and <c>D3D12_BUFFER_UAV_FLAGS</c>).</summary>
[Flags]
public enum BufferViewFlags
{
    None = 0,
    Raw = 1,
}

/// <summary>What a depth-stencil clear clears (<c>D3D12_CLEAR_FLAGS</c>).</summary>
[Flags]
public enum ClearFlags
{
    Depth = 1,
    Stencil = 2,
}

/// <summary>How a texture copy location names its data (<c>D3D12_TEXTURE_COPY_TYPE</c>).</summary>
public enum TextureCopyType
{
    SubresourceIndex = 0,
    PlacedFootprint = 1,
}

/// <summary>Whether an input element is per vertex or per instance (<c>D3D12_INPUT_CLASSIFICATION</c>).</summary>
public enum InputClassification
{
    PerVertexData = 0,
    PerInstanceData = 1,
}

/// <summary>A sampler filter (<c>D3D12_FILTER</c>): the bits are min-linear (0x10), mag-linear (0x4) and mip-linear (0x1).</summary>
public enum Filter
{
    MinMagMipPoint = 0,
    MinMagMipLinear = 0x15,
}

/// <summary>A sampler address mode (<c>D3D12_TEXTURE_ADDRESS_MODE</c>).</summary>
public enum TextureAddressMode
{
    Wrap = 1,
    Mirror = 2,
    Clamp = 3,
}

/// <summary>A comparison function (<c>D3D12_COMPARISON_FUNC</c>).</summary>
public enum ComparisonFunc
{
    Never = 1,
    Less = 2,
    Always = 8,
}

/// <summary>The fill mode of a rasterizer (<c>D3D12_FILL_MODE</c>).</summary>
public enum FillMode
{
    Solid = 3,
}

/// <summary>The cull mode of a rasterizer (<c>D3D12_CULL_MODE</c>).</summary>
public enum CullMode
{
    None = 1,
    Front = 2,
    Back = 3,
}

/// <summary>A blend factor (<c>D3D12_BLEND</c>).</summary>
public enum Blend
{
    Zero = 1,
    One = 2,
    SrcAlpha = 5,
    InvSrcAlpha = 6,
}

/// <summary>A blend operation (<c>D3D12_BLEND_OP</c>).</summary>
public enum BlendOp
{
    Add = 1,
}

/// <summary>A logic operation (<c>D3D12_LOGIC_OP</c>).</summary>
public enum LogicOp
{
    Noop = 4,
}

/// <summary>Whether depth writes are on (<c>D3D12_DEPTH_WRITE_MASK</c>).</summary>
public enum DepthWriteMask
{
    Zero = 0,
    All = 1,
}

/// <summary>A stencil operation (<c>D3D12_STENCIL_OP</c>).</summary>
public enum StencilOp
{
    Keep = 1,
}

/// <summary>The value an index strip cut uses (<c>D3D12_INDEX_BUFFER_STRIP_CUT_VALUE</c>).</summary>
public enum IndexBufferStripCutValue
{
    Disabled = 0,
}

/// <summary>Pipeline state flags (<c>D3D12_PIPELINE_STATE_FLAGS</c>).</summary>
[Flags]
public enum PipelineStateFlags
{
    None = 0,
}

/// <summary>A feature a device can be asked about (<c>D3D12_FEATURE</c>).</summary>
public enum Feature
{
    D3D12Options = 0,
    Architecture = 2,
}

/// <summary>
/// The answer to <see cref="Feature.D3D12Options"/> (<c>D3D12_FEATURE_DATA_D3D12_OPTIONS</c>, 60 bytes). Only the two tiers the Backend reads are named; the rest is padding
/// the header lays out in between (BOOLs and enums, all four bytes each).
/// </summary>
[StructLayout(LayoutKind.Explicit, Size = 60)]
public struct FeatureDataD3D12Options
{
    /// <summary>How many descriptors a root signature may bind per stage: 1, 2 or 3 (<c>D3D12_RESOURCE_BINDING_TIER</c>).</summary>
    [FieldOffset(16)]
    public int ResourceBindingTier;

    /// <summary>1 or 2 (<c>D3D12_RESOURCE_HEAP_TIER</c>): whether buffers and textures may share a heap.</summary>
    [FieldOffset(56)]
    public int ResourceHeapTier;
}

/// <summary>The access mask of a render target's colour write (<c>D3D12_COLOR_WRITE_ENABLE</c>).</summary>
public enum ColorWriteEnable
{
    All = 15,
}

/// <summary>The bits of <see cref="AdapterDesc1.Flags"/> (<c>DXGI_ADAPTER_FLAG</c>).</summary>
[Flags]
public enum AdapterFlags : uint
{
    None = 0,
    Remote = 1,
    Software = 2,
}

/// <summary>The default mapping of a shader resource view's components: red, green, blue, alpha from the texel's own.</summary>
public static class ShaderComponentMapping
{
    public const uint Default = 0x1688;
}

/// <summary>The HRESULTs the Backend treats as a lost device (<c>DXGI_ERROR_*</c>).</summary>
public static class DxgiError
{
    public const int DeviceRemoved = unchecked((int)0x887A0005);
    public const int DeviceHung = unchecked((int)0x887A0006);
    public const int DeviceReset = unchecked((int)0x887A0007);
    public const int DriverInternalError = unchecked((int)0x887A0020);
    public const int NotFound = unchecked((int)0x887A0002);

    /// <summary>The call is invalid in the object's state: a present to a window that no longer exists reports this, which is surface loss and not device loss.</summary>
    public const int InvalidCall = unchecked((int)0x887A0001);

    /// <summary>The window cannot be presented to right now (it is minimised or covered); a success code, so nothing is wrong.</summary>
    public const int Occluded = 0x087A0001;

    /// <summary>True when <paramref name="result"/> says the device is gone.</summary>
    public static bool IsDeviceLost(int result) => result is DeviceRemoved or DeviceHung or DeviceReset or DriverInternalError;

    /// <summary>The name of a device-loss HRESULT, or its hex value.</summary>
    public static string Name(int result) => result switch
    {
        DeviceRemoved => "DXGI_ERROR_DEVICE_REMOVED",
        DeviceHung => "DXGI_ERROR_DEVICE_HUNG",
        DeviceReset => "DXGI_ERROR_DEVICE_RESET",
        DriverInternalError => "DXGI_ERROR_DRIVER_INTERNAL_ERROR",
        _ => "HRESULT 0x" + result.ToString("X8", System.Globalization.CultureInfo.InvariantCulture),
    };
}

/// <summary>A CPU descriptor handle (<c>D3D12_CPU_DESCRIPTOR_HANDLE</c>).</summary>
[StructLayout(LayoutKind.Sequential)]
public struct CpuDescriptorHandle
{
    public nuint Ptr;
}

/// <summary>A GPU descriptor handle (<c>D3D12_GPU_DESCRIPTOR_HANDLE</c>).</summary>
[StructLayout(LayoutKind.Sequential)]
public struct GpuDescriptorHandle
{
    public ulong Ptr;
}

/// <summary>A locally unique identifier (<c>LUID</c>).</summary>
[StructLayout(LayoutKind.Sequential)]
public struct Luid
{
    public uint LowPart;
    public int HighPart;
}

/// <summary>An adapter's description (<c>DXGI_ADAPTER_DESC1</c>); the description text is 128 UTF-16 code units.</summary>
[StructLayout(LayoutKind.Sequential)]
public unsafe struct AdapterDesc1
{
    public fixed char Description[128];
    public uint VendorId;
    public uint DeviceId;
    public uint SubSysId;
    public uint Revision;
    public nuint DedicatedVideoMemory;
    public nuint DedicatedSystemMemory;
    public nuint SharedSystemMemory;
    public Luid AdapterLuid;
    public AdapterFlags Flags;
}

/// <summary>A command queue's description (<c>D3D12_COMMAND_QUEUE_DESC</c>).</summary>
[StructLayout(LayoutKind.Sequential)]
public struct CommandQueueDesc
{
    public CommandListType Type;
    public int Priority;
    public int Flags;
    public uint NodeMask;
}

/// <summary>A descriptor heap's description (<c>D3D12_DESCRIPTOR_HEAP_DESC</c>).</summary>
[StructLayout(LayoutKind.Sequential)]
public struct DescriptorHeapDesc
{
    public DescriptorHeapType Type;
    public uint NumDescriptors;
    public DescriptorHeapFlags Flags;
    public uint NodeMask;
}

/// <summary>Where a resource's memory is (<c>D3D12_HEAP_PROPERTIES</c>).</summary>
[StructLayout(LayoutKind.Sequential)]
public struct HeapProperties
{
    public HeapType Type;
    public CpuPageProperty CpuPageProperty;
    public MemoryPool MemoryPoolPreference;
    public uint CreationNodeMask;
    public uint VisibleNodeMask;
}

/// <summary>A resource's description (<c>D3D12_RESOURCE_DESC</c>).</summary>
[StructLayout(LayoutKind.Sequential)]
public struct ResourceDesc
{
    public ResourceDimension Dimension;
    public ulong Alignment;
    public ulong Width;
    public uint Height;
    public ushort DepthOrArraySize;
    public ushort MipLevels;
    public Format Format;
    public uint SampleCount;
    public uint SampleQuality;
    public TextureLayout Layout;
    public ResourceFlags Flags;
}

/// <summary>A range of bytes of a resource (<c>D3D12_RANGE</c>).</summary>
[StructLayout(LayoutKind.Sequential)]
public struct Range
{
    public nuint Begin;
    public nuint End;
}

/// <summary>A resource barrier (<c>D3D12_RESOURCE_BARRIER</c>): a transition of one subresource or all, or a UAV barrier.</summary>
[StructLayout(LayoutKind.Explicit, Size = 32)]
public unsafe struct ResourceBarrier
{
    [FieldOffset(0)]
    public ResourceBarrierType Type;

    [FieldOffset(4)]
    public int Flags;

    /// <summary>The resource a transition or UAV barrier names; null in a UAV barrier means every UAV.</summary>
    [FieldOffset(8)]
    public void* Resource;

    [FieldOffset(16)]
    public uint Subresource;

    [FieldOffset(20)]
    public ResourceStates StateBefore;

    [FieldOffset(24)]
    public ResourceStates StateAfter;

    /// <summary>The subresource index that means every subresource of the resource.</summary>
    public const uint AllSubresources = 0xFFFFFFFF;

    /// <summary>A transition of every subresource of <paramref name="resource"/>.</summary>
    public static ResourceBarrier Transition(void* resource, ResourceStates before, ResourceStates after) => new()
    {
        Type = ResourceBarrierType.Transition,
        Resource = resource,
        Subresource = AllSubresources,
        StateBefore = before,
        StateAfter = after,
    };

    /// <summary>A barrier between the unordered-access writes before it and the accesses after it, on <paramref name="resource"/> or on every resource when null.</summary>
    public static ResourceBarrier UnorderedAccess(void* resource) => new() { Type = ResourceBarrierType.UnorderedAccess, Resource = resource };
}

/// <summary>A footprint of a texture subresource in a buffer (<c>D3D12_SUBRESOURCE_FOOTPRINT</c>).</summary>
[StructLayout(LayoutKind.Sequential)]
public struct SubresourceFootprint
{
    public Format Format;
    public uint Width;
    public uint Height;
    public uint Depth;
    public uint RowPitch;
}

/// <summary>A footprint placed at an offset in a buffer (<c>D3D12_PLACED_SUBRESOURCE_FOOTPRINT</c>).</summary>
[StructLayout(LayoutKind.Sequential)]
public struct PlacedSubresourceFootprint
{
    public ulong Offset;
    public SubresourceFootprint Footprint;
}

/// <summary>One side of a texture copy (<c>D3D12_TEXTURE_COPY_LOCATION</c>): a texture subresource or a placed footprint in a buffer.</summary>
[StructLayout(LayoutKind.Explicit, Size = 48)]
public unsafe struct TextureCopyLocation
{
    [FieldOffset(0)]
    public void* Resource;

    [FieldOffset(8)]
    public TextureCopyType Type;

    [FieldOffset(16)]
    public PlacedSubresourceFootprint PlacedFootprint;

    [FieldOffset(16)]
    public uint SubresourceIndex;
}

/// <summary>A box of texels (<c>D3D12_BOX</c>).</summary>
[StructLayout(LayoutKind.Sequential)]
public struct Box
{
    public uint Left;
    public uint Top;
    public uint Front;
    public uint Right;
    public uint Bottom;
    public uint Back;
}

/// <summary>A rectangle (<c>D3D12_RECT</c>).</summary>
[StructLayout(LayoutKind.Sequential)]
public struct Rect
{
    public int Left;
    public int Top;
    public int Right;
    public int Bottom;
}

/// <summary>A viewport (<c>D3D12_VIEWPORT</c>).</summary>
[StructLayout(LayoutKind.Sequential)]
public struct Viewport
{
    public float TopLeftX;
    public float TopLeftY;
    public float Width;
    public float Height;
    public float MinDepth;
    public float MaxDepth;
}

/// <summary>A vertex buffer binding (<c>D3D12_VERTEX_BUFFER_VIEW</c>).</summary>
[StructLayout(LayoutKind.Sequential)]
public struct VertexBufferView
{
    public ulong BufferLocation;
    public uint SizeInBytes;
    public uint StrideInBytes;
}

/// <summary>An index buffer binding (<c>D3D12_INDEX_BUFFER_VIEW</c>).</summary>
[StructLayout(LayoutKind.Sequential)]
public struct IndexBufferView
{
    public ulong BufferLocation;
    public uint SizeInBytes;
    public Format Format;
}

/// <summary>A constant buffer view's description (<c>D3D12_CONSTANT_BUFFER_VIEW_DESC</c>).</summary>
[StructLayout(LayoutKind.Sequential)]
public struct ConstantBufferViewDesc
{
    public ulong BufferLocation;
    public uint SizeInBytes;
}

/// <summary>The buffer variant of a shader resource view (<c>D3D12_BUFFER_SRV</c>).</summary>
[StructLayout(LayoutKind.Sequential)]
public struct BufferSrv
{
    public ulong FirstElement;
    public uint NumElements;
    public uint StructureByteStride;
    public BufferViewFlags Flags;
}

/// <summary>The 2D texture variant of a shader resource view (<c>D3D12_TEX2D_SRV</c>).</summary>
[StructLayout(LayoutKind.Sequential)]
public struct Texture2DSrv
{
    public uint MostDetailedMip;
    public uint MipLevels;
    public uint PlaneSlice;
    public float ResourceMinLODClamp;
}

/// <summary>The 2D texture array variant of a shader resource view (<c>D3D12_TEX2D_ARRAY_SRV</c>).</summary>
[StructLayout(LayoutKind.Sequential)]
public struct Texture2DArraySrv
{
    public uint MostDetailedMip;
    public uint MipLevels;
    public uint FirstArraySlice;
    public uint ArraySize;
    public uint PlaneSlice;
    public float ResourceMinLODClamp;
}

/// <summary>A shader resource view's description (<c>D3D12_SHADER_RESOURCE_VIEW_DESC</c>); set the variant <see cref="ViewDimension"/> names.</summary>
[StructLayout(LayoutKind.Explicit, Size = 40)]
public struct ShaderResourceViewDesc
{
    [FieldOffset(0)]
    public Format Format;

    [FieldOffset(4)]
    public SrvDimension ViewDimension;

    [FieldOffset(8)]
    public uint Shader4ComponentMapping;

    [FieldOffset(16)]
    public BufferSrv Buffer;

    [FieldOffset(16)]
    public Texture2DSrv Texture2D;

    [FieldOffset(16)]
    public Texture2DArraySrv Texture2DArray;
}

/// <summary>The buffer variant of an unordered access view (<c>D3D12_BUFFER_UAV</c>).</summary>
[StructLayout(LayoutKind.Sequential)]
public struct BufferUav
{
    public ulong FirstElement;
    public uint NumElements;
    public uint StructureByteStride;
    public ulong CounterOffsetInBytes;
    public BufferViewFlags Flags;
}

/// <summary>The 2D texture variant of an unordered access view (<c>D3D12_TEX2D_UAV</c>).</summary>
[StructLayout(LayoutKind.Sequential)]
public struct Texture2DUav
{
    public uint MipSlice;
    public uint PlaneSlice;
}

/// <summary>The 2D texture array variant of an unordered access view (<c>D3D12_TEX2D_ARRAY_UAV</c>).</summary>
[StructLayout(LayoutKind.Sequential)]
public struct Texture2DArrayUav
{
    public uint MipSlice;
    public uint FirstArraySlice;
    public uint ArraySize;
    public uint PlaneSlice;
}

/// <summary>An unordered access view's description (<c>D3D12_UNORDERED_ACCESS_VIEW_DESC</c>); set the variant <see cref="ViewDimension"/> names.</summary>
[StructLayout(LayoutKind.Explicit, Size = 40)]
public struct UnorderedAccessViewDesc
{
    [FieldOffset(0)]
    public Format Format;

    [FieldOffset(4)]
    public UavDimension ViewDimension;

    [FieldOffset(8)]
    public BufferUav Buffer;

    [FieldOffset(8)]
    public Texture2DUav Texture2D;

    [FieldOffset(8)]
    public Texture2DArrayUav Texture2DArray;
}

/// <summary>A render target view's description (<c>D3D12_RENDER_TARGET_VIEW_DESC</c>), for a mip of a 2D texture.</summary>
[StructLayout(LayoutKind.Explicit, Size = 24)]
public struct RenderTargetViewDesc
{
    [FieldOffset(0)]
    public Format Format;

    [FieldOffset(4)]
    public RtvDimension ViewDimension;

    [FieldOffset(8)]
    public uint MipSlice;

    [FieldOffset(12)]
    public uint PlaneSlice;
}

/// <summary>A depth-stencil view's description (<c>D3D12_DEPTH_STENCIL_VIEW_DESC</c>), for a mip of a 2D texture.</summary>
[StructLayout(LayoutKind.Explicit, Size = 24)]
public struct DepthStencilViewDesc
{
    [FieldOffset(0)]
    public Format Format;

    [FieldOffset(4)]
    public DsvDimension ViewDimension;

    [FieldOffset(8)]
    public int Flags;

    [FieldOffset(12)]
    public uint MipSlice;
}

/// <summary>A sampler's description (<c>D3D12_SAMPLER_DESC</c>).</summary>
[StructLayout(LayoutKind.Sequential)]
public struct SamplerDesc
{
    public Filter Filter;
    public TextureAddressMode AddressU;
    public TextureAddressMode AddressV;
    public TextureAddressMode AddressW;
    public float MipLODBias;
    public uint MaxAnisotropy;
    public ComparisonFunc ComparisonFunc;
    public float BorderColorR;
    public float BorderColorG;
    public float BorderColorB;
    public float BorderColorA;
    public float MinLOD;
    public float MaxLOD;
}

/// <summary>A range of descriptors in a descriptor table (<c>D3D12_DESCRIPTOR_RANGE</c>).</summary>
[StructLayout(LayoutKind.Sequential)]
public struct DescriptorRange
{
    public DescriptorRangeType RangeType;
    public uint NumDescriptors;
    public uint BaseShaderRegister;
    public uint RegisterSpace;
    public uint OffsetInDescriptorsFromTableStart;

    /// <summary>The offset that means "after the previous range".</summary>
    public const uint OffsetAppend = 0xFFFFFFFF;
}

/// <summary>A root parameter (<c>D3D12_ROOT_PARAMETER</c>): a descriptor table or a root descriptor.</summary>
[StructLayout(LayoutKind.Explicit, Size = 32)]
public unsafe struct RootParameter
{
    [FieldOffset(0)]
    public RootParameterType ParameterType;

    /// <summary>For a descriptor table: how many ranges <see cref="DescriptorRanges"/> points to.</summary>
    [FieldOffset(8)]
    public uint NumDescriptorRanges;

    /// <summary>For a descriptor table: the ranges.</summary>
    [FieldOffset(16)]
    public DescriptorRange* DescriptorRanges;

    /// <summary>For a root descriptor: its shader register.</summary>
    [FieldOffset(8)]
    public uint ShaderRegister;

    /// <summary>For a root descriptor: its register space.</summary>
    [FieldOffset(12)]
    public uint RegisterSpace;

    /// <summary>For 32-bit root constants: how many values.</summary>
    [FieldOffset(16)]
    public uint Num32BitValues;

    [FieldOffset(24)]
    public ShaderVisibility ShaderVisibility;
}

/// <summary>A root signature's description (<c>D3D12_ROOT_SIGNATURE_DESC</c>).</summary>
[StructLayout(LayoutKind.Sequential)]
public unsafe struct RootSignatureDesc
{
    public uint NumParameters;
    public RootParameter* Parameters;
    public uint NumStaticSamplers;
    public void* StaticSamplers;
    public RootSignatureFlags Flags;
}

/// <summary>A block of shader code (<c>D3D12_SHADER_BYTECODE</c>).</summary>
[StructLayout(LayoutKind.Sequential)]
public unsafe struct ShaderBytecode
{
    public void* Code;
    public nuint Length;
}

/// <summary>A cached pipeline blob (<c>D3D12_CACHED_PIPELINE_STATE</c>).</summary>
[StructLayout(LayoutKind.Sequential)]
public unsafe struct CachedPipelineState
{
    public void* Blob;
    public nuint Length;
}

/// <summary>A compute pipeline's description (<c>D3D12_COMPUTE_PIPELINE_STATE_DESC</c>).</summary>
[StructLayout(LayoutKind.Sequential)]
public unsafe struct ComputePipelineStateDesc
{
    public void* RootSignature;
    public ShaderBytecode CS;
    public uint NodeMask;
    public CachedPipelineState CachedPSO;
    public PipelineStateFlags Flags;
}

/// <summary>Stream output, which the Backend leaves off (<c>D3D12_STREAM_OUTPUT_DESC</c>).</summary>
[StructLayout(LayoutKind.Sequential)]
public unsafe struct StreamOutputDesc
{
    public void* SODeclaration;
    public uint NumEntries;
    public uint* BufferStrides;
    public uint NumStrides;
    public uint RasterizedStream;
}

/// <summary>The blend state of one render target (<c>D3D12_RENDER_TARGET_BLEND_DESC</c>).</summary>
[StructLayout(LayoutKind.Sequential)]
public struct RenderTargetBlendDesc
{
    public int BlendEnable;
    public int LogicOpEnable;
    public Blend SrcBlend;
    public Blend DestBlend;
    public BlendOp BlendOp;
    public Blend SrcBlendAlpha;
    public Blend DestBlendAlpha;
    public BlendOp BlendOpAlpha;
    public LogicOp LogicOp;
    public byte RenderTargetWriteMask;
}

/// <summary>Eight render target blend states, one per render target.</summary>
[InlineArray(8)]
public struct RenderTargetBlendDescs
{
    private RenderTargetBlendDesc _element0;
}

/// <summary>The blend state of a pipeline (<c>D3D12_BLEND_DESC</c>).</summary>
[StructLayout(LayoutKind.Sequential)]
public struct BlendDesc
{
    public int AlphaToCoverageEnable;
    public int IndependentBlendEnable;
    public RenderTargetBlendDescs RenderTarget;
}

/// <summary>The rasterizer state of a pipeline (<c>D3D12_RASTERIZER_DESC</c>).</summary>
[StructLayout(LayoutKind.Sequential)]
public struct RasterizerDesc
{
    public FillMode FillMode;
    public CullMode CullMode;
    public int FrontCounterClockwise;
    public int DepthBias;
    public float DepthBiasClamp;
    public float SlopeScaledDepthBias;
    public int DepthClipEnable;
    public int MultisampleEnable;
    public int AntialiasedLineEnable;
    public uint ForcedSampleCount;
    public int ConservativeRaster;
}

/// <summary>The stencil operations of one face (<c>D3D12_DEPTH_STENCILOP_DESC</c>).</summary>
[StructLayout(LayoutKind.Sequential)]
public struct DepthStencilOpDesc
{
    public StencilOp StencilFailOp;
    public StencilOp StencilDepthFailOp;
    public StencilOp StencilPassOp;
    public ComparisonFunc StencilFunc;
}

/// <summary>The depth and stencil state of a pipeline (<c>D3D12_DEPTH_STENCIL_DESC</c>).</summary>
[StructLayout(LayoutKind.Sequential)]
public struct DepthStencilDesc
{
    public int DepthEnable;
    public DepthWriteMask DepthWriteMask;
    public ComparisonFunc DepthFunc;
    public int StencilEnable;
    public byte StencilReadMask;
    public byte StencilWriteMask;
    public DepthStencilOpDesc FrontFace;
    public DepthStencilOpDesc BackFace;
}

/// <summary>One vertex attribute of an input layout (<c>D3D12_INPUT_ELEMENT_DESC</c>).</summary>
[StructLayout(LayoutKind.Sequential)]
public unsafe struct InputElementDesc
{
    public byte* SemanticName;
    public uint SemanticIndex;
    public Format Format;
    public uint InputSlot;
    public uint AlignedByteOffset;
    public InputClassification InputSlotClass;
    public uint InstanceDataStepRate;
}

/// <summary>A pipeline's input layout (<c>D3D12_INPUT_LAYOUT_DESC</c>).</summary>
[StructLayout(LayoutKind.Sequential)]
public unsafe struct InputLayoutDesc
{
    public InputElementDesc* InputElementDescs;
    public uint NumElements;
}

/// <summary>Eight render target formats.</summary>
[InlineArray(8)]
public struct RenderTargetFormats
{
    private Format _element0;
}

/// <summary>How a swapchain presents its buffers (<c>DXGI_SWAP_EFFECT</c>); only the flip model that Direct3D 12 supports.</summary>
public enum SwapEffect
{
    /// <summary>The flip model that discards the back buffer's contents after a present.</summary>
    FlipDiscard = 4,
}

/// <summary>How a swapchain's buffer is scaled to the window when their sizes differ (<c>DXGI_SCALING</c>).</summary>
public enum SwapChainScaling
{
    Stretch = 0,
}

/// <summary>The <see cref="SwapChainDesc1.BufferUsage"/> of a swapchain the Backend renders to (<c>DXGI_USAGE_RENDER_TARGET_OUTPUT</c>).</summary>
public static class DxgiUsage
{
    public const uint RenderTargetOutput = 0x20;
}

/// <summary>The flags of <c>IDXGIFactory::MakeWindowAssociation</c> (<c>DXGI_MWA_*</c>).</summary>
public static class WindowAssociation
{
    /// <summary>The factory neither watches the window's messages for Alt+Enter nor switches the swapchain to fullscreen on it.</summary>
    public const uint NoAltEnter = 2;
}

/// <summary>A swapchain's description (<c>DXGI_SWAP_CHAIN_DESC1</c>).</summary>
[StructLayout(LayoutKind.Sequential)]
public struct SwapChainDesc1
{
    public uint Width;
    public uint Height;
    public Format Format;

    /// <summary>A Win32 <c>BOOL</c>: stereo rendering, which the Backend never asks for.</summary>
    public int Stereo;

    public SampleDesc SampleDesc;
    public uint BufferUsage;
    public uint BufferCount;
    public SwapChainScaling Scaling;
    public SwapEffect SwapEffect;

    /// <summary><c>DXGI_ALPHA_MODE</c>; 0 is unspecified, which a window swapchain presents as opaque.</summary>
    public uint AlphaMode;

    public uint Flags;
}

/// <summary>The sample count and quality (<c>DXGI_SAMPLE_DESC</c>).</summary>
[StructLayout(LayoutKind.Sequential)]
public struct SampleDesc
{
    public uint Count;
    public uint Quality;
}

/// <summary>A graphics pipeline's description (<c>D3D12_GRAPHICS_PIPELINE_STATE_DESC</c>).</summary>
[StructLayout(LayoutKind.Sequential)]
public unsafe struct GraphicsPipelineStateDesc
{
    public void* RootSignature;
    public ShaderBytecode VS;
    public ShaderBytecode PS;
    public ShaderBytecode DS;
    public ShaderBytecode HS;
    public ShaderBytecode GS;
    public StreamOutputDesc StreamOutput;
    public BlendDesc BlendState;
    public uint SampleMask;
    public RasterizerDesc RasterizerState;
    public DepthStencilDesc DepthStencilState;
    public InputLayoutDesc InputLayout;
    public IndexBufferStripCutValue IBStripCutValue;
    public PrimitiveTopologyType PrimitiveTopologyType;
    public uint NumRenderTargets;
    public RenderTargetFormats RTVFormats;
    public Format DSVFormat;
    public SampleDesc SampleDesc;
    public uint NodeMask;
    public CachedPipelineState CachedPSO;
    public PipelineStateFlags Flags;
}
