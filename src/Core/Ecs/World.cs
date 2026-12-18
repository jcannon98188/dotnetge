using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using DotNetGE.Scenes;

namespace DotNetGE.Ecs;

/// <summary>
/// A self-contained set of Entities and their Components (ADR 0002). A World is single-threaded: Systems that run in parallel
/// (ADR 0003) never call structural methods directly, they record into a <see cref="CommandBuffer"/> that is applied at a sync
/// point. A World owns raw memory and must be disposed.
/// </summary>
public sealed unsafe partial class World : IDisposable
{
    private const int BlockAlignment = 64;

    private readonly List<Archetype> _archetypes = [];
    private readonly Dictionary<ulong[], Archetype> _archetypeBySignature = new(SignatureComparer.Instance);
    private readonly Dictionary<ulong, int> _componentIndexByStableId = [];
    private readonly List<ComponentDescriptor> _components = [];
    private readonly List<nint> _freeBlocks = [];
    private EntitySlot[] _slots = new EntitySlot[16];
    private uint _nextIndex = 1;
    private uint[] _freeIndices = new uint[16];
    private int _freeCount;
    private bool _disposed;
    private SceneSpawner? _scenes;
    private ulong _changeVersion;
    private ulong _structureVersion;
    private readonly Dictionary<long, ulong> _tickVersions = [];
    private readonly Queue<long> _tickOrder = new();
    private readonly Dictionary<object, ulong[]> _lastRun = new(ReferenceEqualityComparer.Instance);

    /// <summary>How many Fixed Update ticks the tick-to-version table remembers.</summary>
    public const int TickVersionCapacity = 1024;

    /// <summary>Creates an empty World.</summary>
    public World()
    {
        GetOrCreateArchetype([], []);
    }

    /// <summary>The World's Text Store: the immutable text values its Components refer to by <see cref="TextHandle"/> (ADR 0018).</summary>
    public TextStore Text { get; private set; } = new();

    /// <summary>The World's Scene spawning (ADR 0023): its role, its Network Id hook and the events of the spawns a Command Buffer ran.</summary>
    [UnstableApi]
    public SceneSpawner Scenes => _scenes ??= new SceneSpawner(this);

    /// <summary>The World's Scene spawner, or null when nothing has used it, so a World that never spawns a Scene pays nothing for it.</summary>
    internal SceneSpawner? SceneSpawnerIfCreated => _scenes;

    /// <summary>The number of live Entities.</summary>
    public int EntityCount { get; private set; }

    /// <summary>
    /// The World's Change Version counter (ADR 0013): the last version handed out, 0 for a World nothing has changed in. It advances once per System
    /// the scheduler runs, in the schedule's serial order (so every executor assigns the same values), and once per structural change.
    /// </summary>
    public ulong ChangeVersion => _changeVersion;

    /// <summary>
    /// Looks up the counter's value at the end of Fixed Update tick <paramref name="tick"/>, so "changed since tick T" can be asked as "changed
    /// since version V". The table keeps the latest <see cref="TickVersionCapacity"/> ticks; re-runs of a Prediction Set never touch it.
    /// </summary>
    public bool TryGetTickVersion(long tick, out ulong version) => _tickVersions.TryGetValue(tick, out version);

    /// <summary>The number of archetypes created so far. Archetypes are never removed, so the number only grows.</summary>
    public int ArchetypeCount => _archetypes.Count;

    /// <summary>The archetype at <paramref name="index"/>; index 0 is the archetype of Entities with no Components.</summary>
    public Archetype GetArchetype(int index) => _archetypes[index];

    /// <summary>True when <paramref name="entity"/> is a live Entity of this World. The null Entity, deferred and stale handles, and handles this World never issued are not alive.</summary>
    public bool IsAlive(Entity entity)
    {
        var index = entity.Index;
        return index != 0 && index < _nextIndex && entity.Generation != 0 && _slots[index].Generation == entity.Generation && _slots[index].Alive;
    }

    /// <summary>Creates an Entity with no Components.</summary>
    public Entity Create()
    {
        uint index;
        if (_freeCount > 0)
        {
            index = _freeIndices[--_freeCount];
        }
        else
        {
            index = _nextIndex++;
            if (index >= _slots.Length)
            {
                Array.Resize(ref _slots, _slots.Length * 2);
            }

            _slots[index].Generation = 1;
        }

        var entity = new Entity(index, _slots[index].Generation);
        ref var slot = ref _slots[index];
        slot.Alive = true;
        slot.Archetype = 0;
        slot.Row = AppendRow(_archetypes[0], entity);
        EntityCount++;
        return entity;
    }

