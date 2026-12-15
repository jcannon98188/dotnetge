using System;
using System.Collections.Generic;

namespace DotNetGE.Ecs;

/// <summary>
/// The per-tick ring buffer a Client rewinds from when it re-runs a Prediction Set (ADR 0013). For each of the last <see cref="Depth"/> ticks it
/// holds the columns the set writes, on <see cref="Predicted"/> Entities, in a fixed-stride layout: per row the Entity handle, a mask of which
/// columns the Entity had, then every column's bytes. It copies bytes by <see cref="ComponentDescriptor"/> sizes, not through a whole-World container.
/// </summary>
/// <remarks>The ADR keys rows by Network Id; Network Ids live in the optional networking package, so the core keys them by Entity handle.</remarks>
[UnstableApi]
public sealed unsafe class RewindRing
{
    /// <summary>The default depth: 60 ticks, about one second at the default Fixed Update rate.</summary>
    public const int DefaultDepth = 60;

    private const int HeaderBytes = sizeof(ulong) * 2;

    private readonly ComponentDescriptor[] _columns;
    private readonly int[] _columnOffsets;
    private readonly int _stride;
    private readonly Slot[] _slots;
    private int _oldest;
    private int _count;

    /// <summary>Creates a ring that rewinds <paramref name="columns"/> (Tags are ignored) for the last <paramref name="depth"/> ticks.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The depth is below 1, or more than 64 columns are given.</exception>
    public RewindRing(IReadOnlyList<ComponentDescriptor> columns, int depth = DefaultDepth)
    {
        ArgumentNullException.ThrowIfNull(columns);
        ArgumentOutOfRangeException.ThrowIfLessThan(depth, 1);
        var list = new List<ComponentDescriptor>();
        foreach (var column in columns)
        {
            if (!column.IsTag)
            {
                list.Add(column);
            }
        }

        ArgumentOutOfRangeException.ThrowIfGreaterThan(list.Count, 64, nameof(columns));
        _columns = [.. list];
        _columnOffsets = new int[_columns.Length];
        var at = HeaderBytes;
        for (var i = 0; i < _columns.Length; i++)
        {
            _columnOffsets[i] = at;
            at += _columns[i].Size;
        }

        _stride = at;
        Depth = depth;
        _slots = new Slot[depth];
    }

    /// <summary>The number of ticks the ring keeps.</summary>
    public int Depth { get; }

    /// <summary>The number of ticks held now.</summary>
    public int Count => _count;

    /// <summary>The Components the ring rewinds.</summary>
    public IReadOnlyList<ComponentDescriptor> Columns => _columns;

    /// <summary>The oldest tick held, or -1 when the ring is empty.</summary>
    public long OldestTick => _count == 0 ? -1 : _slots[_oldest].Tick;

    /// <summary>The newest tick held, or -1 when the ring is empty.</summary>
    public long NewestTick => _count == 0 ? -1 : _slots[(_oldest + _count - 1) % Depth].Tick;

    /// <summary>True when the ring holds tick <paramref name="tick"/>. An authoritative tick older than the ring is not held: the Client skips the re-run and snaps.</summary>
    public bool Contains(long tick) => Find(tick) >= 0;

