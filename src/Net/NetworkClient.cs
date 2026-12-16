using System;
using System.Collections.Generic;
using System.IO;
using DotNetGE.Ecs;
using DotNetGE.Hosting;
using DotNetGE.Scenes;
using DotNetGE.Systems;

namespace DotNetGE.Net;

/// <summary>Where a <see cref="NetworkClient"/> is in joining a Server.</summary>
public enum NetworkClientState
{
    /// <summary>Not connected: it has not been told to connect, it was disconnected, or it lost the Server and is waiting to try again.</summary>
    Disconnected,

    /// <summary>The Transport is opening the Connection.</summary>
    Connecting,

    /// <summary>The Connection is open and the handshake or the first full state is under way.</summary>
    Joining,

    /// <summary>The first full state arrived: the World mirrors the Server's.</summary>
    Joined,

    /// <summary>The Server refused the Client at the handshake; <see cref="NetworkClient.RejectReason"/> says why. The Client does not try again.</summary>
    Rejected,
}

/// <summary>What a Client needs to know before it joins.</summary>
public sealed class NetworkClientOptions
{
    /// <summary>The build id of the game's content (ADR 0017); the Server rejects a Client whose build differs.</summary>
    public ulong BuildId { get; set; }

    /// <summary>The game's Components (for generated Components, <c>GeneratedComponents.All</c>). It must match the Server's: the handshake compares the replicated ones.</summary>
    public IReadOnlyList<ComponentDescriptor>? Components { get; set; }

    /// <summary>The game's network messages (for generated ones, <c>GeneratedNetMessages.All</c>). It must match the Server's.</summary>
    public IReadOnlyList<NetMessageDescriptor>? Messages { get; set; }

    /// <summary>
    /// How long the Client may hear nothing from the Server, or run no Frame at all (it was suspended), before it takes the Connection for lost; 10 seconds by default. The Frame timestamps
    /// are the clock, so a Platform Layer that suspends the Game for longer than this makes the Client start over with a full-state join.
    /// </summary>
    public TimeSpan Timeout { get; set; } = TimeSpan.FromSeconds(10);

    /// <summary>How often the Client tells the Server it is alive when no state arrives to acknowledge; 100 ms by default.</summary>
    public TimeSpan KeepAliveInterval { get; set; } = TimeSpan.FromMilliseconds(100);

    /// <summary>How long the Client waits before it connects again after the Transport ended the Connection; 1 second by default. A Connection lost to the Timeout is reopened at once.</summary>
    public TimeSpan RetryDelay { get; set; } = TimeSpan.FromSeconds(1);

    /// <summary>True (the default) to join again after a lost Connection; false to stay <see cref="NetworkClientState.Disconnected"/>.</summary>
    public bool AutoRejoin { get; set; } = true;

    /// <summary>
    /// The input Components (plain, not replicated, no Entity or text fields) that the Client records on its <see cref="Predicted"/> Entities every tick and sends to the Server, which applies them to the Entity the Client owns.
    /// It must match the Server's list: the handshake compares it.
    /// </summary>
    public IReadOnlyList<ComponentDescriptor>? InputComponents { get; set; }

    /// <summary>How the Client predicts; null (the default) makes it a plain mirror of the Server's state.</summary>
    public PredictionOptions? Prediction { get; set; }
}

/// <summary>
/// The Client end of Replication (ADR 0005): it joins a Server over a <see cref="ITransport"/>, applies the states the Server sends to its World (creating, updating and destroying Entities with a <see cref="NetworkId"/>),
/// acknowledges them, and keeps a network clock from the Server's tick. If the Connection is lost, including because the Game was suspended past the Timeout, it joins again with a full state and resynchronises the clock.
/// Create it, <see cref="Attach"/> it to the Client's <see cref="Game"/>, add <see cref="Systems"/> to that Game's Systems and call <see cref="Connect"/>.
/// </summary>
public sealed class NetworkClient : IDisposable, IEntityMap
{
    private const double ClockSnapTicks = 8;
    private readonly ITransport _transport;
    private readonly NetworkClientOptions _options;
    private readonly ReplicationSchema _schema;
    private readonly Dictionary<long, StateSnapshot> _baselines = [];
    private readonly Dictionary<ulong, List<(ConnectionId From, long Tick, byte[] Bytes)>> _inbox = [];
    private readonly StateSync _sync;
    private readonly ClientPrediction? _prediction;
    private readonly WireWriter _writer = new(64);
    private TimeService? _time;
    private World? _world;
    private string? _address;
    private ConnectionId _connection;
    private StateSnapshot _synced = StateSnapshot.Empty;
    private long _lastApplied;
    private bool _welcomed;
    private TimeSpan _lastHeard;
    private TimeSpan _lastFrame = TimeSpan.MinValue;
    private TimeSpan _stateSince;
    private TimeSpan _retryAt = TimeSpan.MinValue;
    private TimeSpan _lastAck = TimeSpan.MinValue;
    private double _offset;
    private bool _snapClock = true;
    private bool _disposed;

