using System;
using System.Runtime.InteropServices;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace DotNetGE.Bindings.D3D12.Tests;

/// <summary>
/// The interfaces through a WARP device: each call the Backend makes is made once with the values it uses, so a wrong vtable slot or argument order shows up here. Without
/// d3d12.dll (not Windows) the tests are inconclusive.
/// </summary>
[TestClass]
public sealed unsafe class WarpDeviceTests
{
    private static nint _d3d12;
    private static nint _dxgi;

    [ClassInitialize]
    public static void Load(TestContext _)
    {
        if (!OperatingSystem.IsWindows() || !NativeLibrary.TryLoad("d3d12.dll", out _d3d12) || !NativeLibrary.TryLoad("dxgi.dll", out _dxgi))
        {
            Assert.Inconclusive("d3d12.dll is not available on this machine.");
        }
    }

    private static void Ok(int result, string what) => Assert.AreEqual(0, result, $"{what} returned 0x{result:X8}");

    private static void* CreateWarpDevice(out void* adapter)
    {
        void* factory = null;
        var iidFactory = Iid.DxgiFactory4;
        Ok(Exports.CreateDxgiFactory1((void*)NativeLibrary.GetExport(_dxgi, "CreateDXGIFactory1"), &iidFactory, &factory), "CreateDXGIFactory1");

        var iidAdapter = Iid.DxgiAdapter1;
        void* warp = null;
        Ok(DxgiFactory.EnumWarpAdapter(factory, &iidAdapter, &warp), "EnumWarpAdapter");
        Com.Release(factory);

        var iidDevice = Iid.Device;
        void* device = null;
        Ok(Exports.CreateDevice((void*)NativeLibrary.GetExport(_d3d12, "D3D12CreateDevice"), warp, FeatureLevel.Level11_0, &iidDevice, &device), "D3D12CreateDevice");
        adapter = warp;
        return device;
    }

    private static void* CreateBuffer(void* device, HeapType heap, ulong size, ResourceStates state, ResourceFlags flags = ResourceFlags.None)
    {
        var properties = new HeapProperties { Type = heap, CreationNodeMask = 1, VisibleNodeMask = 1 };
        var desc = new ResourceDesc { Dimension = ResourceDimension.Buffer, Width = size, Height = 1, DepthOrArraySize = 1, MipLevels = 1, SampleCount = 1, Layout = TextureLayout.RowMajor, Flags = flags };
        var iid = Iid.Resource;
        void* resource = null;
        Ok(Device.CreateCommittedResource(device, &properties, 0, &desc, state, null, &iid, &resource), "CreateCommittedResource");
        return resource;
    }

    [TestMethod]
    public void The_WARP_adapter_is_a_software_adapter_with_a_name()
    {
        var device = CreateWarpDevice(out var adapter);
        AdapterDesc1 desc;
        Ok(DxgiAdapter.GetDesc1(adapter, &desc), "GetDesc1");

        Assert.IsTrue((desc.Flags & AdapterFlags.Software) != 0);
        var name = new string(desc.Description);
        StringAssert.Contains(name, "Microsoft");
        Assert.AreEqual(0, Device.GetDeviceRemovedReason(device));

        Com.Release(device);
        Com.Release(adapter);
    }

