using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using DotNetGE.Ecs;

namespace DotNetGE.Net;

/// <summary>Translates between an Entity handle, which never leaves its World, and the Network Id that names the same Entity on every machine.</summary>
internal interface IEntityMap
{
    /// <summary>The Network Id of <paramref name="entity"/>, or 0 when it has none (not replicated, or gone).</summary>
    uint NetIdOf(Entity entity);

    /// <summary>The live Entity with Network Id <paramref name="netId"/>, or the null Entity.</summary>
    Entity EntityOf(uint netId);
}

/// <summary>
/// What the two ends of a Connection must agree on before they exchange state: which Components replicate and which messages exist, each with the layout the generator measured.
/// The Components are sorted by stable id, so an index into the list means the same Component on both ends and travels as a small number.
/// </summary>
internal sealed class ReplicationSchema
{
    /// <summary>Bumped when the wire format changes in a way an old peer cannot read.</summary>
    public const ushort ProtocolVersion = 2;

    private readonly Dictionary<ulong, int> _componentIndex = [];
    private readonly Dictionary<ulong, int> _messageIndex = [];

    public ReplicationSchema(IReadOnlyList<ComponentDescriptor>? components, IReadOnlyList<NetMessageDescriptor>? messages, IReadOnlyList<ComponentDescriptor>? inputs = null)
    {
        var replicated = new List<ComponentDescriptor>();
        foreach (var descriptor in components ?? [])
        {
            if (descriptor.IsReplicated && descriptor.StableId != NetworkId.Descriptor.StableId && !replicated.Exists(d => d.StableId == descriptor.StableId))
            {
                replicated.Add(descriptor);
            }
        }

        replicated.Sort((a, b) => a.StableId.CompareTo(b.StableId));
        Components = [.. replicated];
        for (var i = 0; i < Components.Length; i++)
        {
            _componentIndex.Add(Components[i].StableId, i);
        }

        var known = new List<NetMessageDescriptor>();
        foreach (var descriptor in messages ?? [])
        {
            if (!known.Exists(d => d.StableId == descriptor.StableId))
            {
                known.Add(descriptor);
            }
        }

        known.Sort((a, b) => a.StableId.CompareTo(b.StableId));
        Messages = [.. known];
        for (var i = 0; i < Messages.Length; i++)
        {
            _messageIndex.Add(Messages[i].StableId, i);
        }

        var hash = 14695981039346656037UL;
        hash = Mix(hash, ProtocolVersion);
        hash = Mix(hash, (ulong)Components.Length);
        foreach (var component in Components)
        {
            hash = Mix(hash, component.StableId);
            hash = Mix(hash, component.LayoutHash);
        }

        hash = Mix(hash, (ulong)Messages.Length);
        foreach (var message in Messages)
        {
            hash = Mix(hash, message.StableId);
            hash = Mix(hash, message.LayoutHash);
        }

        var inputList = new List<ComponentDescriptor>();
        foreach (var descriptor in inputs ?? [])
        {
            if (descriptor.IsTag || descriptor.IsReplicated)
            {
                throw new ArgumentException($"{descriptor.Name} cannot be an input Component: an input is data the Client sends, so it is neither a Tag nor replicated.", nameof(inputs));
            }

            foreach (var field in descriptor.Fields)
            {
                if (field.Kind is ComponentFieldKind.Entity or ComponentFieldKind.TextHandle)
                {
                    throw new ArgumentException($"{descriptor.Name} cannot be an input Component: its field {field.Name} is an Entity or a text, which only mean something inside one World.", nameof(inputs));
                }
            }

            if (!inputList.Exists(d => d.StableId == descriptor.StableId))
            {
                inputList.Add(descriptor);
            }
        }

        inputList.Sort((a, b) => a.StableId.CompareTo(b.StableId));
        Inputs = [.. inputList];
        hash = Mix(hash, (ulong)Inputs.Length);
        foreach (var input in Inputs)
        {
            hash = Mix(hash, input.StableId);
            hash = Mix(hash, input.LayoutHash);
        }

        Hash = hash;
    }

