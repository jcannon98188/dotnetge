using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;

namespace DotNetGE.Net;

/// <summary>What a <see cref="UdpTransport"/> does about time and about the network it runs on (ADR 0005). The defaults suit the internet; a test may shorten them.</summary>
public sealed class UdpTransportOptions
{
    private int _maxPacketSize = 1200;
    private TimeSpan _connectTimeout = TimeSpan.FromSeconds(5);
    private TimeSpan _connectRetryInterval = TimeSpan.FromMilliseconds(250);
    private TimeSpan _retransmitInterval = TimeSpan.FromMilliseconds(100);
    private TimeSpan _idleTimeout = TimeSpan.FromSeconds(10);
    private int _sendWindow = 64;
    private double _simulatedLossRate;

    /// <summary>The largest payload of an unreliable packet, and the size of the pieces a larger reliable payload is cut into; the default is 1200 bytes, what fits in one internet packet.</summary>
    public int MaxPacketSize
    {
        get => _maxPacketSize;
        set
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(value, 1);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(value, 60000);
            _maxPacketSize = value;
        }
    }

    /// <summary>How long a client tries to reach the Server before it gives up and reports the Connection ended; the default is 5 seconds.</summary>
    public TimeSpan ConnectTimeout
    {
        get => _connectTimeout;
        set
        {
            ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(value, TimeSpan.Zero);
            _connectTimeout = value;
        }
    }

    /// <summary>How long a client waits for an answer before it asks to connect again; the default is 250 ms.</summary>
    public TimeSpan ConnectRetryInterval
    {
        get => _connectRetryInterval;
        set
        {
            ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(value, TimeSpan.Zero);
            _connectRetryInterval = value;
        }
    }

    /// <summary>How long a reliable packet waits for its acknowledgement before it is sent again; the default is 100 ms.</summary>
    public TimeSpan RetransmitInterval
    {
        get => _retransmitInterval;
        set
        {
            ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(value, TimeSpan.Zero);
            _retransmitInterval = value;
        }
    }

    /// <summary>How long a Connection may hear nothing from the other end before it is reported ended; the default is 10 seconds. A quiet Connection sends a keep-alive a third of this often.</summary>
    public TimeSpan IdleTimeout
    {
        get => _idleTimeout;
        set
        {
            ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(value, TimeSpan.Zero);
            _idleTimeout = value;
        }
    }

    /// <summary>How many reliable packets may be waiting for an acknowledgement at once on one Connection; the rest wait their turn. The default is 64.</summary>
    public int SendWindow
    {
        get => _sendWindow;
        set
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(value, 1);
            _sendWindow = value;
        }
    }

    /// <summary>The chance, from 0 up to but not including 1, that a datagram this Transport sends is dropped instead, to see how a game does on a bad network. The default is 0.</summary>
    public double SimulatedLossRate
    {
        get => _simulatedLossRate;
        set
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(value, 0.0);
            ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(value, 1.0);
            _simulatedLossRate = value;
        }
    }

    /// <summary>Seeds the random choice of which datagrams <see cref="SimulatedLossRate"/> drops.</summary>
    public int SimulatedSeed { get; set; } = 1;
}

/// <summary>
/// The UDP Transport (ADR 0005): the three Channels over one UDP socket with a thin reliability layer of the engine's own. An unreliable packet is one datagram that
/// carries a sequence number, so a stale one is dropped on arrival. Every reliable packet is cut into datagram-sized pieces that carry a sequence number of the
/// Connection's one reliable stream, are acknowledged and are sent again until they are, and are put back together on arrival: an ordered message is held until
/// the ones before it have arrived and an unordered one is handed over at once. A Connection is opened by a handshake that a client repeats until the Server
/// answers, names itself by a token on every datagram afterwards, and ends by an acknowledged disconnect, a timeout, or the other end's. Addresses look like
/// <c>udp://host:port</c>.
/// </summary>
/// <remarks>
/// One thread owns a UdpTransport. It has no thread of its own: it reads its socket and runs its timers when <see cref="Poll"/> or <see cref="TryReceive"/> is
/// called, so a game that polls it once a Frame gets a Transport that is as deterministic as the network allows. It is not available in a browser (there is no
/// raw UDP there); <see cref="NetTransports"/> says which Transports a platform offers.
/// </remarks>
public sealed class UdpTransport : ITransport
{
    private const byte KindConnect = 1;
    private const byte KindAccept = 2;
    private const byte KindUnreliable = 3;
    private const byte KindReliable = 4;
    private const byte KindAck = 5;
    private const byte KindPing = 6;

