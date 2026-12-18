using System;

namespace DotNetGE.Rhi;

/// <summary>What a buffer may be used for.</summary>
[Flags]
public enum BufferUsage : uint
{
    /// <summary>No usage; never valid.</summary>
    None = 0,

    /// <summary>Source of a copy.</summary>
    CopySrc = 1,

    /// <summary>Destination of a copy or a Queue write.</summary>
    CopyDst = 2,

    /// <summary>Bound as an index buffer.</summary>
    Index = 4,

    /// <summary>Bound as a vertex buffer.</summary>
    Vertex = 8,

    /// <summary>Bound as a uniform buffer.</summary>
    Uniform = 16,

    /// <summary>Bound as a storage buffer.</summary>
    Storage = 32,
}

/// <summary>What a texture may be used for.</summary>
[Flags]
public enum TextureUsage : uint
{
    /// <summary>No usage; never valid.</summary>
    None = 0,

    /// <summary>Source of a copy.</summary>
    CopySrc = 1,

    /// <summary>Destination of a copy or a Queue write.</summary>
    CopyDst = 2,

    /// <summary>Sampled in a shader.</summary>
    TextureBinding = 4,

    /// <summary>Written as a storage texture.</summary>
    StorageBinding = 8,

    /// <summary>A color or depth attachment of a render pass.</summary>
    RenderAttachment = 16,
}

/// <summary>Texture formats; the Baseline subset of WebGPU's required formats the engine uses (ADR 0008).</summary>
public enum TextureFormat : uint
{
    /// <summary>No format; never valid for a texture, and "none" for an optional attachment format.</summary>
    Undefined = 0,

    /// <summary>8-bit normalised red.</summary>
    R8Unorm = 1,

    /// <summary>Two 8-bit normalised channels.</summary>
    Rg8Unorm = 2,

    /// <summary>Four 8-bit normalised channels.</summary>
    Rgba8Unorm = 3,

    /// <summary>Four 8-bit channels, sRGB encoded.</summary>
    Rgba8UnormSrgb = 4,

    /// <summary>Blue-green-red-alpha 8-bit normalised.</summary>
    Bgra8Unorm = 5,

    /// <summary>Blue-green-red-alpha 8-bit, sRGB encoded.</summary>
    Bgra8UnormSrgb = 6,

    /// <summary>16-bit float red.</summary>
    R16Float = 7,

    /// <summary>Four 16-bit float channels.</summary>
    Rgba16Float = 8,

    /// <summary>32-bit float red.</summary>
    R32Float = 9,

    /// <summary>Four 32-bit float channels.</summary>
    Rgba32Float = 10,

    /// <summary>A depth format of at least 24 bits.</summary>
    Depth24Plus = 11,

    /// <summary>32-bit float depth.</summary>
    Depth32Float = 12,

    /// <summary>BC1 (DXT1): 4x4 blocks of 8 bytes, RGB with one bit of alpha. Needs the <c>texture-compression-bc</c> Feature (ADR 0037).</summary>
    Bc1RgbaUnorm = 13,

    /// <summary>BC1, sRGB encoded.</summary>
    Bc1RgbaUnormSrgb = 14,

    /// <summary>BC3 (DXT5): 4x4 blocks of 16 bytes, RGB plus a block-compressed alpha.</summary>
    Bc3RgbaUnorm = 15,

    /// <summary>BC3, sRGB encoded.</summary>
    Bc3RgbaUnormSrgb = 16,

    /// <summary>BC4: 4x4 blocks of 8 bytes, one channel (red).</summary>
    Bc4RUnorm = 17,

    /// <summary>BC5: 4x4 blocks of 16 bytes, two channels (red and green; a tangent-space normal map).</summary>
    Bc5RgUnorm = 18,

    /// <summary>BC7: 4x4 blocks of 16 bytes, high-quality RGBA.</summary>
    Bc7RgbaUnorm = 19,

    /// <summary>BC7, sRGB encoded.</summary>
    Bc7RgbaUnormSrgb = 20,
}

/// <summary>Facts about <see cref="TextureFormat"/> values.</summary>
public static class TextureFormats
{
    /// <summary>True for the depth formats.</summary>
    public static bool IsDepth(TextureFormat format) => format is TextureFormat.Depth24Plus or TextureFormat.Depth32Float;

    /// <summary>True for the BC (block-compressed) formats, which are stored as 4x4 blocks and need the <c>texture-compression-bc</c> Feature (ADR 0037).</summary>
    public static bool IsCompressed(TextureFormat format) => format is >= TextureFormat.Bc1RgbaUnorm and <= TextureFormat.Bc7RgbaUnormSrgb;

