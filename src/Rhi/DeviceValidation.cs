using System;
using System.Collections.Generic;

namespace DotNetGE.Rhi;

// The creation-time half of the managed validation layer (ADR 0008). Each Validate method reports at most one diagnostic for a
// descriptor, the first misuse it finds, and returns false so the Device yields the null handle and never reaches the Backend.
public sealed partial class Device
{
    private const BufferUsage AllBufferUsage = BufferUsage.CopySrc | BufferUsage.CopyDst | BufferUsage.Index | BufferUsage.Vertex | BufferUsage.Uniform | BufferUsage.Storage;
    private const TextureUsage AllTextureUsage = TextureUsage.CopySrc | TextureUsage.CopyDst | TextureUsage.TextureBinding | TextureUsage.StorageBinding | TextureUsage.RenderAttachment;
    private const ShaderStage AllShaderStages = ShaderStage.Vertex | ShaderStage.Fragment | ShaderStage.Compute;

    internal static bool IsBufferBinding(BindingKind kind) => kind is BindingKind.UniformBuffer or BindingKind.StorageBuffer or BindingKind.ReadOnlyStorageBuffer;

    internal static bool IsStorageBinding(BindingKind kind) => kind is BindingKind.StorageBuffer or BindingKind.ReadOnlyStorageBuffer;

    /// <summary>True when two bind group layouts bind the same things in the same way, labels aside.</summary>
    internal static bool LayoutsCompatible(BindGroupLayoutDescriptor a, BindGroupLayoutDescriptor b)
    {
        if (ReferenceEquals(a, b))
        {
            return true;
        }

        if (a.Entries.Count != b.Entries.Count)
        {
            return false;
        }

        var theirs = new Dictionary<uint, BindGroupLayoutEntry>();
        foreach (var entry in b.Entries)
        {
            theirs[entry.Binding] = entry;
        }

        foreach (var entry in a.Entries)
        {
            if (!theirs.TryGetValue(entry.Binding, out var other) || other != entry)
            {
                return false;
            }
        }

        return true;
    }

    private bool ValidateBuffer(BufferDescriptor d)
    {
        var limits = Limits;
        if (d.Size == 0)
        {
            Report(ValidationError.InvalidBufferDescriptor, "createBuffer: the size is 0; a buffer needs at least one byte.");
            return false;
        }

        if (d.Usage == BufferUsage.None || (d.Usage & ~AllBufferUsage) != 0)
        {
            Report(ValidationError.InvalidBufferDescriptor, $"createBuffer: the usage {d.Usage} is empty or has unknown bits.");
            return false;
        }

        if (d.Size > limits.MaxBufferSize)
        {
            Report(ValidationError.InvalidBufferDescriptor, $"createBuffer: the size {d.Size} is above the maxBufferSize limit {limits.MaxBufferSize}.");
            return false;
        }

        return true;
    }

    private bool ValidateTexture(TextureDescriptor d)
    {
        var limits = Limits;
        if (d.Width == 0 || d.Height == 0 || d.Width > limits.MaxTextureDimension2D || d.Height > limits.MaxTextureDimension2D)
        {
            Report(ValidationError.InvalidTextureDescriptor, $"createTexture: the size {d.Width}x{d.Height} must be between 1 and the maxTextureDimension2D limit {limits.MaxTextureDimension2D}.");
            return false;
        }

        if (d.Format == TextureFormat.Undefined || !Enum.IsDefined(d.Format))
        {
            Report(ValidationError.InvalidTextureDescriptor, $"createTexture: the format {d.Format} is not a texture format.");
            return false;
        }

        if (d.Usage == TextureUsage.None || (d.Usage & ~AllTextureUsage) != 0)
        {
            Report(ValidationError.InvalidTextureDescriptor, $"createTexture: the usage {d.Usage} is empty or has unknown bits.");
            return false;
        }

        if (TextureFormats.IsCompressed(d.Format))
        {
            // The BC formats are an optional Feature in WebGPU and so here (ADR 0037); a BC texture is whole blocks, and a block cannot be rendered to or stored into.
            if (!System.Linq.Enumerable.Contains(Features, FeatureNames.ToName(Feature.TextureCompressionBc)))
            {
                Report(ValidationError.InvalidTextureDescriptor, $"createTexture: the format {d.Format} needs the texture-compression-bc Feature, which the Backend does not advertise.");
                return false;
            }

            if (d.Width % TextureFormats.BlockWidth(d.Format) != 0 || d.Height % TextureFormats.BlockHeight(d.Format) != 0)
            {
                Report(ValidationError.InvalidTextureDescriptor, $"createTexture: the {d.Format} size {d.Width}x{d.Height} must be a multiple of the 4x4 block.");
                return false;
            }

            if ((d.Usage & (TextureUsage.RenderAttachment | TextureUsage.StorageBinding)) != 0)
            {
                Report(ValidationError.InvalidTextureDescriptor, $"createTexture: the compressed format {d.Format} cannot be rendered to or stored into; the usage is {d.Usage}.");
                return false;
            }
        }

        if (d.DepthOrArrayLayers == 0 || d.DepthOrArrayLayers > limits.MaxTextureArrayLayers)
        {
            Report(ValidationError.InvalidTextureDescriptor, $"createTexture: the layer count {d.DepthOrArrayLayers} must be between 1 and the maxTextureArrayLayers limit {limits.MaxTextureArrayLayers}.");
            return false;
        }

        var maxMips = MaxMipLevels(d.Width, d.Height);
        if (d.MipLevelCount == 0 || d.MipLevelCount > maxMips)
        {
            Report(ValidationError.InvalidTextureDescriptor, $"createTexture: the mip level count {d.MipLevelCount} must be between 1 and {maxMips} for a {d.Width}x{d.Height} texture.");
            return false;
        }

        return true;
    }