    // The Channel byte of a reliable packet that is the end of the Connection rather than data.
    private const byte ChannelDisconnect = 255;

    private const int ReliableHeader = 18;
    private const int UnreliableHeader = 9;
    private const int MaxAcksPerDatagram = 200;

    // How long an ended Connection stays to answer a late retransmission.
    private static readonly long s_linger = ToTicks(TimeSpan.FromSeconds(2));

    private readonly UdpTransportOptions _options;
    private readonly Dictionary<int, Conn> _byId = [];
    private readonly Dictionary<uint, Conn> _byToken = [];
    private readonly Dictionary<(SocketAddress Remote, uint Salt), Conn> _bySalt = [];
    private readonly List<Conn> _conns = [];
    private readonly Queue<TransportEvent> _inbox = new();
    private readonly byte[] _receiveBuffer;
    private readonly long _retransmitTicks;
    private readonly long _connectRetryTicks;
    private readonly long _connectTimeoutTicks;
    private readonly long _idleTicks;
    private Socket? _socket;
    private SocketAddress? _receiveAddress;
    private int _lastId;
    private bool _listening;
    private bool _disposed;
    private ulong _random;

    /// <summary>Makes a UDP Transport; nothing is opened until <see cref="Listen"/> or <see cref="Connect"/>.</summary>
    /// <param name="options">The timing and size options; null means the defaults. They are read once, here.</param>
    public UdpTransport(UdpTransportOptions? options = null)
    {
        options ??= new UdpTransportOptions();
        _options = new UdpTransportOptions
        {
            MaxPacketSize = options.MaxPacketSize,
            ConnectTimeout = options.ConnectTimeout,
            ConnectRetryInterval = options.ConnectRetryInterval,
            RetransmitInterval = options.RetransmitInterval,
            IdleTimeout = options.IdleTimeout,
            SendWindow = options.SendWindow,
            SimulatedLossRate = options.SimulatedLossRate,
            SimulatedSeed = options.SimulatedSeed,
        };
        _receiveBuffer = new byte[_options.MaxPacketSize + 64];
        _retransmitTicks = ToTicks(_options.RetransmitInterval);
        _connectRetryTicks = ToTicks(_options.ConnectRetryInterval);
        _connectTimeoutTicks = ToTicks(_options.ConnectTimeout);
        _idleTicks = ToTicks(_options.IdleTimeout);
        _random = (ulong)_options.SimulatedSeed * 0x9E3779B97F4A7C15UL + 0x7654321UL;
    }

    /// <inheritdoc />
    public TransportCapabilities Capabilities => new(hasUnreliableChannel: true, hasUnorderedChannel: true, _options.MaxPacketSize);

