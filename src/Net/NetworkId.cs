using System.Collections.Generic;
using DotNetGE.Ecs;
using DotNetGE.Scenes;

namespace DotNetGE.Net;

/// <summary>
/// The Network Id of a replicated Entity (ADR 0005): a number the Server gives it, the same on every machine, because Entity handles never leave their World. The Server assigns
/// one to every Entity that has a <see cref="ReplicatedAttribute"/> Component (when a Scene spawns, or at the next replication pass); a Client adds it to the Entities it creates from the
/// Server's state. The value 0 is never assigned and means "no Entity" on the wire.
/// </summary>
[Component]
public partial struct NetworkId
{
    /// <summary>The number; unique among the live replicated Entities of one Server and not reused while the Server runs.</summary>
    public uint Value;
}

/// <summary>
/// Hands out Network Ids on a Server and finds the Entity that has one. It is the <see cref="INetworkIdAssigner"/> a Server sets on its World, so a Scene spawned there gets its ids at the spawn's
/// safe point in the same order on every run (ADR 0023).
/// </summary>
public sealed class NetworkIdAllocator : INetworkIdAssigner
{
    private readonly Dictionary<uint, Entity> _entities = [];
    private uint _next = 1;

    /// <summary>The number of Entities this allocator has given an id that are still alive, as of the last <see cref="Sweep"/>.</summary>
    public int Count => _entities.Count;

    /// <inheritdoc />
    public void Assign(World world, Entity entity)
    {
        System.ArgumentNullException.ThrowIfNull(world);
        if (world.TryGet<NetworkId>(entity, out var existing))
        {
            _entities[existing.Value] = entity;
            return;
        }

        var id = _next++;
        world.Add(entity, new NetworkId { Value = id });
        _entities[id] = entity;
    }

    /// <summary>Finds the live Entity of <paramref name="world"/> that has Network Id <paramref name="id"/>.</summary>
    public bool TryGetEntity(World world, uint id, out Entity entity)
    {
        System.ArgumentNullException.ThrowIfNull(world);
        if (_entities.TryGetValue(id, out entity) && world.IsAlive(entity))
        {
            return true;
        }

        entity = default;
        return false;
    }

    /// <summary>Forgets the Entities of <paramref name="world"/> that were destroyed, so the table does not grow with the churn.</summary>
    public void Sweep(World world)
    {
        System.ArgumentNullException.ThrowIfNull(world);
        List<uint>? dead = null;
        foreach (var (id, entity) in _entities)
        {
            if (!world.IsAlive(entity))
            {
                (dead ??= []).Add(id);
            }
        }

        if (dead is not null)
        {
            foreach (var id in dead)
            {
                _entities.Remove(id);
            }
        }
    }
}