    /// <summary>Creates a Client that talks over <paramref name="transport"/>.</summary>
    public NetworkClient(ITransport transport, NetworkClientOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(transport);
        _transport = transport;
        _options = options ?? new NetworkClientOptions();
        _schema = new ReplicationSchema(_options.Components, _options.Messages, _options.InputComponents);
        _sync = new StateSync(_schema, this, []);
        var systems = new List<SystemDescriptor>
        {
            new("DotNetGE.Net.NetworkClient.Receive", Phase.Input, (world, _) => Receive(world), isExclusive: true),
        };
        if (_options.Prediction is { } prediction)
        {
            _prediction = new ClientPrediction(_schema, prediction);
            systems.Add(new SystemDescriptor("DotNetGE.Net.NetworkClient.Predict", Phase.FixedUpdate, (world, _) => Predict(world), isExclusive: true));
        }

        Systems = systems;
    }

    /// <summary>
    /// The Systems that run the Client: receive in the Input Phase so a Frame's Fixed Updates see the Server's latest state, and, when <see cref="NetworkClientOptions.Prediction"/> is set, predict in the Fixed Update Phase
    /// (it runs the Prediction Set for every tick and sends the tick's input). Add them to the Client Game's Systems.
    /// </summary>
    public IReadOnlyList<SystemDescriptor> Systems { get; }

    /// <summary>Where the Client is in joining.</summary>
    public NetworkClientState State { get; private set; }

    /// <summary>Why the Server refused the Client, or an empty string.</summary>
    public string RejectReason { get; private set; } = string.Empty;

    /// <summary>Why the Client last lost its Connection, or an empty string.</summary>
    public string LastDisconnectReason { get; private set; } = string.Empty;

    /// <summary>How many full-state joins have completed: 1 after the first, and one more for every time the Client lost the Server and joined again.</summary>
    public int Joins { get; private set; }

    /// <summary>How many times the network clock was set from the Server's tick instead of being nudged: the first state of every join, and whenever the estimate was far off.</summary>
    public int ClockResyncs { get; private set; }

    /// <summary>How many state messages were applied.</summary>
    public long StatesApplied { get; private set; }

    /// <summary>The Server tick of the newest state applied in this join; 0 before the first.</summary>
    public long LastServerTick => _lastApplied;

    /// <summary>The Client's estimate of the Server's tick now: its own Fixed Update count plus the offset measured from the states. It lags the Server by about the one-way latency.</summary>
    public long EstimatedServerTick => (_time?.FixedUpdateCount ?? 0) + (long)Math.Round(_offset);

    /// <summary>The number of ticks the Server's clock is ahead of the Client's Fixed Update count.</summary>
    public double ClockOffsetTicks => _offset;

    /// <summary>True when the Client runs a Prediction Set (see <see cref="NetworkClientOptions.Prediction"/>).</summary>
    public bool IsPredicting => _prediction is not null;

    /// <summary>The newest input tick of this Client that the Server said it had applied, in the Client's own Fixed Update count; 0 before the first.</summary>
    public long InputAck { get; private set; }

    /// <summary>How many state messages were reconciled by rewinding the Rewind Ring and re-running the Prediction Set over the inputs the Server had not applied.</summary>
    public int Reconciliations => _prediction?.Reconciliations ?? 0;

    /// <summary>How many ticks the Prediction Set was re-run for, over all reconciliations.</summary>
    public long ReplayedTicks => _prediction?.ReplayedTicks ?? 0;

    /// <summary>How many state messages were applied without a re-run because the tick they acknowledge is older than the Rewind Ring holds: the Predicted Entities snapped to the Server's values.</summary>
    public int PredictionSnaps => _prediction?.Snaps ?? 0;

    /// <summary>The Server's send interval in ticks, as it said in the handshake.</summary>
    public int ServerSendInterval { get; private set; }

    /// <summary>What the transport can do, which a game may read.</summary>
    public TransportCapabilities Capabilities => _transport.Capabilities;

    /// <summary>Binds the Client to <paramref name="game"/>: the clock is its Frame timestamps and Fixed Update count, and the World (the Game's default World unless <paramref name="world"/> is given) becomes a <see cref="SceneRole.Client"/> World.</summary>
    public void Attach(Game game, World? world = null)
    {
        ArgumentNullException.ThrowIfNull(game);
        _time = game.Services.Get<TimeService>();
        Bind(world ?? game.World);
    }

