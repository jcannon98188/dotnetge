using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;

namespace DotNetGE.Ecs;

public sealed unsafe partial class World
{
    /// <summary>
    /// Frees every text no Component refers to (ADR 0018): marks the text handles found in the World's unmanaged data (every Component column, found
    /// through the generated descriptors, and the commands of the <paramref name="pending"/> Command Buffers that are not applied yet), frees the rest and
    /// bumps their slots' generations so a stale handle fails its check. The Game calls it at a Frame boundary once <see cref="TextStore.IsSweepDue"/>.
    /// Returns the number of texts freed.
    /// </summary>
    public int SweepText(params ReadOnlySpan<CommandBuffer> pending)
    {
        Text.BeginSweep();
        foreach (var archetype in _archetypes)
        {
            for (var t = 0; t < archetype.Types.Length; t++)
            {
                var type = archetype.Types[t];
                if (type.TextHandleOffsets.IsEmpty)
                {
                    continue;
                }

                var column = archetype.ColumnOffsetAt(t);
                foreach (var chunk in archetype.Chunks)
                {
                    for (var row = 0; row < chunk.Count; row++)
                    {
                        var value = chunk.Base + column + (row * type.Size);
                        foreach (var offset in type.TextHandleOffsets)
                        {
                            Text.Mark(Unsafe.ReadUnaligned<ulong>(value + offset));
                        }
                    }
                }
            }
        }

        MarkStoreText();
        foreach (var buffer in pending)
        {
            buffer.MarkTextHandles(Text);
        }

        return Text.EndSweep();
    }

    /// <summary>Captures the whole World: Entity slots, every archetype's chunks and the Text Store (ADR 0004). The World is not changed.</summary>
    public Snapshot TakeSnapshot()
    {
        var writer = new ByteWriter();
        writer.U32(Snapshot.Magic);
        writer.U32(Snapshot.FormatVersion);

        writer.U32(_nextIndex);
        for (var index = 1u; index < _nextIndex; index++)
        {
            writer.U32(_slots[index].Generation);
            writer.U8(_slots[index].Alive ? (byte)1 : (byte)0);
        }

        writer.I32(_freeCount);
        for (var i = 0; i < _freeCount; i++)
        {
            writer.U32(_freeIndices[i]);
        }

        writer.I32(_components.Count);
        foreach (var component in _components)
        {
            writer.U64(component.StableId);
            writer.I32(component.Size);
            writer.String(component.Name);
        }

        writer.I32(_archetypes.Count);
        foreach (var archetype in _archetypes)
        {
            writer.I32(archetype.Types.Length);
            foreach (var index in archetype.WorldIndices)
            {
                writer.I32(index);
            }

            writer.I32(archetype.EntityCount);
            foreach (var chunk in archetype.Chunks)
            {
                writer.Bytes(new ReadOnlySpan<byte>(chunk.Base, chunk.Count * sizeof(ulong)));
                for (var t = 0; t < archetype.Types.Length; t++)
                {
                    var type = archetype.Types[t];
                    if (!type.IsTag)
                    {
                        writer.Bytes(new ReadOnlySpan<byte>(chunk.Base + archetype.ColumnOffsetAt(t), chunk.Count * type.Size));
                    }
                }
            }
        }

        Text.Write(writer);
        WriteStores(writer);
        return Snapshot.Complete(writer);
    }

    /// <summary>
    /// Builds a new World from <paramref name="snapshot"/>. <paramref name="components"/> are the descriptors of the Component types the Snapshot may hold
    /// (for generated Components, <c>GeneratedComponents.All</c>); each Component of the Snapshot is matched to one by its stable id and must have the
    /// same size, because migrating a changed Component is Reload's descriptor diff and not part of a plain restore. The World continues exactly as the
    /// captured one would have. The caller disposes the result.
    /// </summary>
    /// <exception cref="InvalidDataException">The Snapshot is damaged, or holds a Component that <paramref name="components"/> does not have at that size.</exception>
    public static World Restore(Snapshot snapshot, IEnumerable<ComponentDescriptor> components)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentNullException.ThrowIfNull(components);
        var known = new Dictionary<ulong, ComponentDescriptor>();
        foreach (var component in components)
        {
            known[component.StableId] = component;
        }