    /// <summary>The replicated Components, sorted by stable id.</summary>
    public ComponentDescriptor[] Components { get; }

    /// <summary>The message types, sorted by stable id.</summary>
    public NetMessageDescriptor[] Messages { get; }

    /// <summary>The input Components a Client sends and the Server applies (ADR 0005), sorted by stable id.</summary>
    public ComponentDescriptor[] Inputs { get; }

    /// <summary>A hash of everything above; the handshake compares it.</summary>
    public ulong Hash { get; }

    public int ComponentIndex(ulong stableId) => _componentIndex.TryGetValue(stableId, out var index) ? index : -1;

    public int MessageIndex(ulong stableId) => _messageIndex.TryGetValue(stableId, out var index) ? index : -1;

    public int InputIndex(ulong stableId) => Array.FindIndex(Inputs, d => d.StableId == stableId);

    private static ulong Mix(ulong hash, ulong value)
    {
        for (var i = 0; i < 8; i++)
        {
            hash = (hash ^ ((value >> (8 * i)) & 0xFF)) * 1099511628211UL;
        }

        return hash;
    }
}

/// <summary>
/// The wire form of one Component or message value, field by field from the generated field list (ADR 0005: no raw chunk copies). Padding and bytes the generator did not list never travel;
/// an Entity field travels as a Network Id and a TextHandle as the text it names, because neither means anything outside its World.
/// </summary>
internal static unsafe class FieldCodec
{
    public static void Write(WireWriter writer, int size, ReadOnlySpan<ComponentField> fields, byte* value, IEntityMap map, TextStore? text)
    {
        if (fields.Length == 0)
        {
            writer.Bytes(new ReadOnlySpan<byte>(value, size));
            return;
        }

        foreach (var field in fields)
        {
            var at = value + field.Offset;
            switch (field.Kind)
            {
                case ComponentFieldKind.Entity:
                    writer.U32(map.NetIdOf(new Entity(Unsafe.ReadUnaligned<ulong>(at))));
                    break;
                case ComponentFieldKind.TextHandle:
                    WriteText(writer, Unsafe.ReadUnaligned<ulong>(at), text);
                    break;
                default:
                    writer.Bytes(new ReadOnlySpan<byte>(at, field.Size));
                    break;
            }
        }
    }

    /// <summary>Reads one value into <paramref name="value"/>, which holds the current value (or zeros), so what the wire form leaves out keeps its value.</summary>
    public static void Read(ref WireReader reader, int size, ReadOnlySpan<ComponentField> fields, byte* value, IEntityMap map, World? world)
    {
        if (fields.Length == 0)
        {
            reader.Bytes(size).CopyTo(new Span<byte>(value, size));
            return;
        }

        foreach (var field in fields)
        {
            var at = value + field.Offset;
            switch (field.Kind)
            {
                case ComponentFieldKind.Entity:
                    Unsafe.WriteUnaligned(at, map.EntityOf(reader.U32()).Value);
                    break;
                case ComponentFieldKind.TextHandle:
                    ReadText(ref reader, at, world);
                    break;
                default:
                    reader.Bytes(field.Size).CopyTo(new Span<byte>(at, field.Size));
                    break;
            }
        }
    }

    private static void WriteText(WireWriter writer, ulong handle, TextStore? text)
    {
        if (handle == 0 || text is null || !text.TryGet(new TextHandle(handle), out var value))
        {
            writer.U8(0);
            return;
        }

        writer.U8(1);
        writer.String(value.Text);
        var spans = value.Spans;
        writer.Var((ulong)spans.Length);
        foreach (var span in spans)
        {
            writer.Var((ulong)span.Start);
            writer.Var((ulong)span.Length);
            writer.U32(span.Color);
            writer.U32(BitConverter.SingleToUInt32Bits(span.Size));
            writer.U16(span.Weight);
            writer.U64(span.Font);
        }
    }

