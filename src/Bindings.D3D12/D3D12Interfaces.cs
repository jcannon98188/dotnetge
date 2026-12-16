using System;
using System.Runtime.InteropServices;

namespace DotNetGE.Bindings.D3D12;

// The COM interfaces the D3D12 Backend calls, as static classes of vtable calls. An interface pointer is a pointer to a pointer to the vtable; each method reads its slot
// and calls it with delegate* unmanaged, so nothing is marshalled and nothing is generated at run time. The slot numbers are the order of the methods in the Windows SDK
// headers, base interfaces first, and tests/DotNetGE.Bindings.D3D12.Tests exercises each one through a WARP device. On x64 Windows there is one calling convention.
//
// A method that returns a struct in the headers (GetDesc, GetCPUDescriptorHandleForHeapStart) is called with a hidden return pointer, as the C interface declares it.

/// <summary>The interface IDs of the interfaces the Backend asks for.</summary>
public static class Iid
{
    public static readonly Guid DxgiFactory1 = new("770aae78-f26f-4dba-a829-253c83d1b387");
    public static readonly Guid DxgiFactory4 = new("1bc6ea02-ef36-464f-bf0c-21ca39e5168a");
    public static readonly Guid DxgiAdapter1 = new("29038f61-3839-4626-91fd-086879011a05");
    public static readonly Guid DxgiSwapChain3 = new("94d99bdb-f1f8-4ab0-b236-7da0170edab1");
    public static readonly Guid Device = new("189819f1-1db6-4b57-be54-1821339b85f7");
    public static readonly Guid CommandQueue = new("0ec870a6-5d7e-4c22-8cfc-5baae07616ed");
    public static readonly Guid CommandAllocator = new("6102dee4-af59-4b09-b999-b44d73f09b24");
    public static readonly Guid GraphicsCommandList = new("5b160d0f-ac1b-4185-8ba8-b3ae42a5a455");
    public static readonly Guid Fence = new("0a753dcf-c4d8-4b91-adf6-be5a60d95a76");
    public static readonly Guid Resource = new("696442be-a72e-4059-bc79-5b5c98040fad");
    public static readonly Guid DescriptorHeap = new("8efb471d-616c-4f49-90f7-127bb763fa51");
    public static readonly Guid RootSignature = new("c54a6b66-72df-4ee8-8be5-a946a1429214");
    public static readonly Guid PipelineState = new("765a30f3-f624-4c6f-a828-ace948622445");
    public static readonly Guid Debug = new("344488b7-6846-474b-b989-f027448245e0");
}

/// <summary>A clear value a render target or depth-stencil texture is created with (<c>D3D12_CLEAR_VALUE</c>).</summary>
[StructLayout(LayoutKind.Explicit, Size = 20)]
public struct ClearValue
{
    [FieldOffset(0)]
    public Format Format;

    [FieldOffset(4)]
    public float R;

    [FieldOffset(8)]
    public float G;

    [FieldOffset(12)]
    public float B;

    [FieldOffset(16)]
    public float A;

    /// <summary>The depth of a depth-stencil clear value; it overlays <see cref="R"/>.</summary>
    [FieldOffset(4)]
    public float Depth;

    /// <summary>The stencil of a depth-stencil clear value; it overlays <see cref="G"/>.</summary>
    [FieldOffset(8)]
    public byte Stencil;
}

/// <summary>The calls every COM object has (<c>IUnknown</c>), and the vtable slot reader the interface classes use.</summary>
public static unsafe class Com
{
    /// <summary>The function pointer in slot <paramref name="index"/> of <paramref name="self"/>'s vtable.</summary>
    public static void* Slot(void* self, int index) => (*(void***)self)[index];

    /// <summary>Asks <paramref name="self"/> for another interface.</summary>
    public static int QueryInterface(void* self, Guid* iid, void** result) => ((delegate* unmanaged<void*, Guid*, void**, int>)Slot(self, 0))(self, iid, result);

    /// <summary>Adds a reference.</summary>
    public static uint AddRef(void* self) => ((delegate* unmanaged<void*, uint>)Slot(self, 1))(self);

    /// <summary>Releases a reference; the object is destroyed when the last is released. Null is ignored.</summary>
    public static uint Release(void* self) => self == null ? 0 : ((delegate* unmanaged<void*, uint>)Slot(self, 2))(self);

