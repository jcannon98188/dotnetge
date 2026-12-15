using System;
using DotNetGE.Conformance.Platform;
using DotNetGE.Hosting;

namespace DotNetGE.Platform.Headless.Conformance.Host;

/// <summary>
/// Wires the managed headless layer to the Conformance Suite. The headless layer is stepped by whoever owns it, so the harness is the loop: a
/// pump is a run of fixed-length steps, and the operating system's lifecycle and surface callbacks are the layer's own methods.
/// </summary>
internal sealed class HeadlessHarness : IPlatformLayerHarness
{
    private static readonly TimeSpan Step = TimeSpan.FromMilliseconds(16);

    private readonly HeadlessPlatformLayer _layer = new();

    public IPlatformLayer Layer => _layer;

    public bool CanFailStorageWrites => true;

    public int Pump(int frames)
    {
        var delivered = 0;
        for (var i = 0; i < frames && _layer.Step(Step); i++)
        {
            delivered++;
        }

        return delivered;
    }

    public void Suspend() => _layer.Suspend();

    public void Resume() => _layer.Resume();

    public void SetSurface(int width, int height) => _layer.Resize(width, height);

    public byte[]? ReadStored(StorageArea area, string name) => _layer.ReadStored(area, name);

    public void FailNextStorageWrite() => _layer.FailNextStorageWrite();

    public void Dispose()
    {
    }
}