    /// <summary>
    /// Destroys a live Entity and every Component on it. Its handle, and every copy of it, becomes stale. Destroying the root of a Scene instance (an Entity with
    /// <see cref="SceneRoot"/>) also destroys every Entity that descends from it through <see cref="ParentLink"/>.
    /// </summary>
    /// <exception cref="StaleEntityException">The handle is not a live Entity of this World.</exception>
    public void Destroy(Entity entity)
    {
        RequireAlive(entity);
        if (_archetypes[_slots[entity.Index].Archetype].Has(SceneRoot.Descriptor))
        {
            foreach (var descendant in DescendantsOf(entity))
            {
                DestroyOne(descendant);
            }
        }

        DestroyOne(entity);
    }

    private void DestroyOne(Entity entity)
    {
        _structureVersion = ++_changeVersion;
        ref var slot = ref _slots[entity.Index];
        RemoveRow(_archetypes[slot.Archetype], slot.Row);
        slot.Alive = false;
        slot.Generation = slot.Generation == uint.MaxValue ? 1 : slot.Generation + 1;
        if (_freeCount == _freeIndices.Length)
        {
            Array.Resize(ref _freeIndices, _freeIndices.Length * 2);
        }

        _freeIndices[_freeCount++] = entity.Index;
        EntityCount--;
    }

    /// <summary>True when <paramref name="entity"/> is alive and has Component or Tag <typeparamref name="T"/>. A stale handle has nothing.</summary>
    public bool Has<T>(Entity entity)
        where T : unmanaged, IComponent
    {
        return IsAlive(entity) && _archetypes[_slots[entity.Index].Archetype].Has(T.Descriptor);
    }

    /// <summary>
    /// Adds <typeparamref name="T"/> to <paramref name="entity"/> with <paramref name="value"/>, or overwrites the value when the Entity
    /// already has it. Adding a new Component moves the Entity to another archetype, which invalidates references from <see cref="Get{T}"/>.
    /// </summary>
    /// <exception cref="StaleEntityException">The handle is not a live Entity of this World.</exception>
    public void Add<T>(Entity entity, in T value)
        where T : unmanaged, IComponent
    {
        fixed (T* pointer = &value)
        {
            AddRaw(entity, T.Descriptor, pointer);
        }
    }

    /// <summary>Adds Tag <typeparamref name="T"/> to <paramref name="entity"/>; adding a Tag it already has does nothing.</summary>
    /// <exception cref="StaleEntityException">The handle is not a live Entity of this World.</exception>
    public void Add<T>(Entity entity)
        where T : unmanaged, IComponent
    {
        var descriptor = T.Descriptor;
        if (!descriptor.IsTag)
        {
            throw new ArgumentException($"{descriptor.Name} has data; pass its value.", nameof(entity));
        }

        AddRaw(entity, descriptor, null);
    }

    /// <summary>Removes <typeparamref name="T"/> from <paramref name="entity"/>; returns whether it had it.</summary>
    /// <exception cref="StaleEntityException">The handle is not a live Entity of this World.</exception>
    public bool Remove<T>(Entity entity)
        where T : unmanaged, IComponent
    {
        return RemoveRaw(entity, T.Descriptor);
    }

    /// <summary>
    /// A reference to the value of <typeparamref name="T"/> on <paramref name="entity"/>, for reading and writing in place. It is valid
    /// until the next structural change (adding or removing a Component, or creating or destroying an Entity).
    /// </summary>
    /// <exception cref="StaleEntityException">The handle is not a live Entity of this World.</exception>
    /// <exception cref="InvalidOperationException">The Entity does not have the Component, or it is a Tag.</exception>
    public ref T Get<T>(Entity entity)
        where T : unmanaged, IComponent
    {
        RequireAlive(entity);
        var slot = _slots[entity.Index];
        var archetype = _archetypes[slot.Archetype];
        if (!archetype.Has(T.Descriptor))
        {
            throw new InvalidOperationException($"{entity} has no {T.Descriptor.Name}.");
        }

        return ref Unsafe.AsRef<T>(CellAddress(archetype, slot.Row, archetype.ColumnOffset(T.Descriptor), sizeof(T)));
    }