    private static void ReadText(ref WireReader reader, byte* at, World? world)
    {
        if (reader.U8() == 0)
        {
            Unsafe.WriteUnaligned(at, 0UL);
            return;
        }

        var text = reader.String();
        var count = reader.Count(20);
        var spans = new TextSpan[count];
        for (var i = 0; i < count; i++)
        {
            spans[i] = new TextSpan((int)reader.Var(), (int)reader.Var(), reader.U32(), BitConverter.UInt32BitsToSingle(reader.U32()), reader.U16(), reader.U64());
        }

        if (world is null)
        {
            throw new InvalidDataException("A message carried a text.");
        }

        var value = new TextValue(text, spans);
        var existing = new TextHandle(Unsafe.ReadUnaligned<ulong>(at));
        if (!existing.IsNone && world.Text.TryGet(existing, out var current) && current.Equals(value))
        {
            return;
        }

        Unsafe.WriteUnaligned(at, world.Text.Create(value).Value);
    }
}

/// <summary>One replicated Entity as the Server last captured it: its Network Id and, per replicated Component (by schema index), the wire form of its value or null when it does not have it.</summary>
internal sealed class EntityState
{
    public EntityState(uint netId, Entity entity, byte[]?[] components)
    {
        NetId = netId;
        Entity = entity;
        Components = components;
    }

    public uint NetId { get; }

    /// <summary>The Server's Entity; the null Entity on a Client, which has no use for it.</summary>
    public Entity Entity { get; }

    public byte[]?[] Components { get; }
}

/// <summary>The replicated state of a World at one tick. It is never changed once built, so it can be kept as the baseline of a delta and shared between snapshots.</summary>
internal sealed class StateSnapshot
{
    public static readonly StateSnapshot Empty = new(0, []);

    public StateSnapshot(long tick, Dictionary<uint, EntityState> entities)
    {
        Tick = tick;
        Entities = entities;
    }

    public long Tick { get; }

    public Dictionary<uint, EntityState> Entities { get; }
}

/// <summary>
/// The state message (ADR 0005): what changed between a baseline the receiver is known to hold and the current state. A join sends it against the empty baseline, so full state and delta
/// are one encoder. Layout: tick, baseline tick, the newest input tick of the receiver the Server had applied by then (0 when none), the despawned Network Ids, then per changed Entity its id, the Components whose value changed (index and bytes) and the ones it lost.
/// </summary>
internal static class StateDelta
{
    public static void Encode(WireWriter writer, ReplicationSchema schema, long tick, long baselineTick, long inputTick, StateSnapshot baseline, StateSnapshot current)
    {
        writer.Var((ulong)tick);
        writer.Var((ulong)baselineTick);
        writer.Var((ulong)inputTick);

        var despawned = new List<uint>();
        foreach (var netId in baseline.Entities.Keys)
        {
            if (!current.Entities.ContainsKey(netId))
            {
                despawned.Add(netId);
            }
        }

        despawned.Sort();
        writer.Var((ulong)despawned.Count);
        foreach (var netId in despawned)
        {
            writer.Var(netId);
        }

        var changed = new List<uint>();
        foreach (var (netId, state) in current.Entities)
        {
            if (!baseline.Entities.TryGetValue(netId, out var before) || (!ReferenceEquals(before, state) && Differs(before, state)))
            {
                changed.Add(netId);
            }
        }

        changed.Sort();
        writer.Var((ulong)changed.Count);
        foreach (var netId in changed)
        {
            var state = current.Entities[netId];
            baseline.Entities.TryGetValue(netId, out var before);
            var updated = 0;
            var removed = 0;
            for (var i = 0; i < state.Components.Length; i++)
            {
                var now = state.Components[i];
                var then = before?.Components[i];
                if (now is not null && (then is null || !now.AsSpan().SequenceEqual(then)))
                {
                    updated++;
                }
                else if (now is null && then is not null)
                {
                    removed++;
                }
            }

            writer.Var(netId);
            writer.Var((ulong)updated);
            for (var i = 0; i < state.Components.Length; i++)
            {
                var now = state.Components[i];
                var then = before?.Components[i];
                if (now is not null && (then is null || !now.AsSpan().SequenceEqual(then)))
                {
                    writer.Var((ulong)i);
                    writer.Var((ulong)now.Length);
                    writer.Bytes(now);
                }
            }

            writer.Var((ulong)removed);
            for (var i = 0; i < state.Components.Length; i++)
            {
                if (state.Components[i] is null && before?.Components[i] is not null)
                {
                    writer.Var((ulong)i);
                }
            }
        }
    }

