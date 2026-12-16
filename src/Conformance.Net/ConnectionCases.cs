using System;
using DotNetGE.Net;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Conformance.Net;

/// <summary>The connection contract of the Transport SPI (ADR 0005): connecting, being refused, several clients, and disconnecting.</summary>
public static class ConnectionCases
{
    [Case(TransportCapabilityTags.Core)]
    public static void A_Transport_reports_its_capabilities()
    {
        using var session = new Session();

        var capabilities = session.Server.Transport.Capabilities;

        Assert.True(capabilities.MaxPacketSize > 0, "an unreliable packet has a size limit");
        Assert.Equal(capabilities, session.Add().Transport.Capabilities);
    }

    [Case(TransportCapabilityTags.Core)]
    public static void A_client_that_connects_to_a_listening_Transport_is_reported_Connected_on_both_ends()
    {
        using var session = new Session();

        var (client, clientSide, serverSide) = session.Connect();

        Assert.False(clientSide.IsNone, "Connect returns the id the Connection has on the client end");
        Assert.Equal(1, client.Count(TransportEventKind.Connected));
        Assert.Equal(clientSide, client.First(TransportEventKind.Connected));
        Assert.Equal(1, session.Server.Count(TransportEventKind.Connected));
        Assert.False(serverSide.IsNone, "the listening end gives the Connection an id of its own");
        Assert.Equal(0, client.Count(TransportEventKind.Disconnected));
    }

    [Case(TransportCapabilityTags.Core)]
    public static void Connecting_to_an_address_nobody_listens_at_is_reported_Disconnected_with_a_reason()
    {
        using var session = new Session();
        var client = session.Add();

        var id = client.Transport.Connect(session.Harness.UnusedAddress);
        session.Pump();

        Assert.Equal(0, client.Count(TransportEventKind.Connected));
        Assert.Equal(1, client.Count(TransportEventKind.Disconnected));
        var ended = client.Events.Find(e => e.Kind == TransportEventKind.Disconnected);
        Assert.Equal(id, ended.Connection);
        Assert.False(string.IsNullOrEmpty(ended.Reason), "a refused connection says why");
        Assert.Equal(0, session.Server.Count(TransportEventKind.Connected));
    }

    [Case(TransportCapabilityTags.Core)]
    public static void Every_client_of_a_listening_Transport_is_its_own_Connection()
    {
        using var session = new Session();

        var first = session.Connect();
        var second = session.Connect();

        Assert.Equal(2, session.Server.Count(TransportEventKind.Connected));
        Assert.NotEqual(first.ServerSide, second.ServerSide);
        Assert.False(first.ServerSide.IsNone || second.ServerSide.IsNone, "both Connections have ids");
    }

    [Case(TransportCapabilityTags.Core)]
    public static void Listening_where_another_Transport_listens_is_refused()
    {
        using var session = new Session();
        var other = session.Add();

        Assert.Throws<InvalidOperationException>(() => other.Transport.Listen(session.Address));
    }

    [Case(TransportCapabilityTags.Core)]
    public static void Disconnecting_is_reported_to_the_other_end_and_after_the_packets_sent_before_it()
    {
        using var session = new Session();
        var (client, clientSide, serverSide) = session.Connect();
        session.Server.Transport.Send(serverSide, Channel.ReliableOrdered, [1, 2, 3]);

        session.Server.Transport.Disconnect(serverSide);
        session.Pump();

        Assert.Equal(1, client.Count(TransportEventKind.Disconnected));
        var order = client.Events.FindIndex(e => e.Kind == TransportEventKind.Data);
        var ended = client.Events.FindIndex(e => e.Kind == TransportEventKind.Disconnected);
        Assert.True(order >= 0 && order < ended, "the packet sent before the disconnect arrives before the client sees the end");
        Assert.Equal(clientSide, client.Events[ended].Connection);
    }

    [Case(TransportCapabilityTags.Core)]
    public static void Sending_on_an_ended_Connection_does_nothing_and_on_an_unknown_one_is_refused()
    {
        using var session = new Session();
        var (client, clientSide, _) = session.Connect();
        client.Transport.Disconnect(clientSide);
        session.Pump();
        var before = session.Server.Events.Count;

        client.Transport.Send(clientSide, Channel.ReliableOrdered, [9]);
        client.Transport.Disconnect(clientSide);
        session.Pump();

        Assert.Equal(0, session.Server.Received(Channel.ReliableOrdered).Count);
        Assert.Equal(before, session.Server.Events.Count);
        Assert.Throws<ArgumentException>(() => client.Transport.Send(new ConnectionId(9999), Channel.ReliableOrdered, [1]));
    }

    [Case(TransportCapabilityTags.Core)]
    public static void A_Connection_that_one_end_disconnected_is_reported_ended_to_the_other_exactly_once()
    {
        using var session = new Session();
        var (client, clientSide, _) = session.Connect();

        client.Transport.Disconnect(clientSide);
        client.Transport.Disconnect(clientSide);
        session.Pump();

        Assert.Equal(1, session.Server.Count(TransportEventKind.Disconnected));
    }
}