    /// <summary>The width in texels of one block: 4 for the BC formats, 1 for the rest.</summary>
    public static uint BlockWidth(TextureFormat format) => IsCompressed(format) ? 4u : 1u;

    /// <summary>The height in texels of one block: 4 for the BC formats, 1 for the rest.</summary>
    public static uint BlockHeight(TextureFormat format) => IsCompressed(format) ? 4u : 1u;

    /// <summary>The size of one block in bytes: 8 or 16 for a BC format, and the size of a texel for the rest. 0 for <see cref="TextureFormat.Undefined"/>.</summary>
    public static uint BytesPerBlock(TextureFormat format) => format switch
    {
        TextureFormat.Bc1RgbaUnorm or TextureFormat.Bc1RgbaUnormSrgb or TextureFormat.Bc4RUnorm => 8,
        TextureFormat.Bc3RgbaUnorm or TextureFormat.Bc3RgbaUnormSrgb or TextureFormat.Bc5RgUnorm or TextureFormat.Bc7RgbaUnorm or TextureFormat.Bc7RgbaUnormSrgb => 16,
        _ => BytesPerTexel(format),
    };

    /// <summary>The bytes of one row of blocks that covers <paramref name="width"/> texels: the width rounded up to whole blocks, times the block size. For an uncompressed format, the width times the texel size.</summary>
    public static ulong RowBytes(TextureFormat format, uint width) => (ulong)BlocksAcross(format, width) * BytesPerBlock(format);

    /// <summary>The number of blocks across <paramref name="width"/> texels, rounded up.</summary>
    public static uint BlocksAcross(TextureFormat format, uint width) => (width + BlockWidth(format) - 1) / BlockWidth(format);

    /// <summary>The number of rows of blocks that cover <paramref name="height"/> texels, rounded up.</summary>
    public static uint BlockRows(TextureFormat format, uint height) => (height + BlockHeight(format) - 1) / BlockHeight(format);

    /// <summary>The size of one texel in bytes, or 0 for <see cref="TextureFormat.Undefined"/> and for the BC formats (a texel of a compressed format has no size of its own: see <see cref="BytesPerBlock"/>).</summary>
    public static uint BytesPerTexel(TextureFormat format) => format switch
    {
        TextureFormat.R8Unorm => 1,
        TextureFormat.Rg8Unorm or TextureFormat.R16Float => 2,
        TextureFormat.Rgba8Unorm or TextureFormat.Rgba8UnormSrgb or TextureFormat.Bgra8Unorm or TextureFormat.Bgra8UnormSrgb
            or TextureFormat.R32Float or TextureFormat.Depth24Plus or TextureFormat.Depth32Float => 4,
        TextureFormat.Rgba16Float => 8,
        TextureFormat.Rgba32Float => 16,
        _ => 0,
    };
}

/// <summary>What a sampled-texture binding promises to read, as in WebGPU's bind group layout: the texture bound to it must be of a format this sample type allows.</summary>
public enum TextureSampleType : uint
{
    /// <summary>Filterable floating-point color: any color format, not a depth format. The default, as in WebGPU. A 32-bit float format bound with this type needs the <c>float32-filterable</c> Feature in a browser.</summary>
    Float = 0,

    /// <summary>Floating-point color or depth read without filtering (texel fetches or a non-filtering sampler): any color format or a depth format. A 32-bit float format needs no Feature this way.</summary>
    UnfilterableFloat = 1,

    /// <summary>Depth: the texture bound must be a depth format.</summary>
    Depth = 2,
}

/// <summary>The shader stages a binding is visible to.</summary>
[Flags]
public enum ShaderStage : uint
{
    /// <summary>No stage; never valid.</summary>
    None = 0,

    /// <summary>The vertex stage.</summary>
    Vertex = 1,

    /// <summary>The fragment stage.</summary>
    Fragment = 2,

    /// <summary>The compute stage.</summary>
    Compute = 4,
}

/// <summary>What a bind group layout entry binds.</summary>
public enum BindingKind : uint
{
    /// <summary>A uniform buffer.</summary>
    UniformBuffer = 1,

    /// <summary>A read-write storage buffer.</summary>
    StorageBuffer = 2,

    /// <summary>A read-only storage buffer.</summary>
    ReadOnlyStorageBuffer = 3,

    /// <summary>A sampler.</summary>
    Sampler = 4,

    /// <summary>A sampled texture.</summary>
    SampledTexture = 5,

    /// <summary>A storage texture.</summary>
    StorageTexture = 6,
}