    public static void ReadHeader(ref WireReader reader, out long tick, out long baselineTick, out long inputTick)
    {
        tick = (long)reader.Var();
        baselineTick = (long)reader.Var();
        inputTick = (long)reader.Var();
    }

    /// <summary>Applies the rest of a state message (after <see cref="ReadHeader"/>) to <paramref name="baseline"/> and returns the snapshot at <paramref name="tick"/>.</summary>
    public static StateSnapshot Apply(ref WireReader reader, ReplicationSchema schema, StateSnapshot baseline, long tick)
    {
        var entities = new Dictionary<uint, EntityState>(baseline.Entities);
        var despawned = reader.Count(1);
        for (var i = 0; i < despawned; i++)
        {
            entities.Remove((uint)reader.Var());
        }

        var changed = reader.Count(3);
        for (var i = 0; i < changed; i++)
        {
            var netId = (uint)reader.Var();
            if (netId == 0)
            {
                throw new InvalidDataException("A state message names the Network Id 0.");
            }

            byte[]?[] components;
            if (entities.TryGetValue(netId, out var before))
            {
                components = (byte[]?[])before.Components.Clone();
            }
            else
            {
                components = new byte[]?[schema.Components.Length];
            }

            var updated = reader.Count(2);
            for (var j = 0; j < updated; j++)
            {
                var index = Index(reader.Var(), schema);
                var length = reader.Count(1);
                components[index] = reader.Bytes(length).ToArray();
            }

            var removed = reader.Count(1);
            for (var j = 0; j < removed; j++)
            {
                components[Index(reader.Var(), schema)] = null;
            }

            entities[netId] = new EntityState(netId, default, components);
        }

        return new StateSnapshot(tick, entities);
    }

    private static int Index(ulong value, ReplicationSchema schema)
    {
        if (value >= (ulong)schema.Components.Length)
        {
            throw new InvalidDataException("A state message names a Component the schema does not have.");
        }

        return (int)value;
    }

    private static bool Differs(EntityState before, EntityState now)
    {
        for (var i = 0; i < now.Components.Length; i++)
        {
            var a = before.Components[i];
            var b = now.Components[i];
            if (a is null != b is null || (a is not null && !a.AsSpan().SequenceEqual(b)))
            {
                return true;
            }
        }

        return false;
    }
}

/// <summary>Reads the replicated state out of a Server's World: one pass over the archetypes that hold Entities with a Network Id.</summary>
internal sealed unsafe class StateCapture
{
    private readonly ReplicationSchema _schema;
    private readonly NetworkIdAllocator _allocator;
    private readonly IEntityMap _map;
    private readonly WireWriter _scratch = new();

    public StateCapture(ReplicationSchema schema, NetworkIdAllocator allocator, IEntityMap map)
    {
        _schema = schema;
        _allocator = allocator;
        _map = map;
    }

