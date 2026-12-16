namespace DotNetGE.Rhi.D3D12;

/// <summary>Options for the <see cref="D3D12Backend"/>.</summary>
public sealed record D3D12BackendOptions
{
    /// <summary>
    /// The adapter to run on, by the name <see cref="D3D12AdapterSource"/> lists (WARP is "Microsoft Basic Render Driver"). Null, the default, takes the best adapter
    /// that meets <see cref="Limits"/>: discrete first, then integrated, then software. The environment variable <c>DOTNETGE_D3D12_ADAPTER</c> names one too.
    /// </summary>
    public string? AdapterName { get; init; }

    /// <summary>The limits the Device is created with (ADR 0022). The Backend refuses an adapter that falls short of any of them. Defaults to the Baseline.</summary>
    public Limits Limits { get; init; } = Limits.Baseline;

    /// <summary>Turns on the Direct3D 12 debug layer when the Graphics Tools are installed. <c>DOTNETGE_D3D12_VALIDATION=1</c> does the same without a code change.</summary>
    public bool EnableValidation { get; init; }

    /// <summary>The <c>d3d12.dll</c> to use; null takes the system's. A test or a launcher that knows where the library is passes its path.</summary>
    public string? LibraryPath { get; init; }
}
