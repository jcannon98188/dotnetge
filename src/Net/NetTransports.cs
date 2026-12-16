using System;
using System.Collections.Generic;
using System.Linq;

namespace DotNetGE.Net;

/// <summary>The Transports the engine ships (ADR 0005).</summary>
public enum TransportKind
{
    /// <summary>UDP with the engine's thin reliability layer: <see cref="UdpTransport"/>. Native platforms only.</summary>
    Udp = 0,

    /// <summary>One reliable stream over a WebSocket: <see cref="WebSocketTransport"/>. Every platform, the browser included.</summary>
    WebSocket = 1,
}

/// <summary>Which of the shipped Transports the platform the game runs on can run, and a way to make one (ADR 0005, ADR 0006).</summary>
/// <remarks>
/// A browser cannot open a UDP socket, so there <see cref="Supported"/> lists the WebSocket Transport alone; every other platform lists UDP first, the one a
/// game prefers, and WebSocket after it. A game picks a Transport from this list instead of from the platform's name.
/// </remarks>
public static class NetTransports
{
    private static readonly IReadOnlyList<TransportKind> s_native = Array.AsReadOnly([TransportKind.Udp, TransportKind.WebSocket]);
    private static readonly IReadOnlyList<TransportKind> s_browser = Array.AsReadOnly([TransportKind.WebSocket]);

    /// <summary>The Transports this platform offers, the preferred one first.</summary>
    public static IReadOnlyList<TransportKind> Supported => OperatingSystem.IsBrowser() ? s_browser : s_native;

    /// <summary>Says whether this platform offers <paramref name="kind"/>.</summary>
    public static bool IsSupported(TransportKind kind) => Supported.Contains(kind);

    /// <summary>Makes a Transport of <paramref name="kind"/> with its default options; make it directly to choose them.</summary>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="kind"/> is not a Transport.</exception>
    /// <exception cref="PlatformNotSupportedException">This platform cannot run that Transport.</exception>
    public static ITransport Create(TransportKind kind)
    {
        switch (kind)
        {
            case TransportKind.Udp:
                if (!IsSupported(kind))
                {
                    throw new PlatformNotSupportedException("The UDP Transport is not available in a browser; use the WebSocket Transport.");
                }

                return new UdpTransport();
            case TransportKind.WebSocket:
                return new WebSocketTransport();
            default:
                throw new ArgumentOutOfRangeException(nameof(kind), kind, "There is no such Transport.");
        }
    }
}
