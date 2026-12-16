using System;
using System.Linq;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Net.Cases;

/// <summary>Which Transports a platform offers (ADR 0005, ADR 0006): UDP and WebSocket natively, WebSocket alone in the browser.</summary>
public static class TransportAvailabilityCases
{
    [Case]
    public static void A_platform_offers_exactly_the_Transports_it_can_run()
    {
        if (OperatingSystem.IsBrowser())
        {
            // The browser has WebSocket only: raw UDP is a platform-not-supported stub there and a page has no listening socket.
            Assert.SequenceEqual(new[] { TransportKind.WebSocket }, NetTransports.Supported);
            Assert.False(NetTransports.IsSupported(TransportKind.Udp), "the browser build exposes no UDP Transport");
            Assert.True(NetTransports.IsSupported(TransportKind.WebSocket), "the browser build exposes the WebSocket Transport");
            Assert.Throws<PlatformNotSupportedException>(() => NetTransports.Create(TransportKind.Udp));
        }
        else
        {
            Assert.SequenceEqual(new[] { TransportKind.Udp, TransportKind.WebSocket }, NetTransports.Supported);
            Assert.True(NetTransports.IsSupported(TransportKind.Udp), "a native build exposes UDP");
            Assert.True(NetTransports.IsSupported(TransportKind.WebSocket), "a native build exposes WebSocket");
        }
    }

    [Case]
    public static void Every_offered_Transport_can_be_made_and_says_what_it_can_do()
    {
        foreach (var kind in NetTransports.Supported)
        {
            using var transport = NetTransports.Create(kind);
            Assert.True(transport.Capabilities.MaxPacketSize > 0, $"{kind} has a packet size limit");
            Assert.Equal(kind == TransportKind.Udp, transport.Capabilities.HasUnreliableChannel, $"{kind}: only UDP can really drop a packet");
            Assert.Equal(kind == TransportKind.Udp, transport.Capabilities.HasUnorderedChannel, $"{kind}: only UDP can really deliver out of order");
        }

        Assert.True(NetTransports.Supported.Contains(TransportKind.WebSocket), "WebSocket is offered everywhere");
    }

    [Case]
    public static void An_unknown_kind_is_not_offered()
    {
        Assert.False(NetTransports.IsSupported((TransportKind)99), "no such Transport");
        Assert.Throws<ArgumentOutOfRangeException>(() => NetTransports.Create((TransportKind)99));
    }
}