/// <summary>The format tag of a precompiled shader module blob (ADR 0008): the RHI never compiles shaders.</summary>
public enum ShaderFormat : uint
{
    /// <summary>No format; never valid.</summary>
    Undefined = 0,

    /// <summary>SPIR-V words (Vulkan).</summary>
    SpirV = 1,

    /// <summary>DXIL (D3D12).</summary>
    Dxil = 2,

    /// <summary>WGSL source (browser WebGPU).</summary>
    Wgsl = 3,

    /// <summary>MSL source (the Metal Backend, designed for and not built in V1).</summary>
    Msl = 4,
}

/// <summary>What a render pass does with an attachment's contents at the start.</summary>
public enum LoadOp : uint
{
    /// <summary>Keep the existing contents.</summary>
    Load = 1,

    /// <summary>Clear to the attachment's clear value.</summary>
    Clear = 2,
}

/// <summary>What a render pass does with an attachment's contents at the end.</summary>
public enum StoreOp : uint
{
    /// <summary>Write the results back.</summary>
    Store = 1,

    /// <summary>Discard the results.</summary>
    Discard = 2,
}

/// <summary>The element type of an index buffer.</summary>
public enum IndexFormat : uint
{
    /// <summary>16-bit indices.</summary>
    Uint16 = 1,

    /// <summary>32-bit indices.</summary>
    Uint32 = 2,
}

/// <summary>How vertices form primitives.</summary>
public enum PrimitiveTopology : uint
{
    /// <summary>Independent triangles.</summary>
    TriangleList = 1,

    /// <summary>A triangle strip.</summary>
    TriangleStrip = 2,

    /// <summary>Independent lines.</summary>
    LineList = 3,

    /// <summary>A line strip.</summary>
    LineStrip = 4,

    /// <summary>Points.</summary>
    PointList = 5,
}

/// <summary>The format of one vertex attribute.</summary>
public enum VertexFormat : uint
{
    /// <summary>One 32-bit float.</summary>
    Float32 = 1,

    /// <summary>Two 32-bit floats.</summary>
    Float32x2 = 2,

    /// <summary>Three 32-bit floats.</summary>
    Float32x3 = 3,

    /// <summary>Four 32-bit floats.</summary>
    Float32x4 = 4,

    /// <summary>One 32-bit unsigned integer.</summary>
    Uint32 = 5,

    /// <summary>Four 8-bit normalised channels.</summary>
    Unorm8x4 = 6,
}

/// <summary>How a sampler treats coordinates outside 0 to 1.</summary>
public enum AddressMode : uint
{
    /// <summary>Clamp to the edge texel.</summary>
    ClampToEdge = 1,

    /// <summary>Repeat.</summary>
    Repeat = 2,

    /// <summary>Repeat, mirrored.</summary>
    MirrorRepeat = 3,
}

/// <summary>A sampler's filter.</summary>
public enum FilterMode : uint
{
    /// <summary>The nearest texel.</summary>
    Nearest = 1,

    /// <summary>Linear interpolation.</summary>
    Linear = 2,
}

/// <summary>How a render pipeline blends its fragment output with what the color attachment already holds. Every color attachment of the pipeline uses the same mode.</summary>
public enum BlendMode : uint
{
    /// <summary>The output replaces the attachment: no blending.</summary>
    Opaque = 0,

    /// <summary>Straight alpha: color = source * source alpha + destination * (1 - source alpha). The alpha channel accumulates as source alpha + destination alpha * (1 - source alpha).</summary>
    Alpha = 1,

    /// <summary>Premultiplied alpha: color = source + destination * (1 - source alpha), the source color already scaled by its alpha.</summary>
    Premultiplied = 2,

    /// <summary>Additive: color = source * source alpha + destination. The destination alpha is kept.</summary>
    Additive = 3,
}

/// <summary>Which faces of a triangle a render pipeline discards before rasterising. Lines and points are never culled.</summary>
public enum CullMode : uint
{
    /// <summary>Both faces are drawn.</summary>
    None = 0,

    /// <summary>Front faces are discarded.</summary>
    Front = 1,

    /// <summary>Back faces are discarded.</summary>
    Back = 2,
}

/// <summary>The winding order that makes a triangle a front face, as seen with clip space's +X to the right and +Y up (the same on every Backend, as in WebGPU).</summary>
public enum FrontFace : uint
{
    /// <summary>A triangle whose vertices run counterclockwise is a front face.</summary>
    CounterClockwise = 0,

    /// <summary>A triangle whose vertices run clockwise is a front face.</summary>
    Clockwise = 1,
}
