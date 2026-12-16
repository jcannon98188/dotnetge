using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.JavaScript;
using System.Runtime.Versioning;

namespace DotNetGE.Audio.Browser;

/// <summary>
/// The browser's <see cref="IWebAudioHost"/>: four <c>[JSImport]</c> calls into the <c>dotnetge-audio</c> module (<c>js/audio-host.mjs</c>), which hands each message to
/// the engine on the page's main thread (through a message port when the Game runs in a Worker) and keeps the completions the engine answers with until
/// <see cref="Drain"/> takes them. Nothing here blocks: the engine runs on its own thread, the browser's.
/// </summary>
[UnstableApi]
[SupportedOSPlatform("browser")]
public sealed partial class BrowserAudioHost : IWebAudioHost
{
    private bool _disposed;

    /// <inheritdoc />
    public void Open(int channels) => OpenEngine(channels);

    /// <inheritdoc />
    public void Send(ReadOnlySpan<byte> message) => SendMessage(AsMutable(message));

    /// <inheritdoc />
    public int Drain(Span<byte> destination) => DrainCompletions(destination);

    /// <inheritdoc />
    public void Dispose()
    {
        if (!_disposed)
        {
            _disposed = true;
            CloseEngine();
        }
    }

    // The JS interop marshals only mutable spans as memory views; the JS side treats this one as read-only.
    private static Span<byte> AsMutable(ReadOnlySpan<byte> bytes) => MemoryMarshal.CreateSpan(ref Unsafe.AsRef(in MemoryMarshal.GetReference(bytes)), bytes.Length);

    [JSImport("open", "dotnetge-audio")]
    private static partial void OpenEngine(int channels);

    [JSImport("send", "dotnetge-audio")]
    private static partial void SendMessage([JSMarshalAs<JSType.MemoryView>] Span<byte> message);

    [JSImport("drain", "dotnetge-audio")]
    private static partial int DrainCompletions([JSMarshalAs<JSType.MemoryView>] Span<byte> destination);

    [JSImport("close", "dotnetge-audio")]
    private static partial void CloseEngine();
}
