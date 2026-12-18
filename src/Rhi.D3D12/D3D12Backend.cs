using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using DotNetGE.Bindings.D3D12;
using Dev = DotNetGE.Bindings.D3D12.Device;

namespace DotNetGE.Rhi.D3D12;

/// <summary>
/// The Direct3D 12 Backend (ADR 0008, ADR 0009). It consumes the signed DXIL the managed DXIL backend emits (<see cref="DxilModule"/>), runs on any feature level 11_0 adapter
/// including WARP, and records every Frame into one direct command list: the Queue's writes, the submitted encoders, then the readbacks. It presents to a Win32 window through a
/// flip-model swapchain (<see cref="IPresentingBackend"/>, ADR 0033), and it is not the Windows default Backend: Vulkan stays that until the DXIL gates pass in CI (ADR 0009, <see cref="D3D12Policy"/>).
/// </summary>
public sealed unsafe partial class D3D12Backend : IBackend, IDisposable
{
    private const int MaxFramesInFlight = 3;

    /// <summary>The register space of the root constant that carries a draw's first instance; the Shader Compiler's DXIL backend declares the same one (<c>DxilEmitter.FirstInstanceSpace</c>).</summary>
    private const uint FirstInstanceSpace = 4000;

    private readonly D3D12Context _cx;
    private readonly CpuDescriptorAllocator _rtv;
    private readonly CpuDescriptorAllocator _dsv;
    private readonly CpuDescriptorAllocator _views;
    private readonly CpuDescriptorAllocator _samplerBlocks;
    private readonly ConcurrentDictionary<ulong, BufferEntry> _buffers = new();
    private readonly ConcurrentDictionary<ulong, TextureEntry> _textures = new();
    private readonly ConcurrentDictionary<ulong, SamplerEntry> _samplers = new();
    private readonly ConcurrentDictionary<ulong, ShaderEntry> _shaders = new();
    private readonly ConcurrentDictionary<ulong, BindGroupLayoutRecord> _bindGroupLayouts = new();
    private readonly ConcurrentDictionary<ulong, PipelineLayoutEntry> _pipelineLayouts = new();
    private readonly ConcurrentDictionary<ulong, BindGroupRecord> _bindGroups = new();
    private readonly ConcurrentDictionary<ulong, PipelineEntry> _renderPipelines = new();
    private readonly ConcurrentDictionary<ulong, PipelineEntry> _computePipelines = new();
    private readonly object _sync = new();
    private bool _disposed;

    /// <summary>Creates the Backend on the adapter <paramref name="options"/> select.</summary>
    /// <exception cref="InvalidOperationException">Direct3D 12 is not available, or no adapter can run the Backend with the requested Limits.</exception>
    public D3D12Backend(D3D12BackendOptions? options = null)
    {
        options ??= new D3D12BackendOptions();
        if (!D3D12Library.TryLoad(options.LibraryPath, out var library, out var error))
        {
            throw new InvalidOperationException(error);
        }

        var validation = options.EnableValidation || Environment.GetEnvironmentVariable("DOTNETGE_D3D12_VALIDATION") == "1";
        var adapter = Select(D3D12Adapters.Enumerate(library!), options);
        _cx = D3D12Context.Create(library!, adapter, validation);
        try
        {
            _rtv = new CpuDescriptorAllocator(_cx, DescriptorHeapType.Rtv, 256);
            _dsv = new CpuDescriptorAllocator(_cx, DescriptorHeapType.Dsv, 256);
            _views = new CpuDescriptorAllocator(_cx, DescriptorHeapType.CbvSrvUav, 16384);
            _samplerBlocks = new CpuDescriptorAllocator(_cx, DescriptorHeapType.Sampler, 2048);
        }
        catch
        {
            _cx.Dispose();
            throw;
        }

        // Every Direct3D 12 adapter samples BC1 to BC7 (they are required of feature level 11_0), so texture-compression-bc is always on (ADR 0040).
        Capabilities = new BackendCapabilities(options.Limits, [FeatureNames.ToName(Feature.TextureCompressionBc)], ExecutesGpuWork: true) { ShaderFormat = ShaderFormat.Dxil };
    }

