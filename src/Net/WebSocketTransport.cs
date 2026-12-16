using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace DotNetGE.Net;

/// <summary>What a <see cref="WebSocketTransport"/> does about size and time (ADR 0005). The defaults suit the internet.</summary>
public sealed class WebSocketTransportOptions
{
    private int _maxPacketSize = 1200;
    private int _maxMessageSize = 1 << 24;
    private TimeSpan _connectTimeout = TimeSpan.FromSeconds(5);
    private TimeSpan _keepAliveInterval = TimeSpan.FromSeconds(20);

    /// <summary>
    /// The largest payload of an <see cref="Channel.UnreliableSequenced"/> packet. A WebSocket has no unreliable Channel, so this only keeps a game honest: what fits here
    /// fits in one datagram of the UDP Transport as well. The default is 1200 bytes.
    /// </summary>
    public int MaxPacketSize
    {
        get => _maxPacketSize;
        set
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(value, 1);
            _maxPacketSize = value;
        }
    }

    /// <summary>The largest message a Connection accepts; a larger one ends the Connection. The default is 16 MiB.</summary>
    public int MaxMessageSize
    {
        get => _maxMessageSize;
        set
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(value, 1);
            _maxMessageSize = value;
        }
    }

    /// <summary>How long opening a Connection may take, handshake included; the default is 5 seconds.</summary>
    public TimeSpan ConnectTimeout
    {
        get => _connectTimeout;
        set
        {
            ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(value, TimeSpan.Zero);
            _connectTimeout = value;
        }
    }

    /// <summary>How often a listening Transport pings an idle Connection to notice that the other end is gone; the default is 20 seconds. A connecting Transport leaves this to the platform.</summary>
    public TimeSpan KeepAliveInterval
    {
        get => _keepAliveInterval;
        set
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(value, TimeSpan.Zero);
            _keepAliveInterval = value;
        }
    }
}

/// <summary>
/// The WebSocket Transport (ADR 0005): every Channel mapped onto the one reliable ordered stream of a WebSocket, so it is the Transport a browser can use and the
/// one to fall back on where UDP cannot get through. Each packet is one binary message, a byte for the Channel followed by the payload, so a Connection tells the
/// Channels apart even though they all behave as <see cref="Channel.ReliableOrdered"/> here; <see cref="TransportCapabilities"/> says so. Addresses look like
/// <c>ws://host:port/path</c> (<c>wss://</c> to connect through TLS).
/// </summary>
/// <remarks>
/// A client connects with <see cref="ClientWebSocket"/>, which a browser provides as well. A listening Transport is a small HTTP server of its own on a
/// <see cref="TcpListener"/> that answers the upgrade request and speaks WebSocket from then on, so it works only where sockets can be opened: not in a browser, and
/// without TLS. The work runs on the thread pool (on the event loop in a browser) and is handed to the caller through <see cref="TryReceive"/>, which is safe to
/// call from the thread that owns the Transport.
/// </remarks>
public sealed class WebSocketTransport : ITransport
{
    private const string HandshakeGuid = "258EAFA5-E914-47DA-95CA-C5AB0DC85B11";
    private const int MaxHandshakeBytes = 16 * 1024;

    private readonly WebSocketTransportOptions _options;
    private readonly ConcurrentQueue<TransportEvent> _inbox = new();
    private readonly ConcurrentDictionary<int, Link> _links = new();
    private readonly CancellationTokenSource _lifetime = new();
    private TcpListener? _listener;
    private string _path = "/";
    private int _lastId;
    private int _activity;
    private int _seenActivity;
    private int _pending;
    private bool _connected;
    private volatile bool _disposed;

