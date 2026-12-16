using System;
using System.Runtime.InteropServices;
using System.Threading;

namespace DotNetGE.Shaders.Compiler.Cases;

/// <summary>How a buffer is bound to a Warp dispatch.</summary>
internal enum WarpBinding
{
    /// <summary>A constant buffer (root CBV).</summary>
    Uniform,

    /// <summary>A read-only storage buffer (root SRV).</summary>
    ReadOnly,

    /// <summary>A read-write storage buffer (root UAV), read back after the dispatch.</summary>
    ReadWrite,
}

/// <summary>One buffer of a Warp dispatch: the register it is bound to and its initial contents.</summary>
internal readonly record struct WarpBuffer(WarpBinding Kind, int Register, int Space, byte[] Data);

/// <summary>
/// A Direct3D 12 device on WARP, the Microsoft software rasteriser, used to run the emitted compute Shaders and compare what they compute with
/// the results the Case computes on the CPU (the differential execution Oracle, ADR 0020). The COM interfaces are called through their vtables
/// directly: the repository has no Direct3D 12 binding yet and the harness must not add a package. Windows only.
/// </summary>
internal sealed unsafe class Warp : IDisposable
{
    private const int Uav = 8;
    private const int CopySource = 0x800;
    private const int CopyDestination = 0x400;
    private const int GenericRead = 0xAC3;

    private static readonly Guid s_factory4 = new("1bc6ea02-ef36-464f-bf0c-21ca39e5168a");
    private static readonly Guid s_adapter = new("2411e7e1-12ac-4ccf-bd14-9798e8534dc0");
    private static readonly Guid s_device = new("189819f1-1db6-4b57-be54-1821339b85f7");
    private static readonly Guid s_queue = new("0ec870a6-5d7e-4c22-8cfc-5baae07616ed");
    private static readonly Guid s_allocator = new("6102dee4-af59-4b09-b999-b44d73f09b24");
    private static readonly Guid s_list = new("5b160d0f-ac1b-4185-8ba8-b3ae42a5a455");
    private static readonly Guid s_rootSignature = new("c54a6b66-72df-4ee8-8be5-a946a1429214");
    private static readonly Guid s_pipeline = new("765a30f3-f624-4c6f-a828-ace948622445");
    private static readonly Guid s_resource = new("696442be-a72e-4059-bc79-5b5c98040fad");
    private static readonly Guid s_fence = new("0a753dcf-c4d8-4b91-adf6-be5a60d95a76");

    [DllImport("dxgi.dll")]
    private static extern int CreateDXGIFactory1(Guid* riid, void** factory);

    [DllImport("d3d12.dll")]
    private static extern int D3D12CreateDevice(void* adapter, int featureLevel, Guid* riid, void** device);

    [DllImport("d3d12.dll")]
    private static extern int D3D12SerializeRootSignature(RootSignatureDesc* desc, int version, void** blob, void** error);