    /// <summary>
    /// Records the rewound columns of every <see cref="Predicted"/> Entity of <paramref name="world"/> as the state at the start of
    /// <paramref name="tick"/>. Capturing a tick already held replaces it (a re-run corrects its ticks); a new tick must be later than the newest held,
    /// and the oldest tick is dropped when the ring is full.
    /// </summary>
    /// <exception cref="ArgumentException">The tick is earlier than the newest held and not held itself.</exception>
    public void Capture(World world, long tick)
    {
        ArgumentNullException.ThrowIfNull(world);
        var index = Find(tick);
        if (index < 0)
        {
            if (_count > 0 && tick < NewestTick)
            {
                throw new ArgumentException($"Tick {tick} is older than the newest tick {NewestTick} held and is not in the ring.", nameof(tick));
            }

            if (_count == Depth)
            {
                _oldest = (_oldest + 1) % Depth;
                _count--;
            }

            index = (_oldest + _count) % Depth;
            _count++;
        }

        var rows = 0;
        for (var a = 0; a < world.ArchetypeCount; a++)
        {
            var archetype = world.GetArchetype(a);
            if (archetype.Has(Predicted.Descriptor))
            {
                rows += archetype.EntityCount;
            }
        }

        ref var slot = ref _slots[index];
        slot.Tick = tick;
        slot.Rows = rows;
        if (slot.Data is null || slot.Data.Length < rows * _stride)
        {
            slot.Data = new byte[Math.Max(rows * _stride, 1)];
        }

        fixed (byte* data = slot.Data)
        {
            var at = 0;
            for (var a = 0; a < world.ArchetypeCount; a++)
            {
                var archetype = world.GetArchetype(a);
                if (!archetype.Has(Predicted.Descriptor))
                {
                    continue;
                }

                var typeIndexes = new int[_columns.Length];
                ulong mask = 0;
                for (var i = 0; i < _columns.Length; i++)
                {
                    typeIndexes[i] = archetype.IndexOf(_columns[i].StableId);
                    if (typeIndexes[i] >= 0)
                    {
                        mask |= 1UL << i;
                    }
                }

                for (var c = 0; c < archetype.ChunkCount; c++)
                {
                    var chunk = archetype.GetChunk(c);
                    for (var row = 0; row < chunk.Count; row++)
                    {
                        var target = data + (at * _stride);
                        ((ulong*)target)[0] = chunk.Entities[row].Value;
                        ((ulong*)target)[1] = mask;
                        for (var i = 0; i < _columns.Length; i++)
                        {
                            var size = _columns[i].Size;
                            if (typeIndexes[i] >= 0)
                            {
                                Buffer.MemoryCopy(chunk.Base + archetype.ColumnOffsetAt(typeIndexes[i]) + (row * size), target + _columnOffsets[i], size, size);
                            }
                            else
                            {
                                new Span<byte>(target + _columnOffsets[i], size).Clear();
                            }
                        }

                        at++;
                    }
                }
            }
        }
    }

    /// <summary>
    /// Writes the values held for <paramref name="tick"/> back into <paramref name="world"/>: every Entity still alive, still <see cref="Predicted"/>
    /// and still holding a column gets that column's old bytes. Entities created since are left alone. The columns are stamped with a new Change
    /// Version so readers of the stamps see the rewind. Returns false, changing nothing, when the ring does not hold the tick.
    /// </summary>
    public bool TryRestore(World world, long tick)
    {
        ArgumentNullException.ThrowIfNull(world);
        var index = Find(tick);
        if (index < 0)
        {
            return false;
        }

        var slot = _slots[index];
        var version = world.ReserveVersions(1);
        fixed (byte* data = slot.Data!)
        {
            for (var row = 0; row < slot.Rows; row++)
            {
                var source = data + (row * _stride);
                var entity = new Entity(((ulong*)source)[0]);
                var mask = ((ulong*)source)[1];
                if (!world.Has<Predicted>(entity))
                {
                    continue;
                }

                for (var i = 0; i < _columns.Length; i++)
                {
                    if ((mask & (1UL << i)) != 0)
                    {
                        world.TryWriteRaw(entity, _columns[i], new ReadOnlySpan<byte>(source + _columnOffsets[i], _columns[i].Size), version);
                    }
                }
            }
        }

        return true;
    }

    /// <summary>Forgets every tick.</summary>
    public void Clear()
    {
        _oldest = 0;
        _count = 0;
    }

    private int Find(long tick)
    {
        for (var i = 0; i < _count; i++)
        {
            var index = (_oldest + i) % Depth;
            if (_slots[index].Tick == tick)
            {
                return index;
            }
        }

        return -1;
    }

    private struct Slot
    {
        public long Tick;
        public int Rows;
        public byte[]? Data;
    }
}
