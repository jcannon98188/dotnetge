using System;

namespace DotNetGE.Net;

/// <summary>
/// A delivery guarantee a Connection offers (ADR 0005). A Transport may provide a stronger guarantee than the Channel asked for: a Transport that has only
/// one reliable ordered stream (a WebSocket) maps every Channel onto it.
/// </summary>
public enum Channel : byte
{
    /// <summary>A packet may be lost, but one that arrives is never older than one that arrived before it: a stale packet is dropped. For state that is superseded by the next one.</summary>
    UnreliableSequenced = 0,

    /// <summary>Every packet arrives, once, in the order it was sent. For the handshake and for messages whose order matters.</summary>
    ReliableOrdered = 1,

    /// <summary>Every packet arrives, once, in any order. For messages that must not be lost but do not depend on each other.</summary>
    ReliableUnordered = 2,
}

/// <summary>What a Transport can do, which a game may read (ADR 0005).</summary>
public readonly struct TransportCapabilities : IEquatable<TransportCapabilities>
{
    /// <summary>Describes a Transport.</summary>
    /// <param name="hasUnreliableChannel">True when <see cref="Channel.UnreliableSequenced"/> really can drop a packet; false when it is mapped onto a reliable stream.</param>
    /// <param name="hasUnorderedChannel">True when <see cref="Channel.ReliableUnordered"/> may deliver out of order; false when it is mapped onto an ordered stream.</param>
    /// <param name="maxPacketSize">The largest payload an unreliable packet may carry. A reliable send may be larger: the Transport splits it.</param>
    public TransportCapabilities(bool hasUnreliableChannel, bool hasUnorderedChannel, int maxPacketSize)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(maxPacketSize, 1);
        HasUnreliableChannel = hasUnreliableChannel;
        HasUnorderedChannel = hasUnorderedChannel;
        MaxPacketSize = maxPacketSize;
    }

    /// <summary>True when the unreliable Channel is really unreliable.</summary>
    public bool HasUnreliableChannel { get; }

    /// <summary>True when the unordered Channel is really unordered.</summary>
    public bool HasUnorderedChannel { get; }

    /// <summary>The largest payload of an unreliable packet in bytes.</summary>
    public int MaxPacketSize { get; }

    /// <inheritdoc />
    public bool Equals(TransportCapabilities other) =>
        HasUnreliableChannel == other.HasUnreliableChannel && HasUnorderedChannel == other.HasUnorderedChannel && MaxPacketSize == other.MaxPacketSize;

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is TransportCapabilities other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(HasUnreliableChannel, HasUnorderedChannel, MaxPacketSize);

    /// <summary>Equality.</summary>
    public static bool operator ==(TransportCapabilities left, TransportCapabilities right) => left.Equals(right);

    /// <summary>Inequality.</summary>
    public static bool operator !=(TransportCapabilities left, TransportCapabilities right) => !left.Equals(right);
}

/// <summary>One link between two Transports as one end of it sees it. Ids are local to the Transport that made them and are never reused by it.</summary>
public readonly struct ConnectionId : IEquatable<ConnectionId>
{
    /// <summary>Wraps a number; only a Transport makes meaningful ones.</summary>
    public ConnectionId(int value)
    {
        Value = value;
    }

    /// <summary>The number; zero is never a Connection.</summary>
    public int Value { get; }

    /// <summary>True for the default value, which is no Connection.</summary>
    public bool IsNone => Value == 0;

    /// <inheritdoc />
    public bool Equals(ConnectionId other) => Value == other.Value;

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is ConnectionId other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode() => Value;

    /// <inheritdoc />
    public override string ToString() => IsNone ? "Connection(none)" : $"Connection({Value})";

    /// <summary>Equality.</summary>
    public static bool operator ==(ConnectionId left, ConnectionId right) => left.Equals(right);

    /// <summary>Inequality.</summary>
    public static bool operator !=(ConnectionId left, ConnectionId right) => !left.Equals(right);
}