    private void* _device;
    private void* _queue;

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryRange
    {
        public nuint Begin;
        public nuint End;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct QueueDesc
    {
        public int Type;
        public int Priority;
        public int Flags;
        public uint NodeMask;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct HeapProperties
    {
        public int Type;
        public int CpuPageProperty;
        public int MemoryPoolPreference;
        public uint CreationNodeMask;
        public uint VisibleNodeMask;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ResourceDesc
    {
        public int Dimension;
        public ulong Alignment;
        public ulong Width;
        public uint Height;
        public ushort DepthOrArraySize;
        public ushort MipLevels;
        public int Format;
        public uint SampleCount;
        public uint SampleQuality;
        public int Layout;
        public int Flags;
    }

    [StructLayout(LayoutKind.Explicit, Size = 32)]
    private struct RootParameter
    {
        [FieldOffset(0)]
        public int Type;

        [FieldOffset(8)]
        public uint ShaderRegister;

        [FieldOffset(12)]
        public uint RegisterSpace;

        [FieldOffset(24)]
        public int Visibility;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RootSignatureDesc
    {
        public uint NumParameters;
        public RootParameter* Parameters;
        public uint NumStaticSamplers;
        public void* StaticSamplers;
        public int Flags;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ComputePipelineDesc
    {
        public void* RootSignature;
        public void* ShaderBytecode;
        public nuint ShaderLength;
        public uint NodeMask;
        public void* CachedBlob;
        public nuint CachedLength;
        public int Flags;
    }

    [StructLayout(LayoutKind.Explicit, Size = 32)]
    private struct Barrier
    {
        [FieldOffset(0)]
        public int Type;

        [FieldOffset(4)]
        public int Flags;

        [FieldOffset(8)]
        public void* Resource;

        [FieldOffset(16)]
        public uint Subresource;

        [FieldOffset(20)]
        public int Before;

        [FieldOffset(24)]
        public int After;
    }

    private static void* Method(void* instance, int index) => (*(void***)instance)[index];

    private static void Check(int result, string what)
    {
        if (result < 0)
        {
            throw new InvalidOperationException(what + " failed with HRESULT 0x" + result.ToString("X8", System.Globalization.CultureInfo.InvariantCulture));
        }
    }

    private static void Release(void* instance)
    {
        if (instance != null)
        {
            ((delegate* unmanaged<void*, uint>)Method(instance, 2))(instance);
        }
    }

    /// <summary>The environment variable that moves the differential execution from WARP to the machine's real GPU: <c>hardware</c> (the Hardware Lane sets it, ADR 0027).</summary>
    public const string AdapterVariable = "DOTNETGE_D3D12_ADAPTER";

    /// <summary>
    /// Creates a device on the WARP adapter, or, with <c>DOTNETGE_D3D12_ADAPTER=hardware</c>, on the first hardware adapter DXGI lists. Asking for hardware where there is
    /// none fails: a Hardware Lane that quietly ran on WARP would be no evidence about the GPU.
    /// </summary>
    public static Warp Create()
    {
        var warp = new Warp();
        void* factory = null;
        void* adapter = null;
        try
        {
            var factoryId = s_factory4;
            Check(CreateDXGIFactory1(&factoryId, &factory), "CreateDXGIFactory1");
            if (Environment.GetEnvironmentVariable(AdapterVariable) == "hardware")
            {
                adapter = FirstHardwareAdapter(factory);
            }
            else
            {
                var adapterId = s_adapter;
                Check(((delegate* unmanaged<void*, Guid*, void**, int>)Method(factory, 27))(factory, &adapterId, &adapter), "IDXGIFactory4.EnumWarpAdapter");
            }

            var deviceId = s_device;
            void* device = null;
            Check(D3D12CreateDevice(adapter, 0xB000, &deviceId, &device), "D3D12CreateDevice");
            warp._device = device;
            var queueDesc = new QueueDesc { Type = 2 };
            var queueId = s_queue;
            void* queue = null;
            Check(((delegate* unmanaged<void*, QueueDesc*, Guid*, void**, int>)Method(device, 8))(device, &queueDesc, &queueId, &queue), "CreateCommandQueue");
            warp._queue = queue;
            return warp;
        }
        catch
        {
            warp.Dispose();
            throw;
        }
        finally
        {
            Release(adapter);
            Release(factory);
        }
    }

    /// <summary>The first adapter of IDXGIFactory1.EnumAdapters1 that is not a software adapter (DXGI_ADAPTER_FLAG_SOFTWARE, or the Microsoft Basic Render Driver).</summary>
    private static void* FirstHardwareAdapter(void* factory)
    {
        const uint dxgiErrorNotFound = 0x887A0002;
        const uint softwareFlag = 2;
        const uint microsoftVendor = 0x1414;
        var names = new System.Collections.Generic.List<string>();
        var desc = stackalloc byte[320];
        for (uint index = 0; ; index++)
        {
            void* candidate = null;
            var result = ((delegate* unmanaged<void*, uint, void**, int>)Method(factory, 12))(factory, index, &candidate);
            if ((uint)result == dxgiErrorNotFound)
            {
                break;
            }

            Check(result, "IDXGIFactory1.EnumAdapters1");

            // DXGI_ADAPTER_DESC1: Description[128] (UTF-16), VendorId at 256, LUID at 296, Flags at 304; 312 bytes.
            Check(((delegate* unmanaged<void*, byte*, int>)Method(candidate, 10))(candidate, desc), "IDXGIAdapter1.GetDesc1");
            var name = new string((char*)desc).TrimEnd('\0');
            var vendor = *(uint*)(desc + 256);
            var flags = *(uint*)(desc + 304);
            if ((flags & softwareFlag) == 0 && vendor != microsoftVendor)
            {
                Console.Error.WriteLine($"D3D12 adapter: {name} (hardware).");
                return candidate;
            }

            names.Add(name + " (software)");
            Release(candidate);
        }

        throw new InvalidOperationException($"{AdapterVariable}=hardware but DXGI lists no hardware adapter. Adapters: {(names.Count == 0 ? "none" : string.Join("; ", names))}.");
    }

    private void* CreateBuffer(int heapType, ulong size, int flags, int state)
    {
        var heap = new HeapProperties { Type = heapType, CreationNodeMask = 1, VisibleNodeMask = 1 };
        var desc = new ResourceDesc { Dimension = 1, Alignment = 0, Width = size, Height = 1, DepthOrArraySize = 1, MipLevels = 1, Format = 0, SampleCount = 1, Layout = 1, Flags = flags };
        var id = s_resource;
        void* resource = null;
        Check(
            ((delegate* unmanaged<void*, HeapProperties*, int, ResourceDesc*, int, void*, Guid*, void**, int>)Method(_device, 27))(_device, &heap, 0, &desc, state, null, &id, &resource),
            "CreateCommittedResource");
        return resource;
    }

    private static ulong Aligned(int length) => (ulong)((Math.Max(length, 4) + 255) & ~255);

    private static void Write(void* resource, byte[] data)
    {
        void* mapped = null;
        var range = new MemoryRange();
        Check(((delegate* unmanaged<void*, uint, MemoryRange*, void**, int>)Method(resource, 8))(resource, 0, &range, &mapped), "Map");
        data.AsSpan().CopyTo(new Span<byte>(mapped, data.Length));
        ((delegate* unmanaged<void*, uint, void*, void>)Method(resource, 9))(resource, 0, null);
    }

    /// <summary>
    /// Runs a compute Shader container with the buffers bound to the roots in order (one root descriptor each) and returns the contents of every
    /// read-write buffer after the dispatch, in binding order.
    /// </summary>
    public byte[][] Dispatch(byte[] container, WarpBuffer[] buffers, uint x, uint y, uint z)
    {
        var owned = new System.Collections.Generic.List<IntPtr>();
        try
        {
            var parameters = new RootParameter[buffers.Length];
            for (var i = 0; i < buffers.Length; i++)
            {
                parameters[i] = new RootParameter
                {
                    Type = buffers[i].Kind switch { WarpBinding.Uniform => 2, WarpBinding.ReadOnly => 3, _ => 4 },
                    ShaderRegister = (uint)buffers[i].Register,
                    RegisterSpace = (uint)buffers[i].Space,
                };
            }

            void* blob = null;
            void* error = null;
            fixed (RootParameter* parameterPointer = parameters)
            {
                var signature = new RootSignatureDesc { NumParameters = (uint)parameters.Length, Parameters = parameterPointer };
                Check(D3D12SerializeRootSignature(&signature, 1, &blob, &error), "D3D12SerializeRootSignature");
            }

            owned.Add((IntPtr)blob);
            var blobPointer = ((delegate* unmanaged<void*, void*>)Method(blob, 3))(blob);
            var blobSize = ((delegate* unmanaged<void*, nuint>)Method(blob, 4))(blob);
            var signatureId = s_rootSignature;
            void* rootSignature = null;
            Check(((delegate* unmanaged<void*, uint, void*, nuint, Guid*, void**, int>)Method(_device, 16))(_device, 0, blobPointer, blobSize, &signatureId, &rootSignature), "CreateRootSignature");
            owned.Add((IntPtr)rootSignature);

            void* pipeline = null;
            fixed (byte* code = container)
            {
                var desc = new ComputePipelineDesc { RootSignature = rootSignature, ShaderBytecode = code, ShaderLength = (nuint)container.Length };
                var pipelineId = s_pipeline;
                Check(((delegate* unmanaged<void*, ComputePipelineDesc*, Guid*, void**, int>)Method(_device, 11))(_device, &desc, &pipelineId, &pipeline), "CreateComputePipelineState");
            }

            owned.Add((IntPtr)pipeline);

            var allocatorId = s_allocator;
            void* allocator = null;
            Check(((delegate* unmanaged<void*, int, Guid*, void**, int>)Method(_device, 9))(_device, 2, &allocatorId, &allocator), "CreateCommandAllocator");
            owned.Add((IntPtr)allocator);
            var listId = s_list;
            void* list = null;
            Check(((delegate* unmanaged<void*, uint, int, void*, void*, Guid*, void**, int>)Method(_device, 12))(_device, 0, 2, allocator, pipeline, &listId, &list), "CreateCommandList");
            owned.Add((IntPtr)list);

            var gpuBuffers = new void*[buffers.Length];
            var readbacks = new void*[buffers.Length];
            var uploads = new void*[buffers.Length];
            for (var i = 0; i < buffers.Length; i++)
            {
                var size = Aligned(buffers[i].Data.Length);
                if (buffers[i].Kind == WarpBinding.ReadWrite)
                {
                    gpuBuffers[i] = CreateBuffer(1, size, 4, CopyDestination);
                    readbacks[i] = CreateBuffer(3, size, 0, CopyDestination);
                    owned.Add((IntPtr)readbacks[i]);
                    uploads[i] = CreateBuffer(2, size, 0, GenericRead);
                    owned.Add((IntPtr)uploads[i]);
                    Write(uploads[i], buffers[i].Data);
                }
                else
                {
                    gpuBuffers[i] = CreateBuffer(2, size, 0, GenericRead);
                    Write(gpuBuffers[i], buffers[i].Data);
                }

                owned.Add((IntPtr)gpuBuffers[i]);
            }

            for (var i = 0; i < buffers.Length; i++)
            {
                if (buffers[i].Kind != WarpBinding.ReadWrite)
                {
                    continue;
                }

                ((delegate* unmanaged<void*, void*, void*, void>)Method(list, 17))(list, gpuBuffers[i], uploads[i]);
                var toUav = new Barrier { Type = 0, Resource = gpuBuffers[i], Subresource = 0xFFFFFFFF, Before = CopyDestination, After = Uav };
                ((delegate* unmanaged<void*, uint, Barrier*, void>)Method(list, 26))(list, 1, &toUav);
            }

            ((delegate* unmanaged<void*, void*, void>)Method(list, 29))(list, rootSignature);
            for (var i = 0; i < buffers.Length; i++)
            {
                var address = ((delegate* unmanaged<void*, ulong>)Method(gpuBuffers[i], 11))(gpuBuffers[i]);
                var slot = buffers[i].Kind switch { WarpBinding.Uniform => 37, WarpBinding.ReadOnly => 39, _ => 41 };
                ((delegate* unmanaged<void*, uint, ulong, void>)Method(list, slot))(list, (uint)i, address);
            }

            ((delegate* unmanaged<void*, uint, uint, uint, void>)Method(list, 14))(list, x, y, z);
            for (var i = 0; i < buffers.Length; i++)
            {
                if (buffers[i].Kind != WarpBinding.ReadWrite)
                {
                    continue;
                }

                var barrier = new Barrier { Type = 0, Resource = gpuBuffers[i], Subresource = 0xFFFFFFFF, Before = Uav, After = CopySource };
                ((delegate* unmanaged<void*, uint, Barrier*, void>)Method(list, 26))(list, 1, &barrier);
                ((delegate* unmanaged<void*, void*, void*, void>)Method(list, 17))(list, readbacks[i], gpuBuffers[i]);
            }

            Check(((delegate* unmanaged<void*, int>)Method(list, 9))(list), "ID3D12GraphicsCommandList.Close");
            var lists = stackalloc void*[1];
            lists[0] = list;
            ((delegate* unmanaged<void*, uint, void**, void>)Method(_queue, 10))(_queue, 1, lists);

            var fenceId = s_fence;
            void* fence = null;
            Check(((delegate* unmanaged<void*, ulong, int, Guid*, void**, int>)Method(_device, 36))(_device, 0, 0, &fenceId, &fence), "CreateFence");
            owned.Add((IntPtr)fence);
            Check(((delegate* unmanaged<void*, void*, ulong, int>)Method(_queue, 14))(_queue, fence, 1), "ID3D12CommandQueue.Signal");
            var deadline = Environment.TickCount64 + 60_000;
            while (((delegate* unmanaged<void*, ulong>)Method(fence, 8))(fence) < 1)
            {
                if (Environment.TickCount64 > deadline)
                {
                    throw new TimeoutException("the WARP dispatch did not complete within 60 seconds");
                }

                Thread.Sleep(1);
            }

            var results = new System.Collections.Generic.List<byte[]>();
            for (var i = 0; i < buffers.Length; i++)
            {
                if (buffers[i].Kind != WarpBinding.ReadWrite)
                {
                    continue;
                }

                void* mapped = null;
                var range = new MemoryRange { End = (nuint)buffers[i].Data.Length };
                Check(((delegate* unmanaged<void*, uint, MemoryRange*, void**, int>)Method(readbacks[i], 8))(readbacks[i], 0, &range, &mapped), "Map");
                results.Add(new Span<byte>(mapped, buffers[i].Data.Length).ToArray());
                ((delegate* unmanaged<void*, uint, void*, void>)Method(readbacks[i], 9))(readbacks[i], 0, null);
            }

            return [.. results];
        }
        finally
        {
            foreach (var pointer in owned)
            {
                Release((void*)pointer);
            }
        }
    }

    public void Dispose()
    {
        Release(_queue);
        Release(_device);
        _queue = null;
        _device = null;
    }
}
