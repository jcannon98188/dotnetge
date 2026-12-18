using System;
using System.Collections.Generic;
using DotNetGE.Bindings.D3D12;
using Dev = DotNetGE.Bindings.D3D12.Device;
using D3dFeature = DotNetGE.Bindings.D3D12.Feature;

namespace DotNetGE.Rhi.D3D12;

/// <summary>One adapter the Backend can run on: what DXGI says about it and the Limits Direct3D 12 gives it.</summary>
internal sealed record D3D12Adapter(int Index, string Name, AdapterKind Kind, Limits Limits);

/// <summary>Maps what Direct3D 12 reports onto the RHI's Limits (ADR 0008: the Limits mirror WebGPU's).</summary>
internal static class D3D12Limits
{
    /// <summary>
    /// The Limits of a feature level 11_0 adapter with the given resource binding tier (1 to 3) and memory. Tier 1 caps the descriptors a stage can see, and a feature
    /// level 11_0 device has 8 UAV slots at tier 1 and none in the vertex stage; a feature level 11_1 device has 64 UAV slots in every stage; tier 2 has 64; tier 3 has no cap, which the Limits express as a large number.
    /// </summary>
    public static Limits Map(int bindingTier, ulong dedicatedVideoMemory, ulong sharedSystemMemory, bool level11_1 = false)
    {
        const uint Unbounded = 1_000_000;
        var srvs = bindingTier >= 2 ? Unbounded : 128u;
        var uavs = bindingTier >= 3 ? Unbounded : bindingTier == 2 || level11_1 ? 64u : 8u;
        var cbvs = bindingTier >= 3 ? Unbounded : 14u;
        var samplers = bindingTier >= 2 ? 2048u : 16u;
        var budget = dedicatedVideoMemory + sharedSystemMemory;
        var maxBuffer = Math.Clamp(budget / 4, 268_435_456UL, 2_147_483_648UL);

        return new Limits
        {
            MaxTextureDimension1D = 16384,
            MaxTextureDimension2D = 16384,
            MaxTextureDimension3D = 2048,
            MaxTextureArrayLayers = 2048,
            MaxBindGroups = 16,
            MaxBindGroupsPlusVertexBuffers = 32,
            MaxBindingsPerBindGroup = 65536,
            MaxDynamicUniformBuffersPerPipelineLayout = 64,
            MaxDynamicStorageBuffersPerPipelineLayout = 64,
            MaxSampledTexturesPerShaderStage = srvs,
            MaxSamplersPerShaderStage = samplers,
            MaxStorageBuffersPerShaderStage = uavs,
            MaxStorageBuffersInVertexStage = uavs,
            MaxStorageBuffersInFragmentStage = uavs,
            MaxStorageTexturesPerShaderStage = uavs,
            MaxStorageTexturesInVertexStage = level11_1 ? uavs : 0,
            MaxStorageTexturesInFragmentStage = uavs,
            MaxUniformBuffersPerShaderStage = cbvs,
            MaxUniformBufferBindingSize = 65536,
            MaxStorageBufferBindingSize = 536_870_912,
            MinUniformBufferOffsetAlignment = 256,
            MinStorageBufferOffsetAlignment = 256,
            MaxVertexBuffers = 16,
            MaxBufferSize = maxBuffer,
            MaxVertexAttributes = 32,
            MaxVertexBufferArrayStride = 2048,
            MaxInterStageShaderVariables = 32,
            MaxColorAttachments = 8,
            MaxColorAttachmentBytesPerSample = 128,
            MaxComputeWorkgroupStorageSize = 32768,
            MaxComputeInvocationsPerWorkgroup = 1024,
            MaxComputeWorkgroupSizeX = 1024,
            MaxComputeWorkgroupSizeY = 1024,
            MaxComputeWorkgroupSizeZ = 64,
            MaxComputeWorkgroupsPerDimension = 65535,
        };
    }

    /// <summary>The Limits <paramref name="actual"/> falls short of <paramref name="required"/> on, named for a message; empty when it meets every one.</summary>
    public static List<string> Shortfalls(Limits required, Limits actual)
    {
        var shortfalls = new List<string>();
        foreach (var limit in LimitNames.All)
        {
            if (!limit.IsMet(required.Get(limit), actual.Get(limit)))
            {
                shortfalls.Add($"{limit.ToName()} needs {required.Get(limit)} but the adapter has {actual.Get(limit)}");
            }
        }

        return shortfalls;
    }
}