    /// <summary>Names an object for the debug layer and graphics debuggers (<c>ID3D12Object::SetName</c>, slot 6).</summary>
    public static int SetName(void* self, char* name) => ((delegate* unmanaged<void*, char*, int>)Slot(self, 6))(self, name);
}

/// <summary>The functions the DLLs export, called by address: the Backend loads the libraries and looks the exports up (<c>d3d12.dll</c> and <c>dxgi.dll</c>).</summary>
public static unsafe class Exports
{
    /// <summary><c>CreateDXGIFactory1</c> (dxgi.dll).</summary>
    public static int CreateDxgiFactory1(void* function, Guid* iid, void** factory) => ((delegate* unmanaged<Guid*, void**, int>)function)(iid, factory);

    /// <summary><c>D3D12CreateDevice</c> (d3d12.dll); pass a null adapter for the default one.</summary>
    public static int CreateDevice(void* function, void* adapter, FeatureLevel level, Guid* iid, void** device)
        => ((delegate* unmanaged<void*, FeatureLevel, Guid*, void**, int>)function)(adapter, level, iid, device);

    /// <summary><c>D3D12SerializeRootSignature</c> (d3d12.dll); on failure the error blob holds the text.</summary>
    public static int SerializeRootSignature(void* function, RootSignatureDesc* desc, RootSignatureVersion version, void** blob, void** error)
        => ((delegate* unmanaged<RootSignatureDesc*, RootSignatureVersion, void**, void**, int>)function)(desc, version, blob, error);

    /// <summary><c>D3D12GetDebugInterface</c> (d3d12.dll).</summary>
    public static int GetDebugInterface(void* function, Guid* iid, void** debug) => ((delegate* unmanaged<Guid*, void**, int>)function)(iid, debug);
}

/// <summary><c>ID3DBlob</c>: a block of bytes a serialiser returns.</summary>
public static unsafe class Blob
{
    public static void* GetBufferPointer(void* self) => ((delegate* unmanaged<void*, void*>)Com.Slot(self, 3))(self);

    public static nuint GetBufferSize(void* self) => ((delegate* unmanaged<void*, nuint>)Com.Slot(self, 4))(self);
}

/// <summary><c>IDXGIFactory4</c> (and the <c>IDXGIFactory1</c> it extends).</summary>
public static unsafe class DxgiFactory
{
    /// <summary><c>IDXGIFactory1::EnumAdapters1</c>; <see cref="DxgiError.NotFound"/> past the last adapter.</summary>
    public static int EnumAdapters1(void* self, uint index, void** adapter) => ((delegate* unmanaged<void*, uint, void**, int>)Com.Slot(self, 12))(self, index, adapter);

    /// <summary><c>IDXGIFactory4::EnumWarpAdapter</c>: the software adapter.</summary>
    public static int EnumWarpAdapter(void* self, Guid* iid, void** adapter) => ((delegate* unmanaged<void*, Guid*, void**, int>)Com.Slot(self, 27))(self, iid, adapter);

    /// <summary><c>IDXGIFactory::MakeWindowAssociation</c> (slot 8): which window messages the factory handles for <paramref name="window"/>; see <see cref="WindowAssociation"/>.</summary>
    public static int MakeWindowAssociation(void* self, nint window, uint flags) => ((delegate* unmanaged<void*, nint, uint, int>)Com.Slot(self, 8))(self, window, flags);

    /// <summary>
    /// <c>IDXGIFactory2::CreateSwapChainForHwnd</c> (slot 15): a swapchain that presents to <paramref name="window"/>, its buffers rendered by the direct command queue <paramref name="queue"/>.
    /// The result is an <c>IDXGISwapChain1</c>; ask it for <see cref="Iid.DxgiSwapChain3"/> to read the current buffer's index.
    /// </summary>
    public static int CreateSwapChainForHwnd(void* self, void* queue, nint window, SwapChainDesc1* desc, void* fullscreenDesc, void* restrictToOutput, void** swapChain)
        => ((delegate* unmanaged<void*, void*, nint, SwapChainDesc1*, void*, void*, void**, int>)Com.Slot(self, 15))(self, queue, window, desc, fullscreenDesc, restrictToOutput, swapChain);
}

/// <summary><c>IDXGISwapChain3</c> (and the <c>IDXGISwapChain</c> it extends).</summary>
public static unsafe class DxgiSwapChain
{
    /// <summary><c>IDXGISwapChain::Present</c> (slot 8). A success code such as <see cref="DxgiError.Occluded"/> is not an error.</summary>
    public static int Present(void* self, uint syncInterval, uint flags) => ((delegate* unmanaged<void*, uint, uint, int>)Com.Slot(self, 8))(self, syncInterval, flags);