    /// <inheritdoc />
    public string Name => "D3D12";

    /// <inheritdoc />
    public BackendCapabilities Capabilities { get; }

    /// <summary>The name of the adapter the Backend runs on.</summary>
    public string AdapterName => _cx.AdapterName;

    /// <summary>The kind of the adapter the Backend runs on.</summary>
    public AdapterKind AdapterKind => _cx.AdapterKind;

    internal D3D12Faults Faults => _cx.Faults;

    internal D3D12Context Context => _cx;

    private static D3D12Adapter Select(List<D3D12Adapter> adapters, D3D12BackendOptions options)
    {
        if (adapters.Count == 0)
        {
            throw new InvalidOperationException("No Direct3D 12 adapter can run the D3D12 Backend: it needs feature level 11_0.");
        }

        var wanted = options.AdapterName ?? Environment.GetEnvironmentVariable("DOTNETGE_D3D12_ADAPTER");
        if (!string.IsNullOrEmpty(wanted))
        {
            var named = adapters.FirstOrDefault(a => string.Equals(a.Name, wanted, StringComparison.Ordinal))
                ?? throw new InvalidOperationException($"No Direct3D 12 adapter is named '{wanted}'. Adapters: {string.Join(", ", adapters.Select(a => "'" + a.Name + "'"))}.");
            var shortfalls = D3D12Limits.Shortfalls(options.Limits, named.Limits);
            return shortfalls.Count == 0
                ? named
                : throw new InvalidOperationException($"The Direct3D 12 adapter '{named.Name}' does not meet the requested Limits: {string.Join("; ", shortfalls)}.");
        }

        foreach (var adapter in adapters.OrderBy(a => a.Kind))
        {
            if (D3D12Limits.Shortfalls(options.Limits, adapter.Limits).Count == 0)
            {
                return adapter;
            }
        }

        var best = adapters.OrderBy(a => a.Kind).First();
        throw new InvalidOperationException($"No Direct3D 12 adapter meets the requested Limits. '{best.Name}': {string.Join("; ", D3D12Limits.Shortfalls(options.Limits, best.Limits))}.");
    }

    private static T Get<T>(ConcurrentDictionary<ulong, T> table, ulong handle, string kind)
        where T : class =>
        table.TryGetValue(handle, out var entry) ? entry : throw new InvalidOperationException($"The D3D12 Backend has no {kind} for the handle with slot {GpuHandle.Slot(handle)} and generation {GpuHandle.Generation(handle)}.");

    internal BufferEntry Buffer(BufferHandle handle) => Get(_buffers, handle.Value, "Buffer");

    internal TextureEntry Texture(TextureHandle handle) => Get(_textures, handle.Value, "Texture");

    internal BindGroupRecord BindGroup(BindGroupHandle handle) => Get(_bindGroups, handle.Value, "BindGroup");

    internal PipelineEntry RenderPipeline(RenderPipelineHandle handle) => Get(_renderPipelines, handle.Value, "RenderPipeline");

    internal PipelineEntry ComputePipeline(ComputePipelineHandle handle) => Get(_computePipelines, handle.Value, "ComputePipeline");

    // ---- buffers ----
    internal void* CreateCommittedBuffer(HeapType heapType, ulong width, ResourceFlags flags, ResourceStates state, string operation)
    {
        var heap = new HeapProperties { Type = heapType, CreationNodeMask = 1, VisibleNodeMask = 1 };
        var desc = new ResourceDesc
        {
            Dimension = ResourceDimension.Buffer,
            Width = width,
            Height = 1,
            DepthOrArraySize = 1,
            MipLevels = 1,
            SampleCount = 1,
            Layout = TextureLayout.RowMajor,
            Flags = flags,
        };
        var iid = Iid.Resource;
        void* resource = null;
        _cx.Check(Dev.CreateCommittedResource(_cx.Device, &heap, 0, &desc, state, null, &iid, &resource), operation);
        return resource;
    }