    /// <summary>Reads the replicated state of <paramref name="world"/>. With <paramref name="assignIds"/> false it changes nothing in the World, so a read-only System can use it: Entities that have no Network Id yet are left out.</summary>
    public StateSnapshot Capture(World world, long tick, StateSnapshot? previous, bool assignIds = true)
    {
        if (assignIds)
        {
            AssignMissingIds(world);
            _allocator.Sweep(world);
        }

        var entities = new Dictionary<uint, EntityState>();
        var idDescriptor = NetworkId.Descriptor;
        for (var a = 0; a < world.ArchetypeCount; a++)
        {
            var archetype = world.GetArchetype(a);
            if (archetype.EntityCount == 0 || !archetype.Has(idDescriptor))
            {
                continue;
            }

            var types = archetype.Types;
            var schemaIndex = new int[types.Length];
            for (var t = 0; t < types.Length; t++)
            {
                schemaIndex[t] = _schema.ComponentIndex(types[t].StableId);
                if (schemaIndex[t] < 0 && types[t].IsReplicated && types[t].StableId != idDescriptor.StableId)
                {
                    throw new InvalidOperationException($"{types[t].Name} is [Replicated] but is not in the Components the network was created with; pass the game's GeneratedComponents.All.");
                }
            }

            for (var c = 0; c < archetype.ChunkCount; c++)
            {
                var chunk = archetype.GetChunk(c);
                var ids = chunk.GetColumn<NetworkId>();
                var rows = chunk.Entities;
                for (var row = 0; row < chunk.Count; row++)
                {
                    var netId = ids[row].Value;
                    if (netId == 0)
                    {
                        continue;
                    }

                    var entity = rows[row];
                    var components = new byte[]?[_schema.Components.Length];
                    entities.TryGetValue(netId, out var duplicate);
                    EntityState? before = null;
                    previous?.Entities.TryGetValue(netId, out before);
                    for (var t = 0; t < types.Length; t++)
                    {
                        if (schemaIndex[t] < 0)
                        {
                            continue;
                        }

                        var descriptor = types[t];
                        byte[] wire;
                        if (descriptor.IsTag)
                        {
                            wire = [];
                        }
                        else
                        {
                            _scratch.Clear();
                            var at = chunk.Base + archetype.ColumnOffsetAt(t) + row * descriptor.Size;
                            FieldCodec.Write(_scratch, descriptor.Size, descriptor.Fields, at, _map, world.Text);
                            var old = before?.Components[schemaIndex[t]];
                            wire = old is not null && old.AsSpan().SequenceEqual(_scratch.AsSpan()) ? old : _scratch.ToArray();
                        }

                        components[schemaIndex[t]] = wire;
                    }

                    entities[netId] = duplicate is not null && duplicate.Entity != entity ? duplicate : Reuse(before, entity, netId, components);
                }
            }
        }

        return new StateSnapshot(tick, entities);
    }

    /// <summary>Keeps the previous object for an Entity whose Components are all unchanged, so the snapshots share it and a delta can skip it by reference.</summary>
    private static EntityState Reuse(EntityState? before, Entity entity, uint netId, byte[]?[] components)
    {
        if (before is not null && before.Entity == entity)
        {
            var same = true;
            for (var i = 0; i < components.Length && same; i++)
            {
                same = ReferenceEquals(before.Components[i], components[i]);
            }

            if (same)
            {
                return before;
            }
        }

        return new EntityState(netId, entity, components);
    }

    /// <summary>Gives a Network Id to every Entity that has a replicated Component and none yet, in archetype and row order so the ids are the same on every run.</summary>
    private void AssignMissingIds(World world)
    {
        List<Entity>? missing = null;
        var idDescriptor = NetworkId.Descriptor;
        for (var a = 0; a < world.ArchetypeCount; a++)
        {
            var archetype = world.GetArchetype(a);
            if (archetype.EntityCount == 0 || archetype.Has(idDescriptor))
            {
                continue;
            }

            var replicated = false;
            foreach (var type in archetype.Types)
            {
                replicated |= type.IsReplicated;
            }

            if (!replicated)
            {
                continue;
            }

            for (var c = 0; c < archetype.ChunkCount; c++)
            {
                foreach (var entity in archetype.GetChunk(c).Entities)
                {
                    (missing ??= []).Add(entity);
                }
            }
        }

        if (missing is not null)
        {
            foreach (var entity in missing)
            {
                _allocator.Assign(world, entity);
            }
        }
    }
}