    /// <summary>Starts joining the Server at <paramref name="address"/>; the Connection opens in the next Frame.</summary>
    public void Connect(string address)
    {
        ArgumentException.ThrowIfNullOrEmpty(address);
        _address = address;
        _retryAt = TimeSpan.MinValue;
        RejectReason = string.Empty;
        if (State == NetworkClientState.Rejected)
        {
            State = NetworkClientState.Disconnected;
        }
    }

    /// <summary>Leaves the Server and does not join again. The Entities it created stay in the World until the next join.</summary>
    public void Disconnect()
    {
        _address = null;
        if (!_connection.IsNone)
        {
            _transport.Disconnect(_connection);
        }

        _connection = default;
        State = NetworkClientState.Disconnected;
        ResetSession();
    }

    /// <summary>Finds the Client's Entity for Network Id <paramref name="netId"/>.</summary>
    public bool TryGetEntity(uint netId, out Entity entity) => _sync.ByNetId.TryGetValue(netId, out entity) && _world is not null && _world.IsAlive(entity);

    /// <summary>Sends <paramref name="message"/> to the Server. Returns false when the Client has not joined. Entity fields are sent as Network Ids.</summary>
    /// <exception cref="ArgumentException">The message is not in the <see cref="NetworkClientOptions.Messages"/> this Client was created with.</exception>
    /// <exception cref="ArgumentOutOfRangeException">It is sent unreliably and does not fit in a packet.</exception>
    public bool Send<T>(in T message, Channel channel = Channel.ReliableOrdered)
        where T : unmanaged, INetMessage
    {
        if (_connection.IsNone || !_welcomed)
        {
            return false;
        }

        _transport.Send(_connection, channel, MessageCodec.Encode(_schema, in message, this));
        return true;
    }

    /// <summary>Moves the messages of type <typeparamref name="T"/> that arrived since the last call into <paramref name="into"/>, in arrival order.</summary>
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

    Entity IEntityMap.EntityOf(uint netId) => TryGetEntity(netId, out var entity) ? entity : default;

    private TimeService Time => _time ?? throw new InvalidOperationException("Attach the Client to its Game first: the network clock is the Game's Fixed Update count.");

    private void Bind(World world)
    {
        if (!ReferenceEquals(_world, world))
        {
            _world = world;
            world.Scenes.Role = SceneRole.Client;
        }
    }

    private void Receive(World world)
    {
        var time = Time;
        Bind(world);
        var now = time.Timestamp;
        var tick = time.FixedUpdateCount;
        if (_lastFrame != TimeSpan.MinValue && now - _lastFrame > _options.Timeout && !_connection.IsNone)
        {
            Lose($"the Client ran no Frame for {(now - _lastFrame).TotalSeconds:0.##} s (suspended or stalled)", retryAt: now);
        }

        _lastFrame = now;
        while (_transport.TryReceive(out var transportEvent))
        {
            if (transportEvent.Connection != _connection)
            {
                continue;
            }

            switch (transportEvent.Kind)
            {
                case TransportEventKind.Connected:
                    SendHello();
                    State = NetworkClientState.Joining;
                    _stateSince = now;
                    _lastHeard = now;
                    break;
                case TransportEventKind.Disconnected:
                    if (State != NetworkClientState.Rejected)
                    {
                        Lose(string.IsNullOrEmpty(transportEvent.Reason) ? "the Server closed the Connection" : transportEvent.Reason, retryAt: now + _options.RetryDelay);
                    }

                    break;
                default:
                    _lastHeard = now;
                    try
                    {
                        Handle(world, transportEvent.Payload.Span, tick, now);
                    }
                    catch (InvalidDataException)
                    {
                        // A damaged or hostile packet is dropped, never trusted and never fatal.
                    }

                    break;
            }
        }

        switch (State)
        {
            case NetworkClientState.Connecting or NetworkClientState.Joining when now - _stateSince > _options.Timeout:
                Lose("the Server did not answer the handshake in time", retryAt: now);
                break;
            case NetworkClientState.Joined when now - _lastHeard > _options.Timeout:
                Lose($"no packet from the Server for {(now - _lastHeard).TotalSeconds:0.##} s", retryAt: now);
                break;
        }

        if (State == NetworkClientState.Disconnected && _address is not null && _options.AutoRejoin && now >= _retryAt)
        {
            _connection = _transport.Connect(_address);
            State = NetworkClientState.Connecting;
            _stateSince = now;
            _lastHeard = now;
        }

        if (_welcomed && (_lastAck == TimeSpan.MinValue || now - _lastAck >= _options.KeepAliveInterval))
        {
            SendAck(now);
        }
    }