    private static uint MaxMipLevels(uint width, uint height) => (uint)(32 - System.Numerics.BitOperations.LeadingZeroCount(Math.Max(width, height)));

    private bool ValidateSampler(SamplerDescriptor d)
    {
        if (!Enum.IsDefined(d.AddressModeU) || !Enum.IsDefined(d.AddressModeV) || !Enum.IsDefined(d.AddressModeW)
            || !Enum.IsDefined(d.MagFilter) || !Enum.IsDefined(d.MinFilter) || !Enum.IsDefined(d.MipmapFilter))
        {
            Report(ValidationError.InvalidSamplerDescriptor, "createSampler: an address mode or filter is not a defined value.");
            return false;
        }

        return true;
    }

    private bool ValidateShaderModule(ShaderModuleDescriptor d)
    {
        if (d.Format == ShaderFormat.Undefined || !Enum.IsDefined(d.Format))
        {
            Report(ValidationError.InvalidShaderModule, $"createShaderModule: the format {d.Format} is not a shader format; a blob must be tagged.");
            return false;
        }

        if (d.Code.IsEmpty)
        {
            Report(ValidationError.InvalidShaderModule, "createShaderModule: the code is empty.");
            return false;
        }

        var accepted = _backend.Capabilities.ShaderFormat;
        if (d.Format != accepted)
        {
            Report(ValidationError.InvalidShaderModule, $"createShaderModule: the {_backend.Name} Backend consumes {accepted} shaders, not {d.Format}.");
            return false;
        }

        // A SPIR-V module is a stream of 32-bit words that starts with the magic number; a driver given anything else may crash instead of failing.
        if (d.Format == ShaderFormat.SpirV)
        {
            var code = d.Code.Span;
            if (code.Length % 4 != 0 || System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(code) != 0x07230203u)
            {
                Report(ValidationError.InvalidShaderModule, "createShaderModule: the blob is not SPIR-V (it must be whole 32-bit words and start with the magic number 0x07230203).");
                return false;
            }
        }

        return true;
    }

    private bool ValidateBindGroupLayout(BindGroupLayoutDescriptor d)
    {
        var limits = Limits;
        if (d.Entries.Count > limits.MaxBindingsPerBindGroup)
        {
            Report(ValidationError.InvalidBindGroupLayout, $"createBindGroupLayout: {d.Entries.Count} bindings are above the maxBindingsPerBindGroup limit {limits.MaxBindingsPerBindGroup}.");
            return false;
        }

        var seen = new HashSet<uint>();
        foreach (var entry in d.Entries)
        {
            if (!seen.Add(entry.Binding))
            {
                Report(ValidationError.InvalidBindGroupLayout, $"createBindGroupLayout: binding {entry.Binding} appears twice.");
                return false;
            }

            if (!Enum.IsDefined(entry.Kind))
            {
                Report(ValidationError.InvalidBindGroupLayout, $"createBindGroupLayout: binding {entry.Binding} has an unknown kind.");
                return false;
            }

            if (entry.Visibility == ShaderStage.None || (entry.Visibility & ~AllShaderStages) != 0)
            {
                Report(ValidationError.InvalidBindGroupLayout, $"createBindGroupLayout: binding {entry.Binding} is visible to no shader stage, or to an unknown one.");
                return false;
            }

            if (entry.HasDynamicOffset && !IsBufferBinding(entry.Kind))
            {
                Report(ValidationError.InvalidBindGroupLayout, $"createBindGroupLayout: binding {entry.Binding} is a {entry.Kind}; only buffer bindings take a dynamic offset.");
                return false;
            }

            if (!Enum.IsDefined(entry.SampleType) || (entry.SampleType != TextureSampleType.Float && entry.Kind != BindingKind.SampledTexture))
            {
                Report(ValidationError.InvalidBindGroupLayout, $"createBindGroupLayout: binding {entry.Binding} is a {entry.Kind} with sample type {entry.SampleType}; only a sampled texture takes a sample type other than Float, and it must be a defined one.");
                return false;
            }
        }

        return true;
    }

