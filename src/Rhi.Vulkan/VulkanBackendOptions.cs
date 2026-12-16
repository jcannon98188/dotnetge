namespace DotNetGE.Rhi.Vulkan;

/// <summary>Options for the <see cref="VulkanBackend"/>.</summary>
public sealed record VulkanBackendOptions
{
    /// <summary>
    /// The adapter to run on, by the name <see cref="VulkanAdapterSource"/> lists. Null, the default, takes the best adapter that meets <see cref="Limits"/>:
    /// discrete first, then integrated, then software.
    /// </summary>
    public string? AdapterName { get; init; }

    /// <summary>
    /// The limits the Device is created with (ADR 0022: exactly what the Requirements ask for, never more than the Baseline floor). The Backend refuses an adapter
    /// that falls short of any of them. Defaults to the Baseline.
    /// </summary>
    public Limits Limits { get; init; } = Limits.Baseline;

    /// <summary>
    /// Turns on the Khronos validation layer when it is installed. The environment variable <c>DOTNETGE_VULKAN_VALIDATION=1</c> does the same without a code
    /// change. The layer's messages go where the layer sends them by default, so leave it off where stdout carries a protocol.
    /// </summary>
    public bool EnableValidation { get; init; }

    /// <summary>The Vulkan loader library to use; null takes the system's. A test or a launcher that knows where the library is passes its path.</summary>
    public string? LibraryPath { get; init; }
}