/// <summary>Makes a Client's World match the replicated state it was sent: creates, updates and destroys Entities by the difference between the state it last matched and the new one.</summary>
internal sealed unsafe class StateSync
{
    private readonly ReplicationSchema _schema;
    private readonly IEntityMap _map;
    private byte[] _scratch = new byte[64];

    public StateSync(ReplicationSchema schema, IEntityMap map, Dictionary<uint, Entity> byNetId)
    {
        _schema = schema;
        _map = map;
        ByNetId = byNetId;
    }

    /// <summary>The Client's Entity for each Network Id.</summary>
    public Dictionary<uint, Entity> ByNetId { get; }

    public void Apply(World world, StateSnapshot from, StateSnapshot to)
    {
        foreach (var netId in from.Entities.Keys)
        {
            if (!to.Entities.ContainsKey(netId) && ByNetId.Remove(netId, out var gone) && world.IsAlive(gone))
            {
                world.Destroy(gone);
            }
        }

        var fresh = new HashSet<uint>();
        foreach (var netId in to.Entities.Keys)
        {
            if (!ByNetId.TryGetValue(netId, out var entity) || !world.IsAlive(entity))
            {
                entity = world.Create();
                world.Add(entity, new NetworkId { Value = netId });
                ByNetId[netId] = entity;
                fresh.Add(netId);
            }
        }

        foreach (var (netId, state) in to.Entities)
        {
            from.Entities.TryGetValue(netId, out var before);
            if (fresh.Contains(netId))
            {
                before = null;
            }

            if (ReferenceEquals(before, state))
            {
                continue;
            }

            var entity = ByNetId[netId];
            for (var i = 0; i < state.Components.Length; i++)
            {
                var now = state.Components[i];
                var then = before?.Components[i];
                if (now is not null)
                {
                    if (then is null || !now.AsSpan().SequenceEqual(then))
                    {
                        Write(world, entity, _schema.Components[i], now);
                    }
                }
                else if (then is not null && world.IsAlive(entity))
                {
                    world.RemoveRaw(entity, _schema.Components[i]);
                }
            }
        }
    }

    /// <summary>
    /// Writes every replicated Component value of <paramref name="state"/> onto the Entities that carry <see cref="Predicted"/>, whether or not it changed since the last state: a Predicted Entity holds the
    /// Client's own value, so the difference between two Server states says nothing about the difference between the Server and the Client.
    /// </summary>
    public void Assert(World world, StateSnapshot state)
    {
        foreach (var (netId, entityState) in state.Entities)
        {
            if (!ByNetId.TryGetValue(netId, out var entity) || !world.IsAlive(entity) || !world.Has<Predicted>(entity))
            {
                continue;
            }

            for (var i = 0; i < entityState.Components.Length; i++)
            {
                if (entityState.Components[i] is { } wire)
                {
                    Write(world, entity, _schema.Components[i], wire);
                }
            }
        }
    }

    private void Write(World world, Entity entity, ComponentDescriptor descriptor, byte[] wire)
    {
        if (descriptor.IsTag)
        {
            world.AddRaw(entity, descriptor, null);
            return;
        }

        if (_scratch.Length < descriptor.Size)
        {
            _scratch = new byte[Math.Max(_scratch.Length * 2, descriptor.Size)];
        }

        var current = world.TryGetRaw(entity, descriptor);
        fixed (byte* scratch = _scratch)
        {
            if (current is not null)
            {
                new ReadOnlySpan<byte>(current, descriptor.Size).CopyTo(new Span<byte>(scratch, descriptor.Size));
            }
            else
            {
                new Span<byte>(scratch, descriptor.Size).Clear();
            }

            var reader = new WireReader(wire);
            FieldCodec.Read(ref reader, descriptor.Size, descriptor.Fields, scratch, _map, world);
            world.AddRaw(entity, descriptor, scratch);
        }
    }
}