    private bool ValidatePipelineLayout(PipelineLayoutDescriptor d, List<BindGroupLayoutDescriptor> layouts)
    {
        var limits = Limits;
        if (d.BindGroupLayouts.Count > limits.MaxBindGroups)
        {
            Report(ValidationError.InvalidPipelineLayout, $"createPipelineLayout: {d.BindGroupLayouts.Count} bind groups are above the maxBindGroups limit {limits.MaxBindGroups}.");
            return false;
        }

        uint dynamicUniform = 0;
        uint dynamicStorage = 0;
        for (var i = 0; i < d.BindGroupLayouts.Count; i++)
        {
            if (!Resolve(BindGroupLayouts, d.BindGroupLayouts[i].Value, $"createPipelineLayout: bind group layout {i}", out var layout))
            {
                return false;
            }

            layouts.Add(layout);
            foreach (var entry in layout.Entries)
            {
                if (entry.HasDynamicOffset)
                {
                    if (IsStorageBinding(entry.Kind))
                    {
                        dynamicStorage++;
                    }
                    else
                    {
                        dynamicUniform++;
                    }
                }
            }
        }

        if (dynamicUniform > limits.MaxDynamicUniformBuffersPerPipelineLayout || dynamicStorage > limits.MaxDynamicStorageBuffersPerPipelineLayout)
        {
            Report(ValidationError.InvalidPipelineLayout, $"createPipelineLayout: {dynamicUniform} dynamic uniform and {dynamicStorage} dynamic storage buffers are above the per-layout limits ({limits.MaxDynamicUniformBuffersPerPipelineLayout} and {limits.MaxDynamicStorageBuffersPerPipelineLayout}).");
            return false;
        }

        return true;
    }

    private bool ValidateBindGroup(BindGroupDescriptor d, out BindGroupLayoutDescriptor? layout)
    {
        layout = null;
        if (!Resolve(BindGroupLayouts, d.Layout.Value, "createBindGroup: the layout", out var resolved))
        {
            return false;
        }

        layout = resolved;
        var provided = new Dictionary<uint, BindGroupEntry>();
        foreach (var entry in d.Entries)
        {
            if (!provided.TryAdd(entry.Binding, entry))
            {
                Report(ValidationError.BindGroupLayoutMismatch, $"createBindGroup: binding {entry.Binding} is given twice.");
                return false;
            }
        }

        var declared = new HashSet<uint>();
        foreach (var slot in resolved.Entries)
        {
            declared.Add(slot.Binding);
            if (!provided.TryGetValue(slot.Binding, out var entry))
            {
                Report(ValidationError.BindGroupLayoutMismatch, $"createBindGroup: the layout declares binding {slot.Binding} ({slot.Kind}) but the group does not provide it.");
                return false;
            }

            if (!ValidateBinding(slot, entry))
            {
                return false;
            }
        }

        foreach (var binding in provided.Keys)
        {
            if (!declared.Contains(binding))
            {
                Report(ValidationError.BindGroupLayoutMismatch, $"createBindGroup: binding {binding} is not in the layout.");
                return false;
            }
        }

        return true;
    }