    /// <summary><c>IDXGISwapChain::GetBuffer</c> (slot 9): the buffer <paramref name="index"/> as an <see cref="Iid.Resource"/> (the caller releases it).</summary>
    public static int GetBuffer(void* self, uint index, Guid* iid, void** surface) => ((delegate* unmanaged<void*, uint, Guid*, void**, int>)Com.Slot(self, 9))(self, index, iid, surface);

    /// <summary><c>IDXGISwapChain::ResizeBuffers</c> (slot 13): every reference to the buffers must be released first and the GPU must be done with them.</summary>
    public static int ResizeBuffers(void* self, uint bufferCount, uint width, uint height, Format format, uint flags)
        => ((delegate* unmanaged<void*, uint, uint, uint, Format, uint, int>)Com.Slot(self, 13))(self, bufferCount, width, height, format, flags);

    /// <summary><c>IDXGISwapChain3::GetCurrentBackBufferIndex</c> (slot 36): the buffer the next frame renders to.</summary>
    public static uint GetCurrentBackBufferIndex(void* self) => ((delegate* unmanaged<void*, uint>)Com.Slot(self, 36))(self);
}

/// <summary><c>IDXGIAdapter1</c>.</summary>
public static unsafe class DxgiAdapter
{
    public static int GetDesc1(void* self, AdapterDesc1* desc) => ((delegate* unmanaged<void*, AdapterDesc1*, int>)Com.Slot(self, 10))(self, desc);
}

/// <summary><c>ID3D12Device</c>.</summary>
public static unsafe class Device
{
    public static int CreateCommandQueue(void* self, CommandQueueDesc* desc, Guid* iid, void** queue)
        => ((delegate* unmanaged<void*, CommandQueueDesc*, Guid*, void**, int>)Com.Slot(self, 8))(self, desc, iid, queue);

    public static int CreateCommandAllocator(void* self, CommandListType type, Guid* iid, void** allocator)
        => ((delegate* unmanaged<void*, CommandListType, Guid*, void**, int>)Com.Slot(self, 9))(self, type, iid, allocator);

    public static int CreateGraphicsPipelineState(void* self, GraphicsPipelineStateDesc* desc, Guid* iid, void** pipeline)
        => ((delegate* unmanaged<void*, GraphicsPipelineStateDesc*, Guid*, void**, int>)Com.Slot(self, 10))(self, desc, iid, pipeline);

    public static int CreateComputePipelineState(void* self, ComputePipelineStateDesc* desc, Guid* iid, void** pipeline)
        => ((delegate* unmanaged<void*, ComputePipelineStateDesc*, Guid*, void**, int>)Com.Slot(self, 11))(self, desc, iid, pipeline);

    public static int CreateCommandList(void* self, uint nodeMask, CommandListType type, void* allocator, void* initialState, Guid* iid, void** list)
        => ((delegate* unmanaged<void*, uint, CommandListType, void*, void*, Guid*, void**, int>)Com.Slot(self, 12))(self, nodeMask, type, allocator, initialState, iid, list);

    public static int CheckFeatureSupport(void* self, Feature feature, void* data, uint size)
        => ((delegate* unmanaged<void*, Feature, void*, uint, int>)Com.Slot(self, 13))(self, feature, data, size);

    public static int CreateDescriptorHeap(void* self, DescriptorHeapDesc* desc, Guid* iid, void** heap)
        => ((delegate* unmanaged<void*, DescriptorHeapDesc*, Guid*, void**, int>)Com.Slot(self, 14))(self, desc, iid, heap);

    public static uint GetDescriptorHandleIncrementSize(void* self, DescriptorHeapType type)
        => ((delegate* unmanaged<void*, DescriptorHeapType, uint>)Com.Slot(self, 15))(self, type);

    public static int CreateRootSignature(void* self, uint nodeMask, void* blob, nuint length, Guid* iid, void** rootSignature)
        => ((delegate* unmanaged<void*, uint, void*, nuint, Guid*, void**, int>)Com.Slot(self, 16))(self, nodeMask, blob, length, iid, rootSignature);

    public static void CreateConstantBufferView(void* self, ConstantBufferViewDesc* desc, CpuDescriptorHandle destination)
        => ((delegate* unmanaged<void*, ConstantBufferViewDesc*, CpuDescriptorHandle, void>)Com.Slot(self, 17))(self, desc, destination);

