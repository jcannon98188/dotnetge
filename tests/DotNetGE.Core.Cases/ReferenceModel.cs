using System.Collections.Generic;
using DotNetGE.Ecs;

namespace DotNetGE.Core.Cases;

/// <summary>
/// The deliberately naive, test-only model of a World (ADR 0020): a dictionary from Entity handle to the value of each Component
/// type. It knows nothing about archetypes or chunks. It shares no code with the ECS except the handle value type, which keys it.
/// </summary>
internal sealed class ReferenceModel
{
    private readonly Dictionary<Entity, Row> _rows = [];
    private readonly List<Entity> _live = [];

    public int Count => _rows.Count;

    public IReadOnlyList<Entity> Live => _live;

    public bool IsAlive(Entity entity) => _rows.ContainsKey(entity);

    public void Create(Entity entity)
    {
        _rows.Add(entity, new Row());
        _live.Add(entity);
    }

    public void Destroy(Entity entity)
    {
        _rows.Remove(entity);
        _live.Remove(entity);
    }

    public void Set(Entity entity, int type, long value)
    {
        var row = _rows[entity];
        row.Has[type] = true;
        row.Value[type] = value;
    }

    /// <summary>Removes the Component and returns whether the Entity had it.</summary>
    public bool Remove(Entity entity, int type)
    {
        var row = _rows[entity];
        var had = row.Has[type];
        row.Has[type] = false;
        row.Value[type] = 0;
        return had;
    }

    public bool Has(Entity entity, int type) => _rows[entity].Has[type];

    public long Value(Entity entity, int type) => _rows[entity].Value[type];

    private sealed class Row
    {
        public readonly bool[] Has = new bool[RandomOperations.TypeCount];
        public readonly long[] Value = new long[RandomOperations.TypeCount];
    }
}
