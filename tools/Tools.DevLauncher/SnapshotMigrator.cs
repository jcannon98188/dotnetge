using System;
using System.Collections.Generic;
using System.IO;
using DotNetGE.Ecs;

namespace DotNetGE.Tools.DevLauncher;

/// <summary>
/// Rewrites a Snapshot taken from the old build of a Game Module into one the new build's World can restore (ADR 0004). A Component the new build still has is carried over;
/// one whose layout changed is rebuilt value by value (fields that kept their name and kind are copied, a field that was only renamed is followed when that is unambiguous,
/// everything else starts zeroed, then the authored <see cref="ComponentConverterAttribute"/> method, if there is one, runs); one the new build no longer has is dropped from every Entity.
/// Entities, their generations and the Text Store are untouched, so every Entity handle and text handle in the data stays valid. When nothing changed, the bytes come out identical.
/// The result is an ordinary Snapshot: <see cref="World.Restore"/> reads it unchanged.
/// </summary>
internal static class SnapshotMigrator
{
    /// <summary>Rewrites <paramref name="snapshot"/> for the new build.</summary>
    /// <param name="snapshot">A Snapshot of a World of the old build.</param>
    /// <param name="oldComponents">The Components of the old build, which say how the old values were laid out.</param>
    /// <param name="newComponents">The Components of the new build.</param>
    /// <param name="converters">The authored converters of the new build.</param>
    /// <param name="notes">Receives one line for each thing a developer should know about (a Component that changed, a field that was dropped, a rename that was inferred).</param>
    /// <exception cref="InvalidDataException">The Snapshot is damaged, or does not match the old build's Components.</exception>
    public static Snapshot Migrate(Snapshot snapshot, IEnumerable<ComponentDescriptor> oldComponents, IEnumerable<ComponentDescriptor> newComponents, IReadOnlyList<ConverterBinding> converters, IList<string> notes)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        var oldById = new Dictionary<ulong, ComponentDescriptor>();
        foreach (var component in oldComponents)
        {
            oldById[component.StableId] = component;
        }

        var newById = new Dictionary<ulong, ComponentDescriptor>();
        var newByName = new Dictionary<string, ComponentDescriptor>(StringComparer.Ordinal);
        foreach (var component in newComponents)
        {
            newById[component.StableId] = component;
            newByName[component.Name] = component;
        }

        foreach (var converter in converters)
        {
            if (!newByName.ContainsKey(converter.Component))
            {
                notes.Add($"The converter {converter.Method} names Component {converter.Component}, which the new build does not have; it is not used.");
            }
        }

        var reader = snapshot.Reader();
        var writer = new ByteWriter();
        writer.U32(Snapshot.Magic);
        writer.U32(Snapshot.FormatVersion);

        var nextIndex = reader.U32();
        writer.U32(nextIndex);
        for (var index = 1u; index < nextIndex; index++)
        {
            writer.U32(reader.U32());
            writer.U8(reader.U8());
        }

        var freeCount = reader.Count(4);
        writer.I32(freeCount);
        for (var i = 0; i < freeCount; i++)
        {
            writer.U32(reader.U32());
        }

        var plans = ReadPlans(reader, oldById, newById, newByName, converters, notes);
        var kept = new List<Plan>();
        var keptIds = new HashSet<ulong>();
        foreach (var plan in plans)
        {
            if (plan.New is null)
            {
                continue;
            }

            if (!keptIds.Add(plan.New.StableId))
            {
                throw new InvalidDataException($"Two Components of the Snapshot become {plan.New.Name} in the new build; a converter's From must name a Component the new build no longer has.");
            }

            plan.NewIndex = kept.Count;
            kept.Add(plan);
        }

        writer.I32(kept.Count);
        foreach (var plan in kept)
        {
            writer.U64(plan.New!.StableId);
            writer.I32(plan.New.Size);
            writer.String(plan.New.Name);
        }

        var archetypeCount = reader.Count(8);
        var merged = new List<Merged>();
        var byKey = new Dictionary<string, Merged>(StringComparer.Ordinal);
        for (var a = 0; a < archetypeCount; a++)
        {
            ReadArchetype(reader, plans, merged, byKey);
        }

        writer.I32(merged.Count);
        foreach (var archetype in merged)
        {
            Write(writer, archetype);
        }

