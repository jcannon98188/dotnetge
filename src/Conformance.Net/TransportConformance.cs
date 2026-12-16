using System;
using System.Collections.Generic;
using System.IO;
using DotNetGE.Net;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Conformance.Net;

/// <summary>
/// The capability tags of the Transport Conformance Suite (ADR 0020). A Case runs only on a host that advertises every tag the Case lists;
/// <see cref="TransportConformance.CapabilitiesFor"/> works out what a Transport under test advertises.
/// </summary>
public static class TransportCapabilityTags
{
    /// <summary>The Cases every Transport must pass: connecting, refusing, the three Channels, disconnecting.</summary>
    public const string Core = "transport.core";

    /// <summary>The Cases that need <see cref="TransportCapabilities.HasUnreliableChannel"/>: the packet size limit of an unreliable send.</summary>
    public const string Unreliable = "transport.unreliable";
}

/// <summary>
/// How the suite drives the Transport under test. A Transport only makes progress when it is polled, and an in-process one has a virtual clock, so the
/// author of a Transport wires it up here: the harness makes Transports that can reach each other and says what letting time pass means for them.
/// </summary>
public interface ITransportHarness : IDisposable
{
    /// <summary>Makes a new Transport that can reach every other Transport this harness made.</summary>
    ITransport CreateTransport();

    /// <summary>A fresh address a Transport can <see cref="ITransport.Listen"/> at, different on every call.</summary>
    string NewAddress();

    /// <summary>An address nobody listens at.</summary>
    string UnusedAddress { get; }

    /// <summary>
    /// Lets <paramref name="duration"/> of time pass for the Transports: an in-process network advances its clock, a socket Transport waits. Packets that were
    /// sent, and that the network does not lose, have arrived afterwards, even over a lossy or reordering network (a reliable Channel's retries included).
    /// </summary>
    void Pump(TimeSpan duration);
}

/// <summary>
/// The entry point an out-of-tree Transport uses to run the suite: give <see cref="Run"/> a factory for the harness around your Transport and the host's
/// command-line arguments, and it advertises the right capability tags and runs every Case through the standard runner (NDJSON out).
/// </summary>
public static class TransportConformance
{
    private static Func<ITransportHarness>? s_factory;

    /// <summary>The capability tags a Transport made by this harness advertises.</summary>
    public static IReadOnlyList<string> CapabilitiesFor(ITransportHarness harness)
    {
        ArgumentNullException.ThrowIfNull(harness);
        var tags = new List<string> { TransportCapabilityTags.Core };
        using var probe = harness.CreateTransport();
        if (probe.Capabilities.HasUnreliableChannel)
        {
            tags.Add(TransportCapabilityTags.Unreliable);
        }

        return tags;
    }

    /// <summary>Chooses the harness the Cases run against. Each Case asks the factory for a fresh one, so a Case never sees another's state.</summary>
    public static void Use(Func<ITransportHarness> factory)
    {
        ArgumentNullException.ThrowIfNull(factory);
        s_factory = factory;
    }

    /// <summary>
    /// Runs the suite against the Transport <paramref name="factory"/> wraps, as <see cref="CaseHost.Run"/> does (same flags, same NDJSON, same exit
    /// codes), adding the capability tags the Transport earns. Returns the process exit code.
    /// </summary>
    public static int Run(string[] args, Func<ITransportHarness> factory, TextWriter output)
    {
        ArgumentNullException.ThrowIfNull(args);
        Use(factory);
        var all = new List<string>(args);
        using (var probe = factory())
        {
            foreach (var tag in CapabilitiesFor(probe))
            {
                all.Add("--capability");
                all.Add(tag);
            }
        }

        return CaseHost.Run(all.ToArray(), GeneratedCases.All, output);
    }

    /// <summary>A fresh harness from the factory given to <see cref="Use"/>, for a Case to drive.</summary>
    internal static ITransportHarness NewHarness() =>
        s_factory?.Invoke() ?? throw new InvalidOperationException("No Transport chosen: call TransportConformance.Use or TransportConformance.Run first.");
}