    /// <summary>Makes a WebSocket Transport; nothing is opened until <see cref="Listen"/> or <see cref="Connect"/>.</summary>
    /// <param name="options">Sizes and timeouts; null means the defaults. They are read once, here.</param>
    public WebSocketTransport(WebSocketTransportOptions? options = null)
    {
        options ??= new WebSocketTransportOptions();
        _options = new WebSocketTransportOptions
        {
            MaxPacketSize = options.MaxPacketSize,
            MaxMessageSize = options.MaxMessageSize,
            ConnectTimeout = options.ConnectTimeout,
            KeepAliveInterval = options.KeepAliveInterval,
        };
    }

    /// <inheritdoc />
    public TransportCapabilities Capabilities => new(hasUnreliableChannel: false, hasUnorderedChannel: false, _options.MaxPacketSize);

    /// <inheritdoc />
    public void Listen(string address)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_listener is not null || _connected)
        {
            throw new InvalidOperationException("This Transport already listens or has connected.");
        }

        ArgumentException.ThrowIfNullOrEmpty(address);
        if (!Uri.TryCreate(address, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeWs)
        {
            throw new ArgumentException($"'{address}' cannot be listened at; expected ws://host:port/path (a listening Transport does not do TLS).", nameof(address));
        }

        var ip = ResolveHost(uri.Host);
        var listener = new TcpListener(ip, uri.Port);
        if (OperatingSystem.IsWindows())
        {
            listener.ExclusiveAddressUse = true;
        }

        try
        {
            listener.Start();
        }
        catch (SocketException exception)
        {
            throw new InvalidOperationException($"Cannot listen at '{address}': {exception.Message}", exception);
        }

        _listener = listener;
        _path = uri.AbsolutePath;
        _ = AcceptLoopAsync(listener);
    }

    /// <inheritdoc />
    public ConnectionId Connect(string address)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentException.ThrowIfNullOrEmpty(address);
        if (_listener is not null)
        {
            throw new InvalidOperationException("A listening Transport does not connect.");
        }

        if (!Uri.TryCreate(address, UriKind.Absolute, out var uri) || (uri.Scheme != Uri.UriSchemeWs && uri.Scheme != Uri.UriSchemeWss))
        {
            throw new ArgumentException($"'{address}' is not a WebSocket address; expected ws://host:port/path.", nameof(address));
        }

        _connected = true;
        var link = new Link(Interlocked.Increment(ref _lastId));
        _links[link.Id] = link;
        Interlocked.Increment(ref _pending);
        _ = ConnectAsync(link, uri);
        return new ConnectionId(link.Id);
    }

    /// <inheritdoc />
    public void Send(ConnectionId connection, Channel channel, ReadOnlySpan<byte> payload)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (connection.Value < 1 || connection.Value > Volatile.Read(ref _lastId))
        {
            throw new ArgumentException($"{connection} is not a Connection of this Transport.", nameof(connection));
        }

        if (channel == Channel.UnreliableSequenced)
        {
            ArgumentOutOfRangeException.ThrowIfGreaterThan(payload.Length, _options.MaxPacketSize, nameof(payload));
        }

        if (!_links.TryGetValue(connection.Value, out var link) || link.LocalClosed)
        {
            return;
        }

        var message = new byte[payload.Length + 1];
        message[0] = (byte)channel;
        payload.CopyTo(message.AsSpan(1));
        Enqueue(link, message);
    }

    /// <inheritdoc />
    public void Disconnect(ConnectionId connection)
    {
        if (_disposed || !_links.TryGetValue(connection.Value, out var link) || link.LocalClosed)
        {
            return;
        }

        link.LocalClosed = true;
        if (!link.Ready)
        {
            // Still connecting: nothing to say to the other end.
            link.Abandon();
            return;
        }

        // The close goes out after every packet queued before it.
        Enqueue(link, null);
    }

    /// <inheritdoc />
    public bool TryReceive(out TransportEvent transportEvent) => _inbox.TryDequeue(out transportEvent);

    /// <summary>
    /// Says whether this Transport has been doing anything since the last call or still has a Connection being opened. The work itself happens on its own, so this is
    /// only for a caller that wants to know when the network has gone quiet.
    /// </summary>
    public bool Poll()
    {
        var activity = Volatile.Read(ref _activity);
        var busy = activity != _seenActivity || Volatile.Read(ref _pending) > 0;
        _seenActivity = activity;
        return busy;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _lifetime.Cancel();
        _listener?.Stop();
        foreach (var link in _links.Values)
        {
            link.LocalClosed = true;
            link.Abandon();
        }

        _links.Clear();
        _inbox.Clear();
        _lifetime.Dispose();
    }

    private static IPAddress ResolveHost(string host)
    {
        if (host is "" or "*" or "+")
        {
            return IPAddress.Any;
        }

        if (IPAddress.TryParse(host, out var ip))
        {
            return ip;
        }

        if (host.Equals("localhost", StringComparison.OrdinalIgnoreCase))
        {
            return IPAddress.Loopback;
        }

        var addresses = Dns.GetHostAddresses(host);
        foreach (var candidate in addresses)
        {
            if (candidate.AddressFamily == AddressFamily.InterNetwork)
            {
                return candidate;
            }
        }

        return addresses[0];
    }

    private static string DescribeFailure(Exception exception)
    {
        var inner = exception;
        while (inner.InnerException is not null)
        {
            inner = inner.InnerException;
        }

        return inner.Message.Length > 0 ? inner.Message : "an unknown error";
    }

    private void Touch() => Interlocked.Increment(ref _activity);

    private void Post(TransportEvent transportEvent)
    {
        if (!_disposed)
        {
            Touch();
            _inbox.Enqueue(transportEvent);
        }
    }

    private void Enqueue(Link link, byte[]? message)
    {
        var start = false;
        lock (link.Gate)
        {
            link.Outbox.Enqueue(message);
            if (link.Ready && !link.Sending)
            {
                link.Sending = true;
                start = true;
            }
        }

        if (start)
        {
            _ = SendLoopAsync(link);
        }
    }

    /// <summary>Ends a Connection from this side for a reason the other end does not know; reports it unless the game itself disconnected.</summary>
    private void Fail(Link link, string reason)
    {
        if (Interlocked.Exchange(ref link.Reported, 1) == 0 && !link.LocalClosed)
        {
            Post(new TransportEvent(TransportEventKind.Disconnected, new ConnectionId(link.Id), reason: reason));
        }

        link.Abandon();
        _links.TryRemove(link.Id, out _);
        Touch();
    }

    private async Task ConnectAsync(Link link, Uri uri)
    {
        var socket = new ClientWebSocket();
        try
        {
            link.Attach(socket, null);
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token, link.Token);
            timeout.CancelAfter(_options.ConnectTimeout);
            await socket.ConnectAsync(uri, timeout.Token).ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            Interlocked.Decrement(ref _pending);
            Fail(link, $"could not connect to '{uri}': {DescribeFailure(exception)}");
            return;
        }

        Interlocked.Decrement(ref _pending);
        if (link.LocalClosed || _disposed)
        {
            link.Abandon();
            return;
        }

        link.MarkReady();
        Post(new TransportEvent(TransportEventKind.Connected, new ConnectionId(link.Id)));
        Enqueue(link, Link.Wake);
        await ReceiveLoopAsync(link).ConfigureAwait(false);
    }

    private async Task AcceptLoopAsync(TcpListener listener)
    {
        while (!_disposed)
        {
            TcpClient client;
            try
            {
                client = await listener.AcceptTcpClientAsync(_lifetime.Token).ConfigureAwait(false);
            }
            catch (Exception)
            {
                return;
            }

            _ = ServeAsync(client);
        }
    }

    private async Task ServeAsync(TcpClient client)
    {
        try
        {
            client.NoDelay = true;
            var stream = client.GetStream();
            using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token))
            {
                timeout.CancelAfter(_options.ConnectTimeout);
                if (!await HandshakeAsync(stream, timeout.Token).ConfigureAwait(false))
                {
                    client.Dispose();
                    return;
                }
            }

            var socket = WebSocket.CreateFromStream(stream, new WebSocketCreationOptions { IsServer = true, KeepAliveInterval = _options.KeepAliveInterval });
            var link = new Link(Interlocked.Increment(ref _lastId));
            link.Attach(socket, client);
            _links[link.Id] = link;
            link.MarkReady();
            Post(new TransportEvent(TransportEventKind.Connected, new ConnectionId(link.Id)));
            await ReceiveLoopAsync(link).ConfigureAwait(false);
        }
        catch (Exception)
        {
            client.Dispose();
        }
    }

    /// <summary>Reads the HTTP upgrade request and answers it; says whether the Connection is now a WebSocket.</summary>
    private async Task<bool> HandshakeAsync(NetworkStream stream, CancellationToken token)
    {
        var buffer = new byte[MaxHandshakeBytes];
        var length = 0;
        while (true)
        {
            if (length == buffer.Length)
            {
                return false;
            }

            var read = await stream.ReadAsync(buffer.AsMemory(length), token).ConfigureAwait(false);
            if (read == 0)
            {
                return false;
            }

            length += read;
            if (Encoding.ASCII.GetString(buffer, 0, length).Contains("\r\n\r\n", StringComparison.Ordinal))
            {
                break;
            }
        }

        var lines = Encoding.ASCII.GetString(buffer, 0, length).Split("\r\n");
        var request = lines[0].Split(' ');
        string? key = null;
        var upgrade = false;
        var version = string.Empty;
        for (var i = 1; i < lines.Length && lines[i].Length > 0; i++)
        {
            var colon = lines[i].IndexOf(':', StringComparison.Ordinal);
            if (colon <= 0)
            {
                continue;
            }

            var name = lines[i][..colon].Trim();
            var value = lines[i][(colon + 1)..].Trim();
            if (name.Equals("Sec-WebSocket-Key", StringComparison.OrdinalIgnoreCase))
            {
                key = value;
            }
            else if (name.Equals("Upgrade", StringComparison.OrdinalIgnoreCase))
            {
                upgrade = value.Equals("websocket", StringComparison.OrdinalIgnoreCase);
            }
            else if (name.Equals("Sec-WebSocket-Version", StringComparison.OrdinalIgnoreCase))
            {
                version = value;
            }
        }

        var target = request.Length > 1 ? request[1] : string.Empty;
        var query = target.IndexOf('?', StringComparison.Ordinal);
        var path = query >= 0 ? target[..query] : target;
        var good = request.Length == 3 && request[0] == "GET" && upgrade && key is not null && version == "13" && (path == _path || (path.Length == 0 && _path == "/"));
        if (!good)
        {
            await stream.WriteAsync("HTTP/1.1 400 Bad Request\r\nConnection: close\r\nContent-Length: 0\r\n\r\n"u8.ToArray(), token).ConfigureAwait(false);
            return false;
        }

        // SHA-1 here is the opening handshake of RFC 6455, which says to use it, and protects nothing.
#pragma warning disable CA5350
        var accept = Convert.ToBase64String(SHA1.HashData(Encoding.ASCII.GetBytes(key + HandshakeGuid)));
#pragma warning restore CA5350
        var response = "HTTP/1.1 101 Switching Protocols\r\nUpgrade: websocket\r\nConnection: Upgrade\r\nSec-WebSocket-Accept: " + accept + "\r\n\r\n";
        await stream.WriteAsync(Encoding.ASCII.GetBytes(response), token).ConfigureAwait(false);
        return true;
    }

    private async Task SendLoopAsync(Link link)
    {
        var socket = link.Socket!;
        try
        {
            while (true)
            {
                byte[]? message;
                lock (link.Gate)
                {
                    if (!link.Outbox.TryDequeue(out message))
                    {
                        link.Sending = false;
                        return;
                    }
                }

                if (ReferenceEquals(message, Link.Wake))
                {
                    continue;
                }

                if (message is null)
                {
                    await socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "disconnect", CancellationToken.None).ConfigureAwait(false);

                    // The other end answers with its own close; do not wait for ever for one that never comes.
                    link.CloseAfter(TimeSpan.FromSeconds(5));
                    Touch();
                    continue;
                }

                await socket.SendAsync(message.AsMemory(), WebSocketMessageType.Binary, true, link.Token).ConfigureAwait(false);
                Touch();
            }
        }
        catch (Exception exception)
        {
            Fail(link, $"the Connection broke while sending: {DescribeFailure(exception)}");
        }
    }

    private async Task ReceiveLoopAsync(Link link)
    {
        var socket = link.Socket!;
        var chunk = new byte[16 * 1024];
        var message = new List<byte>();
        try
        {
            while (true)
            {
                var result = await socket.ReceiveAsync(chunk.AsMemory(), link.Token).ConfigureAwait(false);
                Touch();
                if (result.MessageType == WebSocketMessageType.Close)
                {
                    if (Interlocked.Exchange(ref link.Reported, 1) == 0 && !link.LocalClosed)
                    {
                        Post(new TransportEvent(TransportEventKind.Disconnected, new ConnectionId(link.Id), reason: "the other end disconnected"));
                    }

                    if (socket.State == WebSocketState.CloseReceived)
                    {
                        await socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "disconnect", CancellationToken.None).ConfigureAwait(false);
                    }

                    break;
                }

                for (var i = 0; i < result.Count; i++)
                {
                    message.Add(chunk[i]);
                }

                if (message.Count > _options.MaxMessageSize)
                {
                    Fail(link, "the other end sent a message that is too large");
                    return;
                }

                if (result.EndOfMessage)
                {
                    Deliver(link, message);
                    message.Clear();
                }
            }
        }
        catch (Exception exception)
        {
            Fail(link, $"the Connection broke: {DescribeFailure(exception)}");
            return;
        }

        link.Abandon();
        _links.TryRemove(link.Id, out _);
    }

    private void Deliver(Link link, List<byte> message)
    {
        if (message.Count < 1 || message[0] > (byte)Channel.ReliableUnordered || link.LocalClosed)
        {
            return;
        }

        var payload = new byte[message.Count - 1];
        message.CopyTo(1, payload, 0, payload.Length);
        Post(new TransportEvent(TransportEventKind.Data, new ConnectionId(link.Id), (Channel)message[0], payload));
    }

    /// <summary>One Connection: its WebSocket, what waits to be sent, and the flags that decide what is reported.</summary>
    private sealed class Link(int id)
    {
        /// <summary>A marker in the outbox that only makes the send loop look again.</summary>
        public static readonly byte[] Wake = [];

        private readonly CancellationTokenSource _cancel = new();
        private TcpClient? _client;

        public int Id { get; } = id;

        public object Gate { get; } = new();

        public Queue<byte[]?> Outbox { get; } = new();

        public WebSocket? Socket { get; private set; }

        public CancellationToken Token => _cancel.Token;

        public bool Ready { get; private set; }

        public bool Sending { get; set; }

        public volatile bool LocalClosed;

        public int Reported;

        public void Attach(WebSocket socket, TcpClient? client)
        {
            _client = client;
            Socket = socket;
        }

        public void MarkReady()
        {
            lock (Gate)
            {
                Ready = true;
            }
        }

        public void CloseAfter(TimeSpan delay) => _cancel.CancelAfter(delay);

        /// <summary>Gives up the Connection now, without a closing handshake.</summary>
        public void Abandon()
        {
            try
            {
                _cancel.Cancel();
            }
            catch (ObjectDisposedException)
            {
                // Already gone.
            }

            Socket?.Abort();
            Socket?.Dispose();
            _client?.Dispose();
        }
    }
}