    public static void CreateShaderResourceView(void* self, void* resource, ShaderResourceViewDesc* desc, CpuDescriptorHandle destination)
        => ((delegate* unmanaged<void*, void*, ShaderResourceViewDesc*, CpuDescriptorHandle, void>)Com.Slot(self, 18))(self, resource, desc, destination);

    public static void CreateUnorderedAccessView(void* self, void* resource, void* counterResource, UnorderedAccessViewDesc* desc, CpuDescriptorHandle destination)
        => ((delegate* unmanaged<void*, void*, void*, UnorderedAccessViewDesc*, CpuDescriptorHandle, void>)Com.Slot(self, 19))(self, resource, counterResource, desc, destination);

    public static void CreateRenderTargetView(void* self, void* resource, RenderTargetViewDesc* desc, CpuDescriptorHandle destination)
        => ((delegate* unmanaged<void*, void*, RenderTargetViewDesc*, CpuDescriptorHandle, void>)Com.Slot(self, 20))(self, resource, desc, destination);

    public static void CreateDepthStencilView(void* self, void* resource, DepthStencilViewDesc* desc, CpuDescriptorHandle destination)
        => ((delegate* unmanaged<void*, void*, DepthStencilViewDesc*, CpuDescriptorHandle, void>)Com.Slot(self, 21))(self, resource, desc, destination);

    public static void CreateSampler(void* self, SamplerDesc* desc, CpuDescriptorHandle destination)
        => ((delegate* unmanaged<void*, SamplerDesc*, CpuDescriptorHandle, void>)Com.Slot(self, 22))(self, desc, destination);

    public static void CopyDescriptorsSimple(void* self, uint count, CpuDescriptorHandle destinationStart, CpuDescriptorHandle sourceStart, DescriptorHeapType type)
        => ((delegate* unmanaged<void*, uint, CpuDescriptorHandle, CpuDescriptorHandle, DescriptorHeapType, void>)Com.Slot(self, 24))(self, count, destinationStart, sourceStart, type);

    public static int CreateCommittedResource(void* self, HeapProperties* heap, uint heapFlags, ResourceDesc* desc, ResourceStates initialState, ClearValue* optimizedClearValue, Guid* iid, void** resource)
        => ((delegate* unmanaged<void*, HeapProperties*, uint, ResourceDesc*, ResourceStates, ClearValue*, Guid*, void**, int>)Com.Slot(self, 27))(self, heap, heapFlags, desc, initialState, optimizedClearValue, iid, resource);

    public static int CreateFence(void* self, ulong initialValue, uint flags, Guid* iid, void** fence)
        => ((delegate* unmanaged<void*, ulong, uint, Guid*, void**, int>)Com.Slot(self, 36))(self, initialValue, flags, iid, fence);

    public static int GetDeviceRemovedReason(void* self) => ((delegate* unmanaged<void*, int>)Com.Slot(self, 37))(self);

    public static void GetCopyableFootprints(void* self, ResourceDesc* desc, uint firstSubresource, uint subresourceCount, ulong baseOffset, PlacedSubresourceFootprint* layouts, uint* rowCounts, ulong* rowSizes, ulong* totalBytes)
        => ((delegate* unmanaged<void*, ResourceDesc*, uint, uint, ulong, PlacedSubresourceFootprint*, uint*, ulong*, ulong*, void>)Com.Slot(self, 38))(self, desc, firstSubresource, subresourceCount, baseOffset, layouts, rowCounts, rowSizes, totalBytes);
}

/// <summary><c>ID3D12CommandQueue</c>.</summary>
public static unsafe class CommandQueue
{
    public static void ExecuteCommandLists(void* self, uint count, void** lists) => ((delegate* unmanaged<void*, uint, void**, void>)Com.Slot(self, 10))(self, count, lists);

    public static int Signal(void* self, void* fence, ulong value) => ((delegate* unmanaged<void*, void*, ulong, int>)Com.Slot(self, 14))(self, fence, value);
}

/// <summary><c>ID3D12CommandAllocator</c>.</summary>
public static unsafe class CommandAllocator
{
    public static int Reset(void* self) => ((delegate* unmanaged<void*, int>)Com.Slot(self, 8))(self);
}

/// <summary><c>ID3D12Fence</c>.</summary>
public static unsafe class Fence
{
    public static ulong GetCompletedValue(void* self) => ((delegate* unmanaged<void*, ulong>)Com.Slot(self, 8))(self);

