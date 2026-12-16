using System;
using System.Runtime.InteropServices;
using DotNetGE.Bindings.D3D12;

namespace DotNetGE.Rhi.D3D12;

/// <summary>
/// Loads <c>d3d12.dll</c> and <c>dxgi.dll</c> and looks up the four functions the Backend calls by address; the bindings never load anything themselves (ADR 0007). Both are
/// system components, so only the system's copy is used unless a path is given for <c>d3d12.dll</c>. Loading is idempotent and thread-safe.
/// </summary>
internal sealed unsafe class D3D12Library
{
    private static readonly object s_gate = new();
    private static D3D12Library? s_system;

    private D3D12Library(void* createFactory, void* createDevice, void* serializeRootSignature, void* getDebugInterface)
    {
        CreateFactory = createFactory;
        CreateDevice = createDevice;
        SerializeRootSignature = serializeRootSignature;
        GetDebugInterface = getDebugInterface;
    }

    public void* CreateFactory { get; }

    public void* CreateDevice { get; }

    public void* SerializeRootSignature { get; }

    public void* GetDebugInterface { get; }

    /// <summary>Loads the libraries. False, with an error naming what was tried, when this is not a Windows machine with Direct3D 12.</summary>
    public static bool TryLoad(string? path, out D3D12Library? library, out string error)
    {
        lock (s_gate)
        {
            if (path is null && s_system is not null)
            {
                library = s_system;
                error = string.Empty;
                return true;
            }

            library = null;
            if (!OperatingSystem.IsWindows())
            {
                error = "Direct3D 12 exists only on Windows.";
                return false;
            }

            if (!NativeLibrary.TryLoad(path ?? "d3d12.dll", out var d3d12))
            {
                error = $"'{path ?? "d3d12.dll"}' could not be loaded.";
                return false;
            }

            if (!NativeLibrary.TryLoad("dxgi.dll", out var dxgi))
            {
                error = "'dxgi.dll' could not be loaded.";
                return false;
            }

            if (!NativeLibrary.TryGetExport(d3d12, "D3D12CreateDevice", out var createDevice)
                || !NativeLibrary.TryGetExport(d3d12, "D3D12SerializeRootSignature", out var serialize)
                || !NativeLibrary.TryGetExport(dxgi, "CreateDXGIFactory1", out var createFactory))
            {
                error = "d3d12.dll or dxgi.dll does not export the functions the Backend needs.";
                return false;
            }

            NativeLibrary.TryGetExport(d3d12, "D3D12GetDebugInterface", out var debug);
            library = new D3D12Library((void*)createFactory, (void*)createDevice, (void*)serialize, (void*)debug);
            if (path is null)
            {
                s_system = library;
            }

            error = string.Empty;
            return true;
        }
    }

    /// <summary>Creates a DXGI factory (the caller releases it).</summary>
    public void* NewFactory()
    {
        var iid = Iid.DxgiFactory4;
        void* factory = null;
        var hr = Exports.CreateDxgiFactory1(CreateFactory, &iid, &factory);
        return hr >= 0 ? factory : throw new InvalidOperationException($"CreateDXGIFactory1 failed: 0x{hr:X8}.");
    }
}
