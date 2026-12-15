using System;
using System.Collections.Generic;
using System.IO;
using DotNetGE.Hosting;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Conformance.Platform;

/// <summary>
/// The capability tags of the Platform Layer Conformance Suite (ADR 0020). A Case runs only on a host that advertises every tag the Case lists;
/// <see cref="PlatformConformance.CapabilitiesFor"/> works out what a layer under test advertises.
/// </summary>
public static class PlatformCapabilities
{
    /// <summary>The Cases every Platform Layer must pass: Frame Requests, the final Suspending Frame, withheld Frames, Resumed, the zero-size Surface.</summary>
    public const string Core = "platform.core";

    /// <summary>The Storage Area Cases: write completion events, atomic replace, reads. Every layer provides Storage Areas (memory when headless).</summary>
    public const string Storage = "platform.storage";

    /// <summary>The Storage Cases that need the layer to fail a write on request (<see cref="IPlatformLayerHarness.CanFailStorageWrites"/>).</summary>
    public const string StorageFaults = "platform.storage.faults";
}

/// <summary>
/// How the suite drives and observes the Platform Layer under test. A layer owns the loop (ADR 0016), so the suite cannot just call it: the layer's
/// author wires it up here, playing the part of the operating system around it (the window system, the lifecycle callbacks, the disk). A
/// callback-driven layer, whose <see cref="IPlatformLayer.Run"/> returns early, is driven by a harness that fires those callbacks.
/// </summary>
[UnstableApi]
public interface IPlatformLayerHarness : IDisposable
{
    /// <summary>The layer under test. A Case hands it a Game with <see cref="IPlatformLayer.Run"/>.</summary>
    IPlatformLayer Layer { get; }

    /// <summary>True when <see cref="FailNextStorageWrite"/> works; the Cases that need it are tagged <see cref="PlatformCapabilities.StorageFaults"/> and skipped otherwise.</summary>
    bool CanFailStorageWrites { get; }

    /// <summary>
    /// Lets the layer run until it has delivered <paramref name="frames"/> Frames to the Game or will deliver no more (it is suspended), however the
    /// layer's loop is driven: a headless layer is stepped, a callback-driven one is called back.
    /// </summary>
    /// <returns>How many Frames reached the Game.</returns>
    int Pump(int frames);

    /// <summary>
    /// The operating system tells the application it is about to be suspended (or ended). The layer delivers the one final Frame with
    /// <see cref="LifecycleState.Suspending"/>, waits for the Storage writes that Frame issued to complete, and only then withholds Frames. This
    /// returns when the layer has acknowledged the suspension to the operating system.
    /// </summary>
    void Suspend();

    /// <summary>The operating system brings the application back to the foreground. Frames flow again, the first with a <see cref="InputEventKind.Resumed"/> event.</summary>
    void Resume();

    /// <summary>The operating system's surface changes size: zero by zero when the window is minimised or the platform surface is gone. Frames carry on and the Surface generation changes.</summary>
    void SetSurface(int width, int height);

    /// <summary>The bytes of the blob as the layer's storage holds it now, out of band (what a restart of the process would find), or null when there is none.</summary>
    byte[]? ReadStored(StorageArea area, string name);

    /// <summary>The next Storage write fails with <see cref="StorageStatus.Failed"/>; only called when <see cref="CanFailStorageWrites"/> is true.</summary>
    void FailNextStorageWrite();
}

/// <summary>
/// The entry point an out-of-tree Platform Layer uses to run the suite: give <see cref="Run"/> a factory for the harness around your layer and the
/// host's command-line arguments, and it advertises the right capability tags and runs every Case through the standard runner (NDJSON out).
/// </summary>
public static class PlatformConformance
{
    private static Func<IPlatformLayerHarness>? s_factory;

    /// <summary>The capability tags a layer behind this harness advertises.</summary>
    public static IReadOnlyList<string> CapabilitiesFor(IPlatformLayerHarness harness)
    {
        ArgumentNullException.ThrowIfNull(harness);
        var tags = new List<string> { PlatformCapabilities.Core, PlatformCapabilities.Storage };
        if (harness.CanFailStorageWrites)
        {
            tags.Add(PlatformCapabilities.StorageFaults);
        }

        return tags;
    }

    /// <summary>Chooses the harness the Cases run against. Each Case asks the factory for a fresh one, so a Case never sees another's state.</summary>
    public static void Use(Func<IPlatformLayerHarness> factory)
    {
        ArgumentNullException.ThrowIfNull(factory);
        s_factory = factory;
    }

    /// <summary>
    /// Runs the suite against the layer <paramref name="factory"/> wraps, as <see cref="CaseHost.Run"/> does (same flags, same NDJSON, same exit
    /// codes), adding the capability tags the layer earns. Returns the process exit code.
    /// </summary>
    public static int Run(string[] args, Func<IPlatformLayerHarness> factory, TextWriter output)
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
    internal static IPlatformLayerHarness NewHarness() =>
        s_factory?.Invoke() ?? throw new InvalidOperationException("No layer chosen: call PlatformConformance.Use or PlatformConformance.Run first.");
}