    /// <inheritdoc />
    public void CreateBuffer(BufferHandle handle, BufferDescriptor descriptor)
    {
        _cx.ThrowIfLost();
        var flags = (descriptor.Usage & BufferUsage.Storage) != 0 ? ResourceFlags.AllowUnorderedAccess : ResourceFlags.None;
        var resource = CreateCommittedBuffer(HeapType.Default, D3D12Mapping.AlignUp(Math.Max(descriptor.Size, 1), 256), flags, ResourceStates.Common, "CreateBuffer");
        _buffers[handle.Value] = new BufferEntry { Resource = resource, Size = descriptor.Size, Address = Resource.GetGpuVirtualAddress(resource) };
    }

    /// <inheritdoc />
    public void DestroyBuffer(BufferHandle handle)
    {
        if (_buffers.TryRemove(handle.Value, out var entry))
        {
            Com.Release(entry.Resource);
        }
    }

    // ---- textures ----
    /// <inheritdoc />
    public void CreateTexture(TextureHandle handle, TextureDescriptor descriptor)
    {
        _cx.ThrowIfLost();
        var depth = TextureFormats.IsDepth(descriptor.Format);
        var sampled = (descriptor.Usage & TextureUsage.TextureBinding) != 0;
        var attachment = (descriptor.Usage & TextureUsage.RenderAttachment) != 0;
        var resourceFormat = D3D12Mapping.ResourceFormat(descriptor.Format, depth && sampled);
        var viewFormat = depth ? Format.D32Float : resourceFormat;
        var flags = ResourceFlags.None;
        if (attachment)
        {
            flags |= depth ? ResourceFlags.AllowDepthStencil : ResourceFlags.AllowRenderTarget;
        }

        if ((descriptor.Usage & TextureUsage.StorageBinding) != 0)
        {
            flags |= ResourceFlags.AllowUnorderedAccess;
        }

        var heap = new HeapProperties { Type = HeapType.Default, CreationNodeMask = 1, VisibleNodeMask = 1 };
        var desc = new ResourceDesc
        {
            Dimension = ResourceDimension.Texture2D,
            Width = descriptor.Width,
            Height = descriptor.Height,
            DepthOrArraySize = (ushort)descriptor.DepthOrArrayLayers,
            MipLevels = (ushort)descriptor.MipLevelCount,
            Format = resourceFormat,
            SampleCount = 1,
            Layout = TextureLayout.Unknown,
            Flags = flags,
        };
        var clear = new ClearValue { Format = viewFormat };
        if (depth)
        {
            clear.Depth = 1f;
        }

        var iid = Iid.Resource;
        void* resource = null;
        _cx.Check(Dev.CreateCommittedResource(_cx.Device, &heap, 0, &desc, ResourceStates.Common, attachment ? &clear : null, &iid, &resource), "CreateTexture");
        var entry = new TextureEntry
        {
            Resource = resource,
            RhiFormat = descriptor.Format,
            Desc = desc,
            ViewFormat = viewFormat,
            CopyFormat = depth ? (sampled ? D3D12Mapping.DepthShaderFormat : Format.D32Float) : resourceFormat,
            Width = descriptor.Width,
            Height = descriptor.Height,
            Layers = descriptor.DepthOrArrayLayers,
            Mips = descriptor.MipLevelCount,
            BytesPerTexel = TextureFormats.BytesPerTexel(descriptor.Format),
            IsDepth = depth,
        };
        if (attachment)
        {
            entry.HasAttachmentView = true;
            if (depth)
            {
                entry.AttachmentBlock = _dsv.Allocate(1);
                var view = new DepthStencilViewDesc { Format = Format.D32Float, ViewDimension = DsvDimension.Texture2D, MipSlice = 0 };
                Dev.CreateDepthStencilView(_cx.Device, resource, &view, _dsv.Handle(entry.AttachmentBlock));
            }
            else
            {
                entry.AttachmentBlock = _rtv.Allocate(1);
                var view = new RenderTargetViewDesc { Format = viewFormat, ViewDimension = RtvDimension.Texture2D, MipSlice = 0 };
                Dev.CreateRenderTargetView(_cx.Device, resource, &view, _rtv.Handle(entry.AttachmentBlock));
            }
        }

        _textures[handle.Value] = entry;
    }

