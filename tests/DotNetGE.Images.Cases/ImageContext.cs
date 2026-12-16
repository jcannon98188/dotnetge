using System;
using System.Collections.Generic;
using System.Linq;
using DotNetGE.Rhi;
using DotNetGE.Rhi.Vulkan;

namespace DotNetGE.Images.Cases;

/// <summary>The capability tags of the image Cases (ADR 0020): a host advertises one when it can run them.</summary>
public static class ImageCapabilities
{
    /// <summary>A Vulkan 1.3 adapter is present, so the Vulkan Backend can render and read back.</summary>
    public const string Vulkan = "images.vulkan";
}

/// <summary>
/// A Device on the Vulkan Backend for one Case, on the adapter the image tests use. The Merge Gate runs on software adapters (Mesa lavapipe, ADR 0027), so by default the
/// software adapter is preferred when the machine has one and the first adapter is used otherwise. <c>DOTNETGE_IMAGE_ADAPTER</c> overrides that: <c>software</c> or <c>hardware</c>
/// pick a kind (the Hardware Lane sets <c>hardware</c>), anything else is an exact adapter name.
/// </summary>
public sealed class ImageContext : IDisposable
{
    /// <summary>The environment variable that chooses the adapter.</summary>
    public const string AdapterVariable = "DOTNETGE_IMAGE_ADAPTER";

    private readonly VulkanBackend _backend;

    private ImageContext(VulkanBackend backend, Device device, AdapterInfo adapter)
    {
        _backend = backend;
        Device = device;
        Adapter = adapter;
    }

    /// <summary>The Device the Case renders with.</summary>
    internal Device Device { get; }

    /// <summary>The adapter the Device runs on.</summary>
    internal AdapterInfo Adapter { get; }

    /// <summary>True when the machine lists at least one Vulkan 1.3 adapter the Backend can use.</summary>
    public static bool HasAdapter() => new VulkanAdapterSource().EnumerateAdapters().Count > 0;

    /// <summary>One line naming the adapter the image Cases will use.</summary>
    public static string Describe()
    {
        var adapter = Choose(new VulkanAdapterSource().EnumerateAdapters(), Environment.GetEnvironmentVariable(AdapterVariable));
        return $"{adapter.Name} ({adapter.Kind})";
    }

    /// <summary>Opens a Device on the chosen adapter.</summary>
    internal static ImageContext Open()
    {
        var adapters = new VulkanAdapterSource().EnumerateAdapters();
        var adapter = Choose(adapters, Environment.GetEnvironmentVariable(AdapterVariable));
        var backend = new VulkanBackend(new VulkanBackendOptions { AdapterName = adapter.Name });
        return new ImageContext(backend, DeviceFactory.Create(backend), adapter);
    }

    /// <summary>Picks the adapter: see the class remarks. Fails with the list of adapters when the request names none of them.</summary>
    internal static AdapterInfo Choose(IReadOnlyList<AdapterInfo> adapters, string? request)
    {
        if (adapters.Count == 0)
        {
            throw new InvalidOperationException("No Vulkan 1.3 adapter is available.");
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
