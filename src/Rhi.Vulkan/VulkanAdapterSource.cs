using System;
using System.Collections.Generic;

namespace DotNetGE.Rhi.Vulkan;

/// <summary>
/// Lists the Vulkan adapters before any Device exists (ADR 0022): whether a Vulkan loader is there at all and which physical devices can run the Backend. The
/// start-up check reads it to drop adapters that fail a Requirement, rank the rest and choose one. A physical device that is not Vulkan 1.3 with dynamic
/// rendering and synchronization2, or that has no graphics-and-compute queue, is not listed: the Backend cannot use it.
/// </summary>
public sealed class VulkanAdapterSource : IAdapterSource
{
    private readonly string? _libraryPath;

    /// <summary>Creates an adapter source. <paramref name="libraryPath"/> names the Vulkan loader library to use; the default is the system's.</summary>
    public VulkanAdapterSource(string? libraryPath = null)
    {
        _libraryPath = libraryPath;
    }

    /// <inheritdoc />
    public bool GraphicsApiAvailable => VulkanLoader.TryLoad(_libraryPath, out _);

    /// <inheritdoc />
    public IReadOnlyList<AdapterInfo> EnumerateAdapters()
    {
        if (!VulkanLoader.TryLoad(_libraryPath, out _))
        {
            return [];
        }

        VulkanInstance instance;
        try
        {
            instance = VulkanInstance.Create(_libraryPath, validation: false);
        }
        catch (InvalidOperationException)
        {
            return [];
        }

        using (instance)
        {
            var infos = new List<AdapterInfo>();
            foreach (var adapter in VulkanAdapter.Enumerate(instance))
            {
                // The one optional Feature the Backend offers is texture-compression-bc (ADR 0037), which an adapter has or has not.
                infos.Add(new AdapterInfo(adapter.Name, adapter.Kind, new FeatureSet(adapter.TextureCompressionBc ? new[] { Feature.TextureCompressionBc } : []), adapter.Limits));
            }

            return infos;
        }
    }
}