    /// <inheritdoc />
    public void DestroyTexture(TextureHandle handle)
    {
        if (_textures.TryRemove(handle.Value, out var entry) && entry.Owned)
        {
            if (entry.HasAttachmentView)
            {
                (entry.IsDepth ? _dsv : _rtv).Free(entry.AttachmentBlock);
            }

            Com.Release(entry.Resource);
        }
    }

    // ---- samplers and shaders ----
    /// <inheritdoc />
    public void CreateSampler(SamplerHandle handle, SamplerDescriptor descriptor)
    {
        _cx.ThrowIfLost();
        _samplers[handle.Value] = new SamplerEntry
        {
            Desc = new SamplerDesc
            {
                Filter = D3D12Mapping.Filter(descriptor.MinFilter, descriptor.MagFilter, descriptor.MipmapFilter),
                AddressU = D3D12Mapping.Address(descriptor.AddressModeU),
                AddressV = D3D12Mapping.Address(descriptor.AddressModeV),
                AddressW = D3D12Mapping.Address(descriptor.AddressModeW),
                MaxAnisotropy = 1,
                ComparisonFunc = ComparisonFunc.Never,
                MinLOD = 0,
                MaxLOD = float.MaxValue,
            },
        };
    }

    /// <inheritdoc />
    public void DestroySampler(SamplerHandle handle) => _samplers.TryRemove(handle.Value, out _);

    /// <inheritdoc />
    public void CreateShaderModule(ShaderModuleHandle handle, ShaderModuleDescriptor descriptor)
    {
        _cx.ThrowIfLost();
        if (descriptor.Format != ShaderFormat.Dxil)
        {
            throw new InvalidOperationException($"The D3D12 Backend consumes DXIL: a {descriptor.Format} blob is not one.");
        }

        if (!DxilModule.TryUnpack(descriptor.Code.Span, out var entries, out var error))
        {
            throw new InvalidOperationException(error);
        }

        _shaders[handle.Value] = new ShaderEntry { Entries = entries };
    }

    /// <inheritdoc />
    public void DestroyShaderModule(ShaderModuleHandle handle) => _shaders.TryRemove(handle.Value, out _);

    // ---- layouts and bind groups ----
    /// <inheritdoc />
    public void CreateBindGroupLayout(BindGroupLayoutHandle handle, BindGroupLayoutDescriptor descriptor)
    {
        _cx.ThrowIfLost();
        var sorted = new BindGroupLayoutEntry[descriptor.Entries.Count];
        for (var i = 0; i < sorted.Length; i++)
        {
            sorted[i] = descriptor.Entries[i];
        }

        Array.Sort(sorted, static (a, b) => a.Binding.CompareTo(b.Binding));
        var record = new BindGroupLayoutRecord { Slots = new LayoutSlot[sorted.Length] };
        for (var i = 0; i < sorted.Length; i++)
        {
            var sampler = sorted[i].Kind == BindingKind.Sampler;
            record.Slots[i] = new LayoutSlot(sorted[i], sampler, sampler ? record.SamplerCount++ : record.ViewCount++);
            if (sorted[i].HasDynamicOffset)
            {
                record.DynamicCount++;
            }
        }

        _bindGroupLayouts[handle.Value] = record;
    }

    /// <inheritdoc />
    public void DestroyBindGroupLayout(BindGroupLayoutHandle handle) => _bindGroupLayouts.TryRemove(handle.Value, out _);

    private static DescriptorRangeType RangeType(BindingKind kind) => kind switch
    {
        BindingKind.UniformBuffer => DescriptorRangeType.Cbv,
        BindingKind.ReadOnlyStorageBuffer or BindingKind.SampledTexture => DescriptorRangeType.Srv,
        BindingKind.Sampler => DescriptorRangeType.Sampler,
        _ => DescriptorRangeType.Uav,
    };