/// <summary>What a Transport reports.</summary>
public enum TransportEventKind : byte
{
    /// <summary>A Connection is open: the server end saw a client arrive, or the client end was accepted.</summary>
    Connected = 0,

    /// <summary>A Connection ended: the other end disconnected, the Transport refused or lost it. <see cref="TransportEvent.Reason"/> says why.</summary>
    Disconnected = 1,

    /// <summary>A packet arrived on <see cref="TransportEvent.Channel"/>.</summary>
    Data = 2,
}

/// <summary>One thing a Transport reports from <see cref="ITransport.TryReceive"/>.</summary>
public readonly struct TransportEvent
{
    /// <summary>Describes an event.</summary>
    public TransportEvent(TransportEventKind kind, ConnectionId connection, Channel channel = Channel.ReliableOrdered, ReadOnlyMemory<byte> payload = default, string reason = "")
    {
        Kind = kind;
        Connection = connection;
        Channel = channel;
        Payload = payload;
        Reason = reason;
    }

    /// <summary>What happened.</summary>
    public TransportEventKind Kind { get; }

    /// <summary>The Connection it happened on.</summary>
    public ConnectionId Connection { get; }

    /// <summary>The Channel a <see cref="TransportEventKind.Data"/> packet arrived on.</summary>
    public Channel Channel { get; }

    /// <summary>The bytes of a <see cref="TransportEventKind.Data"/> packet. They belong to the receiver.</summary>
    public ReadOnlyMemory<byte> Payload { get; }

    /// <summary>Why a Connection ended; empty otherwise.</summary>
    public string Reason { get; }
}

/// <summary>
/// The Transport SPI (ADR 0005, ADR 0030): connections between a Server and its Clients and packets over three Channels, nothing about what the packets mean.
/// A Transport has no clock of its own in this interface: it makes progress when its owner polls it, so an in-process Transport is deterministic and a socket
/// Transport reads its socket inside <see cref="TryReceive"/>. One Transport object is either a listening end that accepts many Connections or a connecting end
/// that opens them, and a Connection is bound to one World by whoever uses it. The Transport Conformance Suite (<c>DotNetGE.Conformance.Net</c>) is the contract.
/// </summary>
public interface ITransport : IDisposable
{
    /// <summary>What this Transport can do.</summary>
    TransportCapabilities Capabilities { get; }

    /// <summary>Starts accepting Connections at <paramref name="address"/>. Each arriving client is reported as <see cref="TransportEventKind.Connected"/>.</summary>
    /// <exception cref="InvalidOperationException">This Transport is already listening or has connected, or the address is taken.</exception>
    void Listen(string address);

    /// <summary>Opens a Connection to the Transport listening at <paramref name="address"/>. The outcome arrives as an event: <see cref="TransportEventKind.Connected"/>, or <see cref="TransportEventKind.Disconnected"/> when nobody listens there.</summary>
    /// <returns>The id the Connection has on this end.</returns>
    ConnectionId Connect(string address);

    /// <summary>Sends <paramref name="payload"/> on <paramref name="channel"/>; the bytes are copied. Sending on a Connection that has ended does nothing.</summary>
    /// <exception cref="ArgumentOutOfRangeException">An unreliable payload is larger than <see cref="TransportCapabilities.MaxPacketSize"/>.</exception>
    /// <exception cref="ArgumentException">The Connection is not one of this Transport's.</exception>
    void Send(ConnectionId connection, Channel channel, ReadOnlySpan<byte> payload);

    /// <summary>Ends a Connection. Packets already sent on a reliable Channel still arrive before the other end sees it end. Disconnecting a Connection that has ended does nothing.</summary>
    void Disconnect(ConnectionId connection);

    /// <summary>Takes the next thing that happened, if anything did. Events of one Connection come in the order the Channels delivered them.</summary>
    bool TryReceive(out TransportEvent transportEvent);
}
