using System;
using System.Collections.Generic;
using System.Linq;
using DotNetGE.Rhi;
using DotNetGE.Rhi.D3D12;
using DotNetGE.Rhi.Vulkan;

namespace DotNetGE.FrameBench;

/// <summary>The Backend a GPU scene runs on.</summary>
public enum BenchBackend
{
    /// <summary>The Vulkan Backend.</summary>
    Vulkan,

    /// <summary>The Direct3D 12 Backend (Windows).</summary>
    D3D12,
}

/// <summary>
/// A Device on a Backend for one run of the GPU scenes. The adapter is chosen by <see cref="AdapterVariable"/> (<c>DOTNETGE_IMAGE_ADAPTER</c>, the variable the image Cases and the Hardware Lane use):
/// <c>software</c> or <c>hardware</c> pick a kind, anything else is an exact adapter name, and with nothing set the harness prefers hardware and falls back to the first adapter, so the Cases still run on a
/// hosted runner that only has a software one. A result always says which adapter it ran on.
/// </summary>
public sealed class GpuContext : IDisposable
{
    /// <summary>The environment variable that chooses the adapter, shared with the image Cases.</summary>
    public const string AdapterVariable = "DOTNETGE_IMAGE_ADAPTER";

    private readonly IDisposable _backend;

    private GpuContext(IDisposable backend, Device device, AdapterInfo adapter, BenchBackend kind)
    {
        _backend = backend;
        Device = device;
        Adapter = adapter;
        Kind = kind;
    }

    /// <summary>The Device the scenes draw with.</summary>
    public Device Device { get; }

    /// <summary>The adapter the Device runs on.</summary>
    public AdapterInfo Adapter { get; }

    /// <summary>The Backend the Device runs on.</summary>
    public BenchBackend Kind { get; }

    /// <summary>True when the adapter is a software rasteriser, so a frame time measured on it says nothing about a GPU.</summary>
    public bool IsSoftware => Adapter.Kind == AdapterKind.Software;

    /// <summary>The shader format the Backend consumes.</summary>
    public ShaderFormat Format => Device.ShaderFormat;

    /// <summary>The identity to put in a result.</summary>
    public GpuIdentity Identity => new(Kind.ToString(), Adapter.Name, Adapter.Kind.ToString(), HardwareIdentity.DriverVersion(Adapter.Name));

    /// <summary>True when the machine lists an adapter the Backend of <paramref name="kind"/> can use.</summary>
    public static bool HasAdapter(BenchBackend kind) => Adapters(kind).Count > 0;

    /// <summary>One line naming the adapter <see cref="Open"/> would use for <paramref name="kind"/>.</summary>
    public static string Describe(BenchBackend kind)
    {
        var adapter = Choose(Adapters(kind), Environment.GetEnvironmentVariable(AdapterVariable));
        return $"{adapter.Name} ({adapter.Kind})";
    }

    /// <summary>Opens a Device on the chosen adapter of the Backend of <paramref name="kind"/>.</summary>
    public static GpuContext Open(BenchBackend kind)
    {
        var adapter = Choose(Adapters(kind), Environment.GetEnvironmentVariable(AdapterVariable));
        IBackend backend = kind == BenchBackend.D3D12
            ? new D3D12Backend(new D3D12BackendOptions { AdapterName = adapter.Name })
            : new VulkanBackend(new VulkanBackendOptions { AdapterName = adapter.Name });
        return new GpuContext((IDisposable)backend, DeviceFactory.Create(backend), adapter, kind);
    }

    private static IReadOnlyList<AdapterInfo> Adapters(BenchBackend kind) =>
        kind == BenchBackend.D3D12 ? new D3D12AdapterSource().EnumerateAdapters() : new VulkanAdapterSource().EnumerateAdapters();

    /// <summary>Picks the adapter: see the class remarks. Fails with the list of adapters when the request names none of them.</summary>
    internal static AdapterInfo Choose(IReadOnlyList<AdapterInfo> adapters, string? request)
    {
        if (adapters.Count == 0)
        {
            throw new InvalidOperationException("No adapter is available.");
        }

        var chosen = request switch
        {
            null or "" => adapters.FirstOrDefault(a => a.Kind != AdapterKind.Software) ?? adapters[0],
            "software" => adapters.FirstOrDefault(a => a.Kind == AdapterKind.Software) ?? adapters[0],
            "hardware" => adapters.FirstOrDefault(a => a.Kind != AdapterKind.Software),
            _ => adapters.FirstOrDefault(a => a.Name == request),
        };

        return chosen ?? throw new InvalidOperationException(
            $"{AdapterVariable}={request} matches no adapter. Adapters: {string.Join("; ", adapters.Select(a => $"{a.Name} ({a.Kind})"))}.");
    }

    /// <inheritdoc />
    public void Dispose() => _backend.Dispose();
}
