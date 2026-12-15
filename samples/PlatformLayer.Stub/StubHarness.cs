using System;
using DotNetGE.Conformance.Platform;
using DotNetGE.Hosting;

namespace PlatformLayerStub;

/// <summary>
/// How the suite drives the stub layer: this class plays the operating system, firing the callbacks a real host would. Every layer author writes
/// one of these, and it is the only glue between the suite and the layer.
/// </summary>
public sealed class StubHarness : IPlatformLayerHarness
{
    private static readonly TimeSpan Refresh = TimeSpan.FromMilliseconds(16);

    private readonly StubDisk _disk = new();
    private readonly StubPlatformLayer _layer;
    private TimeSpan _now;

    /// <summary>Creates a harness around a fresh stub layer, optionally with deliberate bugs.</summary>
    public StubHarness(StubDefects defects = StubDefects.None) => _layer = new StubPlatformLayer(_disk, defects);

    /// <inheritdoc />
    public IPlatformLayer Layer => _layer;

    /// <inheritdoc />
    public bool CanFailStorageWrites => true;

    /// <inheritdoc />
    public int Pump(int frames)
    {
        var delivered = 0;
        for (var i = 0; i < frames; i++)
        {
            _now += Refresh;
            if (!_layer.OnVsync(_now))
            {
                break;
            }

            delivered++;
        }

        return delivered;
    }

    /// <inheritdoc />
    public void Suspend() => _layer.OnSuspend(_now);

    /// <inheritdoc />
    public void Resume() => _layer.OnResume();

    /// <inheritdoc />
    public void SetSurface(int width, int height) => _layer.OnSurfaceChanged(width, height);

    /// <inheritdoc />
    public byte[]? ReadStored(StorageArea area, string name) => _disk.Read(area, name);

    /// <inheritdoc />
    public void FailNextStorageWrite() => _disk.FailNextWrite();

    /// <inheritdoc />
    public void Dispose()
    {
    }
}
