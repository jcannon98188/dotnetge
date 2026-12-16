using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using DotNetGE.Ecs;
using DotNetGE.Hosting;
using DotNetGE.Scenes;
using DotNetGE.Systems;

namespace DotNetGE.Net;

/// <summary>The kinds of packet the replication protocol sends. The first byte of every payload.</summary>
internal static class NetPacket
{
    /// <summary>Client to Server, reliable: the build, the schema and the protocol the Client was built for.</summary>
    public const byte Hello = 1;

    /// <summary>Server to Client, reliable: the Client may join. Carries the Server's tick and send interval.</summary>
    public const byte Welcome = 2;

    /// <summary>Server to Client, reliable: the Client may not join, and why.</summary>
    public const byte Reject = 3;

    /// <summary>Server to Client: a state message, a delta against a baseline the Client has acknowledged (or the empty baseline).</summary>
    public const byte State = 4;

    /// <summary>Client to Server, unreliable: the newest state the Client applied. Also the Client's keep-alive.</summary>
    public const byte Ack = 5;

    /// <summary>Either way, on the Channel the sender chose: a <see cref="NetMessageAttribute"/> message.</summary>
    public const byte Message = 6;

    /// <summary>Client to Server, reliable: the input Components of the Client's Predicted Entities for one tick of the Client's own Fixed Update count.</summary>
    public const byte Input = 7;

    /// <summary>"DNGE".</summary>
    public const uint Magic = 0x45474E44;
}

/// <summary>What a Server needs to know before it accepts Clients.</summary>
public sealed class NetworkServerOptions
{
    /// <summary>The build id of the game's content (ADR 0017). A Client that sends another one is rejected: Replication carries Asset Ids that only mean the same thing between identical builds.</summary>
    public ulong BuildId { get; set; }

    /// <summary>The game's Components (for generated Components, <c>GeneratedComponents.All</c>); the ones marked <see cref="ReplicatedAttribute"/> are replicated. A Client must be created with the same list.</summary>
    public IReadOnlyList<ComponentDescriptor>? Components { get; set; }

    /// <summary>The game's network messages (for generated ones, <c>GeneratedNetMessages.All</c>). A Client must be created with the same list.</summary>
    public IReadOnlyList<NetMessageDescriptor>? Messages { get; set; }

    /// <summary>How many Fixed Updates pass between two states sent to one Client; 2 by default, which is 30 Hz at the default 60 Hz (ADR 0005). <see cref="NetworkServer.SetSendInterval"/> changes it for one Client.</summary>
    public int SendInterval { get; set; } = 2;

    /// <summary>How long a Client may stay silent before the Server drops it and forgets what it knew; 10 seconds by default. Time is the Game's Frame timestamps, so a Server that was suspended counts the suspension too.</summary>
    public TimeSpan Timeout { get; set; } = TimeSpan.FromSeconds(10);

    /// <summary>How many states a Client may leave unacknowledged before the Server stops keeping them; 64 by default. The newest acknowledged one is always kept.</summary>
    public int MaxUnackedStates { get; set; } = 64;

    /// <summary>
    /// The input Components (plain, not replicated, no Entity or text fields) that Clients send for the Entities they own (<see cref="NetworkServer.SetOwner"/>). The Server writes one tick of a Client's input to its Entity at the start of each Fixed Update.
    /// A Client must be created with the same list.
    /// </summary>
    public IReadOnlyList<ComponentDescriptor>? InputComponents { get; set; }

    /// <summary>How many ticks of input the Server holds for one Client waiting to be applied, one per Fixed Update; 64 by default. Input beyond it is dropped.</summary>
    public int MaxQueuedInputs { get; set; } = 64;

    /// <summary>
    /// How many ticks of replicated state the Server keeps for lag compensation (<see cref="NetworkServer.LagCompensation"/>), the longest it can rewind; 0 (the default) keeps none.
    /// 30 is half a second at the default 60 Hz.
    /// </summary>
    public int LagCompensationTicks { get; set; }
}

