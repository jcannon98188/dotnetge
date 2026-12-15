using System;
using System.Collections.Generic;

namespace DotNetGE.Rhi;

/// <summary>What kind of adapter a machine offers, in the order the start-up check prefers them (ADR 0022).</summary>
public enum AdapterKind
{
    /// <summary>A discrete GPU.</summary>
    Discrete = 0,

    /// <summary>An integrated GPU.</summary>
    Integrated = 1,

    /// <summary>A software adapter such as lavapipe or WARP: accepted last, with a dev-only warning.</summary>
    Software = 2,
}

/// <summary>One adapter a Backend can create a Device on: what it is and what it can do.</summary>
/// <param name="Name">The adapter's name, shown in warnings and matched by the dev-only adapter override.</param>
/// <param name="Kind">The kind of adapter.</param>
/// <param name="Features">The Features the adapter has.</param>
/// <param name="Limits">The adapter's own limits. They appear only in failure detail: the Device is created with exactly what the Requirements ask for.</param>
public sealed record AdapterInfo(string Name, AdapterKind Kind, FeatureSet Features, Limits Limits);

/// <summary>
/// What a Backend offers before any Device exists (ADR 0022): whether the graphics API is there at all and which adapters it lists. The start-up
/// check reads it to drop adapters that fail a Requirement, rank the rest and choose one. Part of the unstable Backend SPI (ADR 0030); the null
/// Backend implements it with a fake adapter profile so every Reason Code is testable without a GPU.
/// </summary>
[UnstableApi]
public interface IAdapterSource
{
    /// <summary>False when there is no graphics API to ask: no WebGPU, Vulkan loader or D3D12.</summary>
    bool GraphicsApiAvailable { get; }

    /// <summary>Lists the adapters, in the order the Backend found them.</summary>
    IReadOnlyList<AdapterInfo> EnumerateAdapters();
}
