using System;
using DotNetGE.Conformance.Platform;
using DotNetGE.Hosting;

namespace DotNetGE.Platform.Browser.Conformance.Host;

/// <summary>
/// What stands behind the browser layer's command sink: the Worker Host's job of applying Platform Commands (title, Storage) and answering Storage
/// commands. The managed <see cref="LoopbackBackend"/> does it in C# so the layer's own logic runs on every runtime; the Mono WASM host swaps in the
/// real JavaScript Worker Host (Chromium) behind the same interface.
/// </summary>
internal interface IHostBackend : IDisposable
{
    /// <summary>Connects <paramref name="layer"/>'s command sink and failure sink to the backend.</summary>
    void Attach(BrowserPlatformLayer layer);

    /// <summary>The bytes of the stored blob out of band, or null when there is none.</summary>
    byte[]? Peek(StorageArea area, string name);

    /// <summary>Makes the next Storage write fail, leaving the old content whole.</summary>
    void FailNextWrite();
}

/// <summary>
/// Wires the browser layer to the Platform Layer Conformance Suite. The browser layer has no loop of its own: the Worker Host posts messages and
/// calls Frame from <c>requestAnimationFrame</c>, so the harness plays both the Shim (lifecycle and Surface messages, in their wire format) and the
/// animation-frame timer (a Pump is a run of fixed-length frames of a manual clock), and the backend plays the rest of the Worker Host.
/// </summary>
internal sealed class BrowserHarness : IPlatformLayerHarness
{
    private static readonly TimeSpan Step = TimeSpan.FromMilliseconds(16);

    private readonly BrowserPlatformLayer _layer = new();
    private readonly IHostBackend _backend;
    private TimeSpan _clock;

    public BrowserHarness(IHostBackend backend)
    {
        _backend = backend;
        _backend.Attach(_layer);
    }

    public IPlatformLayer Layer => _layer;

    public bool CanFailStorageWrites => true;

    public int Pump(int frames)
    {
        var delivered = 0;
        for (var i = 0; i < frames; i++)
        {
            _clock += Step;
            if (!_layer.Frame(_clock))
            {
                break;
            }

            delivered++;
        }

        return delivered;
    }

    public void Suspend() => Send(ShimMessageCodec.EncodeSuspend());

    public void Resume() => Send(ShimMessageCodec.EncodeResume());

    public void SetSurface(int width, int height) => Send(ShimMessageCodec.EncodeSurface(width, height, 1f));

    public byte[]? ReadStored(StorageArea area, string name) => _backend.Peek(area, name);

    public void FailNextStorageWrite() => _backend.FailNextWrite();

    public void Dispose() => _backend.Dispose();

    private void Send(byte[] message)
    {
        if (!_layer.Post(message))
        {
            throw new InvalidOperationException("The layer refused a message the Shim's own codec produced.");
        }
    }
}
