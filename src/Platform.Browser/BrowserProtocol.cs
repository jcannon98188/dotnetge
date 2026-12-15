namespace DotNetGE.Platform.Browser;

/// <summary>
/// The constants of the browser message protocol between the Shim (the main-thread half) and the Worker Host (the half that runs the Game), ADR 0021.
/// Every hot-path message is a bare <c>ArrayBuffer</c> whose first little-endian u32 is its channel id; rare control messages (<c>init</c>,
/// <c>ready</c>, <c>failed</c>, <c>log</c>) are plain structured-clone objects and carry no channel. Unstable like the Platform Layer SPI: the
/// first message each way carries <see cref="Version"/>, and a mismatch is fatal.
/// </summary>
[UnstableApi]
public static class BrowserProtocol
{
    /// <summary>The protocol version this build speaks, checked in the handshake alongside <see cref="DotNetGE.Hosting.PlatformInterface.Version"/>. Bumped on every incompatible change of any message layout.</summary>
    public const int Version = 1;

    /// <summary>Shim to Worker Host: an Input Batch message (<see cref="InputMessageCodec"/>), posted at event time.</summary>
    public const uint InputChannel = 1;

    /// <summary>Shim to Worker Host: a Surface or lifecycle change (<see cref="ShimMessageCodec"/>).</summary>
    public const uint LifecycleChannel = 2;

    /// <summary>Worker Host to Shim: the Platform Commands of one Frame that the Shim applies (<see cref="PlatformCommandCodec"/>).</summary>
    public const uint CommandChannel = 3;

    /// <summary>The first channel id reserved for DOM-only devices such as audio. Their wire formats belong to their own decisions.</summary>
    public const uint FirstDeviceChannel = 0x100;

    /// <summary>The size in bytes of one input event record on the wire (and in linear memory).</summary>
    public const int InputEventSize = 32;
}