    private bool ValidateBinding(BindGroupLayoutEntry slot, BindGroupEntry entry)
    {
        var role = $"createBindGroup: binding {slot.Binding}";
        var limits = Limits;
        var isBuffer = !entry.Buffer.IsNull;
        var isTexture = !entry.Texture.IsNull;
        var isSampler = !entry.Sampler.IsNull;
        var given = (isBuffer ? 1 : 0) + (isTexture ? 1 : 0) + (isSampler ? 1 : 0);
        var wants = IsBufferBinding(slot.Kind) ? "buffer" : slot.Kind == BindingKind.Sampler ? "sampler" : "texture";
        var matches = given == 1 && (IsBufferBinding(slot.Kind) ? isBuffer : slot.Kind == BindingKind.Sampler ? isSampler : isTexture);
        if (!matches)
        {
            Report(ValidationError.BindGroupLayoutMismatch, $"{role} is a {slot.Kind} and needs exactly one {wants}, but {(given == 0 ? "none" : given.ToString(System.Globalization.CultureInfo.InvariantCulture))} resource{(given == 1 ? " of another kind was" : "s were")} given.");
            return false;
        }

        if (isSampler)
        {
            return Resolve(Samplers, entry.Sampler.Value, role, out _);
        }

        if (isTexture)
        {
            if (!Resolve(Textures, entry.Texture.Value, role, out var texture))
            {
                return false;
            }

            var needed = slot.Kind == BindingKind.StorageTexture ? TextureUsage.StorageBinding : TextureUsage.TextureBinding;
            if ((texture.Usage & needed) == 0)
            {
                Report(ValidationError.TextureUsageMismatch, $"{role} is a {slot.Kind}, so its texture needs usage {needed}, but it has {texture.Usage}.");
                return false;
            }

            if (slot.Kind == BindingKind.SampledTexture)
            {
                var depth = TextureFormats.IsDepth(texture.Format);
                if ((slot.SampleType == TextureSampleType.Float && depth) || (slot.SampleType == TextureSampleType.Depth && !depth))
                {
                    Report(ValidationError.BindGroupLayoutMismatch, $"{role} has sample type {slot.SampleType}, which a {texture.Format} texture does not satisfy (a depth texture needs UnfilterableFloat or Depth, and Depth needs a depth texture).");
                    return false;
                }
            }

            return true;
        }

        if (!Resolve(Buffers, entry.Buffer.Value, role, out var buffer))
        {
            return false;
        }

        var neededUsage = IsStorageBinding(slot.Kind) ? BufferUsage.Storage : BufferUsage.Uniform;
        if ((buffer.Usage & neededUsage) == 0)
        {
            Report(ValidationError.BufferUsageMismatch, $"{role} is a {slot.Kind}, so its buffer needs usage {neededUsage}, but it has {buffer.Usage}.");
            return false;
        }

        if (entry.Offset > buffer.Size)
        {
            Report(ValidationError.BindingOutOfBounds, $"{role}: the offset {entry.Offset} is past the end of the {buffer.Size}-byte buffer.");
            return false;
        }

        var size = entry.Size == 0 ? buffer.Size - entry.Offset : entry.Size;
        if (size == 0 || size > buffer.Size - entry.Offset)
        {
            Report(ValidationError.BindingOutOfBounds, $"{role}: the range {entry.Offset}+{size} reaches past the end of the {buffer.Size}-byte buffer.");
            return false;
        }

        var maxSize = IsStorageBinding(slot.Kind) ? limits.MaxStorageBufferBindingSize : limits.MaxUniformBufferBindingSize;
        if (size > maxSize)
        {
            Report(ValidationError.BindingOutOfBounds, $"{role}: the range of {size} bytes is above the {(IsStorageBinding(slot.Kind) ? "maxStorageBufferBindingSize" : "maxUniformBufferBindingSize")} limit {maxSize}.");
            return false;
        }

        var alignment = IsStorageBinding(slot.Kind) ? limits.MinStorageBufferOffsetAlignment : limits.MinUniformBufferOffsetAlignment;
        if (entry.Offset % alignment != 0)
        {
            Report(ValidationError.BindingOutOfBounds, $"{role}: the offset {entry.Offset} is not a multiple of the {alignment}-byte offset alignment.");
            return false;
        }

        if (slot.MinBindingSize > size)
        {
            Report(ValidationError.BindingOutOfBounds, $"{role}: the range of {size} bytes is below the layout's minimum binding size {slot.MinBindingSize}.");
            return false;
        }

        return true;
    }

    private bool ValidateStage(ProgrammableStage stage, string role)
    {
        if (!Resolve(ShaderModules, stage.Module.Value, role + " shader module", out _))
        {
            return false;
        }

        return true;
    }

