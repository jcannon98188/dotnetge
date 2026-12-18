namespace DotNetGE.FrameBench.Cases;

/// <summary>The capability tags of the GPU Cases, which the host advertises for each Backend whose adapter the machine lists.</summary>
public static class FrameBenchCapabilities
{
    /// <summary>A Vulkan 1.3 adapter is available.</summary>
    public const string Vulkan = "framebench.vulkan";

    /// <summary>A Direct3D 12 adapter is available.</summary>
    public const string D3D12 = "framebench.d3d12";
}
