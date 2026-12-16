using System;
using System.Collections.Generic;
using System.Linq;
using DotNetGE.Net;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Conformance.Net;

/// <summary>The Channel contract of the Transport SPI (ADR 0005): what each of the three Channels guarantees, on a clean or a lossy and reordering network.</summary>
public static class ChannelCases
{
    private const int Count = 120;

    [Case(TransportCapabilityTags.Core)]
    public static void ReliableOrdered_delivers_every_packet_exactly_once_in_the_order_sent()
    {
        using var session = new Session();
        var (client, clientSide, serverSide) = session.Connect();
        for (var i = 0; i < Count; i++)
        {
            client.Transport.Send(clientSide, Channel.ReliableOrdered, Packet(i));
            session.Harness.Pump(TimeSpan.FromMilliseconds(3));
        }

        session.Pump();

        var received = session.Server.Received(Channel.ReliableOrdered).Select(Number).ToList();
        Assert.SequenceEqual(Enumerable.Range(0, Count), received);
        Assert.True(session.Server.Events.Where(e => e.Kind == TransportEventKind.Data).All(e => e.Connection == serverSide), "the packets are on the client's Connection");
    }

    [Case(TransportCapabilityTags.Core)]
    public static void ReliableUnordered_delivers_every_packet_exactly_once_in_any_order()
    {
        using var session = new Session();
        var (client, clientSide, _) = session.Connect();
        for (var i = 0; i < Count; i++)
        {
            client.Transport.Send(clientSide, Channel.ReliableUnordered, Packet(i));
            session.Harness.Pump(TimeSpan.FromMilliseconds(3));
        }

        session.Pump();

        var received = session.Server.Received(Channel.ReliableUnordered).Select(Number).Order().ToList();
        Assert.SequenceEqual(Enumerable.Range(0, Count), received);
    }

    [Case(TransportCapabilityTags.Core)]
    public static void UnreliableSequenced_never_delivers_a_packet_older_than_one_it_already_delivered()
    {
        using var session = new Session();
        var (client, clientSide, _) = session.Connect();
        for (var i = 0; i < Count; i++)
        {
            client.Transport.Send(clientSide, Channel.UnreliableSequenced, Packet(i));
            session.Harness.Pump(TimeSpan.FromMilliseconds(3));
        }

        session.Pump();

        var received = session.Server.Received(Channel.UnreliableSequenced).Select(Number).ToList();
        Assert.True(received.Count > 0, "a network that is not entirely lossy delivers some of the packets");
        Assert.True(received.Count <= Count, "no packet arrives twice");
        for (var i = 1; i < received.Count; i++)
        {
            Assert.True(received[i] > received[i - 1], $"packet {received[i]} arrived after {received[i - 1]}");
        }
    }

    [Case(TransportCapabilityTags.Core)]
    public static void Payloads_arrive_unchanged_in_both_directions_and_the_receiver_owns_them()
    {
        using var session = new Session();
        var (client, clientSide, serverSide) = session.Connect();
        var up = Enumerable.Range(0, 200).Select(i => (byte)(i * 7)).ToArray();
        var down = Enumerable.Range(0, 5).Select(i => (byte)(255 - i)).ToArray();

        client.Transport.Send(clientSide, Channel.ReliableOrdered, up);
        session.Server.Transport.Send(serverSide, Channel.ReliableOrdered, down);
        up[0] ^= 0xFF;
        session.Pump();

        Assert.Equal(200, session.Server.Received(Channel.ReliableOrdered)[0].Length);
        Assert.Equal((byte)0, session.Server.Received(Channel.ReliableOrdered)[0][0]);
        Assert.SequenceEqual(down, client.Received(Channel.ReliableOrdered)[0]);
    }

    [Case(TransportCapabilityTags.Core)]
    public static void A_reliable_payload_larger_than_an_unreliable_packet_arrives_whole()
    {
        using var session = new Session();
        var (client, clientSide, _) = session.Connect();
        var big = new byte[session.Server.Transport.Capabilities.MaxPacketSize * 3 + 17];
        for (var i = 0; i < big.Length; i++)
        {
            big[i] = (byte)(i * 31);
        }

        client.Transport.Send(clientSide, Channel.ReliableOrdered, big);
        session.Pump();

        var received = session.Server.Received(Channel.ReliableOrdered);
        Assert.Equal(1, received.Count);
        Assert.SequenceEqual(big, received[0]);
    }

    [Case(TransportCapabilityTags.Core)]
    public static void Packets_to_one_client_do_not_reach_another()
    {
        using var session = new Session();
        var first = session.Connect();
        var second = session.Connect();

        session.Server.Transport.Send(first.ServerSide, Channel.ReliableOrdered, [1]);
        session.Server.Transport.Send(second.ServerSide, Channel.ReliableOrdered, [2]);
        session.Pump();

        Assert.SequenceEqual(new[] { 1 }, first.Client.Received(Channel.ReliableOrdered).Select(p => (int)p[0]));
        Assert.SequenceEqual(new[] { 2 }, second.Client.Received(Channel.ReliableOrdered).Select(p => (int)p[0]));
    }

    [Case(TransportCapabilityTags.Core, TransportCapabilityTags.Unreliable)]
    public static void An_unreliable_packet_larger_than_the_packet_size_is_refused()
    {
        using var session = new Session();
        var (client, clientSide, _) = session.Connect();
        var limit = client.Transport.Capabilities.MaxPacketSize;

        client.Transport.Send(clientSide, Channel.UnreliableSequenced, new byte[limit]);
        Assert.Throws<ArgumentOutOfRangeException>(() => client.Transport.Send(clientSide, Channel.UnreliableSequenced, new byte[limit + 1]));
    }

    private static byte[] Packet(int number)
    {
        var bytes = new byte[8];
        BitConverter.TryWriteBytes(bytes, number);
        bytes[4] = 0xAB;
        return bytes;
    }

    private static int Number(byte[] packet) => BitConverter.ToInt32(packet, 0);
}