/// <summary>
/// The Server end of Replication (ADR 0005): it accepts Clients over a <see cref="ITransport"/>, checks the handshake, and every few Fixed Updates sends each Client the replicated state of its World as a
/// delta against the last state that Client acknowledged (a joining Client's baseline is empty, so full state is the same encoder). It is also where <see cref="NetMessageAttribute"/> messages arrive and leave.
/// Create it, <see cref="Attach"/> it to the Server's <see cref="Game"/> and add <see cref="Systems"/> to that Game's Systems.
/// </summary>
public sealed class NetworkServer : IDisposable, IEntityMap
{
    private readonly ITransport _transport;
    private readonly NetworkServerOptions _options;
    private readonly ReplicationSchema _schema;
    private readonly Dictionary<int, Peer> _peers = [];
    private readonly Dictionary<ulong, List<(ConnectionId From, long Tick, byte[] Bytes)>> _inbox = [];
    private readonly StateCapture _capture;
    private readonly Dictionary<Entity, ConnectionId> _owners = [];
    private readonly WireWriter _writer = new(1024);
    private TimeService? _time;
    private World? _world;
    private StateSnapshot? _lastCapture;
    private bool _disposed;

    /// <summary>Creates a Server that talks over <paramref name="transport"/>.</summary>
    public NetworkServer(ITransport transport, NetworkServerOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(transport);
        _transport = transport;
        _options = options ?? new NetworkServerOptions();
        ArgumentOutOfRangeException.ThrowIfLessThan(_options.SendInterval, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(_options.MaxQueuedInputs, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(_options.LagCompensationTicks, 0);
        _schema = new ReplicationSchema(_options.Components, _options.Messages, _options.InputComponents);
        Allocator = new NetworkIdAllocator();
        _capture = new StateCapture(_schema, Allocator, this);
        var systems = new List<SystemDescriptor>
        {
            new("DotNetGE.Net.NetworkServer.Receive", Phase.Input, (world, _) => Receive(world), isExclusive: true),
        };
        if (_schema.Inputs.Length > 0)
        {
            systems.Add(new SystemDescriptor("DotNetGE.Net.NetworkServer.ApplyInput", Phase.FixedUpdate, (world, _) => ApplyInput(world), isExclusive: true));
        }

        if (_options.LagCompensationTicks > 0)
        {
            LagCompensation = new LagCompensation(_schema, this, _options.LagCompensationTicks);

            // It only reads, and says what: it runs before the Systems of the game that change replicated state, in the order they were added, and does not stamp Change Versions the way an Exclusive System would.
            var reads = new List<ComponentDescriptor>(_schema.Components) { NetworkId.Descriptor };
            systems.Add(new SystemDescriptor("DotNetGE.Net.NetworkServer.RecordHistory", Phase.FixedUpdate, (world, _) => RecordHistory(world), reads: reads));
        }

        systems.Add(new SystemDescriptor("DotNetGE.Net.NetworkServer.Send", Phase.Update, (world, _) => Send(world), isExclusive: true));
        Systems = systems;
    }

    /// <summary>Gives Entities their Network Ids. It is set on the World's Scene spawner by <see cref="Attach"/>.</summary>
    public NetworkIdAllocator Allocator { get; }

    /// <summary>
    /// The Systems that run the Server: receive in the Input Phase (so a Frame's Fixed Updates see what Clients sent), apply Client input at the start of the Fixed Update Phase (only when <see cref="NetworkServerOptions.InputComponents"/> is set),
    /// and send in the Update Phase (so a state holds the Frame's last Fixed Update). Add them to the Server Game's Systems before the game's own, so the input is in place when the game's Fixed Update Systems read it.
    /// </summary>
    public IReadOnlyList<SystemDescriptor> Systems { get; }

    /// <summary>
    /// The history of replicated state for lag compensation, or null when <see cref="NetworkServerOptions.LagCompensationTicks"/> is 0. It is recorded at the start of every Fixed Update (the state the tick before left)
    /// and at the end of every Frame, so every tick a Client can name, including the <see cref="NetworkClient.LastServerTick"/> of a state it was sent, can be asked for.
    /// </summary>
    public LagCompensation? LagCompensation { get; }

    /// <summary>A hash of the Components and messages this Server replicates; a Client with another one is rejected.</summary>
    public ulong SchemaHash => _schema.Hash;

    /// <summary>The Server's network clock: the Fixed Update tick of the latest Frame (ADR 0005).</summary>
    public long Tick => _time?.FixedUpdateCount ?? 0;

    /// <summary>What the transport can do, which a game may read.</summary>
    public TransportCapabilities Capabilities => _transport.Capabilities;

    /// <summary>How many state messages were sent.</summary>
    public long StatesSent { get; private set; }

    /// <summary>How many of them were sent on the reliable Channel because they did not fit in a packet.</summary>
    public long ReliableStatesSent { get; private set; }

    /// <summary>How many payload bytes state messages took.</summary>
    public long StateBytesSent { get; private set; }

    /// <summary>The Clients that have joined.</summary>
    public IReadOnlyList<ConnectionId> Clients
    {
        get
        {
            var list = new List<ConnectionId>();
            foreach (var peer in _peers.Values)
            {
                if (peer.Joined)
                {
                    list.Add(peer.Id);
                }
            }

            list.Sort((a, b) => a.Value.CompareTo(b.Value));
            return list;
        }
    }

    /// <summary>Decides, for one Client, whether an Entity is sent to it (interest management, ADR 0005); null sends everything. Called every time a state is built, so keep it cheap.</summary>
    public Func<ConnectionId, Entity, bool>? RelevanceFilter { get; set; }

    /// <summary>Raised when a Client has passed the handshake. The Client is in <see cref="Clients"/> and gets its first state at the next send.</summary>
    public event Action<ConnectionId>? ClientJoined;

    /// <summary>Raised when a joined Client is gone, with the reason.</summary>
    public event Action<ConnectionId, string>? ClientLeft;

    /// <summary>Raised when a Client was refused at the handshake, with the reason it was sent.</summary>
    public event Action<ConnectionId, string>? ClientRejected;

    /// <summary>Starts accepting Clients at <paramref name="address"/> on the Transport.</summary>
    public void Listen(string address) => _transport.Listen(address);

    /// <summary>
    /// Binds the Server to <paramref name="game"/>: the network clock reads its Fixed Update count and its Frame timestamps, and the World (the Game's default World unless <paramref name="world"/> is given)
    /// becomes a <see cref="SceneRole.Server"/> World whose Scenes get Network Ids from <see cref="Allocator"/>.
    /// </summary>
    public void Attach(Game game, World? world = null)
    {
        ArgumentNullException.ThrowIfNull(game);
        _time = game.Services.Get<TimeService>();
        Bind(world ?? game.World);
    }

    /// <summary>Gives <paramref name="entity"/> a Network Id so it replicates even before the next send; an Entity that has a replicated Component gets one then anyway.</summary>
    public void Assign(Entity entity)
    {
        Allocator.Assign(_world ?? throw new InvalidOperationException("Attach the Server to its Game first."), entity);
    }

    /// <summary>Sets how many Fixed Updates pass between two states sent to <paramref name="client"/>, for example a larger number for a Client on a slow link (ADR 0005).</summary>
    public void SetSendInterval(ConnectionId client, int ticks)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(ticks, 1);
        if (_peers.TryGetValue(client.Value, out var peer))
        {
            peer.SendInterval = ticks;
            if (peer.Joined)
            {
                SendWelcome(peer, Tick);
            }
        }
    }

    /// <summary>Makes <paramref name="client"/> the owner of <paramref name="entity"/>: input the Client sends for the Entity (see <see cref="NetworkServerOptions.InputComponents"/>) is applied to it, and only that Client's. The ownership ends when the Client leaves.</summary>
    public void SetOwner(Entity entity, ConnectionId client) => _owners[entity] = client;

    /// <summary>Ends the ownership of <paramref name="entity"/>; it no longer takes input from anyone.</summary>
    public void ClearOwner(Entity entity) => _owners.Remove(entity);

    /// <summary>Finds the Client that owns <paramref name="entity"/>.</summary>
    public bool TryGetOwner(Entity entity, out ConnectionId client) => _owners.TryGetValue(entity, out client);

    /// <summary>The newest input tick of <paramref name="client"/> (in the Client's own Fixed Update count) the Server has applied; 0 before the first. States tell the Client this so it knows where to re-run from.</summary>
    public long AppliedInputTick(ConnectionId client) => _peers.TryGetValue(client.Value, out var peer) ? peer.AppliedInput : 0;

    /// <summary>Drops a Client now.</summary>
    public void Disconnect(ConnectionId client, string reason = "disconnected by the Server") => Drop(client.Value, reason, tell: true);

    /// <summary>Sends <paramref name="message"/> to one joined Client. Returns false when it is not joined. Entity fields are sent as Network Ids.</summary>
    /// <exception cref="ArgumentException">The message is not in the <see cref="NetworkServerOptions.Messages"/> this Server was created with.</exception>
    /// <exception cref="ArgumentOutOfRangeException">It is sent unreliably and does not fit in a packet.</exception>
    public bool Send<T>(ConnectionId client, in T message, Channel channel = Channel.ReliableOrdered)
        where T : unmanaged, INetMessage
    {
        if (!_peers.TryGetValue(client.Value, out var peer) || !peer.Joined)
        {
            return false;
        }

        _transport.Send(peer.Id, channel, MessageCodec.Encode(_schema, in message, this));
        return true;
    }

    /// <summary>Sends <paramref name="message"/> to every joined Client.</summary>
    public void Broadcast<T>(in T message, Channel channel = Channel.ReliableOrdered)
        where T : unmanaged, INetMessage
    {
        foreach (var client in Clients)
        {
            Send(client, in message, channel);
        }
    }

    /// <summary>Moves the messages of type <typeparamref name="T"/> that arrived since the last call into <paramref name="into"/>, in arrival order. This is how a System reads them (ADR 0005 delivers them as Events).</summary>
    public int TakeMessages<T>(List<ReceivedMessage<T>> into)
        where T : unmanaged, INetMessage
    {
        ArgumentNullException.ThrowIfNull(into);
        return MessageCodec.Take(_inbox, into);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (!_disposed)
        {
            _disposed = true;
            _transport.Dispose();
        }
    }

    uint IEntityMap.NetIdOf(Entity entity) => _world is not null && _world.TryGet<NetworkId>(entity, out var id) ? id.Value : 0;

    Entity IEntityMap.EntityOf(uint netId) => _world is not null && Allocator.TryGetEntity(_world, netId, out var entity) ? entity : default;

    private void Bind(World world)
    {
        if (!ReferenceEquals(_world, world))
        {
            _world = world;
            world.Scenes.Role = SceneRole.Server;
            world.Scenes.NetworkIds = Allocator;
        }
    }

    private TimeService Time => _time ?? throw new InvalidOperationException("Attach the Server to its Game first: the network clock is the Game's Fixed Update count.");

    private void Receive(World world)
    {
        var time = Time;
        Bind(world);
        var now = time.Timestamp;
        var tick = time.FixedUpdateCount;
        while (_transport.TryReceive(out var transportEvent))
        {
            var id = transportEvent.Connection.Value;
            switch (transportEvent.Kind)
            {
                case TransportEventKind.Connected:
                    _peers[id] = new Peer(transportEvent.Connection, now, _options.SendInterval);
                    break;
                case TransportEventKind.Disconnected:
                    Drop(id, string.IsNullOrEmpty(transportEvent.Reason) ? "the Client disconnected" : transportEvent.Reason, tell: false);
                    break;
                default:
                    if (_peers.TryGetValue(id, out var peer))
                    {
                        peer.LastHeard = now;
                        try
                        {
                            Handle(peer, transportEvent.Payload.Span, tick);
                        }
                        catch (InvalidDataException)
                        {
                            // A damaged or hostile packet is dropped, never trusted and never fatal.
                        }
                    }

                    break;
            }
        }

        List<int>? silent = null;
        foreach (var peer in _peers.Values)
        {
            if (now - peer.LastHeard > _options.Timeout)
            {
                (silent ??= []).Add(peer.Id.Value);
            }
        }

        if (silent is not null)
        {
            foreach (var id in silent)
            {
                Drop(id, $"no packet for {_options.Timeout.TotalSeconds:0.##} s", tell: true);
            }
        }
    }

    private void Handle(Peer peer, ReadOnlySpan<byte> payload, long tick)
    {
        var reader = new WireReader(payload);
        switch (reader.U8())
        {
            case NetPacket.Hello:
                if (!peer.Joined)
                {
                    Join(peer, ref reader, tick);
                }

                break;
            case NetPacket.Ack:
                if (peer.Joined)
                {
                    Acknowledge(peer, (long)reader.Var());
                }

                break;
            case NetPacket.Message:
                if (peer.Joined)
                {
                    MessageCodec.Receive(_schema, ref reader, peer.Id, tick, _inbox, this);
                }

                break;
            case NetPacket.Input:
                if (peer.Joined && _schema.Inputs.Length > 0)
                {
                    Enqueue(peer, ref reader);
                }

                break;
        }
    }

    // One tick of a Client's input: kept until a Fixed Update takes it, newest after oldest. A tick that is not newer than the last one received is a repeat or arrived out of order and is dropped.
    private void Enqueue(Peer peer, ref WireReader reader)
    {
        var inputTick = (long)reader.Var();
        var count = reader.Count(3);
        var entries = new List<(uint NetId, int Index, byte[] Bytes)>(count);
        for (var i = 0; i < count; i++)
        {
            var netId = (uint)reader.Var();
            var index = reader.Var();
            if (index >= (ulong)_schema.Inputs.Length)
            {
                throw new InvalidDataException("An input names a Component the schema does not have.");
            }

            entries.Add((netId, (int)index, reader.Bytes(_schema.Inputs[(int)index].Size).ToArray()));
        }

        if (inputTick <= peer.LastReceivedInput || peer.Inputs.Count >= _options.MaxQueuedInputs)
        {
            return;
        }

        peer.LastReceivedInput = inputTick;
        peer.Inputs.Enqueue((inputTick, entries));
    }

    private void Join(Peer peer, ref WireReader reader, long tick)
    {
        var magic = reader.U32();
        var version = reader.U16();
        var build = reader.U64();
        var schema = reader.U64();
        string? reason = null;
        if (magic != NetPacket.Magic)
        {
            Drop(peer.Id.Value, "not a DotNetGE Client", tell: true);
            return;
        }

        if (version != ReplicationSchema.ProtocolVersion)
        {
            reason = $"protocol version mismatch: the Server speaks {ReplicationSchema.ProtocolVersion}, the Client {version}";
        }
        else if (build != _options.BuildId)
        {
            reason = $"content build id mismatch: the Server has {_options.BuildId:X16}, the Client {build:X16}";
        }
        else if (schema != _schema.Hash)
        {
            reason = $"replication schema mismatch: the Server replicates {_schema.Components.Length} Components and {_schema.Messages.Length} messages (schema {_schema.Hash:X16}), the Client was built with schema {schema:X16}";
        }

        if (reason is not null)
        {
            _writer.Clear();
            _writer.U8(NetPacket.Reject);
            _writer.String(reason);
            _transport.Send(peer.Id, Channel.ReliableOrdered, _writer.AsSpan());
            _transport.Disconnect(peer.Id);
            _peers.Remove(peer.Id.Value);
            ClientRejected?.Invoke(peer.Id, reason);
            return;
        }

        peer.Joined = true;
        SendWelcome(peer, tick);
        ClientJoined?.Invoke(peer.Id);
    }

    // The Welcome tells a Client the Server's tick and how often it will hear; it is sent again when the interval changes.
    private void SendWelcome(Peer peer, long tick)
    {
        _writer.Clear();
        _writer.U8(NetPacket.Welcome);
        _writer.Var((ulong)tick);
        _writer.Var((ulong)peer.SendInterval);
        _transport.Send(peer.Id, Channel.ReliableOrdered, _writer.AsSpan());
    }

    private static void Acknowledge(Peer peer, long tick)
    {
        if (tick <= peer.Acked || !peer.Sent.ContainsKey(tick))
        {
            return;
        }

        peer.Acked = tick;
        foreach (var key in new List<long>(peer.Sent.Keys))
        {
            if (key < tick)
            {
                peer.Sent.Remove(key);
            }
        }

        if (peer.AwaitingReliable != 0 && peer.AwaitingReliable <= tick)
        {
            peer.AwaitingReliable = 0;
        }
    }

    private void Drop(int id, string reason, bool tell)
    {
        if (_peers.Remove(id, out var peer))
        {
            if (tell)
            {
                _transport.Disconnect(peer.Id);
            }

            if (_owners.Count > 0)
            {
                var owned = new List<Entity>();
                foreach (var (entity, owner) in _owners)
                {
                    if (owner == peer.Id)
                    {
                        owned.Add(entity);
                    }
                }

                foreach (var entity in owned)
                {
                    _owners.Remove(entity);
                }
            }

            if (peer.Joined)
            {
                ClientLeft?.Invoke(peer.Id, reason);
            }
        }
    }

    private void Send(World world)
    {
        var time = Time;
        Bind(world);
        var tick = time.FixedUpdateCount;
        StateSnapshot? current = null;
        var maxPacket = _transport.Capabilities.MaxPacketSize;
        if (LagCompensation is not null)
        {
            // The end of the Frame's last tick: the state the Clients are about to be told about.
            current = Capture(world, tick);
        }

        foreach (var peer in _peers.Values)
        {
            if (!peer.Joined || peer.AwaitingReliable != 0 || tick - peer.LastSent < peer.SendInterval)
            {
                continue;
            }

            if (current is null)
            {
                current = Capture(world, tick);
            }

            var snapshot = RelevanceFilter is { } filter ? Filter(current, peer.Id, filter) : current;
            var baseline = peer.Acked != 0 && peer.Sent.TryGetValue(peer.Acked, out var acked) ? acked : StateSnapshot.Empty;
            _writer.Clear();
            _writer.U8(NetPacket.State);
            StateDelta.Encode(_writer, _schema, tick, baseline.Tick, peer.AppliedInput, baseline, snapshot);
            var reliable = _writer.Length > maxPacket;
            _transport.Send(peer.Id, reliable ? Channel.ReliableOrdered : Channel.UnreliableSequenced, _writer.AsSpan());
            StatesSent++;
            StateBytesSent += _writer.Length;
            if (reliable)
            {
                ReliableStatesSent++;
                peer.AwaitingReliable = tick;
            }

            peer.LastSent = tick;
            peer.Sent[tick] = snapshot;
            while (peer.Sent.Count > _options.MaxUnackedStates)
            {
                var oldest = long.MaxValue;
                foreach (var key in peer.Sent.Keys)
                {
                    if (key != peer.Acked && key != peer.AwaitingReliable && key < oldest)
                    {
                        oldest = key;
                    }
                }

                if (oldest == long.MaxValue)
                {
                    break;
                }

                peer.Sent.Remove(oldest);
            }
        }
    }

    private StateSnapshot Capture(World world, long tick)
    {
        var captured = _capture.Capture(world, tick, _lastCapture);
        _lastCapture = captured;
        LagCompensation?.Record(tick, captured);
        return captured;
    }

    // At the start of a Fixed Update the world is what the tick before left: the state at the end of tick - 1, which a Client can have been shown. It changes nothing, so it is not Exclusive.
    private void RecordHistory(World world)
    {
        var lag = LagCompensation;
        var label = Time.FixedUpdateCount - 1;
        if (lag is null || label < 0 || lag.Contains(label) || label < lag.NewestTick)
        {
            return;
        }

        lag.Record(label, _capture.Capture(world, label, lag.NewestSnapshot, assignIds: false));
    }

    // The start of a Fixed Update: one tick of each Client's input, if it has arrived, goes to the Entities the Client owns. A Client with nothing waiting presses nothing this tick. An input for an Entity the Client does not own is ignored.
    private unsafe void ApplyInput(World world)
    {
        Bind(world);
        foreach (var peer in _peers.Values)
        {
            if (!peer.Joined || peer.LastReceivedInput == 0)
            {
                continue;
            }

            if (peer.Inputs.TryDequeue(out var input))
            {
                foreach (var (netId, index, bytes) in input.Entries)
                {
                    if (Allocator.TryGetEntity(world, netId, out var entity) && _owners.TryGetValue(entity, out var owner) && owner == peer.Id)
                    {
                        WriteInput(world, entity, _schema.Inputs[index], bytes);
                    }
                }

                peer.AppliedInput = input.Tick;
                continue;
            }

            foreach (var (entity, owner) in _owners)
            {
                if (owner != peer.Id || !world.IsAlive(entity))
                {
                    continue;
                }

                foreach (var descriptor in _schema.Inputs)
                {
                    if (world.TryGetRaw(entity, descriptor) is not null)
                    {
                        WriteInput(world, entity, descriptor, new byte[descriptor.Size]);
                    }
                }
            }
        }
    }

    private static unsafe void WriteInput(World world, Entity entity, ComponentDescriptor descriptor, byte[] bytes)
    {
        fixed (byte* value = bytes)
        {
            world.AddRaw(entity, descriptor, value);
        }
    }

    private static StateSnapshot Filter(StateSnapshot snapshot, ConnectionId client, Func<ConnectionId, Entity, bool> filter)
    {
        var kept = new Dictionary<uint, EntityState>();
        foreach (var (netId, state) in snapshot.Entities)
        {
            if (filter(client, state.Entity))
            {
                kept.Add(netId, state);
            }
        }

        return new StateSnapshot(snapshot.Tick, kept);
    }

    private sealed class Peer
    {
        public Peer(ConnectionId id, TimeSpan now, int sendInterval)
        {
            Id = id;
            LastHeard = now;
            SendInterval = sendInterval;
        }

        public ConnectionId Id { get; }

        public bool Joined { get; set; }

        public TimeSpan LastHeard { get; set; }

        public int SendInterval { get; set; }

        public long LastSent { get; set; } = long.MinValue / 2;

        public long Acked { get; set; }

        public long AwaitingReliable { get; set; }

        public long LastReceivedInput { get; set; }

        public long AppliedInput { get; set; }

        public Queue<(long Tick, List<(uint NetId, int Index, byte[] Bytes)> Entries)> Inputs { get; } = new();

        public Dictionary<long, StateSnapshot> Sent { get; } = [];
    }
}

/// <summary>Encodes and decodes <see cref="NetMessageAttribute"/> messages, shared by the Server and the Client.</summary>
internal static unsafe class MessageCodec
{
    public static byte[] Encode<T>(ReplicationSchema schema, in T message, IEntityMap map)
        where T : unmanaged, INetMessage
    {
        var descriptor = T.Descriptor;
        var index = schema.MessageIndex(descriptor.StableId);
        if (index < 0)
        {
            throw new ArgumentException($"{descriptor.Name} is not one of the messages this end was created with; pass the game's GeneratedNetMessages.All.", nameof(message));
        }

        var writer = new WireWriter(descriptor.Size + 8);
        writer.U8(NetPacket.Message);
        writer.Var((ulong)index);
        fixed (T* value = &message)
        {
            FieldCodec.Write(writer, descriptor.Size, descriptor.Fields, (byte*)value, map, null);
        }

        return writer.ToArray();
    }

