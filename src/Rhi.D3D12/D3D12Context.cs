using System;
using System.Collections.Generic;
using System.Threading;
using DotNetGE.Bindings.D3D12;
using Dev = DotNetGE.Bindings.D3D12.Device;

namespace DotNetGE.Rhi.D3D12;

/// <summary>
/// Faults a test can inject to exercise the recovery paths no healthy driver produces on demand: a lost device or a lost surface (ADR 0033). The fault is consumed by the next submit or present, which then
/// sees the HRESULT as though the driver had returned it.
/// </summary>
internal sealed class D3D12Faults
{
    private int _submit;
    private int _present;

    /// <summary>The next Frame's submit fails with <paramref name="hr"/>.</summary>
    public void FailNextSubmit(int hr) => _submit = hr;

    public int? TakeSubmit()
    {
        var value = Interlocked.Exchange(ref _submit, 0);
        return value == 0 ? null : value;
    }

    /// <summary>The next present returns <paramref name="hr"/> in place of presenting; <see cref="DxgiError.InvalidCall"/> is the surface-lost result.</summary>
    public void FailNextPresent(int hr) => _present = hr;

    public int? TakePresent()
    {
        var value = Interlocked.Exchange(ref _present, 0);
        return value == 0 ? null : value;
    }
}

/// <summary>The device, queue and fence the Backend works on, plus what every part of it shares: result checking, device loss and the descriptor increment sizes.</summary>
internal sealed unsafe class D3D12Context : IDisposable
{
    private volatile string? _lostMessage;
    private bool _disposed;
    private void* _infoQueue;

    private D3D12Context(D3D12Library library, string adapterName, AdapterKind kind, void* device, void* queue, void* fence)
    {
        Library = library;
        AdapterName = adapterName;
        AdapterKind = kind;
        Device = device;
        Queue = queue;
        Fence = fence;
        ViewIncrement = Dev.GetDescriptorHandleIncrementSize(device, DescriptorHeapType.CbvSrvUav);
        SamplerIncrement = Dev.GetDescriptorHandleIncrementSize(device, DescriptorHeapType.Sampler);
    }

    public D3D12Library Library { get; }

    public string AdapterName { get; }

    public AdapterKind AdapterKind { get; }

    public void* Device { get; }

    public void* Queue { get; }

    public void* Fence { get; }

    public ulong FenceValue { get; set; }

    public uint ViewIncrement { get; }

    public uint SamplerIncrement { get; }

    public D3D12Faults Faults { get; } = new();

    public bool IsLost => _lostMessage is not null;

    public static D3D12Context Create(D3D12Library library, D3D12Adapter adapter, bool validation)
    {
        if (validation && library.GetDebugInterface != null)
        {
            var iidDebug = Iid.Debug;
            void* debug = null;
            if (Exports.GetDebugInterface(library.GetDebugInterface, &iidDebug, &debug) >= 0)
            {
                ((delegate* unmanaged<void*, void>)Com.Slot(debug, 3))(debug);
                Com.Release(debug);
            }
        }

        var dxgi = D3D12Adapters.Open(library, adapter.Index);
        void* device = null;
        void* queue = null;
        void* fence = null;
        try
        {
            var iidDevice = Iid.Device;
            var hr = Exports.CreateDevice(library.CreateDevice, dxgi, FeatureLevel.Level11_0, &iidDevice, &device);
            if (hr < 0)
            {
                throw new InvalidOperationException($"D3D12CreateDevice failed on '{adapter.Name}': 0x{hr:X8}.");
            }

            var queueDesc = new CommandQueueDesc { Type = CommandListType.Direct };
            var iidQueue = Iid.CommandQueue;
            hr = Dev.CreateCommandQueue(device, &queueDesc, &iidQueue, &queue);
            if (hr < 0)
            {
                throw new InvalidOperationException($"CreateCommandQueue failed on '{adapter.Name}': 0x{hr:X8}.");
            }

            var iidFence = Iid.Fence;
            hr = Dev.CreateFence(device, 0, 0, &iidFence, &fence);
            if (hr < 0)
            {
                throw new InvalidOperationException($"CreateFence failed on '{adapter.Name}': 0x{hr:X8}.");
            }

            var context = new D3D12Context(library, adapter.Name, adapter.Kind, device, queue, fence);
            if (validation)
            {
                context.OpenInfoQueue();
            }

            return context;
        }
        catch
        {
            Com.Release(fence);
            Com.Release(queue);
            Com.Release(device);
            throw;
        }
        finally
        {
            Com.Release(dxgi);
        }
    }