    /// <summary>Arranges for <paramref name="eventHandle"/> to be signalled when the fence reaches <paramref name="value"/>; a null handle blocks until it does.</summary>
    public static int SetEventOnCompletion(void* self, ulong value, void* eventHandle) => ((delegate* unmanaged<void*, ulong, void*, int>)Com.Slot(self, 9))(self, value, eventHandle);

    public static int Signal(void* self, ulong value) => ((delegate* unmanaged<void*, ulong, int>)Com.Slot(self, 10))(self, value);
}

/// <summary><c>ID3D12Resource</c>.</summary>
public static unsafe class Resource
{
    public static int Map(void* self, uint subresource, Range* readRange, void** data) => ((delegate* unmanaged<void*, uint, Range*, void**, int>)Com.Slot(self, 8))(self, subresource, readRange, data);

    public static void Unmap(void* self, uint subresource, Range* writtenRange) => ((delegate* unmanaged<void*, uint, Range*, void>)Com.Slot(self, 9))(self, subresource, writtenRange);

    public static void GetDesc(void* self, ResourceDesc* desc) => ((delegate* unmanaged<void*, ResourceDesc*, ResourceDesc*>)Com.Slot(self, 10))(self, desc);

    public static ulong GetGpuVirtualAddress(void* self) => ((delegate* unmanaged<void*, ulong>)Com.Slot(self, 11))(self);
}

/// <summary><c>ID3D12DescriptorHeap</c>.</summary>
public static unsafe class DescriptorHeap
{
    public static CpuDescriptorHandle GetCpuDescriptorHandleForHeapStart(void* self)
    {
        CpuDescriptorHandle handle;
        ((delegate* unmanaged<void*, CpuDescriptorHandle*, CpuDescriptorHandle*>)Com.Slot(self, 9))(self, &handle);
        return handle;
    }

    public static GpuDescriptorHandle GetGpuDescriptorHandleForHeapStart(void* self)
    {
        GpuDescriptorHandle handle;
        ((delegate* unmanaged<void*, GpuDescriptorHandle*, GpuDescriptorHandle*>)Com.Slot(self, 10))(self, &handle);
        return handle;
    }
}

/// <summary><c>ID3D12GraphicsCommandList</c>.</summary>
public static unsafe class GraphicsCommandList
{
    public static int Close(void* self) => ((delegate* unmanaged<void*, int>)Com.Slot(self, 9))(self);

    public static int Reset(void* self, void* allocator, void* initialState) => ((delegate* unmanaged<void*, void*, void*, int>)Com.Slot(self, 10))(self, allocator, initialState);

    public static void DrawInstanced(void* self, uint vertexCountPerInstance, uint instanceCount, uint startVertexLocation, uint startInstanceLocation)
        => ((delegate* unmanaged<void*, uint, uint, uint, uint, void>)Com.Slot(self, 12))(self, vertexCountPerInstance, instanceCount, startVertexLocation, startInstanceLocation);

    public static void DrawIndexedInstanced(void* self, uint indexCountPerInstance, uint instanceCount, uint startIndexLocation, int baseVertexLocation, uint startInstanceLocation)
        => ((delegate* unmanaged<void*, uint, uint, uint, int, uint, void>)Com.Slot(self, 13))(self, indexCountPerInstance, instanceCount, startIndexLocation, baseVertexLocation, startInstanceLocation);

    public static void Dispatch(void* self, uint x, uint y, uint z) => ((delegate* unmanaged<void*, uint, uint, uint, void>)Com.Slot(self, 14))(self, x, y, z);

    public static void CopyBufferRegion(void* self, void* destination, ulong destinationOffset, void* source, ulong sourceOffset, ulong byteCount)
        => ((delegate* unmanaged<void*, void*, ulong, void*, ulong, ulong, void>)Com.Slot(self, 15))(self, destination, destinationOffset, source, sourceOffset, byteCount);

    public static void CopyTextureRegion(void* self, TextureCopyLocation* destination, uint x, uint y, uint z, TextureCopyLocation* source, Box* sourceBox)
        => ((delegate* unmanaged<void*, TextureCopyLocation*, uint, uint, uint, TextureCopyLocation*, Box*, void>)Com.Slot(self, 16))(self, destination, x, y, z, source, sourceBox);

    public static void CopyResource(void* self, void* destination, void* source) => ((delegate* unmanaged<void*, void*, void*, void>)Com.Slot(self, 17))(self, destination, source);