        // The Text Store is the rest of the Snapshot, and it does not depend on any Component layout: handles in the data stay valid.
        writer.Bytes(reader.Bytes(reader.Remaining));
        return Snapshot.Complete(writer);
    }

    private static List<Plan> ReadPlans(ByteReader reader, Dictionary<ulong, ComponentDescriptor> oldById, Dictionary<ulong, ComponentDescriptor> newById, Dictionary<string, ComponentDescriptor> newByName, IReadOnlyList<ConverterBinding> converters, IList<string> notes)
    {
        var renames = new Dictionary<string, ConverterBinding>(StringComparer.Ordinal);
        var byTarget = new Dictionary<string, ConverterBinding>(StringComparer.Ordinal);
        foreach (var converter in converters)
        {
            byTarget[converter.Component] = converter;
            if (converter.From is not null)
            {
                renames[converter.From] = converter;
            }
        }

        var count = reader.Count(12);
        var plans = new List<Plan>(count);
        for (var i = 0; i < count; i++)
        {
            var id = reader.U64();
            var size = reader.I32();
            var name = reader.String();
            var plan = new Plan { OldSize = size, OldName = name };
            plans.Add(plan);

            ComponentDescriptor? known = oldById.GetValueOrDefault(id);
            if (known is not null && known.Size != size)
            {
                throw new InvalidDataException($"Component {name} is {size} bytes in the Snapshot and {known.Size} bytes in the old build: the Snapshot is not of the build being replaced.");
            }

            plan.OldDescriptor = known ?? new ComponentDescriptor(id, name, size, size == 0);
            var renamed = false;
            if (newById.TryGetValue(id, out var sameName))
            {
                plan.New = sameName;
            }
            else if (renames.TryGetValue(name, out var rename) && newByName.TryGetValue(rename.Component, out var renamedTo))
            {
                plan.New = renamedTo;
                renamed = true;
            }
            else
            {
                notes.Add($"Component {name} no longer exists: its values are dropped from every Entity that had it.");
                continue;
            }

            var target = plan.New!;
            if (known is null)
            {
                if (target.Size != size)
                {
                    throw new InvalidDataException($"Component {name} is not part of the old build's registry and changed size ({size} to {target.Size} bytes), so there is no way to know how to convert it.");
                }

                continue;
            }

            var oldHasFields = known.Fields.Length > 0;
            var newHasFields = target.Fields.Length > 0;
            plan.Changed = renamed || known.Size != target.Size || (oldHasFields && newHasFields && known.LayoutHash != target.LayoutHash);
            if (!plan.Changed)
            {
                continue;
            }

            plan.Copies = MatchFields(known, target, notes, renamed ? name : null);
            if (byTarget.TryGetValue(target.Name, out var binding))
            {
                plan.Converter = binding.Invoke;
                notes.Add($"Component {target.Name} changed: converted with {binding.Method}.");
            }
            else
            {
                notes.Add($"Component {target.Name} changed and has no [ComponentConverter]: only the fields the diff could match are carried over.");
            }
        }

        return plans;
    }

    private static FieldCopy[] MatchFields(ComponentDescriptor old, ComponentDescriptor current, IList<string> notes, string? renamedFrom)
    {
        if (renamedFrom is not null)
        {
            notes.Add($"Component {renamedFrom} is now {current.Name}.");
        }

        var oldFields = old.Fields.ToArray();
        var newFields = current.Fields.ToArray();
        var copies = new List<FieldCopy>();
        if (oldFields.Length == 0 || newFields.Length == 0)
        {
            if (old.Size == current.Size)
            {
                if (old.Size > 0)
                {
                    copies.Add(new FieldCopy(0, 0, old.Size));
                }
            }
            else
            {
                notes.Add($"Component {current.Name} changed size ({old.Size} to {current.Size} bytes) and one side lists no fields, so its values restart zeroed.");
            }

            return [.. copies];
        }

        var oldMatched = new bool[oldFields.Length];
        var newMatched = new bool[newFields.Length];
        for (var n = 0; n < newFields.Length; n++)
        {
            for (var o = 0; o < oldFields.Length; o++)
            {
                if (!oldMatched[o] && oldFields[o].Name == newFields[n].Name && oldFields[o].Kind == newFields[n].Kind && oldFields[o].Size == newFields[n].Size)
                {
                    copies.Add(new FieldCopy(oldFields[o].Offset, newFields[n].Offset, newFields[n].Size));
                    oldMatched[o] = true;
                    newMatched[n] = true;
                    break;
                }
            }
        }

        // A field that was only renamed: the one leftover old field and the one leftover new field of the same kind and size.
        for (var n = 0; n < newFields.Length; n++)
        {
            if (newMatched[n])
            {
                continue;
            }

            var candidates = 0;
            var candidate = -1;
            for (var o = 0; o < oldFields.Length; o++)
            {
                if (!oldMatched[o] && oldFields[o].Kind == newFields[n].Kind && oldFields[o].Size == newFields[n].Size)
                {
                    candidates++;
                    candidate = o;
                }
            }

            var rivals = 0;
            for (var m = 0; m < newFields.Length; m++)
            {
                if (!newMatched[m] && newFields[m].Kind == newFields[n].Kind && newFields[m].Size == newFields[n].Size)
                {
                    rivals++;
                }
            }

            if (candidates == 1 && rivals == 1)
            {
                copies.Add(new FieldCopy(oldFields[candidate].Offset, newFields[n].Offset, newFields[n].Size));
                oldMatched[candidate] = true;
                newMatched[n] = true;
                notes.Add($"{current.Name}: field {oldFields[candidate].Name} is followed as {newFields[n].Name} (the only field of its kind and size that changed).");
            }
        }

        for (var n = 0; n < newFields.Length; n++)
        {
            if (!newMatched[n])
            {
                notes.Add($"{current.Name}: field {newFields[n].Name} is new and starts zeroed.");
            }
        }

        for (var o = 0; o < oldFields.Length; o++)
        {
            if (!oldMatched[o])
            {
                notes.Add($"{current.Name}: field {oldFields[o].Name} no longer exists and its values are dropped.");
            }
        }

        return [.. copies];
    }

    private static void ReadArchetype(ByteReader reader, List<Plan> plans, List<Merged> merged, Dictionary<string, Merged> byKey)
    {
        var typeCount = reader.Count(4);
        var indices = new int[typeCount];
        var sizes = new int[typeCount];
        for (var t = 0; t < typeCount; t++)
        {
            indices[t] = reader.I32();
            if (indices[t] < 0 || indices[t] >= plans.Count)
            {
                throw new InvalidDataException($"The Snapshot is damaged: an archetype lists Component {indices[t]}, which is out of range.");
            }

            sizes[t] = plans[indices[t]].OldSize;
        }

        var count = reader.I32();
        if (count < 0 || (long)count * sizeof(ulong) > reader.Remaining)
        {
            throw new InvalidDataException($"The Snapshot is damaged: an archetype claims {count} Entities.");
        }

        var capacity = Archetype.CapacityOf(sizes);
        if (capacity <= 0)
        {
            throw new InvalidDataException("The Snapshot holds an archetype whose Components do not fit in a chunk.");
        }

        var entities = new byte[count * sizeof(ulong)];
        var columns = new byte[typeCount][];
        for (var t = 0; t < typeCount; t++)
        {
            columns[t] = sizes[t] == 0 ? [] : new byte[count * sizes[t]];
        }

        for (var row = 0; row < count; row += capacity)
        {
            var rows = Math.Min(capacity, count - row);
            reader.Bytes(rows * sizeof(ulong)).CopyTo(entities.AsSpan(row * sizeof(ulong)));
            for (var t = 0; t < typeCount; t++)
            {
                if (sizes[t] > 0)
                {
                    reader.Bytes(rows * sizes[t]).CopyTo(columns[t].AsSpan(row * sizes[t]));
                }
            }
        }

        // What each surviving Component becomes, in the order the Snapshot format wants them: by stable id.
        var survivors = new List<(Plan Plan, byte[] Column)>();
        for (var t = 0; t < typeCount; t++)
        {
            var plan = plans[indices[t]];
            if (plan.New is not null)
            {
                survivors.Add((plan, ConvertColumn(plan, columns[t], count)));
            }
        }

        survivors.Sort(static (left, right) => left.Plan.New!.StableId.CompareTo(right.Plan.New!.StableId));
        var key = string.Join(',', survivors.ConvertAll(static s => s.Plan.NewIndex.ToString(System.Globalization.CultureInfo.InvariantCulture)));
        if (!byKey.TryGetValue(key, out var target))
        {
            target = new Merged(survivors.ConvertAll(static s => s.Plan.NewIndex).ToArray(), survivors.ConvertAll(static s => s.Plan.New!.Size).ToArray());
            byKey[key] = target;
            merged.Add(target);
        }

        target.Add(entities, count, survivors.ConvertAll(static s => s.Column));
    }

    /// <summary>Rebuilds one column for the new layout: the old values field by field, then the converter. An unchanged Component keeps its bytes.</summary>
    private static byte[] ConvertColumn(Plan plan, byte[] oldColumn, int rows)
    {
        if (!plan.Changed)
        {
            return oldColumn;
        }

        var newSize = plan.New!.Size;
        var oldSize = plan.OldSize;
        if (newSize == 0)
        {
            return [];
        }

        var result = new byte[rows * newSize];
        for (var r = 0; r < rows; r++)
        {
            var oldValue = oldSize == 0 ? default : new ReadOnlySpan<byte>(oldColumn, r * oldSize, oldSize);
            var newValue = result.AsSpan(r * newSize, newSize);
            foreach (var copy in plan.Copies)
            {
                oldValue.Slice(copy.OldOffset, copy.Size).CopyTo(newValue.Slice(copy.NewOffset, copy.Size));
            }

            if (plan.Converter is { } converter)
            {
                var conversion = new ComponentConversion(plan.OldDescriptor!, oldValue, plan.New, newValue);
                converter(in conversion);
            }
        }

        return result;
    }

    private static void Write(ByteWriter writer, Merged archetype)
    {
        writer.I32(archetype.Indices.Length);
        foreach (var index in archetype.Indices)
        {
            writer.I32(index);
        }

        writer.I32(archetype.Count);
        var entities = Join(archetype.Entities);
        var columns = new byte[archetype.Indices.Length][];
        for (var t = 0; t < columns.Length; t++)
        {
            columns[t] = Join(archetype.Columns[t]);
        }

        var capacity = Archetype.CapacityOf(archetype.Sizes);
        for (var row = 0; row < archetype.Count; row += capacity)
        {
            var rows = Math.Min(capacity, archetype.Count - row);
            writer.Bytes(entities.AsSpan(row * sizeof(ulong), rows * sizeof(ulong)));
            for (var t = 0; t < columns.Length; t++)
            {
                if (archetype.Sizes[t] > 0)
                {
                    writer.Bytes(columns[t].AsSpan(row * archetype.Sizes[t], rows * archetype.Sizes[t]));
                }
            }
        }
    }

    private static byte[] Join(List<byte[]> parts)
    {
        if (parts.Count == 1)
        {
            return parts[0];
        }

        var total = 0;
        foreach (var part in parts)
        {
            total += part.Length;
        }

        var result = new byte[total];
        var at = 0;
        foreach (var part in parts)
        {
            part.CopyTo(result, at);
            at += part.Length;
        }

        return result;
    }

    private readonly record struct FieldCopy(int OldOffset, int NewOffset, int Size);

    private sealed class Plan
    {
        public int OldSize { get; init; }

        public string OldName { get; init; } = string.Empty;

        public ComponentDescriptor? OldDescriptor { get; set; }

        public ComponentDescriptor? New { get; set; }

        public int NewIndex { get; set; } = -1;

        public bool Changed { get; set; }

        public FieldCopy[] Copies { get; set; } = [];

        public ConverterInvoker? Converter { get; set; }
    }

    /// <summary>The Entities of every old archetype that became one new archetype, with their columns, until they are written out.</summary>
    private sealed class Merged
    {
        public Merged(int[] indices, int[] sizes)
        {
            Indices = indices;
            Sizes = sizes;
            Columns = new List<byte[]>[indices.Length];
            for (var t = 0; t < Columns.Length; t++)
            {
                Columns[t] = [];
            }
        }

        public int[] Indices { get; }

        public int[] Sizes { get; }

        public List<byte[]> Entities { get; } = [];

        public List<byte[]>[] Columns { get; }

        public int Count { get; private set; }

        public void Add(byte[] entities, int count, List<byte[]> columns)
        {
            Entities.Add(entities);
            for (var t = 0; t < columns.Count; t++)
            {
                Columns[t].Add(columns[t]);
            }

            Count += count;
        }
    }
}