    // The Prediction Set runs for every tick the Client simulates, and the tick's input goes to the Server with the tick it belongs to.
    private void Predict(World world)
    {
        if (_prediction is null || State != NetworkClientState.Joined || !_welcomed)
        {
            return;
        }

        var time = Time;
        var tick = time.FixedUpdateCount;
        var inputs = _prediction.Step(world, tick, TimeSpan.FromSeconds(time.FixedDeltaSeconds));
        if (inputs.Length == 0)
        {
            return;
        }

        _writer.Clear();
        _writer.U8(NetPacket.Input);
        _writer.Var((ulong)tick);
        _writer.Var((ulong)inputs.Length);
        foreach (var entry in inputs)
        {
            _writer.Var(entry.NetId);
            _writer.Var((ulong)entry.Index);
            _writer.Bytes(entry.Bytes);
        }

        _transport.Send(_connection, Channel.ReliableOrdered, _writer.AsSpan());
    }

    private void SendHello()
    {
        _writer.Clear();
        _writer.U8(NetPacket.Hello);
        _writer.U32(NetPacket.Magic);
        _writer.U16(ReplicationSchema.ProtocolVersion);
        _writer.U64(_options.BuildId);
        _writer.U64(_schema.Hash);
        _transport.Send(_connection, Channel.ReliableOrdered, _writer.AsSpan());
    }

    private void SendAck(TimeSpan now)
    {
        _writer.Clear();
        _writer.U8(NetPacket.Ack);
        _writer.Var((ulong)_lastApplied);
        _transport.Send(_connection, Channel.UnreliableSequenced, _writer.AsSpan());
        _lastAck = now;
    }

    private void Handle(World world, ReadOnlySpan<byte> payload, long tick, TimeSpan now)
    {
        var reader = new WireReader(payload);
        switch (reader.U8())
        {
            case NetPacket.Welcome:
                ReadWelcome(ref reader);
                break;
            case NetPacket.Reject:
                RejectReason = reader.String();
                State = NetworkClientState.Rejected;
                _transport.Disconnect(_connection);
                _connection = default;
                ResetSession();
                break;
            case NetPacket.State:
                if (_welcomed)
                {
                    ApplyState(world, ref reader, now);
                }

                break;
            case NetPacket.Message:
                if (_welcomed)
                {
                    MessageCodec.Receive(_schema, ref reader, _connection, tick, _inbox, this);
                }

                break;
        }
    }

    private void ReadWelcome(ref WireReader reader)
    {
        _ = reader.Var();
        ServerSendInterval = (int)reader.Var();
        _welcomed = true;
    }

    private void ApplyState(World world, ref WireReader reader, TimeSpan now)
    {
        StateDelta.ReadHeader(ref reader, out var tick, out var baselineTick, out var inputTick);
        if (tick > _lastApplied)
        {
            StateSnapshot? baseline = StateSnapshot.Empty;
            if (baselineTick != 0 && !_baselines.TryGetValue(baselineTick, out baseline))
            {
                return;
            }

            var next = StateDelta.Apply(ref reader, _schema, baseline, tick);
            _sync.Apply(world, _synced, next);
            _synced = next;
            InputAck = inputTick;
            _prediction?.Reconcile(world, _sync, next, inputTick, Time.FixedUpdateCount, TimeSpan.FromSeconds(Time.FixedDeltaSeconds));
            _baselines[tick] = next;
            foreach (var key in new List<long>(_baselines.Keys))
            {
                if (key < baselineTick)
                {
                    _baselines.Remove(key);
                }
            }

            _lastApplied = tick;
            StatesApplied++;
            SampleClock(tick);
            if (State != NetworkClientState.Joined)
            {
                State = NetworkClientState.Joined;
                Joins++;
            }
        }

        SendAck(now);
    }

    private void SampleClock(long serverTick)
    {
        var sample = serverTick - Time.FixedUpdateCount;
        if (_snapClock || Math.Abs(sample - _offset) > ClockSnapTicks)
        {
            _offset = sample;
            _snapClock = false;
            ClockResyncs++;
        }
        else
        {
            _offset += (sample - _offset) / 8;
        }
    }

    private void Lose(string reason, TimeSpan retryAt)
    {
        if (!_connection.IsNone)
        {
            _transport.Disconnect(_connection);
        }

        _connection = default;
        LastDisconnectReason = reason;
        State = NetworkClientState.Disconnected;
        _retryAt = retryAt;
        ResetSession();
    }

    /// <summary>Forgets what the Server and the Client agreed on, so the next join starts from the empty baseline. The World keeps what it has: the first state of the next join is compared with it, so what is still true stays put and the rest is corrected.</summary>
    private void ResetSession()
    {
        _welcomed = false;
        _lastApplied = 0;
        InputAck = 0;
        _prediction?.Reset();
        _baselines.Clear();
        _snapClock = true;
        _lastAck = TimeSpan.MinValue;
    }
}
