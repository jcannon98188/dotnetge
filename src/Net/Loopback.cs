using System;
using System.Collections.Generic;

namespace DotNetGE.Net;

/// <summary>What the in-process network between loopback Transports does to the packets (ADR 0005): how long they take, how unevenly, how many are lost and how many arrive out of order.</summary>
public sealed class LoopbackOptions
{
    private TimeSpan _latency = TimeSpan.FromMilliseconds(20);
    private TimeSpan _jitter;
    private double _lossRate;
    private double _reorderRate;
    private int _maxPacketSize = 1200;

    /// <summary>How long a packet takes one way; the default is 20 ms.</summary>
    public TimeSpan Latency
    {
        get => _latency;
        set
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(value, TimeSpan.Zero);
            _latency = value;
        }
    }

    /// <summary>Each packet takes up to this much longer than <see cref="Latency"/>, a different amount for each, so packets close together can overtake each other.</summary>
    public TimeSpan Jitter
    {
        get => _jitter;
        set
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(value, TimeSpan.Zero);
            _jitter = value;
        }
    }

    /// <summary>The chance, from 0 up to but not including 1, that a packet is lost on the way. An unreliable packet is gone; a reliable one is sent again after a timeout, as often as it takes.</summary>
    public double LossRate
    {
        get => _lossRate;
        set
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(value, 0.0);
            ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(value, 1.0);
            _lossRate = value;
        }
    }

    /// <summary>The chance, from 0 to 1, that a packet is held back for up to two more latencies, so a later packet overtakes it.</summary>
    public double ReorderRate
    {
        get => _reorderRate;
        set
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(value, 0.0);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(value, 1.0);
            _reorderRate = value;
        }
    }

    /// <summary>The largest payload of an unreliable packet; the default is 1200 bytes, what fits in one internet packet.</summary>
    public int MaxPacketSize
    {
        get => _maxPacketSize;
        set
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(value, 1);
            _maxPacketSize = value;
        }
    }
}

/// <summary>
/// An in-process network that <see cref="LoopbackTransport"/>s connect through, with a virtual clock that only <see cref="Advance"/> moves, so a run is
/// the same every time for the same seed (ADR 0005). It models the three Channels over a lossy, jittery medium: an unreliable packet may be lost and a late one
/// is dropped, a reliable one is retried until it arrives and (when ordered) held until its turn comes. Tests use it for a Server and Clients in one process; a
/// listen server's local player uses it with no loss and no latency.
/// </summary>
public sealed class LoopbackNetwork
{
    private readonly Dictionary<string, LoopbackTransport> _listeners = new(StringComparer.Ordinal);
    private readonly PriorityQueue<Packet, (long At, long Order)> _queue = new();
    private ulong _random;
    private long _order;

    /// <summary>Creates a network. The same <paramref name="seed"/> and the same calls give the same losses and delays.</summary>
    /// <param name="options">What the network does to packets; null means a clean network with the default latency. The object is used live, so changing it changes the network from then on.</param>
    /// <param name="seed">Seeds the random choices of loss, jitter and reordering.</param>
    public LoopbackNetwork(LoopbackOptions? options = null, int seed = 1)
    {
        Options = options ?? new LoopbackOptions();
        _random = (ulong)seed * 0x9E3779B97F4A7C15UL + 0x1234567UL;
    }

    /// <summary>What the network does to packets. Changing it takes effect for the packets sent afterwards.</summary>
    public LoopbackOptions Options { get; }

    /// <summary>The virtual time: zero at the start, moved only by <see cref="Advance"/>.</summary>
    public TimeSpan Now { get; private set; }

    /// <summary>How many unreliable packets were sent.</summary>
    public long UnreliableSent { get; private set; }

    /// <summary>How many unreliable packets the network lost.</summary>
    public long UnreliableLost { get; private set; }

    /// <summary>How many times a reliable packet had to be sent again because the network lost it.</summary>
    public long Retransmissions { get; private set; }

    /// <summary>Makes a Transport on this network.</summary>
    public LoopbackTransport CreateTransport() => new(this);

    /// <summary>Lets <paramref name="duration"/> of virtual time pass: every packet whose arrival time falls inside it arrives, in arrival order.</summary>
    public void Advance(TimeSpan duration)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(duration, TimeSpan.Zero);
        var target = Now + duration;
        while (_queue.TryPeek(out var packet, out var key) && key.At <= target.Ticks)
        {
            _queue.Dequeue();
            if (key.At > Now.Ticks)
            {
                Now = TimeSpan.FromTicks(key.At);
            }

            Deliver(packet);
        }