    /// <summary>Decodes a message (after its kind byte) into the inbox as the bytes of the value, with its Entity fields translated.</summary>
    public static void Receive(ReplicationSchema schema, ref WireReader reader, ConnectionId from, long tick, Dictionary<ulong, List<(ConnectionId From, long Tick, byte[] Bytes)>> inbox, IEntityMap map)
    {
        var index = reader.Var();
        if (index >= (ulong)schema.Messages.Length)
        {
            throw new InvalidDataException("A message names a type the schema does not have.");
        }

        var descriptor = schema.Messages[(int)index];
        var bytes = new byte[descriptor.Size];
        fixed (byte* value = bytes)
        {
            FieldCodec.Read(ref reader, descriptor.Size, descriptor.Fields, value, map, null);
        }

        if (!inbox.TryGetValue(descriptor.StableId, out var list))
        {
            list = [];
            inbox.Add(descriptor.StableId, list);
        }

        list.Add((from, tick, bytes));
    }

    public static int Take<T>(Dictionary<ulong, List<(ConnectionId From, long Tick, byte[] Bytes)>> inbox, List<ReceivedMessage<T>> into)
        where T : unmanaged, INetMessage
    {
        if (!inbox.TryGetValue(T.Descriptor.StableId, out var list) || list.Count == 0)
        {
            return 0;
        }

        var count = list.Count;
        foreach (var (from, tick, bytes) in list)
        {
            into.Add(new ReceivedMessage<T>(from, tick, MemoryMarshal.Read<T>(bytes)));
        }

        list.Clear();
        return count;
    }
}
