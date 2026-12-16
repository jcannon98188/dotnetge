using System;
using System.Collections.Generic;
using DotNetGE.Net;

namespace DotNetGE.Conformance.Net;

/// <summary>One Transport under test with everything it has reported so far, so a Case can look at it after letting time pass.</summary>
internal sealed class Peer : IDisposable
{
    public Peer(ITransport transport)
    {
        Transport = transport;
    }

    public ITransport Transport { get; }

    public List<TransportEvent> Events { get; } = [];

    /// <summary>Takes everything the Transport reports now into <see cref="Events"/>.</summary>
    public void Drain()
    {
        while (Transport.TryReceive(out var transportEvent))
        {
            Events.Add(transportEvent);
        }
    }

    public int Count(TransportEventKind kind)
    {
        var count = 0;
        foreach (var transportEvent in Events)
        {
            if (transportEvent.Kind == kind)
            {
                count++;
            }
        }

        return count;
    }

    public ConnectionId First(TransportEventKind kind)
    {
        foreach (var transportEvent in Events)
        {
            if (transportEvent.Kind == kind)
            {
                return transportEvent.Connection;
            }
        }

        return default;
    }

    /// <summary>The payloads that arrived on <paramref name="channel"/>, in arrival order.</summary>
    public List<byte[]> Received(Channel channel)
    {
        var payloads = new List<byte[]>();
        foreach (var transportEvent in Events)
        {
            if (transportEvent.Kind == TransportEventKind.Data && transportEvent.Channel == channel)
            {
                payloads.Add(transportEvent.Payload.ToArray());
            }
        }

        return payloads;
    }

    public void Dispose() => Transport.Dispose();
}

/// <summary>A listening Transport and any number of connecting ones, over the harness under test.</summary>
internal sealed class Session : IDisposable
{
    /// <summary>Long enough for a retried reliable packet over a lossy network to arrive.</summary>
    public static readonly TimeSpan Settle = TimeSpan.FromSeconds(20);

    private readonly List<Peer> _peers = [];

    public Session()
    {
        Harness = TransportConformance.NewHarness();
        Address = Harness.NewAddress();
        Server = Add();
        Server.Transport.Listen(Address);
    }

    public ITransportHarness Harness { get; }

    public string Address { get; }

    public Peer Server { get; }

    public Peer Add()
    {
        var peer = new Peer(Harness.CreateTransport());
        _peers.Add(peer);
        return peer;
    }

    /// <summary>Connects a new client and lets the handshake settle; returns the client with the Connection ids of both ends.</summary>
    public (Peer Client, ConnectionId ClientSide, ConnectionId ServerSide) Connect()
    {
        var client = Add();
        var before = Server.Count(TransportEventKind.Connected);
        var clientSide = client.Transport.Connect(Address);
        Pump();
        var serverSide = default(ConnectionId);
        var seen = 0;
        foreach (var transportEvent in Server.Events)
        {
            if (transportEvent.Kind == TransportEventKind.Connected && ++seen == before + 1)
            {
                serverSide = transportEvent.Connection;
            }
        }

        return (client, clientSide, serverSide);
    }

    /// <summary>Lets time pass and collects what every Transport reported.</summary>
    public void Pump()
    {
        Harness.Pump(Settle);
        foreach (var peer in _peers)
        {
            peer.Drain();
        }
    }

    public void Dispose()
    {
        foreach (var peer in _peers)
        {
            peer.Dispose();
        }

        Harness.Dispose();
    }
}
