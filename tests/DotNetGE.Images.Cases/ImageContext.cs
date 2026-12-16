using System;
using System.Collections.Generic;
using System.Linq;
using DotNetGE.Rhi;
using DotNetGE.Rhi.D3D12;
using DotNetGE.Rhi.Vulkan;

namespace DotNetGE.Images.Cases;

/// <summary>The capability tags of the image Cases (ADR 0020): a host advertises one when it can run them.</summary>
public static class ImageCapabilities
{
    /// <summary>A Vulkan 1.3 adapter is present, so the Vulkan Backend can render and read back.</summary>
    public const string Vulkan = "images.vulkan";

    /// <summary>A Direct3D 12 adapter is present, so the D3D12 Backend can render and read back (Windows).</summary>
    public const string D3D12 = "images.d3d12";
}

/// <summary>The Backend an image Case renders with.</summary>
public enum ImageBackendKind
{
    /// <summary>The Vulkan reference Backend, which made the goldens.</summary>
    Vulkan,

    /// <summary>The Direct3D 12 Backend, whose pictures must match the Vulkan goldens within named tolerances.</summary>
    D3D12,
}

/// <summary>
/// A Device on a Backend for one Case, on the adapter the image tests use. The Merge Gate runs on software adapters (Mesa lavapipe for Vulkan, WARP for Direct3D 12, ADR 0027),
/// so by default the software adapter is preferred when the machine has one and the first adapter is used otherwise. <c>DOTNETGE_IMAGE_ADAPTER</c> overrides that: <c>software</c>
/// or <c>hardware</c> pick a kind (the Hardware Lane sets <c>hardware</c>), anything else is an exact adapter name.
/// </summary>
public sealed class ImageContext : IDisposable
{
    /// <summary>The environment variable that chooses the adapter.</summary>
    public const string AdapterVariable = "DOTNETGE_IMAGE_ADAPTER";

    private readonly IDisposable _backend;

    private ImageContext(IDisposable backend, Device device, AdapterInfo adapter, ImageBackendKind kind)
    {
        _backend = backend;
        Device = device;
        Adapter = adapter;
        Kind = kind;
    }

    /// <summary>The Device the Case renders with.</summary>
    internal Device Device { get; }

    /// <summary>The adapter the Device runs on.</summary>
    internal AdapterInfo Adapter { get; }

    /// <summary>The Backend the Device runs on.</summary>
    internal ImageBackendKind Kind { get; }

    /// <summary>The shader format the Backend consumes.</summary>
    internal ShaderFormat Format => Device.ShaderFormat;

    /// <summary>True when the machine lists at least one Vulkan 1.3 adapter the Backend can use.</summary>
    public static bool HasAdapter() => HasAdapter(ImageBackendKind.Vulkan);

    /// <summary>True when the machine lists at least one adapter the Backend of <paramref name="kind"/> can use.</summary>
    public static bool HasAdapter(ImageBackendKind kind) => Adapters(kind).Count > 0;

    /// <summary>One line naming the adapter the image Cases will use.</summary>
    public static string Describe(ImageBackendKind kind = ImageBackendKind.Vulkan)
    {
        var adapter = Choose(Adapters(kind), Environment.GetEnvironmentVariable(AdapterVariable));
        return $"{adapter.Name} ({adapter.Kind})";
    }

    /// <summary>Opens a Device on the chosen adapter of the Vulkan Backend.</summary>
    internal static ImageContext Open() => Open(ImageBackendKind.Vulkan);

    /// <summary>Opens a Device on the chosen adapter of the Backend of <paramref name="kind"/>.</summary>
    internal static ImageContext Open(ImageBackendKind kind)
    {
        var adapter = Choose(Adapters(kind), Environment.GetEnvironmentVariable(AdapterVariable));
        IBackend backend = kind == ImageBackendKind.D3D12
            ? new D3D12Backend(new D3D12BackendOptions { AdapterName = adapter.Name })
            : new VulkanBackend(new VulkanBackendOptions { AdapterName = adapter.Name });
        return new ImageContext((IDisposable)backend, DeviceFactory.Create(backend), adapter, kind);
    }

    private static IReadOnlyList<AdapterInfo> Adapters(ImageBackendKind kind) =>
        kind == ImageBackendKind.D3D12 ? new D3D12AdapterSource().EnumerateAdapters() : new VulkanAdapterSource().EnumerateAdapters();

    /// <summary>Picks the adapter: see the class remarks. Fails with the list of adapters when the request names none of them.</summary>
    internal static AdapterInfo Choose(IReadOnlyList<AdapterInfo> adapters, string? request)
    {
        if (adapters.Count == 0)
        {
            throw new InvalidOperationException("No adapter is available.");
        }

        var chosen = request switch
        {
            null or "" or "software" => adapters.FirstOrDefault(a => a.Kind == AdapterKind.Software) ?? adapters[0],
            "hardware" => adapters.FirstOrDefault(a => a.Kind != AdapterKind.Software),
            _ => adapters.FirstOrDefault(a => a.Name == request),
        };

        return chosen ?? throw new InvalidOperationException(
            $"{AdapterVariable}={request} matches no adapter. Adapters: {string.Join("; ", adapters.Select(a => $"{a.Name} ({a.Kind})"))}.");
    }

    /// <inheritdoc />
    public void Dispose() => _backend.Dispose();
}