    /// <summary>
    /// With the debug layer on, the messages it stored since the last call (its error and warning text) joined for an exception message; empty when the layer is off or has nothing to say.
    /// A failed call names its cause here, where its HRESULT only says E_INVALIDARG.
    /// </summary>
    public string TakeDebugMessages()
    {
        if (_infoQueue is null)
        {
            return string.Empty;
        }

        var count = ((delegate* unmanaged<void*, ulong>)Com.Slot(_infoQueue, 8))(_infoQueue);
        var messages = new List<string>();
        for (ulong i = 0; i < count && messages.Count < 8; i++)
        {
            nuint length = 0;
            var get = (delegate* unmanaged<void*, ulong, void*, nuint*, int>)Com.Slot(_infoQueue, 5);
            if (get(_infoQueue, i, null, &length) < 0 || length == 0)
            {
                continue;
            }

            var buffer = new byte[(int)length];
            fixed (byte* message = buffer)
            {
                if (get(_infoQueue, i, message, &length) >= 0)
                {
                    // D3D12_MESSAGE: Category, Severity, ID (three ints and 4 bytes of padding), then the description pointer and its length including the terminator.
                    var description = System.Text.Encoding.UTF8.GetString((byte*)*(void**)(message + 16), (int)(*(nuint*)(message + 24)) - 1);
                    messages.Add(description);
                }
            }
        }

        ((delegate* unmanaged<void*, void>)Com.Slot(_infoQueue, 4))(_infoQueue);
        return string.Join(" | ", messages);
    }

    private void OpenInfoQueue()
    {
        var iid = new Guid("0742a90b-c387-483f-b946-30a7e4e61458");
        void* queue = null;
        if (Com.QueryInterface(Device, &iid, &queue) >= 0)
        {
            _infoQueue = queue;
        }
    }

    /// <summary>Throws <see cref="DeviceLostException"/> if the device was lost.</summary>
    public void ThrowIfLost()
    {
        if (_lostMessage is { } message)
        {
            throw new DeviceLostException(message);
        }
    }

    /// <summary>Turns an HRESULT into success or an exception. A lost device marks the Backend lost for good (device loss is fatal, ADR 0033).</summary>
    public void Check(int hr, string operation)
    {
        if (hr >= 0)
        {
            return;
        }

        Fail(hr, operation);
    }

    /// <summary>Throws for a failed call: <see cref="DeviceLostException"/> for a lost device, <see cref="OutOfMemoryException"/> for exhausted memory, otherwise <see cref="InvalidOperationException"/>.</summary>
    public void Fail(int hr, string operation)
    {
        if (DxgiError.IsDeviceLost(hr))
        {
            throw MarkLost(hr, operation);
        }

        if (hr == unchecked((int)0x8007000E))
        {
            throw new OutOfMemoryException($"Direct3D 12 ran out of memory during {operation} (0x{hr:X8}).");
        }

        var debug = TakeDebugMessages();
        throw new InvalidOperationException($"Direct3D 12 failed during {operation}: {DxgiError.Name(hr)} (0x{hr:X8}).{(debug.Length == 0 ? string.Empty : " The debug layer says: " + debug)}");
    }

    /// <summary>Checks the device-removed reason; throws if the device has been removed.</summary>
    public void CheckRemoved(string operation)
    {
        var reason = Dev.GetDeviceRemovedReason(Device);
        if (reason != 0)
        {
            throw MarkLost(reason, operation);
        }
    }

    private DeviceLostException MarkLost(int hr, string operation)
    {
        _lostMessage ??= $"The Direct3D 12 device on '{AdapterName}' was lost during {operation} ({DxgiError.Name(hr)}, 0x{hr:X8}). Device loss is fatal: every resource lived on the lost device, so the Game must restart.";
        return new DeviceLostException(_lostMessage);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        Com.Release(_infoQueue);
        Com.Release(Fence);
        Com.Release(Queue);
        Com.Release(Device);
    }
}