        Now = target;
    }

    internal void Listen(LoopbackTransport transport, string address)
    {
        ArgumentException.ThrowIfNullOrEmpty(address);
        if (!_listeners.TryAdd(address, transport))
        {
            throw new InvalidOperationException($"Another Transport already listens at '{address}'.");
        }
    }

    internal void StopListening(LoopbackTransport transport)
    {
        string? address = null;
        foreach (var pair in _listeners)
        {
            if (ReferenceEquals(pair.Value, transport))
            {
                address = pair.Key;
            }
        }

        if (address is not null)
        {
            _listeners.Remove(address);
        }
    }

    internal bool TryFindListener(string address, out LoopbackTransport listener) => _listeners.TryGetValue(address, out listener!);

    internal void Send(Packet packet, bool reliable)
    {
        var delay = Options.Latency;
        if (Options.Jitter > TimeSpan.Zero)
        {
            delay += TimeSpan.FromTicks((long)(NextDouble() * Options.Jitter.Ticks));
        }

        if (Options.ReorderRate > 0 && NextDouble() < Options.ReorderRate)
        {
            delay += TimeSpan.FromTicks((long)(NextDouble() * (2 * Options.Latency + Options.Jitter + TimeSpan.FromMilliseconds(1)).Ticks));
        }

        if (reliable)
        {
            var timeout = TimeSpan.FromTicks(Math.Max(2 * (Options.Latency + Options.Jitter).Ticks, TimeSpan.TicksPerMillisecond * 10));
            for (var attempt = 0; attempt < 64 && Options.LossRate > 0 && NextDouble() < Options.LossRate; attempt++)
            {
                delay += timeout;
                Retransmissions++;
            }
        }
        else
        {
            UnreliableSent++;
            if (Options.LossRate > 0 && NextDouble() < Options.LossRate)
            {
                UnreliableLost++;
                return;
            }
        }

        _queue.Enqueue(packet, ((Now + delay).Ticks, _order++));
    }

    private void Deliver(Packet packet)
    {
        switch (packet.Kind)
        {
            case PacketKind.Request:
                DeliverRequest(packet);
                break;
            case PacketKind.Refused:
                if (!packet.To!.Closed)
                {
                    packet.To.Closed = true;
                    packet.To.Owner.Post(new TransportEvent(TransportEventKind.Disconnected, packet.To.Id, reason: packet.Reason));
                }

                break;
            case PacketKind.Accept:
            case PacketKind.Disconnect:
                DeliverOrdered(packet);
                break;
            case PacketKind.Data:
                DeliverData(packet);
                break;
        }
    }

    private void DeliverRequest(Packet packet)
    {
        var client = packet.From!;
        var listener = packet.Listener!;
        if (client.Closed)
        {
            return;
        }

        if (!listener.IsListening)
        {
            Send(new Packet { Kind = PacketKind.Refused, To = client, Reason = "no Transport is listening at that address any more" }, reliable: true);
            return;
        }

        var server = listener.NewEnd();
        server.Peer = client;
        client.Peer = server;
        server.Established = true;
        server.ExpectedOrdered = 1;
        listener.Post(new TransportEvent(TransportEventKind.Connected, server.Id));
        server.SendOrdered(new Packet { Kind = PacketKind.Accept });
    }

    private void DeliverData(Packet packet)
    {
        var to = packet.To!;
        switch (packet.Channel)
        {
            case Channel.ReliableOrdered:
                DeliverOrdered(packet);
                break;
            case Channel.ReliableUnordered:
                to.UnorderedReceived++;
                if (!to.Established)
                {
                    to.Early.Add(packet);
                }
                else if (!to.Closed)
                {
                    to.Owner.Post(new TransportEvent(TransportEventKind.Data, to.Id, packet.Channel, packet.Payload));
                }

                to.Advance();
                break;
            default:
                if (to.Established && !to.Closed && packet.Sequence > to.LastSequenced)
                {
                    to.LastSequenced = packet.Sequence;
                    to.Owner.Post(new TransportEvent(TransportEventKind.Data, to.Id, packet.Channel, packet.Payload));
                }

                break;
        }
    }

    private static void DeliverOrdered(Packet packet)
    {
        var to = packet.To!;
        to.Buffer[packet.Sequence] = packet;
        to.Advance();
    }

    private double NextDouble()
    {
        _random += 0x9E3779B97F4A7C15UL;
        var z = _random;
        z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
        z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
        z ^= z >> 31;
        return (z >> 11) * (1.0 / (1UL << 53));
    }

    internal enum PacketKind : byte
    {
        Request,
        Refused,
        Accept,
        Data,
        Disconnect,
    }

    internal sealed class Packet
    {
        public PacketKind Kind;
        public Channel Channel;
        public byte[] Payload = [];
        public uint Sequence;
        public string Reason = string.Empty;
        public End? To;
        public End? From;
        public LoopbackTransport? Listener;
        public int UnorderedBefore;
    }

    /// <summary>One end of a Connection: its counters for the three Channels in each direction, and what it holds back.</summary>
    internal sealed class End
    {
        public End(LoopbackTransport owner, ConnectionId id)
        {
            Owner = owner;
            Id = id;
        }

        public LoopbackTransport Owner { get; }

        public ConnectionId Id { get; }

        public End? Peer { get; set; }

        public bool Established { get; set; }

        public bool Closed { get; set; }

        /// <summary>The next sequence number on the ordered stream this end sends: control packets and ordered data share it, so a disconnect arrives after the data before it.</summary>
        public uint NextOrdered { get; set; }

        public uint ExpectedOrdered { get; set; }

        public uint NextSequenced { get; set; }

        public uint LastSequenced { get; set; }

        public int UnorderedSent { get; set; }

        public int UnorderedReceived { get; set; }

        public SortedDictionary<uint, Packet> Buffer { get; } = [];

        /// <summary>Unordered packets that arrived before the Connection was established, delivered when it is.</summary>
        public List<Packet> Early { get; } = [];

        /// <summary>What a client end was asked to send before the Connection was accepted.</summary>
        public List<(Channel Channel, byte[] Payload)> Pending { get; } = [];

        public void SendOrdered(Packet packet)
        {
            packet.To = Peer;
            packet.Sequence = NextOrdered++;
            if (packet.Kind == PacketKind.Data)
            {
                packet.Channel = Channel.ReliableOrdered;
            }

            if (packet.Kind == PacketKind.Disconnect)
            {
                packet.UnorderedBefore = UnorderedSent;
            }

            Owner.Network.Send(packet, reliable: true);
        }

        public void SendData(Channel channel, byte[] payload)
        {
            switch (channel)
            {
                case Channel.ReliableOrdered:
                    SendOrdered(new Packet { Kind = PacketKind.Data, Payload = payload });
                    break;
                case Channel.ReliableUnordered:
                    UnorderedSent++;
                    Owner.Network.Send(new Packet { Kind = PacketKind.Data, Channel = channel, Payload = payload, To = Peer }, reliable: true);
                    break;
                default:
                    Owner.Network.Send(new Packet { Kind = PacketKind.Data, Channel = channel, Payload = payload, To = Peer, Sequence = ++NextSequenced }, reliable: false);
                    break;
            }
        }

        /// <summary>Handles the packets of the ordered stream that are next in turn; a disconnect also waits for the unordered packets sent before it.</summary>
        public void Advance()
        {
            while (Buffer.Count > 0)
            {
                var first = Buffer.GetEnumerator();
                first.MoveNext();
                var packet = first.Current.Value;
                if (packet.Sequence != ExpectedOrdered || (packet.Kind == PacketKind.Disconnect && UnorderedReceived < packet.UnorderedBefore))
                {
                    return;
                }

                Buffer.Remove(packet.Sequence);
                ExpectedOrdered++;
                switch (packet.Kind)
                {
                    case PacketKind.Accept:
                        Established = true;
                        if (!Closed)
                        {
                            Owner.Post(new TransportEvent(TransportEventKind.Connected, Id));
                        }

                        foreach (var early in Early)
                        {
                            if (!Closed)
                            {
                                Owner.Post(new TransportEvent(TransportEventKind.Data, Id, early.Channel, early.Payload));
                            }
                        }

                        Early.Clear();
                        foreach (var (channel, payload) in Pending)
                        {
                            if (!Closed)
                            {
                                SendData(channel, payload);
                            }
                        }

                        Pending.Clear();
                        break;
                    case PacketKind.Data:
                        if (!Closed)
                        {
                            Owner.Post(new TransportEvent(TransportEventKind.Data, Id, Channel.ReliableOrdered, packet.Payload));
                        }

                        break;
                    case PacketKind.Disconnect:
                        if (!Closed)
                        {
                            Closed = true;
                            Owner.Post(new TransportEvent(TransportEventKind.Disconnected, Id, reason: "the other end disconnected"));
                        }

                        break;
                }
            }
        }
    }
}