    /// <inheritdoc />
    public void CreatePipelineLayout(PipelineLayoutHandle handle, PipelineLayoutDescriptor descriptor)
    {
        _cx.ThrowIfLost();
        var groups = descriptor.BindGroupLayouts.Select(l => Get(_bindGroupLayouts, l.Value, "BindGroupLayout")).ToArray();
        var entry = new PipelineLayoutEntry { Groups = groups, ViewParameter = new int[groups.Length], SamplerParameter = new int[groups.Length] };

        // Per group, one table for the views (a range of one descriptor per entry, in binding order) and one for the samplers; the register space is the group and the
        // register the binding, which is what the DXIL backend declares.
        var ranges = new List<DescriptorRange>();
        var tables = new List<(int Start, int Count)>();
        for (var g = 0; g < groups.Length; g++)
        {
            entry.ViewParameter[g] = -1;
            entry.SamplerParameter[g] = -1;
            foreach (var isSampler in new[] { false, true })
            {
                var start = ranges.Count;
                foreach (var slot in groups[g].Slots.Where(s => s.IsSampler == isSampler))
                {
                    ranges.Add(new DescriptorRange
                    {
                        RangeType = RangeType(slot.Entry.Kind),
                        NumDescriptors = 1,
                        BaseShaderRegister = slot.Entry.Binding,
                        RegisterSpace = (uint)g,
                        OffsetInDescriptorsFromTableStart = DescriptorRange.OffsetAppend,
                    });
                    entry.UsesUav |= slot.Entry.Kind is BindingKind.StorageBuffer or BindingKind.StorageTexture;
                }

                if (ranges.Count > start)
                {
                    (isSampler ? entry.SamplerParameter : entry.ViewParameter)[g] = tables.Count;
                    tables.Add((start, ranges.Count - start));
                }
            }
        }

        var rangeArray = ranges.ToArray();
        // After the tables, one root constant: the draw's first instance. Direct3D's SV_InstanceID starts at 0 for every draw while WebGPU's instance_index starts at the first instance, so the DXIL backend adds this
        // value (register b0 of space FirstInstanceSpace) to SV_InstanceID in every vertex shader that reads instance_index, and the translator sets it before each draw.
        entry.FirstInstanceParameter = tables.Count;
        var parameters = new RootParameter[tables.Count + 1];
        void* blob = null;
        void* error = null;
        fixed (DescriptorRange* pRanges = rangeArray)
        fixed (RootParameter* pParameters = parameters)
        {
            for (var i = 0; i < tables.Count; i++)
            {
                parameters[i] = new RootParameter
                {
                    ParameterType = RootParameterType.DescriptorTable,
                    NumDescriptorRanges = (uint)tables[i].Count,
                    DescriptorRanges = pRanges + tables[i].Start,
                    ShaderVisibility = ShaderVisibility.All,
                };
            }

            parameters[tables.Count] = new RootParameter
            {
                ParameterType = RootParameterType.Constants32Bit,
                ShaderRegister = 0,
                RegisterSpace = FirstInstanceSpace,
                Num32BitValues = 1,
                ShaderVisibility = ShaderVisibility.Vertex,
            };

            var root = new RootSignatureDesc
            {
                NumParameters = (uint)parameters.Length,
                Parameters = pParameters,
                Flags = RootSignatureFlags.AllowInputAssemblerInputLayout,
            };
            var hr = Exports.SerializeRootSignature(_cx.Library.SerializeRootSignature, &root, RootSignatureVersion.Version1_0, &blob, &error);
            if (hr < 0)
            {
                var text = error == null ? string.Empty : new string((sbyte*)Blob.GetBufferPointer(error), 0, (int)Blob.GetBufferSize(error));
                Com.Release(error);
                throw new InvalidOperationException($"Serialising a root signature failed (0x{hr:X8}): {text}");
            }
        }

        try
        {
            var iid = Iid.RootSignature;
            void* rootSignature = null;
            _cx.Check(Dev.CreateRootSignature(_cx.Device, 0, Blob.GetBufferPointer(blob), Blob.GetBufferSize(blob), &iid, &rootSignature), "CreatePipelineLayout");
            entry.RootSignature = rootSignature;
        }
        finally
        {
            Com.Release(blob);
        }

        _pipelineLayouts[handle.Value] = entry;
    }

