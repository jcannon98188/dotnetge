using System.Runtime.InteropServices;
using TerraFX.Interop.DirectX;
using TerraFX.Interop.Windows;
using static TerraFX.Interop.DirectX.DirectX;
using static TerraFX.Interop.Windows.Windows;
using static TerraFX.Interop.DirectX.D3D12_HEAP_TYPE;
using static TerraFX.Interop.DirectX.D3D12_RESOURCE_STATES;
using static TerraFX.Interop.DirectX.D3D12_RESOURCE_FLAGS;
using static TerraFX.Interop.DirectX.DXGI_FORMAT;

namespace Spike;

/// <summary>Minimal D3D12 host: device (hardware or WARP), one direct queue, helpers for buffers/readback/fences. Throwaway test harness.</summary>
public unsafe sealed class Gpu : IDisposable
{
    public ID3D12Device* Dev; public ID3D12CommandQueue* Queue; public ID3D12CommandAllocator* Alloc; public ID3D12GraphicsCommandList* Cl;
    ID3D12Fence* fence; HANDLE ev; ulong fv; public string AdapterName = "";

    static void Ck(HRESULT hr, string what) { if (hr.FAILED) throw new Exception($"{what} failed: 0x{(uint)hr.Value:X8}"); }

    public static Gpu Create(bool warp)
    {
        var g = new Gpu();
        IDXGIFactory4* fac; Ck(CreateDXGIFactory1(__uuidof<IDXGIFactory4>(), (void**)&fac), "CreateDXGIFactory1");
        IDXGIAdapter1* ad = null;
        if (warp) { Ck(fac->EnumWarpAdapter(__uuidof<IDXGIAdapter1>(), (void**)&ad), "EnumWarpAdapter"); }
        else
        {
            for (uint i = 0; fac->EnumAdapters1(i, &ad).SUCCEEDED; i++)
            {
                DXGI_ADAPTER_DESC1 d; ad->GetDesc1(&d);
                if ((d.Flags & (uint)DXGI_ADAPTER_FLAG.DXGI_ADAPTER_FLAG_SOFTWARE) == 0) break;
                ad->Release(); ad = null;
            }
            if (ad == null) throw new Exception("no hardware adapter");
        }
        { DXGI_ADAPTER_DESC1 d; ad->GetDesc1(&d); g.AdapterName = new string((char*)System.Runtime.CompilerServices.Unsafe.AsPointer(ref d.Description.e0)); }
        fixed (ID3D12Device** pd = &g.Dev) Ck(D3D12CreateDevice((IUnknown*)ad, D3D_FEATURE_LEVEL.D3D_FEATURE_LEVEL_12_0, __uuidof<ID3D12Device>(), (void**)pd), "D3D12CreateDevice");
        D3D12_COMMAND_QUEUE_DESC qd = default; qd.Type = D3D12_COMMAND_LIST_TYPE.D3D12_COMMAND_LIST_TYPE_DIRECT;
        fixed (ID3D12CommandQueue** pq = &g.Queue) Ck(g.Dev->CreateCommandQueue(&qd, __uuidof<ID3D12CommandQueue>(), (void**)pq), "CreateCommandQueue");
        fixed (ID3D12CommandAllocator** pa = &g.Alloc) Ck(g.Dev->CreateCommandAllocator(D3D12_COMMAND_LIST_TYPE.D3D12_COMMAND_LIST_TYPE_DIRECT, __uuidof<ID3D12CommandAllocator>(), (void**)pa), "CreateCommandAllocator");
        fixed (ID3D12GraphicsCommandList** pc = &g.Cl) Ck(g.Dev->CreateCommandList(0, D3D12_COMMAND_LIST_TYPE.D3D12_COMMAND_LIST_TYPE_DIRECT, g.Alloc, null, __uuidof<ID3D12GraphicsCommandList>(), (void**)pc), "CreateCommandList");
        fixed (ID3D12Fence** pf = &g.fence) Ck(g.Dev->CreateFence(0, D3D12_FENCE_FLAGS.D3D12_FENCE_FLAG_NONE, __uuidof<ID3D12Fence>(), (void**)pf), "CreateFence");
        g.ev = CreateEventW(null, false, false, null);
        ad->Release(); fac->Release();
        return g;
    }