    private bool ValidateRenderPipeline(RenderPipelineDescriptor d, out PipelineLayoutInfo? layout)
    {
        layout = null;
        var limits = Limits;
        if (!Resolve(PipelineLayouts, d.Layout.Value, "createRenderPipeline: the layout", out var resolved))
        {
            return false;
        }

        layout = resolved;
        if (!ValidateStage(d.Vertex, "createRenderPipeline: the vertex stage's"))
        {
            return false;
        }

        if (string.IsNullOrEmpty(d.Vertex.EntryPoint))
        {
            Report(ValidationError.InvalidRenderPipeline, "createRenderPipeline: the vertex stage has no entry point name.");
            return false;
        }

        if (d.Fragment is { } fragment)
        {
            if (!ValidateStage(fragment, "createRenderPipeline: the fragment stage's"))
            {
                return false;
            }

            if (string.IsNullOrEmpty(fragment.EntryPoint))
            {
                Report(ValidationError.InvalidRenderPipeline, "createRenderPipeline: the fragment stage has no entry point name.");
                return false;
            }
        }
        else if (d.ColorFormats.Count > 0)
        {
            Report(ValidationError.InvalidRenderPipeline, "createRenderPipeline: color attachment formats are given but there is no fragment stage to write them.");
            return false;
        }

        if (d.ColorFormats.Count > limits.MaxColorAttachments)
        {
            Report(ValidationError.InvalidRenderPipeline, $"createRenderPipeline: {d.ColorFormats.Count} color attachments are above the maxColorAttachments limit {limits.MaxColorAttachments}.");
            return false;
        }

        foreach (var format in d.ColorFormats)
        {
            if (format == TextureFormat.Undefined || !Enum.IsDefined(format) || TextureFormats.IsDepth(format))
            {
                Report(ValidationError.InvalidRenderPipeline, $"createRenderPipeline: {format} is not a color attachment format.");
                return false;
            }
        }

        if (d.DepthFormat != TextureFormat.Undefined && !TextureFormats.IsDepth(d.DepthFormat))
        {
            Report(ValidationError.InvalidRenderPipeline, $"createRenderPipeline: {d.DepthFormat} is not a depth format.");
            return false;
        }

        if (!Enum.IsDefined(d.Topology))
        {
            Report(ValidationError.InvalidRenderPipeline, "createRenderPipeline: the topology is not a defined value.");
            return false;
        }

        if (!Enum.IsDefined(d.CullMode))
        {
            Report(ValidationError.InvalidRenderPipeline, "createRenderPipeline: the cull mode is not a defined value.");
            return false;
        }

        if (!Enum.IsDefined(d.FrontFace))
        {
            Report(ValidationError.InvalidRenderPipeline, "createRenderPipeline: the front face is not a defined value.");
            return false;
        }

        if (!float.IsFinite(d.DepthBias.SlopeScale) || !float.IsFinite(d.DepthBias.Clamp))
        {
            Report(ValidationError.InvalidRenderPipeline, "createRenderPipeline: the depth bias slope scale and clamp must be finite numbers.");
            return false;
        }

        if (!d.DepthBias.IsZero && d.Topology is not (PrimitiveTopology.TriangleList or PrimitiveTopology.TriangleStrip))
        {
            Report(ValidationError.InvalidRenderPipeline, $"createRenderPipeline: a depth bias applies to triangles only, and the topology is {d.Topology}.");
            return false;
        }

        if (d.VertexBuffers.Count > limits.MaxVertexBuffers)
        {
            Report(ValidationError.InvalidRenderPipeline, $"createRenderPipeline: {d.VertexBuffers.Count} vertex buffers are above the maxVertexBuffers limit {limits.MaxVertexBuffers}.");
            return false;
        }

        var locations = new HashSet<uint>();
        foreach (var vertexBuffer in d.VertexBuffers)
        {
            foreach (var attribute in vertexBuffer.Attributes)
            {
                if (!Enum.IsDefined(attribute.Format))
                {
                    Report(ValidationError.InvalidRenderPipeline, "createRenderPipeline: a vertex attribute has an unknown format.");
                    return false;
                }

                if (!locations.Add(attribute.ShaderLocation))
                {
                    Report(ValidationError.InvalidRenderPipeline, $"createRenderPipeline: shader location {attribute.ShaderLocation} is used by two vertex attributes.");
                    return false;
                }
            }
        }

        return true;
    }

    private bool ValidateComputePipeline(ComputePipelineDescriptor d, out PipelineLayoutInfo? layout)
    {
        layout = null;
        if (!Resolve(PipelineLayouts, d.Layout.Value, "createComputePipeline: the layout", out var resolved))
        {
            return false;
        }

        layout = resolved;
        if (!ValidateStage(d.Compute, "createComputePipeline: the compute stage's"))
        {
            return false;
        }

        if (string.IsNullOrEmpty(d.Compute.EntryPoint))
        {
            Report(ValidationError.InvalidComputePipeline, "createComputePipeline: the compute stage has no entry point name.");
            return false;
        }

        return true;
    }
}