    /// <inheritdoc />
    public void DestroyPipelineLayout(PipelineLayoutHandle handle)
    {
        if (_pipelineLayouts.TryRemove(handle.Value, out var entry))
        {
            Com.Release(entry.RootSignature);
        }
    }

    /// <inheritdoc />
    public void CreateBindGroup(BindGroupHandle handle, BindGroupDescriptor descriptor)
    {
        _cx.ThrowIfLost();
        var layout = Get(_bindGroupLayouts, descriptor.Layout.Value, "BindGroupLayout");
        var record = new BindGroupRecord
        {
            Layout = layout,
            Views = new BoundView[layout.ViewCount],
            ViewBlock = _views.Allocate(layout.ViewCount),
            SamplerBlock = _samplerBlocks.Allocate(layout.SamplerCount),
        };
        try
        {
            foreach (var slot in layout.Slots)
            {
                var entry = default(BindGroupEntry);
                for (var i = 0; i < descriptor.Entries.Count; i++)
                {
                    if (descriptor.Entries[i].Binding == slot.Entry.Binding)
                    {
                        entry = descriptor.Entries[i];
                        break;
                    }
                }

                if (slot.IsSampler)
                {
                    var desc = Get(_samplers, entry.Sampler.Value, "Sampler").Desc;
                    Dev.CreateSampler(_cx.Device, &desc, _samplerBlocks.Handle(record.SamplerBlock, slot.Index));
                    continue;
                }

                var view = new BoundView { Kind = slot.Entry.Kind, Slot = slot.Index, Offset = entry.Offset, Size = entry.Size, Dynamic = slot.Entry.HasDynamicOffset };
                if (slot.Entry.Kind is BindingKind.UniformBuffer or BindingKind.StorageBuffer or BindingKind.ReadOnlyStorageBuffer)
                {
                    view.Buffer = Get(_buffers, entry.Buffer.Value, "Buffer");
                }
                else
                {
                    view.Texture = Get(_textures, entry.Texture.Value, "Texture");
                }

                record.Views[slot.Index] = view;
                WriteView(view, _views.Handle(record.ViewBlock, slot.Index), 0);
            }
        }
        catch
        {
            _views.Free(record.ViewBlock);
            _samplerBlocks.Free(record.SamplerBlock);
            throw;
        }

        _bindGroups[handle.Value] = record;
    }