    /// <inheritdoc />
    public void Listen(string address)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_listening || _socket is not null)
        {
            throw new InvalidOperationException("This Transport already listens or has connected.");
        }

        var endpoint = ParseAddress(address);
        var socket = NewSocket(endpoint.AddressFamily);
        try
        {
            socket.Bind(endpoint);
        }
        catch (SocketException exception)
        {
            socket.Dispose();
            throw new InvalidOperationException($"Cannot listen at '{address}': {exception.Message}", exception);
        }

        _socket = socket;
        _receiveAddress = new SocketAddress(endpoint.AddressFamily);
        _listening = true;
    }

    /// <inheritdoc />
    public ConnectionId Connect(string address)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_listening)
        {
            throw new InvalidOperationException("A listening Transport does not connect.");
        }

        IPEndPoint endpoint;
        try
        {
            endpoint = ParseAddress(address);
        }
        catch (SocketException exception)
        {
            var failed = NewConn(null);
            failed.State = State.Ended;
            _inbox.Enqueue(new TransportEvent(TransportEventKind.Disconnected, failed.Id, reason: $"cannot resolve '{address}': {exception.Message}"));
            _byId.Remove(failed.Id.Value);
            _conns.Remove(failed);
            return failed.Id;
        }

        if (_socket is null)
        {
            _socket = NewSocket(endpoint.AddressFamily);
            _socket.Bind(new IPEndPoint(endpoint.AddressFamily == AddressFamily.InterNetworkV6 ? IPAddress.IPv6Any : IPAddress.Any, 0));
            _receiveAddress = new SocketAddress(endpoint.AddressFamily);
        }

        var now = Stopwatch.GetTimestamp();
        var conn = NewConn(endpoint.Serialize());
        conn.Address = address;
        conn.State = State.Connecting;
        conn.Salt = RandomNonZero();
        conn.StartedAt = now;
        conn.LastReceiveAt = now;
        SendConnect(conn, now);
        return conn.Id;
    }

    /// <inheritdoc />
    public void Send(ConnectionId connection, Channel channel, ReadOnlySpan<byte> payload)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (connection.Value < 1 || connection.Value > _lastId)
        {
            throw new ArgumentException($"{connection} is not a Connection of this Transport.", nameof(connection));
        }

        if (channel == Channel.UnreliableSequenced)
        {
            ArgumentOutOfRangeException.ThrowIfGreaterThan(payload.Length, _options.MaxPacketSize, nameof(payload));
        }

        if (!_byId.TryGetValue(connection.Value, out var conn))
        {
            return;
        }

        switch (conn.State)
        {
            case State.Connecting:
                conn.PendingSends.Add((channel, payload.ToArray()));
                break;
            case State.Open:
                Enqueue(conn, channel, payload);
                break;
        }
    }

    /// <inheritdoc />
    public void Disconnect(ConnectionId connection)
    {
        if (_disposed || !_byId.TryGetValue(connection.Value, out var conn))
        {
            return;
        }

        switch (conn.State)
        {
            case State.Connecting:
                Remove(conn);
                break;
            case State.Open:
                var now = Stopwatch.GetTimestamp();
                QueueReliable(conn, ChannelDisconnect, ReadOnlySpan<byte>.Empty);
                conn.State = State.Closing;
                conn.EndedAt = now;
                FillWindow(conn, now);
                break;
        }
    }

    /// <inheritdoc />
    public bool TryReceive(out TransportEvent transportEvent)
    {
        if (_inbox.Count == 0)
        {
            Poll();
        }

        return _inbox.TryDequeue(out transportEvent);
    }

    /// <summary>
    /// Reads what has arrived on the socket and does what the timers owe: sends unanswered requests and unacknowledged packets again, keeps quiet Connections alive
    /// and ends dead ones. <see cref="TryReceive"/> does this itself; call it directly to keep the Transport moving between receives.
    /// </summary>
    /// <returns>True while something is going on: a datagram arrived, a Connection is being opened, or a reliable packet still waits for its acknowledgement.</returns>
    public bool Poll()
    {
        if (_disposed)
        {
            return false;
        }

        var now = Stopwatch.GetTimestamp();
        var busy = _socket is not null && ReceiveAll(now);
        for (var i = _conns.Count - 1; i >= 0; i--)
        {
            if (i < _conns.Count)
            {
                busy |= Tick(_conns[i], now);
            }
        }

        return busy;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        foreach (var conn in _conns.ToArray())
        {
            if (conn.State == State.Open)
            {
                Disconnect(conn.Id);
            }
        }

        _disposed = true;
        _socket?.Dispose();
        _socket = null;
        _inbox.Clear();
        _conns.Clear();
        _byId.Clear();
        _byToken.Clear();
        _bySalt.Clear();
    }

    private static long ToTicks(TimeSpan span) => (long)(span.TotalSeconds * Stopwatch.Frequency);

    private static IPEndPoint ParseAddress(string address)
    {
        ArgumentException.ThrowIfNullOrEmpty(address);
        const string Scheme = "udp://";
        if (!address.StartsWith(Scheme, StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException($"'{address}' is not a UDP address; expected udp://host:port.", nameof(address));
        }

        var rest = address[Scheme.Length..].TrimEnd('/');
        var colon = rest.LastIndexOf(':');
        if (colon <= 0 || !int.TryParse(rest.AsSpan(colon + 1), out var port) || port is < 0 or > 65535)
        {
            throw new ArgumentException($"'{address}' has no valid port; expected udp://host:port.", nameof(address));
        }

        var host = rest[..colon].Trim('[', ']');
        if (host is "*" or "")
        {
            return new IPEndPoint(IPAddress.Any, port);
        }

        if (IPAddress.TryParse(host, out var ip))
        {
            return new IPEndPoint(ip, port);
        }

        var addresses = Dns.GetHostAddresses(host);
        foreach (var candidate in addresses)
        {
            if (candidate.AddressFamily == AddressFamily.InterNetwork)
            {
                return new IPEndPoint(candidate, port);
            }
        }

        return new IPEndPoint(addresses[0], port);
    }

    private static Socket NewSocket(AddressFamily family)
    {
        var socket = new Socket(family, SocketType.Dgram, ProtocolType.Udp) { Blocking = false };
        socket.ReceiveBufferSize = 1 << 20;
        socket.SendBufferSize = 1 << 20;
        if (OperatingSystem.IsWindows())
        {
            // Without this, an ICMP "port unreachable" for an earlier datagram makes the next receive fail on Windows.
            const int SioUdpConnReset = -1744830452;
            try
            {
                socket.IOControl(SioUdpConnReset, [0, 0, 0, 0], null);
            }
            catch (SocketException)
            {
                // Best effort: a failed receive is skipped anyway.
            }
        }

        return socket;
    }

    private static SocketAddress Clone(SocketAddress address)
    {
        var copy = new SocketAddress(address.Family, address.Size);
        address.Buffer.Span[..address.Size].CopyTo(copy.Buffer.Span);
        return copy;
    }

    private static void WriteU32(byte[] buffer, int offset, uint value)
    {
        buffer[offset] = (byte)value;
        buffer[offset + 1] = (byte)(value >> 8);
        buffer[offset + 2] = (byte)(value >> 16);
        buffer[offset + 3] = (byte)(value >> 24);
    }

    private static uint ReadU32(byte[] buffer, int offset) =>
        buffer[offset] | ((uint)buffer[offset + 1] << 8) | ((uint)buffer[offset + 2] << 16) | ((uint)buffer[offset + 3] << 24);

    private static ushort ReadU16(byte[] buffer, int offset) => (ushort)(buffer[offset] | (buffer[offset + 1] << 8));

    private static void Post(Conn conn, Queue<TransportEvent> inbox, Channel channel, byte[] payload) =>
        inbox.Enqueue(new TransportEvent(TransportEventKind.Data, conn.Id, channel, payload));

    private uint RandomNonZero()
    {
        uint value;
        do
        {
            value = (uint)RandomNumberGenerator.GetInt32(1, int.MaxValue);
        }
        while (_byToken.ContainsKey(value));

        return value;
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

    private Conn NewConn(SocketAddress? remote)
    {
        var conn = new Conn(new ConnectionId(++_lastId), remote);
        _byId.Add(conn.Id.Value, conn);
        _conns.Add(conn);
        return conn;
    }

    private void Remove(Conn conn)
    {
        conn.State = State.Ended;
        _byId.Remove(conn.Id.Value);
        _conns.Remove(conn);
        if (conn.Token != 0)
        {
            _byToken.Remove(conn.Token);
        }

        if (conn.Remote is not null && conn.Salt != 0)
        {
            _bySalt.Remove((conn.Remote, conn.Salt));
        }
    }

    private void End(Conn conn, string reason, long now)
    {
        if (conn.State is State.Open or State.Connecting)
        {
            _inbox.Enqueue(new TransportEvent(TransportEventKind.Disconnected, conn.Id, reason: reason));
        }

        if (conn.State == State.Open)
        {
            // Stay a little to acknowledge a retransmission of what the other end sent.
            conn.State = State.Lingering;
            conn.EndedAt = now;
            conn.InFlight.Clear();
            conn.Backlog.Clear();
            return;
        }

        Remove(conn);
    }

    private void Transmit(byte[] datagram, int length, SocketAddress to)
    {
        if (_socket is null || (_options.SimulatedLossRate > 0 && NextDouble() < _options.SimulatedLossRate))
        {
            return;
        }

        try
        {
            _socket.SendTo(datagram.AsSpan(0, length), SocketFlags.None, to);
        }
        catch (SocketException)
        {
            // A datagram the network refuses is a datagram it lost.
        }
    }

    private void SendConnect(Conn conn, long now)
    {
        var datagram = new byte[5];
        datagram[0] = KindConnect;
        WriteU32(datagram, 1, conn.Salt);
        conn.LastConnectSentAt = now;
        conn.LastSendAt = now;
        Transmit(datagram, datagram.Length, conn.Remote!);
    }

    private void SendAccept(Conn conn, long now)
    {
        var datagram = new byte[9];
        datagram[0] = KindAccept;
        WriteU32(datagram, 1, conn.Salt);
        WriteU32(datagram, 5, conn.Token);
        conn.LastSendAt = now;
        Transmit(datagram, datagram.Length, conn.Remote!);
    }

    private void Enqueue(Conn conn, Channel channel, ReadOnlySpan<byte> payload)
    {
        var now = Stopwatch.GetTimestamp();
        if (channel == Channel.UnreliableSequenced)
        {
            var datagram = new byte[UnreliableHeader + payload.Length];
            datagram[0] = KindUnreliable;
            WriteU32(datagram, 1, conn.Token);
            WriteU32(datagram, 5, ++conn.NextSequenced);
            payload.CopyTo(datagram.AsSpan(UnreliableHeader));
            conn.LastSendAt = now;
            Transmit(datagram, datagram.Length, conn.Remote!);
            return;
        }

        QueueReliable(conn, (byte)channel, payload);
        FillWindow(conn, now);
    }

    private void QueueReliable(Conn conn, byte channel, ReadOnlySpan<byte> payload)
    {
        var size = _options.MaxPacketSize;
        var pieces = Math.Max(1, (payload.Length + size - 1) / size);
        if (pieces > ushort.MaxValue)
        {
            throw new ArgumentOutOfRangeException(nameof(payload), "The payload is too large to cut into packets.");
        }

        var message = channel switch
        {
            (byte)Channel.ReliableOrdered => conn.NextOrdered++,
            (byte)Channel.ReliableUnordered => conn.NextUnordered++,
            _ => 0u,
        };
        for (var piece = 0; piece < pieces; piece++)
        {
            var offset = piece * size;
            var length = Math.Min(size, payload.Length - offset);
            var datagram = new byte[ReliableHeader + length];
            datagram[0] = KindReliable;
            WriteU32(datagram, 1, conn.Token);
            var seq = ++conn.NextPacketSeq;
            WriteU32(datagram, 5, seq);
            datagram[9] = channel;
            WriteU32(datagram, 10, message);
            datagram[14] = (byte)piece;
            datagram[15] = (byte)(piece >> 8);
            datagram[16] = (byte)pieces;
            datagram[17] = (byte)(pieces >> 8);
            payload.Slice(offset, length).CopyTo(datagram.AsSpan(ReliableHeader));
            conn.Backlog.Enqueue(new Outgoing(seq, datagram));
        }
    }

    private void FillWindow(Conn conn, long now)
    {
        while (conn.InFlight.Count < _options.SendWindow && conn.Backlog.TryDequeue(out var outgoing))
        {
            conn.InFlight.Add(outgoing.Seq, outgoing);
            outgoing.SentAt = now;
            conn.LastSendAt = now;
            Transmit(outgoing.Datagram, outgoing.Datagram.Length, conn.Remote!);
        }
    }

    private bool ReceiveAll(long now)
    {
        var received = false;
        for (var budget = 0; budget < 8192 && _socket is not null && _socket.Poll(0, SelectMode.SelectRead); budget++)
        {
            int length;
            try
            {
                length = _socket.ReceiveFrom(_receiveBuffer, SocketFlags.None, _receiveAddress!);
            }
            catch (SocketException)
            {
                continue;
            }

            received = true;
            Handle(length, now);
        }

        if (received)
        {
            foreach (var conn in _conns.ToArray())
            {
                FlushAcks(conn);
            }
        }

        return received;
    }

    private void Handle(int length, long now)
    {
        if (length < 1)
        {
            return;
        }

        var buffer = _receiveBuffer;
        switch (buffer[0])
        {
            case KindConnect when length >= 5 && _listening:
                HandleConnect(ReadU32(buffer, 1), now);
                break;
            case KindAccept when length >= 9 && !_listening:
                HandleAccept(ReadU32(buffer, 1), ReadU32(buffer, 5), now);
                break;
            case KindUnreliable when length >= UnreliableHeader:
                if (FindConn(ReadU32(buffer, 1)) is { } sequenced)
                {
                    sequenced.LastReceiveAt = now;
                    var seq = ReadU32(buffer, 5);
                    if (sequenced.State == State.Open && seq > sequenced.LastSequenced)
                    {
                        sequenced.LastSequenced = seq;
                        Post(sequenced, _inbox, Channel.UnreliableSequenced, buffer.AsSpan(UnreliableHeader, length - UnreliableHeader).ToArray());
                    }
                }

                break;
            case KindReliable when length >= ReliableHeader:
                if (FindConn(ReadU32(buffer, 1)) is { } reliable)
                {
                    reliable.LastReceiveAt = now;
                    HandleReliable(reliable, length);
                }

                break;
            case KindAck when length >= 7:
                if (FindConn(ReadU32(buffer, 1)) is { } acked)
                {
                    acked.LastReceiveAt = now;
                    var count = Math.Min(ReadU16(buffer, 5), (length - 7) / 4);
                    for (var i = 0; i < count; i++)
                    {
                        acked.InFlight.Remove(ReadU32(buffer, 7 + (i * 4)));
                    }

                    FillWindow(acked, now);
                }

                break;
            case KindPing when length >= 5:
                if (FindConn(ReadU32(buffer, 1)) is { } pinged)
                {
                    pinged.LastReceiveAt = now;
                }

                break;
        }
    }

    private Conn? FindConn(uint token)
    {
        if (_byToken.TryGetValue(token, out var conn) && conn.Remote!.Equals(_receiveAddress))
        {
            return conn;
        }

        return null;
    }

    private void HandleConnect(uint salt, long now)
    {
        var key = (_receiveAddress!, salt);
        if (!_bySalt.TryGetValue(key, out var conn))
        {
            var remote = Clone(_receiveAddress!);
            conn = NewConn(remote);
            conn.Salt = salt;
            conn.Token = RandomNonZero();
            conn.State = State.Open;
            conn.StartedAt = now;
            conn.LastReceiveAt = now;
            _byToken.Add(conn.Token, conn);
            _bySalt.Add((remote, salt), conn);
            _inbox.Enqueue(new TransportEvent(TransportEventKind.Connected, conn.Id));
        }

        conn.LastReceiveAt = now;
        SendAccept(conn, now);
    }

    private void HandleAccept(uint salt, uint token, long now)
    {
        foreach (var conn in _conns)
        {
            if (conn.State != State.Connecting || conn.Salt != salt || !conn.Remote!.Equals(_receiveAddress))
            {
                continue;
            }

            conn.Token = token;
            conn.State = State.Open;
            conn.LastReceiveAt = now;
            _byToken[token] = conn;
            _inbox.Enqueue(new TransportEvent(TransportEventKind.Connected, conn.Id));
            foreach (var (channel, payload) in conn.PendingSends)
            {
                Enqueue(conn, channel, payload);
            }

            conn.PendingSends.Clear();
            return;
        }
    }

    private void HandleReliable(Conn conn, int length)
    {
        var buffer = _receiveBuffer;
        var seq = ReadU32(buffer, 5);
        conn.AcksOwed.Add(seq);
        if (seq <= conn.Cumulative || conn.Received.Contains(seq) || seq > conn.Cumulative + 100000)
        {
            return;
        }

        conn.Received.Add(seq);
        while (conn.Received.Remove(conn.Cumulative + 1))
        {
            conn.Cumulative++;
        }

        var channel = buffer[9];
        var message = ReadU32(buffer, 10);
        var piece = ReadU16(buffer, 14);
        var pieces = ReadU16(buffer, 16);
        var payloadLength = length - ReliableHeader;
        if (channel == ChannelDisconnect)
        {
            conn.RemoteEndSeq = seq;
        }
        else if (conn.State == State.Open && pieces >= 1 && piece < pieces && channel is (byte)Channel.ReliableOrdered or (byte)Channel.ReliableUnordered)
        {
            Reassemble(conn, (Channel)channel, message, piece, pieces, buffer.AsSpan(ReliableHeader, payloadLength));
        }

        if (conn.RemoteEndSeq != 0 && conn.Cumulative >= conn.RemoteEndSeq && conn.State == State.Open)
        {
            End(conn, "the other end disconnected", Stopwatch.GetTimestamp());
        }
    }

    private void Reassemble(Conn conn, Channel channel, uint message, int piece, int pieces, ReadOnlySpan<byte> payload)
    {
        byte[] whole;
        if (pieces == 1)
        {
            whole = payload.ToArray();
        }
        else
        {
            var key = ((ulong)(byte)channel << 32) | message;
            if (!conn.Partial.TryGetValue(key, out var assembly))
            {
                assembly = new Assembly(pieces);
                conn.Partial.Add(key, assembly);
            }

            if (assembly.Pieces.Length != pieces || assembly.Pieces[piece] is not null)
            {
                return;
            }

            assembly.Pieces[piece] = payload.ToArray();
            assembly.Have++;
            assembly.Length += payload.Length;
            if (assembly.Have < pieces)
            {
                return;
            }

            conn.Partial.Remove(key);
            whole = new byte[assembly.Length];
            var offset = 0;
            foreach (var part in assembly.Pieces)
            {
                part!.CopyTo(whole, offset);
                offset += part.Length;
            }
        }

        if (channel == Channel.ReliableUnordered)
        {
            Post(conn, _inbox, channel, whole);
            return;
        }

        conn.OrderedReady[message] = whole;
        while (conn.OrderedReady.Remove(conn.NextOrderedDeliver, out var next))
        {
            conn.NextOrderedDeliver++;
            Post(conn, _inbox, Channel.ReliableOrdered, next);
        }
    }

    private void FlushAcks(Conn conn)
    {
        if (conn.AcksOwed.Count == 0 || conn.Token == 0)
        {
            conn.AcksOwed.Clear();
            return;
        }

        var sent = 0;
        while (sent < conn.AcksOwed.Count)
        {
            var count = Math.Min(MaxAcksPerDatagram, conn.AcksOwed.Count - sent);
            var datagram = new byte[7 + (count * 4)];
            datagram[0] = KindAck;
            WriteU32(datagram, 1, conn.Token);
            datagram[5] = (byte)count;
            datagram[6] = (byte)(count >> 8);
            for (var i = 0; i < count; i++)
            {
                WriteU32(datagram, 7 + (i * 4), conn.AcksOwed[sent + i]);
            }

            Transmit(datagram, datagram.Length, conn.Remote!);
            sent += count;
        }

        conn.AcksOwed.Clear();
    }

    /// <summary>Runs one Connection's timers; says whether it still has something in flight.</summary>
    private bool Tick(Conn conn, long now)
    {
        switch (conn.State)
        {
            case State.Connecting:
                if (now - conn.StartedAt >= _connectTimeoutTicks)
                {
                    End(conn, $"no Transport answered at '{conn.Address}'", now);
                    return false;
                }

                if (now - conn.LastConnectSentAt >= _connectRetryTicks)
                {
                    SendConnect(conn, now);
                }

                return true;

            case State.Open:
                if (now - conn.LastReceiveAt >= _idleTicks)
                {
                    End(conn, "the other end stopped answering", now);
                    return false;
                }

                Retransmit(conn, now);
                if (now - conn.LastSendAt >= _idleTicks / 3 && conn.Token != 0)
                {
                    var datagram = new byte[5];
                    datagram[0] = KindPing;
                    WriteU32(datagram, 1, conn.Token);
                    conn.LastSendAt = now;
                    Transmit(datagram, datagram.Length, conn.Remote!);
                }

                return conn.InFlight.Count > 0 || conn.Backlog.Count > 0;

            case State.Closing:
                // Our disconnect, and everything before it, must be acknowledged; the other end may be gone, so only for a while.
                Retransmit(conn, now);
                if ((conn.InFlight.Count == 0 && conn.Backlog.Count == 0) || now - conn.EndedAt >= s_linger)
                {
                    Remove(conn);
                    return false;
                }

                return true;

            case State.Lingering:
                if (now - conn.EndedAt >= s_linger)
                {
                    Remove(conn);
                }

                return false;
        }

        return false;
    }

    private void Retransmit(Conn conn, long now)
    {
        if (conn.InFlight.Count == 0)
        {
            return;
        }

        foreach (var outgoing in conn.InFlight.Values)
        {
            if (now - outgoing.SentAt >= _retransmitTicks)
            {
                outgoing.SentAt = now;
                conn.LastSendAt = now;
                Transmit(outgoing.Datagram, outgoing.Datagram.Length, conn.Remote!);
            }
        }
    }

    private enum State : byte
    {
        Connecting,
        Open,
        Closing,
        Lingering,
        Ended,
    }

    private sealed class Outgoing(uint seq, byte[] datagram)
    {
        public uint Seq { get; } = seq;

        public byte[] Datagram { get; } = datagram;

        public long SentAt { get; set; }
    }

    private sealed class Assembly(int pieces)
    {
        public byte[]?[] Pieces { get; } = new byte[pieces][];

        public int Have { get; set; }

        public int Length { get; set; }
    }

    private sealed class Conn(ConnectionId id, SocketAddress? remote)
    {
        public ConnectionId Id { get; } = id;

        public SocketAddress? Remote { get; } = remote;

        public string Address { get; set; } = string.Empty;

        public State State { get; set; }

        public uint Salt { get; set; }

        public uint Token { get; set; }

        public long StartedAt { get; set; }

        public long LastReceiveAt { get; set; }

        public long LastSendAt { get; set; }

        public long LastConnectSentAt { get; set; }

        public long EndedAt { get; set; }

        // Sending.
        public uint NextSequenced { get; set; }

        public uint NextPacketSeq { get; set; }

        public uint NextOrdered { get; set; }

        public uint NextUnordered { get; set; }

        public Queue<Outgoing> Backlog { get; } = new();

        public SortedDictionary<uint, Outgoing> InFlight { get; } = [];

        public List<(Channel Channel, byte[] Payload)> PendingSends { get; } = [];

        // Receiving.
        public uint LastSequenced { get; set; }

        public uint Cumulative { get; set; }

        public HashSet<uint> Received { get; } = [];

        public List<uint> AcksOwed { get; } = [];

        public uint RemoteEndSeq { get; set; }

        public uint NextOrderedDeliver { get; set; }

        public Dictionary<uint, byte[]> OrderedReady { get; } = [];

        public Dictionary<ulong, Assembly> Partial { get; } = [];
    }
}