    [TestMethod]
    public void A_buffer_goes_upload_to_default_to_readback_through_a_direct_queue_and_a_fence()
    {
        var device = CreateWarpDevice(out var adapter);

        var queueDesc = new CommandQueueDesc { Type = CommandListType.Direct };
        var iidQueue = Iid.CommandQueue;
        void* queue = null;
        Ok(Device.CreateCommandQueue(device, &queueDesc, &iidQueue, &queue), "CreateCommandQueue");

        var iidAllocator = Iid.CommandAllocator;
        void* allocator = null;
        Ok(Device.CreateCommandAllocator(device, CommandListType.Direct, &iidAllocator, &allocator), "CreateCommandAllocator");

        var iidList = Iid.GraphicsCommandList;
        void* list = null;
        Ok(Device.CreateCommandList(device, 0, CommandListType.Direct, allocator, null, &iidList, &list), "CreateCommandList");

        var iidFence = Iid.Fence;
        void* fence = null;
        Ok(Device.CreateFence(device, 0, 0, &iidFence, &fence), "CreateFence");

        const int size = 256;
        var upload = CreateBuffer(device, HeapType.Upload, size, ResourceStates.GenericRead);
        var gpu = CreateBuffer(device, HeapType.Default, size, ResourceStates.CopyDest);
        var readback = CreateBuffer(device, HeapType.Readback, size, ResourceStates.CopyDest);

        void* mapped = null;
        var none = new Range();
        Ok(Resource.Map(upload, 0, &none, &mapped), "Map upload");
        for (var i = 0; i < size; i++)
        {
            ((byte*)mapped)[i] = (byte)(i * 7 + 3);
        }

        var written = new Range { Begin = 0, End = size };
        Resource.Unmap(upload, 0, &written);

        GraphicsCommandList.CopyBufferRegion(list, gpu, 0, upload, 0, size);
        var barrier = ResourceBarrier.Transition(gpu, ResourceStates.CopyDest, ResourceStates.CopySource);
        GraphicsCommandList.ResourceBarrier(list, 1, &barrier);
        GraphicsCommandList.CopyBufferRegion(list, readback, 0, gpu, 0, size);
        Ok(GraphicsCommandList.Close(list), "Close");

        var lists = stackalloc void*[1];
        lists[0] = list;
        CommandQueue.ExecuteCommandLists(queue, 1, lists);
        Ok(CommandQueue.Signal(queue, fence, 1), "Signal");
        Ok(Fence.SetEventOnCompletion(fence, 1, null), "SetEventOnCompletion");
        Assert.IsTrue(Fence.GetCompletedValue(fence) >= 1);

        var readRange = new Range { Begin = 0, End = size };
        Ok(Resource.Map(readback, 0, &readRange, &mapped), "Map readback");
        for (var i = 0; i < size; i++)
        {
            Assert.AreEqual((byte)(i * 7 + 3), ((byte*)mapped)[i], $"byte {i}");
        }

        var nothing = new Range();
        Resource.Unmap(readback, 0, &nothing);

        Ok(CommandAllocator.Reset(allocator), "allocator Reset");
        Ok(GraphicsCommandList.Reset(list, allocator, null), "list Reset");
        Ok(GraphicsCommandList.Close(list), "Close again");
        Assert.AreEqual(0, Device.GetDeviceRemovedReason(device));

        foreach (var obj in new[] { (nint)readback, (nint)gpu, (nint)upload, (nint)fence, (nint)list, (nint)allocator, (nint)queue, (nint)device, (nint)adapter })
        {
            Com.Release((void*)obj);
        }
    }

    [TestMethod]
    public void The_device_reports_its_resource_binding_tier()
    {
        var device = CreateWarpDevice(out var adapter);

        FeatureDataD3D12Options options;
        Ok(Device.CheckFeatureSupport(device, Feature.D3D12Options, &options, (uint)sizeof(FeatureDataD3D12Options)), "CheckFeatureSupport");

        Assert.IsTrue(options.ResourceBindingTier is >= 1 and <= 3, $"tier {options.ResourceBindingTier}");
        Assert.IsTrue(options.ResourceHeapTier is 1 or 2, $"heap tier {options.ResourceHeapTier}");

        Com.Release(device);
        Com.Release(adapter);
    }

    [TestMethod]
    public void A_resource_reports_its_description_and_a_GPU_address()
    {
        var device = CreateWarpDevice(out var adapter);
        var buffer = CreateBuffer(device, HeapType.Default, 1024, ResourceStates.Common, ResourceFlags.AllowUnorderedAccess);

        ResourceDesc desc;
        Resource.GetDesc(buffer, &desc);

        Assert.AreEqual(ResourceDimension.Buffer, desc.Dimension);
        Assert.AreEqual(1024UL, desc.Width);
        Assert.AreNotEqual(0UL, Resource.GetGpuVirtualAddress(buffer));

        Com.Release(buffer);
        Com.Release(device);
        Com.Release(adapter);
    }