    public static void IASetPrimitiveTopology(void* self, PrimitiveTopology topology) => ((delegate* unmanaged<void*, PrimitiveTopology, void>)Com.Slot(self, 20))(self, topology);

    public static void RSSetViewports(void* self, uint count, Viewport* viewports) => ((delegate* unmanaged<void*, uint, Viewport*, void>)Com.Slot(self, 21))(self, count, viewports);

    public static void RSSetScissorRects(void* self, uint count, Rect* rects) => ((delegate* unmanaged<void*, uint, Rect*, void>)Com.Slot(self, 22))(self, count, rects);

    public static void OMSetBlendFactor(void* self, float* blendFactor) => ((delegate* unmanaged<void*, float*, void>)Com.Slot(self, 23))(self, blendFactor);

    public static void OMSetStencilRef(void* self, uint stencilRef) => ((delegate* unmanaged<void*, uint, void>)Com.Slot(self, 24))(self, stencilRef);

    public static void SetPipelineState(void* self, void* pipelineState) => ((delegate* unmanaged<void*, void*, void>)Com.Slot(self, 25))(self, pipelineState);

    public static void ResourceBarrier(void* self, uint count, ResourceBarrier* barriers) => ((delegate* unmanaged<void*, uint, ResourceBarrier*, void>)Com.Slot(self, 26))(self, count, barriers);

    public static void SetDescriptorHeaps(void* self, uint count, void** heaps) => ((delegate* unmanaged<void*, uint, void**, void>)Com.Slot(self, 28))(self, count, heaps);

    public static void SetComputeRootSignature(void* self, void* rootSignature) => ((delegate* unmanaged<void*, void*, void>)Com.Slot(self, 29))(self, rootSignature);

    public static void SetGraphicsRootSignature(void* self, void* rootSignature) => ((delegate* unmanaged<void*, void*, void>)Com.Slot(self, 30))(self, rootSignature);

    public static void SetComputeRootDescriptorTable(void* self, uint rootParameterIndex, GpuDescriptorHandle baseDescriptor)
        => ((delegate* unmanaged<void*, uint, GpuDescriptorHandle, void>)Com.Slot(self, 31))(self, rootParameterIndex, baseDescriptor);

    public static void SetGraphicsRootDescriptorTable(void* self, uint rootParameterIndex, GpuDescriptorHandle baseDescriptor)
        => ((delegate* unmanaged<void*, uint, GpuDescriptorHandle, void>)Com.Slot(self, 32))(self, rootParameterIndex, baseDescriptor);

    public static void SetGraphicsRoot32BitConstant(void* self, uint rootParameterIndex, uint value, uint destOffsetIn32BitValues)
        => ((delegate* unmanaged<void*, uint, uint, uint, void>)Com.Slot(self, 34))(self, rootParameterIndex, value, destOffsetIn32BitValues);

    public static void IASetIndexBuffer(void* self, IndexBufferView* view) => ((delegate* unmanaged<void*, IndexBufferView*, void>)Com.Slot(self, 43))(self, view);

    public static void IASetVertexBuffers(void* self, uint startSlot, uint count, VertexBufferView* views)
        => ((delegate* unmanaged<void*, uint, uint, VertexBufferView*, void>)Com.Slot(self, 44))(self, startSlot, count, views);

    public static void OMSetRenderTargets(void* self, uint count, CpuDescriptorHandle* renderTargets, int singleHandleToDescriptorRange, CpuDescriptorHandle* depthStencil)
        => ((delegate* unmanaged<void*, uint, CpuDescriptorHandle*, int, CpuDescriptorHandle*, void>)Com.Slot(self, 46))(self, count, renderTargets, singleHandleToDescriptorRange, depthStencil);

    public static void ClearDepthStencilView(void* self, CpuDescriptorHandle view, ClearFlags flags, float depth, byte stencil, uint rectCount, Rect* rects)
        => ((delegate* unmanaged<void*, CpuDescriptorHandle, ClearFlags, float, byte, uint, Rect*, void>)Com.Slot(self, 47))(self, view, flags, depth, stencil, rectCount, rects);

    public static void ClearRenderTargetView(void* self, CpuDescriptorHandle view, float* color, uint rectCount, Rect* rects)
        => ((delegate* unmanaged<void*, CpuDescriptorHandle, float*, uint, Rect*, void>)Com.Slot(self, 48))(self, view, color, rectCount, rects);
}