    /// <summary>Closes the list, executes it, waits for completion, then resets the allocator/list for the next batch.</summary>
    public void Submit()
    {
        Ck(Cl->Close(), "Close");
        var l = (ID3D12CommandList*)Cl; Queue->ExecuteCommandLists(1, &l);
        Ck(Queue->Signal(fence, ++fv), "Signal");
        if (fence->GetCompletedValue() < fv) { Ck(fence->SetEventOnCompletion(fv, ev), "SetEvent"); WaitForSingleObject(ev, 20000); }
        var rm = Dev->GetDeviceRemovedReason(); if (rm.FAILED) throw new Exception($"device removed: 0x{(uint)rm.Value:X8}");
        Ck(Alloc->Reset(), "Alloc reset"); Ck(Cl->Reset(Alloc, null), "Cl reset");
    }

    public ID3D12Resource* Buffer(ulong size, D3D12_HEAP_TYPE heap, D3D12_RESOURCE_STATES state, bool uav = false)
    {
        var hp = new D3D12_HEAP_PROPERTIES { Type = heap };
        var rd = new D3D12_RESOURCE_DESC
        {
            Dimension = D3D12_RESOURCE_DIMENSION.D3D12_RESOURCE_DIMENSION_BUFFER, Width = size, Height = 1, DepthOrArraySize = 1, MipLevels = 1,
            Format = DXGI_FORMAT_UNKNOWN, SampleDesc = new DXGI_SAMPLE_DESC { Count = 1 }, Layout = D3D12_TEXTURE_LAYOUT.D3D12_TEXTURE_LAYOUT_ROW_MAJOR,
            Flags = uav ? D3D12_RESOURCE_FLAG_ALLOW_UNORDERED_ACCESS : D3D12_RESOURCE_FLAG_NONE
        };
        ID3D12Resource* r; Ck(Dev->CreateCommittedResource(&hp, D3D12_HEAP_FLAGS.D3D12_HEAP_FLAG_NONE, &rd, state, null, __uuidof<ID3D12Resource>(), (void**)&r), "CreateCommittedResource(buffer)");
        return r;
    }

    public ID3D12Resource* Upload(ReadOnlySpan<byte> data)
    {
        var r = Buffer((ulong)Math.Max(data.Length, 256), D3D12_HEAP_TYPE_UPLOAD, D3D12_RESOURCE_STATE_GENERIC_READ);
        void* p; D3D12_RANGE none = default; Ck(r->Map(0, &none, &p), "Map"); data.CopyTo(new Span<byte>(p, data.Length)); r->Unmap(0, null);
        return r;
    }

    public void Barrier(ID3D12Resource* r, D3D12_RESOURCE_STATES from, D3D12_RESOURCE_STATES to)
    {
        var b = new D3D12_RESOURCE_BARRIER { Type = D3D12_RESOURCE_BARRIER_TYPE.D3D12_RESOURCE_BARRIER_TYPE_TRANSITION };
        b.Transition.pResource = r; b.Transition.StateBefore = from; b.Transition.StateAfter = to; b.Transition.Subresource = 0xFFFFFFFF;
        Cl->ResourceBarrier(1, &b);
    }

    /// <summary>Copies a default-heap buffer to a readback buffer and returns its bytes (submits).</summary>
    public byte[] ReadBuffer(ID3D12Resource* src, D3D12_RESOURCE_STATES state, int size)
    {
        var rb = Buffer((ulong)size, D3D12_HEAP_TYPE_READBACK, D3D12_RESOURCE_STATE_COPY_DEST);
        Barrier(src, state, D3D12_RESOURCE_STATE_COPY_SOURCE);
        Cl->CopyBufferRegion(rb, 0, src, 0, (ulong)size);
        Barrier(src, D3D12_RESOURCE_STATE_COPY_SOURCE, state);
        Submit();
        var data = new byte[size]; void* p; D3D12_RANGE rr = new() { Begin = 0, End = (nuint)size };
        Ck(rb->Map(0, &rr, &p), "Map readback"); new ReadOnlySpan<byte>(p, size).CopyTo(data); rb->Unmap(0, null); rb->Release();
        return data;
    }

    public ID3D12RootSignature* RootSig(D3D12_ROOT_SIGNATURE_DESC* desc)
    {
        ID3DBlob* blob = null, err = null;
        var hr = D3D12SerializeRootSignature(desc, D3D_ROOT_SIGNATURE_VERSION.D3D_ROOT_SIGNATURE_VERSION_1_0, &blob, &err);
        if (hr.FAILED) throw new Exception("serialize root sig: " + (err != null ? Marshal.PtrToStringAnsi((nint)err->GetBufferPointer()) : hr.Value.ToString("X")));
        ID3D12RootSignature* rs; Ck(Dev->CreateRootSignature(0, blob->GetBufferPointer(), blob->GetBufferSize(), __uuidof<ID3D12RootSignature>(), (void**)&rs), "CreateRootSignature");
        blob->Release(); return rs;
    }

    public void Dispose() { }
}