    [TestMethod]
    public void Descriptor_heaps_hand_out_handles_and_views_can_be_written_to_them()
    {
        var device = CreateWarpDevice(out var adapter);
        var buffer = CreateBuffer(device, HeapType.Default, 4096, ResourceStates.Common, ResourceFlags.AllowUnorderedAccess);

        var heapDesc = new DescriptorHeapDesc { Type = DescriptorHeapType.CbvSrvUav, NumDescriptors = 8, Flags = DescriptorHeapFlags.ShaderVisible };
        var iidHeap = Iid.DescriptorHeap;
        void* heap = null;
        Ok(Device.CreateDescriptorHeap(device, &heapDesc, &iidHeap, &heap), "CreateDescriptorHeap");

        var increment = Device.GetDescriptorHandleIncrementSize(device, DescriptorHeapType.CbvSrvUav);
        Assert.IsTrue(increment is >= 8 and <= 256, $"increment {increment}");
        var cpu = DescriptorHeap.GetCpuDescriptorHandleForHeapStart(heap);
        var gpu = DescriptorHeap.GetGpuDescriptorHandleForHeapStart(heap);
        Assert.AreNotEqual(0UL, (ulong)cpu.Ptr);
        Assert.AreNotEqual(0UL, gpu.Ptr);

        var srv = new ShaderResourceViewDesc { Format = Format.R32Typeless, ViewDimension = SrvDimension.Buffer, Shader4ComponentMapping = ShaderComponentMapping.Default };
        srv.Buffer = new BufferSrv { FirstElement = 0, NumElements = 1024, Flags = BufferViewFlags.Raw };
        Device.CreateShaderResourceView(device, buffer, &srv, cpu);

        var uav = new UnorderedAccessViewDesc { Format = Format.R32Typeless, ViewDimension = UavDimension.Buffer };
        uav.Buffer = new BufferUav { FirstElement = 0, NumElements = 1024, Flags = BufferViewFlags.Raw };
        cpu.Ptr += increment;
        Device.CreateUnorderedAccessView(device, buffer, null, &uav, cpu);

        var cbv = new ConstantBufferViewDesc { BufferLocation = Resource.GetGpuVirtualAddress(buffer), SizeInBytes = 256 };
        cpu.Ptr += increment;
        Device.CreateConstantBufferView(device, &cbv, cpu);

        Assert.AreEqual(0, Device.GetDeviceRemovedReason(device));

        Com.Release(heap);
        Com.Release(buffer);
        Com.Release(device);
        Com.Release(adapter);
    }

    [TestMethod]
    public void A_root_signature_serialises_and_creates()
    {
        var device = CreateWarpDevice(out var adapter);

        var ranges = stackalloc DescriptorRange[2];
        ranges[0] = new DescriptorRange { RangeType = DescriptorRangeType.Srv, NumDescriptors = 2, BaseShaderRegister = 0, RegisterSpace = 0, OffsetInDescriptorsFromTableStart = DescriptorRange.OffsetAppend };
        ranges[1] = new DescriptorRange { RangeType = DescriptorRangeType.Uav, NumDescriptors = 1, BaseShaderRegister = 0, RegisterSpace = 0, OffsetInDescriptorsFromTableStart = DescriptorRange.OffsetAppend };
        var parameter = new RootParameter { ParameterType = RootParameterType.DescriptorTable, NumDescriptorRanges = 2, DescriptorRanges = ranges, ShaderVisibility = ShaderVisibility.All };
        var desc = new RootSignatureDesc { NumParameters = 1, Parameters = &parameter, Flags = RootSignatureFlags.None };

        void* blob = null;
        void* error = null;
        var result = Exports.SerializeRootSignature((void*)NativeLibrary.GetExport(_d3d12, "D3D12SerializeRootSignature"), &desc, RootSignatureVersion.Version1_0, &blob, &error);
        Assert.AreEqual(0, result, error == null ? "no error blob" : Marshal.PtrToStringAnsi((nint)Blob.GetBufferPointer(error)));
        Assert.IsTrue(Blob.GetBufferSize(blob) > 0);

        var iid = Iid.RootSignature;
        void* rootSignature = null;
        Ok(Device.CreateRootSignature(device, 0, Blob.GetBufferPointer(blob), Blob.GetBufferSize(blob), &iid, &rootSignature), "CreateRootSignature");

        Com.Release(rootSignature);
        Com.Release(blob);
        Com.Release(device);
        Com.Release(adapter);
    }

    [TestMethod]
    public void Copyable_footprints_of_a_texture_are_row_aligned()
    {
        var device = CreateWarpDevice(out var adapter);
        var desc = new ResourceDesc { Dimension = ResourceDimension.Texture2D, Width = 5, Height = 3, DepthOrArraySize = 1, MipLevels = 1, Format = Format.R8G8B8A8Unorm, SampleCount = 1 };

        PlacedSubresourceFootprint footprint;
        uint rows;
        ulong rowSize;
        ulong total;
        Device.GetCopyableFootprints(device, &desc, 0, 1, 0, &footprint, &rows, &rowSize, &total);

        Assert.AreEqual(3u, rows);
        Assert.AreEqual(20UL, rowSize);
        Assert.AreEqual(256u, footprint.Footprint.RowPitch);
        Assert.AreEqual(5u, footprint.Footprint.Width);
        Assert.AreEqual(256UL * 2 + 20, total);

        Com.Release(device);
        Com.Release(adapter);
    }
}
