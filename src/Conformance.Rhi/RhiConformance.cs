using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DotNetGE.Rhi;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Conformance.Rhi;

/// <summary>
/// The capability tags of the RHI Conformance Suite (ADR 0020). A Case runs only on a host that advertises every tag the Case lists;
/// <see cref="RhiConformance.CapabilitiesFor"/> works out what a Backend advertises.
/// </summary>
public static class RhiCapabilities
{
    /// <summary>The API-semantics subset: handle lifetimes, deferred destruction, single-use encoders, bind-layout validation and the validation layer's named diagnostics. Every Backend, the null Backend included, advertises it.</summary>
    public const string ApiSemantics = "rhi.api-semantics";

    /// <summary>The result Cases (clears, copies, compute with readback, every Baseline format and Limit). Only a Backend that executes GPU work advertises it.</summary>
    public const string Results = "rhi.results";

    /// <summary>The prefix of a per-Feature tag: <c>rhi.feature.</c> plus the Feature's name. A Feature's Cases run only where the Backend advertises it.</summary>
    public const string FeaturePrefix = "rhi.feature.";
}

/// <summary>
/// The entry point an out-of-tree Backend uses to run the suite: give <see cref="Run"/> a factory for the Backend and the host's
/// command-line arguments, and it advertises the right capability tags and runs every Case through the standard runner (NDJSON out).
/// </summary>
public static class RhiConformance
{
    private static Func<IBackend>? s_factory;
    private static IBackend? s_last;

    /// <summary>The capability tags a Backend with these capabilities advertises.</summary>
    public static IReadOnlyList<string> CapabilitiesFor(BackendCapabilities capabilities)
    {
        ArgumentNullException.ThrowIfNull(capabilities);
        var tags = new List<string> { RhiCapabilities.ApiSemantics };
        if (capabilities.ExecutesGpuWork)
        {
            tags.Add(RhiCapabilities.Results);
        }

        foreach (var feature in capabilities.Features)
        {
            tags.Add(RhiCapabilities.FeaturePrefix + feature);
        }

        return tags;
    }

    /// <summary>Chooses the Backend the Cases run against. Each Case asks the factory for a fresh Backend.</summary>
    public static void Use(Func<IBackend> factory)
    {
        ArgumentNullException.ThrowIfNull(factory);
        s_factory = factory;
    }

    /// <summary>
    /// Runs the suite against the Backend <paramref name="factory"/> makes, as <see cref="CaseHost.Run"/> does (same flags, same NDJSON,
    /// same exit codes), adding the capability tags the Backend earns. Returns the process exit code.
    /// </summary>
    public static int Run(string[] args, Func<IBackend> factory, TextWriter output)
    {
        ArgumentNullException.ThrowIfNull(args);
        Use(factory);
        var all = new List<string>(args);
        foreach (var tag in CapabilitiesFor(factory().Capabilities))
        {
            all.Add("--capability");
            all.Add(tag);
        }

        return CaseHost.Run(all.ToArray(), GeneratedCases.All, output);
    }

    /// <summary>A Device on a fresh Backend from the factory given to <see cref="Use"/>, for the Cases to drive.</summary>
    internal static Device NewDevice(DeviceOptions? options = null)
    {
        s_last = s_factory?.Invoke() ?? throw new InvalidOperationException("No Backend chosen: call RhiConformance.Use or RhiConformance.Run first.");
        return DeviceFactory.Create(s_last, options);
    }

    /// <summary>The readback side of the Backend behind the Device <see cref="NewDevice"/> made last. The result Cases need it; a Backend that executes GPU work implements it.</summary>
    internal static IReadbackBackend Readback =>
        s_last as IReadbackBackend ?? throw new InvalidOperationException("The Backend executes GPU work but does not implement IReadbackBackend, which the result Cases need to see what it drew.");

    /// <summary>Takes the Device's diagnostics and asserts they are exactly <paramref name="expected"/>, in order.</summary>
    internal static void Reported(Device device, params ValidationError[] expected)
    {
        var actual = device.TakeDiagnostics();
        var names = string.Join(", ", actual.Select(d => d.Name));
        Assert.Equal(string.Join(", ", expected.Select(e => e.ToString())), names, "validation diagnostics: " + string.Join(" | ", actual.Select(d => d.ToString())));
    }

    /// <summary>Asserts the Device has no diagnostics.</summary>
    internal static void Clean(Device device) => Reported(device);
}