    /// <summary>Copies the value of <typeparamref name="T"/> to <paramref name="value"/> and returns true when the Entity is alive and has it.</summary>
    public bool TryGet<T>(Entity entity, out T value)
        where T : unmanaged, IComponent
    {
        if (Has<T>(entity) && !T.Descriptor.IsTag)
        {
            value = Get<T>(entity);
            return true;
        }

        value = default;
        return false;
    }

    /// <summary>
    /// Runs every command of <paramref name="buffer"/> in the order it was recorded (ADR 0003's sync point). A command whose target is no
    /// longer alive when it runs is skipped and counted in the result, never applied to a different Entity.
    /// </summary>
    /// <exception cref="InvalidOperationException">The buffer was already applied.</exception>
    public CommandBufferResult Apply(CommandBuffer buffer)
    {
        ArgumentNullException.ThrowIfNull(buffer);
        buffer.MarkApplied();
        var data = buffer.Data;
        var end = buffer.Length;
        var applied = 0;
        var skipped = 0;
        for (var at = 0; at < end;)
        {
            var op = data[at];
            if (op == CommandBuffer.OpCreate)
            {
                buffer.Created.Add(Create());
                applied++;
                at += 1;
                continue;
            }

            if (op == CommandBuffer.OpSpawn)
            {
                var root = Create();
                buffer.Created.Add(root);
                if (Scenes.Spawn(buffer.Spawns[CommandBuffer.Read<int>(data, at + 1)], buffer, root))
                {
                    applied++;
                }
                else
                {
                    skipped++;
                }

                at += 5;
                continue;
            }

            var target = new Entity(CommandBuffer.Read<ulong>(data, at + 1));
            if (target.IsDeferred)
            {
                target = buffer.Created[target.DeferredOrdinal];
            }

            var next = at + 9;
            switch (op)
            {
                case CommandBuffer.OpDestroy:
                    break;
                case CommandBuffer.OpRemove:
                    next += 4;
                    break;
                default:
                    next += 8 + CommandBuffer.Read<int>(data, at + 13);
                    break;
            }

            if (!IsAlive(target))
            {
                skipped++;
                at = next;
                continue;
            }

            switch (op)
            {
                case CommandBuffer.OpDestroy:
                    Destroy(target);
                    break;
                case CommandBuffer.OpRemove:
                    RemoveRaw(target, buffer.Descriptor(CommandBuffer.Read<int>(data, at + 9)));
                    break;
                default:
                    var descriptor = buffer.Descriptor(CommandBuffer.Read<int>(data, at + 9));
                    if (descriptor.IsTag)
                    {
                        AddRaw(target, descriptor, null);
                    }
                    else
                    {
                        fixed (byte* value = &data[at + 17])
                        {
                            AddRaw(target, descriptor, value);
                        }
                    }

                    break;
            }

            applied++;
            at = next;
        }

        return new CommandBufferResult(applied, skipped);
    }

    /// <summary>Frees the World's memory. The World and every reference and span read from it must not be used afterwards.</summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        foreach (var archetype in _archetypes)
        {
            foreach (var chunk in archetype.Chunks)
            {
                NativeMemory.AlignedFree(chunk.Base);
            }

            archetype.Chunks.Clear();
            if (archetype.SpareChunk is { } spare)
            {
                NativeMemory.AlignedFree(spare.Base);
                archetype.SpareChunk = null;
            }
        }

        foreach (var block in _freeBlocks)
        {
            NativeMemory.AlignedFree((void*)block);
        }