    /// <summary>Writes the descriptor of <paramref name="view"/> to <paramref name="destination"/>, with a dynamic offset added to its range.</summary>
    internal void WriteView(BoundView view, CpuDescriptorHandle destination, ulong dynamicOffset)
    {
        switch (view.Kind)
        {
            case BindingKind.UniformBuffer:
            {
                var buffer = view.Buffer!;
                var offset = view.Offset + dynamicOffset;
                var size = view.Size != 0 ? view.Size : buffer.Size - offset;
                var allocated = D3D12Mapping.AlignUp(Math.Max(buffer.Size, 1), 256);
                var bytes = Math.Min(Math.Min(D3D12Mapping.AlignUp(Math.Max(size, 1), 256), 65536UL), allocated - offset);
                var cbv = new ConstantBufferViewDesc { BufferLocation = buffer.Address + offset, SizeInBytes = (uint)bytes };
                Dev.CreateConstantBufferView(_cx.Device, &cbv, destination);
                break;
            }

            case BindingKind.ReadOnlyStorageBuffer:
            {
                var buffer = view.Buffer!;
                var offset = view.Offset + dynamicOffset;
                var size = view.Size != 0 ? view.Size : buffer.Size - offset;
                var srv = new ShaderResourceViewDesc
                {
                    Format = Format.R32Typeless,
                    ViewDimension = SrvDimension.Buffer,
                    Shader4ComponentMapping = ShaderComponentMapping.Default,
                    Buffer = new BufferSrv { FirstElement = offset / 4, NumElements = (uint)(size / 4), Flags = BufferViewFlags.Raw },
                };
                Dev.CreateShaderResourceView(_cx.Device, buffer.Resource, &srv, destination);
                break;
            }

            case BindingKind.StorageBuffer:
            {
                var buffer = view.Buffer!;
                var offset = view.Offset + dynamicOffset;
                var size = view.Size != 0 ? view.Size : buffer.Size - offset;
                var uav = new UnorderedAccessViewDesc
                {
                    Format = Format.R32Typeless,
                    ViewDimension = UavDimension.Buffer,
                    Buffer = new BufferUav { FirstElement = offset / 4, NumElements = (uint)(size / 4), Flags = BufferViewFlags.Raw },
                };
                Dev.CreateUnorderedAccessView(_cx.Device, buffer.Resource, null, &uav, destination);
                break;
            }

            case BindingKind.SampledTexture:
            {
                var texture = view.Texture!;
                var srv = new ShaderResourceViewDesc { Format = texture.IsDepth ? D3D12Mapping.DepthShaderFormat : texture.ViewFormat, Shader4ComponentMapping = ShaderComponentMapping.Default };
                if (texture.Layers > 1)
                {
                    srv.ViewDimension = SrvDimension.Texture2DArray;
                    srv.Texture2DArray = new Texture2DArraySrv { MostDetailedMip = 0, MipLevels = texture.Mips, FirstArraySlice = 0, ArraySize = texture.Layers };
                }
                else
                {
                    srv.ViewDimension = SrvDimension.Texture2D;
                    srv.Texture2D = new Texture2DSrv { MostDetailedMip = 0, MipLevels = texture.Mips };
                }

                Dev.CreateShaderResourceView(_cx.Device, texture.Resource, &srv, destination);
                break;
            }

            default:
            {
                var texture = view.Texture!;
                var uav = new UnorderedAccessViewDesc { Format = texture.ViewFormat };
                if (texture.Layers > 1)
                {
                    uav.ViewDimension = UavDimension.Texture2DArray;
                    uav.Texture2DArray = new Texture2DArrayUav { MipSlice = 0, FirstArraySlice = 0, ArraySize = texture.Layers };
                }
                else
                {
                    uav.ViewDimension = UavDimension.Texture2D;
                    uav.Texture2D = new Texture2DUav { MipSlice = 0 };
                }

                Dev.CreateUnorderedAccessView(_cx.Device, texture.Resource, null, &uav, destination);
                break;
            }
        }
    }

    /// <inheritdoc />
    public void DestroyBindGroup(BindGroupHandle handle)
    {
        if (_bindGroups.TryRemove(handle.Value, out var entry))
        {
            _views.Free(entry.ViewBlock);
            _samplerBlocks.Free(entry.SamplerBlock);
        }
    }

    // ---- teardown ----
    /// <summary>Waits for the GPU, then releases every object.</summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        if (!_cx.IsLost)
        {
            try
            {
                PollFrames(wait: true);
            }
            catch (Exception e) when (e is InvalidOperationException or DeviceLostException)
            {
                // Tearing down after a failure: release what can be released.
            }
        }

        TearDownFrames();
        foreach (var key in _renderPipelines.Keys)
        {
            DestroyRenderPipeline(new RenderPipelineHandle(key));
        }

        foreach (var key in _computePipelines.Keys)
        {
            DestroyComputePipeline(new ComputePipelineHandle(key));
        }

        foreach (var key in _pipelineLayouts.Keys)
        {
            DestroyPipelineLayout(new PipelineLayoutHandle(key));
        }

        foreach (var key in _bindGroups.Keys)
        {
            DestroyBindGroup(new BindGroupHandle(key));
        }

        foreach (var key in _textures.Keys)
        {
            DestroyTexture(new TextureHandle(key));
        }

        foreach (var key in _buffers.Keys)
        {
            DestroyBuffer(new BufferHandle(key));
        }

        TearDownPresentation();
        _rtv.Dispose();
        _dsv.Dispose();
        _views.Dispose();
        _samplerBlocks.Dispose();
        _cx.Dispose();
    }
}
