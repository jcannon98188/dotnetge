using System;
using System.Runtime.InteropServices.JavaScript;
using System.Runtime.Versioning;
using DotNetGE.Hosting;

namespace DotNetGE.Platform.Browser;

/// <summary>
/// The seam between the Mono WASM runtime and the JavaScript Worker Host (ADR 0021), the only place in the engine that uses <c>[JSImport]</c> and
/// <c>[JSExport]</c>. A launcher calls <see cref="Start"/> from its <c>Main</c>, which returns at once (the runtime stays alive); from then on the Worker
/// Host drives the Game by calling the exports (<see cref="Post"/>, <see cref="Frame"/>, the Storage completions) and receives Platform Commands through
/// the imports of the <c>dotnetge-host</c> module it registered before the runtime started. Both sides carry messages as bare byte arrays whose layouts
/// <see cref="BrowserProtocol"/> defines, so a call crosses the boundary once per message, never per event.
/// </summary>
[UnstableApi]
[SupportedOSPlatform("browser")]
public static partial class BrowserHost
{
    private static BrowserPlatformLayer? s_layer;

    /// <summary>The layer the exports drive, or null before <see cref="Attach"/> or <see cref="Start"/>.</summary>
    public static BrowserPlatformLayer? Layer => s_layer;

    /// <summary>
    /// Creates the layer, hands it <paramref name="game"/>, connects it to the Worker Host and tells the Worker Host it is ready (with the versions this build
    /// speaks, which the Worker Host checks against its own). Returns the layer.
    /// </summary>
    public static BrowserPlatformLayer Start(Game game)
    {
        ArgumentNullException.ThrowIfNull(game);
        var layer = new BrowserPlatformLayer();
        Attach(layer);
        layer.Run(game);
        Ready(PlatformInterface.Version, BrowserProtocol.Version);
        return layer;
    }

    /// <summary>Connects <paramref name="layer"/> to the Worker Host: its commands go to <c>sendCommands</c> and its Start-up Failures to <c>fail</c>, and the exports drive it.</summary>
    public static void Attach(BrowserPlatformLayer layer)
    {
        ArgumentNullException.ThrowIfNull(layer);
        layer.CommandSink = SendCommands;
        layer.FailureSink = failure => Fail(failure.Code.ToName(), failure.Describe());
        s_layer = layer;
    }

    /// <summary>The version of the browser message protocol this build speaks.</summary>
    [JSExport]
    public static int ProtocolVersion() => BrowserProtocol.Version;

    /// <summary>The version of the Platform Layer interface this build speaks.</summary>
    [JSExport]
    public static int InterfaceVersion() => PlatformInterface.Version;

    /// <summary>Delivers one Shim message (<see cref="BrowserPlatformLayer.Post"/>); false when it is not valid.</summary>
    [JSExport]
    public static bool Post(byte[] message) => s_layer is not null && s_layer.Post(message);

    /// <summary>Runs one Frame at <paramref name="timestampMs"/> (the <c>requestAnimationFrame</c> time in milliseconds); false when the layer is suspended or has no Game.</summary>
    [JSExport]
    public static bool Frame(double timestampMs) => s_layer is not null && s_layer.Game is not null && s_layer.Frame(TimeSpan.FromTicks((long)(timestampMs * TimeSpan.TicksPerMillisecond)));

    /// <summary>Reports a finished Storage write (<paramref name="status"/> is a <see cref="StorageStatus"/>).</summary>
    [JSExport]
    public static bool CompleteWrite(int id, int status) => s_layer is not null && s_layer.CompleteStorageWrite(id, (StorageStatus)status);

    /// <summary>Reports a finished Storage read (<paramref name="status"/> is a <see cref="StorageStatus"/>; <paramref name="data"/> is the blob when it is Ok).</summary>
    [JSExport]
    public static bool CompleteRead(int id, int status, byte[] data) => s_layer is not null && s_layer.CompleteStorageRead(id, (StorageStatus)status, data);

    /// <summary>True once the Game has asked to quit.</summary>
    [JSExport]
    public static bool QuitRequested() => s_layer?.QuitRequested ?? false;

    [JSImport("sendCommands", "dotnetge-host")]
    private static partial void SendCommands(byte[] message);

    [JSImport("fail", "dotnetge-host")]
    private static partial void Fail(string reasonCode, string detail);

    [JSImport("ready", "dotnetge-host")]
    private static partial void Ready(int interfaceVersion, int protocolVersion);
}