        _freeBlocks.Clear();
    }

    /// <summary>Hands out <paramref name="count"/> consecutive Change Versions and returns the first. Only the scheduler's serial part (a batch's start) calls it.</summary>
    internal ulong ReserveVersions(int count)
    {
        var first = _changeVersion + 1;
        _changeVersion += (ulong)count;
        return first;
    }

    /// <summary>The per-System "last ran at" versions of <paramref name="owner"/> (a batch), zero until a System first runs, kept per World.</summary>
    internal ulong[] LastRunSlots(object owner, int count)
    {
        if (!_lastRun.TryGetValue(owner, out var slots))
        {
            slots = new ulong[count];
            _lastRun.Add(owner, slots);
        }

        return slots;
    }

    /// <summary>Records the version at the end of Fixed Update <paramref name="tick"/> in the tick-to-version table.</summary>
    internal void RecordTick(long tick)
    {
        if (_tickVersions.TryAdd(tick, _changeVersion))
        {
            _tickOrder.Enqueue(tick);
            if (_tickOrder.Count > TickVersionCapacity)
            {
                _tickVersions.Remove(_tickOrder.Dequeue());
            }
        }
        else
        {
            _tickVersions[tick] = _changeVersion;
        }
    }

    /// <summary>
    /// Overwrites the value of <paramref name="descriptor"/> on a live <paramref name="entity"/> with <paramref name="value"/> and stamps the column's
    /// chunk with <paramref name="version"/>; returns false, writing nothing, when the Entity is gone or lacks the Component.
    /// </summary>
    internal bool TryWriteRaw(Entity entity, ComponentDescriptor descriptor, ReadOnlySpan<byte> value, ulong version)
    {
        if (!IsAlive(entity) || descriptor.IsTag)
        {
            return false;
        }

        var slot = _slots[entity.Index];
        var archetype = _archetypes[slot.Archetype];
        var typeIndex = archetype.IndexOf(descriptor.StableId);
        if (typeIndex < 0)
        {
            return false;
        }

        value[..descriptor.Size].CopyTo(new Span<byte>(CellAddress(archetype, slot.Row, archetype.ColumnOffsetAt(typeIndex), descriptor.Size), descriptor.Size));
        archetype.Chunks[slot.Row / archetype.Capacity].Bump(typeIndex, version);
        return true;
    }

    /// <summary>The address of the value of <paramref name="descriptor"/> on a live <paramref name="entity"/>, or null when the Entity is gone or lacks the Component.</summary>
    internal byte* TryGetRaw(Entity entity, ComponentDescriptor descriptor)
    {
        if (!IsAlive(entity) || descriptor.IsTag)
        {
            return null;
        }

        var slot = _slots[entity.Index];
        var archetype = _archetypes[slot.Archetype];
        var typeIndex = archetype.IndexOf(descriptor.StableId);
        return typeIndex < 0 ? null : CellAddress(archetype, slot.Row, archetype.ColumnOffsetAt(typeIndex), descriptor.Size);
    }

    internal void AddRaw(Entity entity, ComponentDescriptor descriptor, void* data)
    {
        RequireAlive(entity);
        ref var slot = ref _slots[entity.Index];
        var from = _archetypes[slot.Archetype];
        if (!from.Has(descriptor))
        {
            _structureVersion = ++_changeVersion;
            var to = ArchetypeWith(from, descriptor);
            MoveRow(entity, ref slot, from, to);
            from = to;
        }
        else if (!descriptor.IsTag)
        {
            _structureVersion = ++_changeVersion;
            from.Chunks[slot.Row / from.Capacity].Bump(from.IndexOf(descriptor.StableId), _structureVersion);
        }

        if (!descriptor.IsTag)
        {
            var offset = from.ColumnOffset(descriptor);
            Buffer.MemoryCopy(data, CellAddress(from, slot.Row, offset, descriptor.Size), descriptor.Size, descriptor.Size);
        }
    }

    internal bool RemoveRaw(Entity entity, ComponentDescriptor descriptor)
    {
        RequireAlive(entity);
        ref var slot = ref _slots[entity.Index];
        var from = _archetypes[slot.Archetype];
        if (!from.Has(descriptor))
        {
            return false;
        }

        _structureVersion = ++_changeVersion;
        MoveRow(entity, ref slot, from, ArchetypeWithout(from, descriptor));
        return true;
    }

    private void RequireAlive(Entity entity)
    {
        if (!IsAlive(entity))
        {
            throw new StaleEntityException(entity);
        }
    }

    private static byte* CellAddress(Archetype archetype, int row, int columnOffset, int size)
    {
        var chunk = archetype.Chunks[row / archetype.Capacity];
        return chunk.Base + columnOffset + (row % archetype.Capacity) * size;
    }

    private int ComponentIndex(ComponentDescriptor descriptor)
    {
        if (_componentIndexByStableId.TryGetValue(descriptor.StableId, out var index))
        {
            if (!ReferenceEquals(_components[index], descriptor) && _components[index].Name != descriptor.Name)
            {
                throw new InvalidOperationException($"{descriptor.Name} and {_components[index].Name} have the same stable id.");
            }

            return index;
        }

        index = _components.Count;
        _components.Add(descriptor);
        _componentIndexByStableId.Add(descriptor.StableId, index);
        return index;
    }

    private Archetype ArchetypeWith(Archetype from, ComponentDescriptor descriptor)
    {
        if (ReferenceEquals(descriptor, from.LastAdded))
        {
            return from.LastAddedTarget!;
        }

        var componentIndex = ComponentIndex(descriptor);
        if (componentIndex < from.AddEdges.Length && from.AddEdges[componentIndex] is { } cached)
        {
            from.LastAdded = descriptor;
            from.LastAddedTarget = cached;
            return cached;
        }

        var types = new ComponentDescriptor[from.Types.Length + 1];
        var indices = new int[types.Length];
        var at = 0;
        var inserted = false;
        for (var i = 0; i < from.Types.Length; i++)
        {
            if (!inserted && descriptor.StableId < from.Types[i].StableId)
            {
                types[at] = descriptor;
                indices[at++] = componentIndex;
                inserted = true;
            }

            types[at] = from.Types[i];
            indices[at++] = from.WorldIndices[i];
        }

        if (!inserted)
        {
            types[at] = descriptor;
            indices[at] = componentIndex;
        }

        var to = GetOrCreateArchetype(types, indices);
        SetEdge(ref from.AddEdges, componentIndex, to);
        from.LastAdded = descriptor;
        from.LastAddedTarget = to;
        return to;
    }

    private Archetype ArchetypeWithout(Archetype from, ComponentDescriptor descriptor)
    {
        if (ReferenceEquals(descriptor, from.LastRemoved))
        {
            return from.LastRemovedTarget!;
        }

        var componentIndex = ComponentIndex(descriptor);
        if (componentIndex < from.RemoveEdges.Length && from.RemoveEdges[componentIndex] is { } cached)
        {
            from.LastRemoved = descriptor;
            from.LastRemovedTarget = cached;
            return cached;
        }

        var types = new ComponentDescriptor[from.Types.Length - 1];
        var indices = new int[types.Length];
        var at = 0;
        for (var i = 0; i < from.Types.Length; i++)
        {
            if (from.Types[i].StableId != descriptor.StableId)
            {
                types[at] = from.Types[i];
                indices[at++] = from.WorldIndices[i];
            }
        }

        var to = GetOrCreateArchetype(types, indices);
        SetEdge(ref from.RemoveEdges, componentIndex, to);
        from.LastRemoved = descriptor;
        from.LastRemovedTarget = to;
        return to;
    }

    private static void SetEdge(ref Archetype?[] edges, int index, Archetype target)
    {
        if (index >= edges.Length)
        {
            Array.Resize(ref edges, Math.Max(index + 1, edges.Length * 2));
        }

        edges[index] = target;
    }

    private Archetype GetOrCreateArchetype(ComponentDescriptor[] sortedTypes, int[] worldIndices)
    {
        var signature = new ulong[sortedTypes.Length];
        for (var i = 0; i < signature.Length; i++)
        {
            signature[i] = sortedTypes[i].StableId;
        }

        if (_archetypeBySignature.TryGetValue(signature, out var existing))
        {
            return existing;
        }

        var created = new Archetype(_archetypes.Count, sortedTypes, worldIndices);
        _archetypes.Add(created);
        _archetypeBySignature.Add(signature, created);
        return created;
    }

    /// <summary>Appends a zeroed row holding <paramref name="entity"/> and returns its row number.</summary>
    private int AppendRow(Archetype archetype, Entity entity)
    {
        var row = archetype.EntityCount;
        if (row == archetype.ChunkCount * archetype.Capacity)
        {
            if (archetype.SpareChunk is { } spare)
            {
                // The chunk this archetype emptied last: its block is all zero and its Chunk object is reusable, so a transient archetype that fills and empties every frame allocates and clears nothing.
                archetype.SpareChunk = null;
                archetype.Chunks.Add(spare);
            }
            else
            {
                archetype.Chunks.Add(new Chunk(archetype, RentBlock(), _structureVersion));
            }
        }

        var chunk = archetype.Chunks[row / archetype.Capacity];
        chunk.BumpAll(_structureVersion);
        ((Entity*)chunk.Base)[row % archetype.Capacity] = entity;
        chunk.Count++;
        archetype.EntityCount++;
        return row;
    }

    /// <summary>Removes a row by moving the archetype's last row into it, so rows stay dense, and zeroes the vacated last row.</summary>
    private void RemoveRow(Archetype archetype, int row)
    {
        var last = archetype.EntityCount - 1;
        archetype.Chunks[row / archetype.Capacity].BumpAll(_structureVersion);
        if (row != last)
        {
            var source = archetype.Chunks[last / archetype.Capacity];
            var target = archetype.Chunks[row / archetype.Capacity];
            source.BumpAll(_structureVersion);
            var sourceRow = last % archetype.Capacity;
            var targetRow = row % archetype.Capacity;
            var moved = ((Entity*)source.Base)[sourceRow];
            ((Entity*)target.Base)[targetRow] = moved;
            for (var i = 0; i < archetype.Types.Length; i++)
            {
                var type = archetype.Types[i];
                if (!type.IsTag)
                {
                    var offset = archetype.ColumnOffsetAt(i);
                    Buffer.MemoryCopy(source.Base + offset + sourceRow * type.Size, target.Base + offset + targetRow * type.Size, type.Size, type.Size);
                }
            }

            _slots[moved.Index].Row = row;
        }

        var lastChunk = archetype.Chunks[last / archetype.Capacity];
        var lastRow = last % archetype.Capacity;
        ((Entity*)lastChunk.Base)[lastRow] = default;
        for (var i = 0; i < archetype.Types.Length; i++)
        {
            var type = archetype.Types[i];
            if (!type.IsTag)
            {
                new Span<byte>(lastChunk.Base + archetype.ColumnOffsetAt(i) + lastRow * type.Size, type.Size).Clear();
            }
        }

        lastChunk.Count--;
        archetype.EntityCount--;
        if (lastChunk.Count == 0)
        {
            archetype.Chunks.RemoveAt(archetype.Chunks.Count - 1);
            if (archetype.SpareChunk is null)
            {
                archetype.SpareChunk = lastChunk;
            }
            else
            {
                ReturnBlock(lastChunk.Base);
            }
        }
    }

    /// <summary>Moves <paramref name="entity"/>'s row from one archetype to another, copying the Components both have.</summary>
    private void MoveRow(Entity entity, ref EntitySlot slot, Archetype from, Archetype to)
    {
        var oldRow = slot.Row;
        var newRow = AppendRow(to, entity);
        for (var i = 0; i < from.Types.Length; i++)
        {
            var type = from.Types[i];
            if (type.IsTag || !to.Has(type))
            {
                continue;
            }

            Buffer.MemoryCopy(
                CellAddress(from, oldRow, from.ColumnOffsetAt(i), type.Size),
                CellAddress(to, newRow, to.ColumnOffset(type), type.Size),
                type.Size,
                type.Size);
        }

        RemoveRow(from, oldRow);
        slot.Archetype = to.Id;
        slot.Row = newRow;
    }

    private byte* RentBlock()
    {
        if (_freeBlocks.Count > 0)
        {
            // A returned block is already all zero (RemoveRow zeroes every row it vacates and only a chunk with no rows is returned), so only fresh memory needs clearing.
            var returned = (byte*)_freeBlocks[^1];
            _freeBlocks.RemoveAt(_freeBlocks.Count - 1);
            return returned;
        }

        var block = (byte*)NativeMemory.AlignedAlloc((nuint)Chunk.Size, BlockAlignment);
        new Span<byte>(block, Chunk.Size).Clear();
        return block;
    }

    /// <summary>Takes back the block of a chunk with no rows left; every byte of it must be zero.</summary>
    private void ReturnBlock(byte* block) => _freeBlocks.Add((nint)block);

    private struct EntitySlot
    {
        public uint Generation;
        public bool Alive;
        public int Archetype;
        public int Row;
    }

    private sealed class SignatureComparer : IEqualityComparer<ulong[]>
    {
        public static readonly SignatureComparer Instance = new();

        public bool Equals(ulong[]? x, ulong[]? y) => x is not null && y is not null && x.AsSpan().SequenceEqual(y);

        public int GetHashCode(ulong[] obj)
        {
            var hash = new HashCode();
            foreach (var id in obj)
            {
                hash.Add(id);
            }

            return hash.ToHashCode();
        }
    }
}