/// <summary>
/// A Transport on a <see cref="LoopbackNetwork"/>: an in-process Transport with no sockets whose packets take virtual time to arrive and may be lost,
/// delayed unevenly or reordered as the network's <see cref="LoopbackOptions"/> say (ADR 0005). It passes the Transport Conformance Suite.
/// </summary>
public sealed class LoopbackTransport : ITransport
{
    private readonly Dictionary<int, LoopbackNetwork.End> _ends = [];
    private readonly Queue<TransportEvent> _inbox = new();
    private int _lastId;
    private bool _disposed;
    private bool _connected;

    internal LoopbackTransport(LoopbackNetwork network)
    {
        Network = network;
    }

    /// <summary>The network this Transport is on.</summary>
    public LoopbackNetwork Network { get; }

    /// <inheritdoc />
    public TransportCapabilities Capabilities => new(hasUnreliableChannel: true, hasUnorderedChannel: true, Network.Options.MaxPacketSize);

    internal bool IsListening { get; private set; }

    /// <inheritdoc />
    public void Listen(string address)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (IsListening || _connected)
        {
            throw new InvalidOperationException("This Transport already listens or has connected.");
        }

        Network.Listen(this, address);
        IsListening = true;
    }

    /// <inheritdoc />
    public ConnectionId Connect(string address)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentException.ThrowIfNullOrEmpty(address);
        if (IsListening)
        {
            throw new InvalidOperationException("A listening Transport does not connect.");
        }

        _connected = true;
        var end = NewEnd();
        end.NextOrdered = 1;
        if (Network.TryFindListener(address, out var listener))
        {
            Network.Send(new LoopbackNetwork.Packet { Kind = LoopbackNetwork.PacketKind.Request, From = end, Listener = listener }, reliable: true);
        }
        else
        {
            Network.Send(new LoopbackNetwork.Packet { Kind = LoopbackNetwork.PacketKind.Refused, To = end, Reason = $"no Transport listens at '{address}'" }, reliable: true);
        }

        return end.Id;
    }

    /// <inheritdoc />
    public void Send(ConnectionId connection, Channel channel, ReadOnlySpan<byte> payload)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!_ends.TryGetValue(connection.Value, out var end))
        {
            throw new ArgumentException($"{connection} is not a Connection of this Transport.", nameof(connection));
        }

        if (channel == Channel.UnreliableSequenced)
        {
            ArgumentOutOfRangeException.ThrowIfGreaterThan(payload.Length, Network.Options.MaxPacketSize, nameof(payload));
        }

        if (end.Closed)
        {
            return;
        }

        var copy = payload.ToArray();
        if (end.Established)
        {
            end.SendData(channel, copy);
        }
        else
        {
            end.Pending.Add((channel, copy));
        }
    }

    /// <inheritdoc />
    public void Disconnect(ConnectionId connection)
    {
        if (_ends.TryGetValue(connection.Value, out var end))
        {
            Close(end);
        }
    }

    /// <inheritdoc />
    public bool TryReceive(out TransportEvent transportEvent)
    {
        if (_inbox.Count > 0)
        {
            transportEvent = _inbox.Dequeue();
            return true;
        }

        transportEvent = default;
        return false;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        foreach (var end in _ends.Values)
        {
            Close(end);
        }

        if (IsListening)
        {
            Network.StopListening(this);
            IsListening = false;
        }

        _disposed = true;
        _inbox.Clear();
    }

    internal LoopbackNetwork.End NewEnd()
    {
        var end = new LoopbackNetwork.End(this, new ConnectionId(++_lastId));
        _ends.Add(end.Id.Value, end);
        return end;
    }

    internal void Post(TransportEvent transportEvent)
    {
        if (!_disposed)
        {
            _inbox.Enqueue(transportEvent);
        }
    }

    private static void Close(LoopbackNetwork.End end)
    {
        if (end.Closed)
        {
            return;
        }

        end.Closed = true;
        if (end.Peer is not null)
        {
            end.SendOrdered(new LoopbackNetwork.Packet { Kind = LoopbackNetwork.PacketKind.Disconnect });
        }
    }
}
