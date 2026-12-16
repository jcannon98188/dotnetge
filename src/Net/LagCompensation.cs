using System;
using System.Collections.Generic;
using DotNetGE.Ecs;

namespace DotNetGE.Net;

/// <summary>
/// The Server's memory of recent replicated state, per tick (ADR 0005): when a Client reports a hit it was aiming at what it saw, which is the Server's state of some ticks ago, so the Server checks the hit
/// against the Components as they were at the tick the Client was looking at (<see cref="NetworkClient.LastServerTick"/>) instead of where everything is now. Enable it with
/// <see cref="NetworkServerOptions.LagCompensationTicks"/>; the history holds that many ticks and nothing older can be asked for, so a Client cannot rewind the world further than the Server allows.
/// A tick the Server never saw (a Client that claims one in the future) is answered with the newest tick it has.
/// </summary>
public sealed unsafe class LagCompensation
{
    private readonly ReplicationSchema _schema;
    private readonly IEntityMap _map;
    private readonly SortedDictionary<long, StateSnapshot> _history = [];
    private long _newestTick;
    private StateSnapshot? _newestSnapshot;

    internal LagCompensation(ReplicationSchema schema, IEntityMap map, int depth)
    {
        _schema = schema;
        _map = map;
        Depth = depth;
    }

    /// <summary>The most ticks the history holds, which is as far back as a hit can be rewound.</summary>
    public int Depth { get; }

    /// <summary>How many ticks the history holds now.</summary>
    public int Count => _history.Count;

    /// <summary>The oldest tick that can be asked for, or 0 when there is none yet.</summary>
    public long OldestTick
    {
        get
        {
            foreach (var key in _history.Keys)
            {
                return key;
            }

            return 0;
        }
    }

    /// <summary>The newest tick that can be asked for, or 0 when there is none yet.</summary>
    public long NewestTick => _newestTick;

    /// <summary>Whether state was recorded at exactly <paramref name="tick"/>.</summary>
    public bool Contains(long tick) => _history.ContainsKey(tick);

    /// <summary>
    /// Finds the recorded tick that answers a question about <paramref name="tick"/>: the newest recorded tick that is not after it, or the newest one there is when <paramref name="tick"/> is in the future.
    /// It is false when <paramref name="tick"/> is older than the history, which is the Server refusing to rewind that far.
    /// </summary>
    public bool TryResolve(long tick, out long resolved)
    {
        resolved = 0;
        if (_history.Count == 0 || tick < OldestTick)
        {
            return false;
        }

        if (tick >= NewestTick)
        {
            resolved = NewestTick;
            return true;
        }

        foreach (var key in _history.Keys)
        {
            if (key > tick)
            {
                break;
            }

            resolved = key;
        }

        return true;
    }

    /// <summary>Reads Component <typeparamref name="T"/> of <paramref name="entity"/> as it was at <paramref name="tick"/> (see <see cref="TryResolve"/>); false when it was not rewindable, did not exist or did not have the Component then.</summary>
    /// <exception cref="ArgumentException"><typeparamref name="T"/> is not replicated: only replicated state is recorded.</exception>
    /// <exception cref="InvalidOperationException"><typeparamref name="T"/> has a text field, which cannot be read outside its World.</exception>
    public bool TryGet<T>(Entity entity, long tick, out T value)
        where T : unmanaged, IComponent
        => TryGet(_map.NetIdOf(entity), tick, out value);

    /// <summary>Reads Component <typeparamref name="T"/> of the Entity with Network Id <paramref name="netId"/> as it was at <paramref name="tick"/>; use it for an Entity that has since been destroyed.</summary>
    /// <exception cref="ArgumentException"><typeparamref name="T"/> is not replicated: only replicated state is recorded.</exception>
    /// <exception cref="InvalidOperationException"><typeparamref name="T"/> has a text field, which cannot be read outside its World.</exception>
    public bool TryGet<T>(uint netId, long tick, out T value)
        where T : unmanaged, IComponent
    {
        value = default;
        var descriptor = T.Descriptor;
        var index = _schema.ComponentIndex(descriptor.StableId);
        if (index < 0)
        {
            throw new ArgumentException($"{descriptor.Name} is not a replicated Component, so the Server keeps no history of it.", nameof(value));
        }

        foreach (var field in descriptor.Fields)
        {
            if (field.Kind == ComponentFieldKind.TextHandle)
            {
                throw new InvalidOperationException($"{descriptor.Name} has a text field, which a rewound state cannot hold.");
            }
        }

        if (netId == 0 || !TryResolve(tick, out var resolved) || !_history[resolved].Entities.TryGetValue(netId, out var state) || state.Components[index] is not { } wire)
        {
            return false;
        }

        if (descriptor.IsTag)
        {
            return true;
        }

        var reader = new WireReader(wire);
        fixed (T* target = &value)
        {
            FieldCodec.Read(ref reader, descriptor.Size, descriptor.Fields, (byte*)target, _map, null);
        }

        return true;
    }

    internal StateSnapshot? NewestSnapshot => _newestSnapshot;

    /// <summary>Keeps <paramref name="snapshot"/> as the state at the end of <paramref name="tick"/>, and forgets what falls out of the depth. A tick that is already recorded, or older than the newest, is ignored.</summary>
    internal void Record(long tick, StateSnapshot snapshot)
    {
        if (_history.Count > 0 && tick <= NewestTick)
        {
            return;
        }

        _history[tick] = snapshot;
        _newestTick = tick;
        _newestSnapshot = snapshot;
        while (_history.Count > Depth)
        {
            _history.Remove(OldestTick);
        }
    }
}