/// <summary>Enumerates DXGI adapters that can run the Backend (feature level 11_0 or better) and opens one.</summary>
internal static unsafe class D3D12Adapters
{
    /// <summary>The adapters, hardware as DXGI lists them and the software one (WARP) last. An adapter that cannot make a feature level 11_0 device is left out.</summary>
    public static List<D3D12Adapter> Enumerate(D3D12Library library)
    {
        var result = new List<D3D12Adapter>();
        var factory = library.NewFactory();
        try
        {
            var iid = Iid.DxgiAdapter1;
            var software = false;
            for (uint i = 0; ; i++)
            {
                void* adapter = null;
                if (DxgiFactory.EnumAdapters1(factory, i, &adapter) < 0)
                {
                    break;
                }

                try
                {
                    if (Describe(library, adapter, (int)i) is { } described)
                    {
                        software |= described.Kind == AdapterKind.Software;
                        result.Add(described);
                    }
                }
                finally
                {
                    Com.Release(adapter);
                }
            }

            if (!software)
            {
                void* warp = null;
                if (DxgiFactory.EnumWarpAdapter(factory, &iid, &warp) >= 0)
                {
                    try
                    {
                        if (Describe(library, warp, -1) is { } described)
                        {
                            result.Add(described);
                        }
                    }
                    finally
                    {
                        Com.Release(warp);
                    }
                }
            }
        }
        finally
        {
            Com.Release(factory);
        }

        return result;
    }

    /// <summary>Opens adapter <paramref name="index"/> (-1 is WARP). The caller releases it.</summary>
    public static void* Open(D3D12Library library, int index)
    {
        var factory = library.NewFactory();
        try
        {
            void* adapter = null;
            int hr;
            if (index < 0)
            {
                var iid = Iid.DxgiAdapter1;
                hr = DxgiFactory.EnumWarpAdapter(factory, &iid, &adapter);
            }
            else
            {
                hr = DxgiFactory.EnumAdapters1(factory, (uint)index, &adapter);
            }

            return hr >= 0 ? adapter : throw new InvalidOperationException($"The DXGI adapter {index} could not be opened: 0x{hr:X8}.");
        }
        finally
        {
            Com.Release(factory);
        }
    }

    private static D3D12Adapter? Describe(D3D12Library library, void* adapter, int index)
    {
        AdapterDesc1 desc;
        if (DxgiAdapter.GetDesc1(adapter, &desc) < 0 || (desc.Flags & AdapterFlags.Remote) != 0)
        {
            return null;
        }

        var iid = Iid.Device;
        void* device = null;
        if (Exports.CreateDevice(library.CreateDevice, adapter, FeatureLevel.Level11_0, &iid, &device) < 0)
        {
            return null;
        }

        try
        {
            FeatureDataD3D12Options options = default;
            var tier = Dev.CheckFeatureSupport(device, D3dFeature.D3D12Options, &options, (uint)sizeof(FeatureDataD3D12Options)) >= 0 ? options.ResourceBindingTier : 1;
            void* device11_1 = null;
            var level11_1 = Exports.CreateDevice(library.CreateDevice, adapter, FeatureLevel.Level11_1, &iid, &device11_1) >= 0;
            Com.Release(device11_1);
            var software = (desc.Flags & AdapterFlags.Software) != 0;
            var kind = software ? AdapterKind.Software : (ulong)desc.DedicatedVideoMemory >= 512UL * 1024 * 1024 ? AdapterKind.Discrete : AdapterKind.Integrated;
            var name = new string(desc.Description);
            return new D3D12Adapter(index, name, kind, D3D12Limits.Map(tier, (ulong)desc.DedicatedVideoMemory, (ulong)desc.SharedSystemMemory, level11_1));
        }
        finally
        {
            Com.Release(device);
        }
    }
}

/// <summary>
/// Lists the Direct3D 12 adapters before any Device exists (ADR 0022): whether Direct3D 12 is there at all and which adapters can run the Backend. The start-up check reads
/// it to drop adapters that fail a Requirement, rank the rest and choose one. WARP, the software adapter, is listed with <see cref="AdapterKind.Software"/>.
/// </summary>
public sealed class D3D12AdapterSource : IAdapterSource
{
    private readonly string? _libraryPath;

    /// <summary>Creates an adapter source. <paramref name="libraryPath"/> names the <c>d3d12.dll</c> to use; the default is the system's.</summary>
    public D3D12AdapterSource(string? libraryPath = null)
    {
        _libraryPath = libraryPath;
    }

    /// <inheritdoc />
    public bool GraphicsApiAvailable => D3D12Library.TryLoad(_libraryPath, out _, out _);

    /// <inheritdoc />
    public IReadOnlyList<AdapterInfo> EnumerateAdapters()
    {
        if (!D3D12Library.TryLoad(_libraryPath, out var library, out _))
        {
            return [];
        }

        var infos = new List<AdapterInfo>();
        foreach (var adapter in D3D12Adapters.Enumerate(library!))
        {
            // The one optional Feature the Backend offers is texture-compression-bc (ADR 0040), which every adapter has.
            infos.Add(new AdapterInfo(adapter.Name, adapter.Kind, new FeatureSet([Feature.TextureCompressionBc]), adapter.Limits));
        }

        return infos;
    }
}