        var world = new World();
        try
        {
            world.ReadSnapshot(snapshot.Reader(), known);
            return world;
        }
        catch
        {
            world.Dispose();
            throw;
        }
    }

    private void ReadSnapshot(ByteReader reader, Dictionary<ulong, ComponentDescriptor> known)
    {
        var nextIndex = reader.U32();
        if (nextIndex == 0 || nextIndex > (uint)(reader.Remaining / 5) + 1)
        {
            throw new InvalidDataException($"The Snapshot is damaged: {nextIndex} Entity slots do not fit the bytes that follow.");
        }

        _slots = new EntitySlot[Math.Max(16, (int)nextIndex)];
        _nextIndex = nextIndex;
        var alive = 0;
        for (var index = 1u; index < nextIndex; index++)
        {
            _slots[index].Generation = reader.U32();
            _slots[index].Alive = reader.U8() != 0;
            alive += _slots[index].Alive ? 1 : 0;
            if (_slots[index].Generation == 0)
            {
                throw new InvalidDataException($"The Snapshot is damaged: Entity slot {index} has generation 0.");
            }
        }

        _freeCount = reader.Count(4);
        _freeIndices = new uint[Math.Max(16, _freeCount)];
        for (var i = 0; i < _freeCount; i++)
        {
            _freeIndices[i] = reader.U32();
            if (_freeIndices[i] == 0 || _freeIndices[i] >= nextIndex || _slots[_freeIndices[i]].Alive)
            {
                throw new InvalidDataException($"The Snapshot is damaged: free Entity slot {_freeIndices[i]} is out of range or alive.");
            }
        }

        var componentCount = reader.Count(12);
        for (var i = 0; i < componentCount; i++)
        {
            var stableId = reader.U64();
            var size = reader.I32();
            var name = reader.String();
            if (!known.TryGetValue(stableId, out var descriptor))
            {
                throw new InvalidDataException($"The Snapshot holds Component {name}, which this build does not know. A plain restore needs every Component type; Reload migrates changed ones.");
            }

            if (descriptor.Size != size)
            {
                throw new InvalidDataException($"Component {name} is {size} bytes in the Snapshot and {descriptor.Size} bytes in this build. A plain restore needs equal layouts; Reload migrates changed ones.");
            }

            ComponentIndex(descriptor);
        }

        if (_components.Count != componentCount)
        {
            throw new InvalidDataException("The Snapshot is damaged: it lists a Component twice.");
        }

        // A Snapshot holds no Change Versions: the restored World starts counting afresh and stamps every chunk with one structural version, so a System that
        // has not run on it yet (last run 0) sees everything as changed (ADR 0013).
        _structureVersion = ++_changeVersion;
        var archetypeCount = reader.Count(8);
        var entities = 0;
        for (var a = 0; a < archetypeCount; a++)
        {
            entities += ReadArchetype(reader, a, nextIndex);
        }

        if (entities != alive)
        {
            throw new InvalidDataException($"The Snapshot is damaged: {alive} Entity slots are alive but the archetypes hold {entities} Entities.");
        }

        EntityCount = entities;
        Text = TextStore.Read(reader);
        ReadStores(reader);
        if (reader.Remaining != 0)
        {
            throw new InvalidDataException($"The Snapshot is damaged: {reader.Remaining} bytes follow the last section.");
        }
    }

    private int ReadArchetype(ByteReader reader, int id, uint nextIndex)
    {
        var typeCount = reader.Count(4);
        var types = new ComponentDescriptor[typeCount];
        var indices = new int[typeCount];
        for (var t = 0; t < typeCount; t++)
        {
            indices[t] = reader.I32();
            if (indices[t] < 0 || indices[t] >= _components.Count || (t > 0 && _components[indices[t]].StableId <= types[t - 1].StableId))
            {
                throw new InvalidDataException($"The Snapshot is damaged: archetype {id} lists Component {indices[t]} out of order or out of range.");
            }

            types[t] = _components[indices[t]];
        }

        var archetype = id == 0 && typeCount == 0 ? _archetypes[0] : GetOrCreateArchetype(types, indices);
        if (archetype.Id != id)
        {
            throw new InvalidDataException($"The Snapshot is damaged: archetype {id} repeats an earlier one.");
        }

        var count = reader.I32();
        if (count < 0 || (long)count * sizeof(ulong) > reader.Remaining)
        {
            throw new InvalidDataException($"The Snapshot is damaged: archetype {id} claims {count} Entities.");
        }

        for (var row = 0; row < count; row += archetype.Capacity)
        {
            var rows = Math.Min(archetype.Capacity, count - row);
            var chunk = new Chunk(archetype, RentBlock(), _structureVersion);
            archetype.Chunks.Add(chunk);
            reader.Bytes(rows * sizeof(ulong)).CopyTo(new Span<byte>(chunk.Base, rows * sizeof(ulong)));
            for (var t = 0; t < archetype.Types.Length; t++)
            {
                var type = archetype.Types[t];
                if (!type.IsTag)
                {
                    reader.Bytes(rows * type.Size).CopyTo(new Span<byte>(chunk.Base + archetype.ColumnOffsetAt(t), rows * type.Size));
                }
            }

            chunk.Count = rows;
            archetype.EntityCount += rows;
            for (var r = 0; r < rows; r++)
            {
                var entity = ((Entity*)chunk.Base)[r];
                if (entity.Index == 0 || entity.Index >= nextIndex || !_slots[entity.Index].Alive || _slots[entity.Index].Generation != entity.Generation)
                {
                    throw new InvalidDataException($"The Snapshot is damaged: archetype {id} row {row + r} holds {entity}, which is not an alive Entity of the Snapshot.");
                }

                _slots[entity.Index].Archetype = id;
                _slots[entity.Index].Row = row + r;
            }
        }

        return count;
    }
}
