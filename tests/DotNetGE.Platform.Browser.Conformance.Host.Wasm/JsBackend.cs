using System;
using System.Runtime.InteropServices.JavaScript;
using System.Runtime.Versioning;
using DotNetGE.Hosting;
using DotNetGE.Platform.Browser;

namespace DotNetGE.Platform.Browser.Conformance.Host;

/// <summary>
/// The real JavaScript Worker Host behind the browser layer: <see cref="BrowserHost"/> connects the layer's sinks to the <c>dotnetge-host</c> module
/// (which decodes every command message, applies it and answers Storage commands from the page's memory storage), and the <c>dotnetge-test</c> module
/// gives the harness the out-of-band view of that storage the suite needs.
/// </summary>
[SupportedOSPlatform("browser")]
internal sealed partial class JsBackend : IHostBackend
{
    public void Attach(BrowserPlatformLayer layer)
    {
        Reset();
        BrowserHost.Attach(layer);
    }

    public byte[]? Peek(StorageArea area, string name) => StoredLength((int)area, name) < 0 ? null : StoredBytes((int)area, name);

    public void FailNextWrite() => FailNextStorageWrite();

    public void Dispose()
    {
    }

    [JSImport("reset", "dotnetge-test")]
    private static partial void Reset();

    [JSImport("storedLength", "dotnetge-test")]
    private static partial int StoredLength(int area, string name);

    [JSImport("storedBytes", "dotnetge-test")]
    private static partial byte[] StoredBytes(int area, string name);

    [JSImport("failNextWrite", "dotnetge-test")]
    private static partial void FailNextStorageWrite();
}
