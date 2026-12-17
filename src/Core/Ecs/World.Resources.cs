using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using DotNetGE.Hosting;
using DotNetGE.Systems;

namespace DotNetGE.Ecs;

public sealed unsafe partial class World
{
    private readonly object _storeLock = new();
    private readonly SortedDictionary<ulong, ResourceCell> _resources = [];
    private readonly SortedDictionary<ulong, EventChannel> _events = [];
    private readonly SortedDictionary<string, IWorldState> _states = new(StringComparer.Ordinal);
    private readonly Dictionary<string, byte[]> _pendingStates = new(StringComparer.Ordinal);

    /// <summary>
    /// The Services of the Game this World belongs to, which <c>[System]</c> methods reach by taking them as parameters. The Game sets it when it adds,
    /// restores or reloads a World; code that runs a <see cref="Schedule"/> without a Game sets it to the Services the Systems need.
    /// </summary>
    [UnstableApi]
    public Services? Services { get; set; }

    /// <summary>The Service <typeparamref name="T"/> a System takes, or an <see cref="InvalidOperationException"/> naming it when this World has no such Service. Called by generated code.</summary>
    [UnstableApi]
    public T GetService<T>()
        where T : class
    {
        if (Services is null)
        {
            throw new InvalidOperationException($"A System takes the Service {typeof(T)} but this World has no Services: it was not added to a Game, and the code running the Schedule did not set World.Services.");
        }

        return Services.Get<T>();
    }

    /// <summary>The Service <typeparamref name="T"/> an optional parameter takes, or null when none is registered. Called by generated code.</summary>
    [UnstableApi]
    public T? FindService<T>()
        where T : class => Services is not null && Services.TryGet<T>(out var service) ? service : null;

    /// <summary>The Action State this World registered with the Input Service, which a System takes as an <c>in</c> or <c>ref</c> <c>ActionStates</c> parameter. Called by generated code.</summary>
    /// <exception cref="InvalidOperationException">This World has no Services or has not registered its Actions.</exception>
    [UnstableApi]
    public Input.ActionStates GetActionStates() => GetService<Input.InputService>().StatesOf(this);

    /// <summary>The Action State this World registered, or null when it has none (an optional parameter). Called by generated code.</summary>
    [UnstableApi]
    public Input.ActionStates? FindActionStates() => FindService<Input.InputService>()?.FindStatesOf(this);

    /// <summary>True when the Resource <typeparamref name="T"/> exists in this World: something set it or took it by reference.</summary>
    [UnstableApi]
    public bool HasResource<T>()
        where T : unmanaged, IResource
    {
        lock (_storeLock)
        {
            return _resources.ContainsKey(T.Descriptor.StableId);
        }
    }

    /// <summary>
    /// A reference to the Resource <typeparamref name="T"/>, for reading and writing in place. A Resource nobody has set exists as its default value, so it
    /// is created on first access. The reference stays valid until the World is disposed or the Resource is removed.
    /// </summary>
    /// <exception cref="InvalidOperationException">The World holds the Resource at another size (a Snapshot of an older layout).</exception>
    [UnstableApi]
    public ref T GetResource<T>()
        where T : unmanaged, IResource
    {
        var cell = ResourceCellOf(T.Descriptor);
        return ref Unsafe.As<byte, T>(ref MemoryMarshal.GetArrayDataReference(cell.Data));
    }

    /// <summary>Sets the Resource <typeparamref name="T"/> to <paramref name="value"/>.</summary>
    [UnstableApi]
    public void SetResource<T>(in T value)
        where T : unmanaged, IResource => GetResource<T>() = value;

    /// <summary>Removes the Resource <typeparamref name="T"/>; the next access creates it afresh as its default value. Returns whether it existed.</summary>
    [UnstableApi]
    public bool RemoveResource<T>()
        where T : unmanaged, IResource
    {
        lock (_storeLock)
        {
            return _resources.Remove(T.Descriptor.StableId);
        }
    }

    /// <summary>
    /// Opens the Event writer a System sends through. While a Prediction Set is re-run (ADR 0013) the writer discards what it is given. Called by generated
    /// code; hosts and tests may call it outside a System too.
    /// </summary>
    [UnstableApi]
    public EventWriter<T> GetEventWriter<T>()
        where T : unmanaged, IEvent => new(SystemContext.IsReRun ? null : ChannelOf(T.Descriptor));

    /// <summary>
    /// Opens the Event reader of the System that is running (or of the empty name outside a System): the Events sent, and not cleared, since it last read.
    /// A re-run of a Prediction Set reads the same range without consuming it.
    /// </summary>
    [UnstableApi]
    public EventReader<T> GetEventReader<T>()
        where T : unmanaged, IEvent
    {
        var descriptor = T.Descriptor;
        EventChannel? channel;
        lock (_storeLock)
        {
            _events.TryGetValue(descriptor.StableId, out channel);
        }

        return channel is null ? default : channel.Read<T>(SystemContext.SystemName, consume: !SystemContext.IsReRun);
    }

    /// <summary>
    /// Ends a Frame for Events (the Game calls it at a Frame boundary, after Render): the Events sent before the previous Frame boundary are dropped, so an
    /// Event is readable through the end of the Frame after the one it was sent in. A System that reads at least once a Frame sees every Event exactly once.
    /// </summary>
    [UnstableApi]
    public void EndEventFrame()
    {
        lock (_storeLock)
        {
            foreach (var channel in _events.Values)
            {
                channel.EndFrame();
            }
        }
    }

    /// <summary>
    /// Attaches the engine state <paramref name="state"/> to this World under <paramref name="name"/> (the Input Service's Action State is one): it is written
    /// into every Snapshot, and so into the World hash, and loaded from the Snapshot this World was restored from. A state the Snapshot held that nobody has
    /// attached yet is kept and handed to the state that is attached later under the same name.
    /// </summary>
    internal void AttachState(string name, IWorldState state)
    {
        lock (_storeLock)
        {
            _states[name] = state;
            if (_pendingStates.Remove(name, out var bytes))
            {
                state.Load(new ByteReader(bytes));
            }
        }
    }

    /// <summary>Detaches the engine state attached under <paramref name="name"/> without disturbing what a Snapshot held for it.</summary>
    internal void DetachState(string name)
    {
        lock (_storeLock)
        {
            _states.Remove(name);
        }
    }

    private ResourceCell ResourceCellOf(ComponentDescriptor descriptor)
    {
        lock (_storeLock)
        {
            if (!_resources.TryGetValue(descriptor.StableId, out var cell))
            {
                cell = new ResourceCell(descriptor.StableId, descriptor.Name, descriptor.Size, descriptor.TextHandleOffsets.ToArray(), new byte[Math.Max(descriptor.Size, 1)]);
                _resources.Add(descriptor.StableId, cell);
            }
            else if (cell.Size != descriptor.Size)
            {
                throw new InvalidOperationException($"Resource {descriptor.Name} is {cell.Size} bytes in this World and {descriptor.Size} bytes in this build.");
            }

            return cell;
        }
    }

    private EventChannel ChannelOf(ComponentDescriptor descriptor)
    {
        lock (_storeLock)
        {
            if (!_events.TryGetValue(descriptor.StableId, out var channel))
            {
                channel = new EventChannel(descriptor.StableId, descriptor.Name, descriptor.Size, descriptor.TextHandleOffsets.ToArray());
                _events.Add(descriptor.StableId, channel);
            }
            else if (channel.Size != descriptor.Size)
            {
                throw new InvalidOperationException($"Event {descriptor.Name} is {channel.Size} bytes in this World and {descriptor.Size} bytes in this build.");
            }

            return channel;
        }
    }

    /// <summary>Marks the text handles the Resources and the Events in flight hold: they are roots of the Text Store sweep (ADR 0018).</summary>
    private void MarkStoreText()
    {
        lock (_storeLock)
        {
            foreach (var cell in _resources.Values)
            {
                MarkText(cell.Data, cell.Size, 1, cell.TextOffsets);
            }

            foreach (var channel in _events.Values)
            {
                MarkText(channel.Bytes, channel.Size, channel.Count, channel.TextOffsets);
            }
        }
    }

    private void MarkText(ReadOnlySpan<byte> bytes, int size, int count, int[] offsets)
    {
        if (offsets.Length == 0)
        {
            return;
        }

        for (var row = 0; row < count; row++)
        {
            foreach (var offset in offsets)
            {
                Text.Mark(Unsafe.ReadUnaligned<ulong>(ref MemoryMarshal.GetReference(bytes.Slice((row * size) + offset, sizeof(ulong)))));
            }
        }
    }

    /// <summary>
    /// Appends the Resources and Events of the World after the Text Store, sorted by stable id so the bytes do not depend on creation order. A World with
    /// neither writes nothing, so its Snapshot is the same bytes as before Resources and Events existed.
    /// </summary>
    private void WriteStores(ByteWriter writer)
    {
        lock (_storeLock)
        {
            if (_resources.Count == 0 && _events.Count == 0 && _states.Count == 0)
            {
                return;
            }

            writer.U32(Snapshot.StoreMagic);
            writer.I32(_resources.Count);
            foreach (var cell in _resources.Values)
            {
                writer.U64(cell.StableId);
                writer.I32(cell.Size);
                writer.String(cell.Name);
                WriteOffsets(writer, cell.TextOffsets);
                writer.Bytes(new ReadOnlySpan<byte>(cell.Data, 0, cell.Size));
            }

            writer.I32(_events.Count);
            foreach (var channel in _events.Values)
            {
                writer.U64(channel.StableId);
                writer.I32(channel.Size);
                writer.String(channel.Name);
                WriteOffsets(writer, channel.TextOffsets);
                writer.U64(channel.BaseSequence);
                writer.U64(channel.FrameMark);
                writer.I32(channel.Count);
                writer.Bytes(channel.Bytes);
                writer.I32(channel.Cursors.Count);
                foreach (var cursor in channel.Cursors)
                {
                    writer.String(cursor.Key);
                    writer.U64(cursor.Value);
                }
            }

            // Engine states follow the Events, only when there are any, so a World without them keeps the bytes it had.
            if (_states.Count > 0 || _pendingStates.Count > 0)
            {
                var all = new SortedDictionary<string, byte[]>(_pendingStates, StringComparer.Ordinal);
                foreach (var (name, state) in _states)
                {
                    var blob = new ByteWriter();
                    state.Save(blob);
                    all[name] = blob.ToArray();
                }

                writer.I32(all.Count);
                foreach (var (name, bytes) in all)
                {
                    writer.String(name);
                    writer.I32(bytes.Length);
                    writer.Bytes(bytes);
                }
            }
        }
    }

    private static void WriteOffsets(ByteWriter writer, int[] offsets)
    {
        writer.I32(offsets.Length);
        foreach (var offset in offsets)
        {
            writer.I32(offset);
        }
    }

    private static int[] ReadOffsets(ByteReader reader, int size)
    {
        var offsets = new int[reader.Count(4)];
        for (var i = 0; i < offsets.Length; i++)
        {
            offsets[i] = reader.I32();
            if (offsets[i] < 0 || offsets[i] > size - sizeof(ulong))
            {
                throw new InvalidDataException("The Snapshot is damaged: a text handle offset does not fit its Resource or Event.");
            }
        }

        return offsets;
    }

    /// <summary>Reads what <see cref="WriteStores"/> wrote, when the Snapshot has any. Each is kept by its stable id and checked against its size when first taken by type.</summary>
    private void ReadStores(ByteReader reader)
    {
        if (reader.Remaining == 0)
        {
            return;
        }

        if (reader.U32() != Snapshot.StoreMagic)
        {
            throw new InvalidDataException($"The Snapshot is damaged: {reader.Remaining + 4} bytes follow the Text Store and they are not the Resources and Events.");
        }

        var resourceCount = reader.Count(16);
        for (var i = 0; i < resourceCount; i++)
        {
            var stableId = reader.U64();
            var size = reader.I32();
            var name = reader.String();
            var offsets = ReadOffsets(reader, size);
            if (size < 0 || size > reader.Remaining)
            {
                throw new InvalidDataException($"The Snapshot is damaged: Resource {name} claims {size} bytes.");
            }

            var data = new byte[Math.Max(size, 1)];
            reader.Bytes(size).CopyTo(data);
            if (!_resources.TryAdd(stableId, new ResourceCell(stableId, name, size, offsets, data)))
            {
                throw new InvalidDataException($"The Snapshot is damaged: Resource {name} is listed twice.");
            }
        }

        var channelCount = reader.Count(16);
        for (var i = 0; i < channelCount; i++)
        {
            var stableId = reader.U64();
            var size = reader.I32();
            var name = reader.String();
            var offsets = ReadOffsets(reader, size);
            var baseSequence = reader.U64();
            var frameMark = reader.U64();
            var count = reader.Count(Math.Max(size, 1));
            var bytes = reader.Bytes(count * size);
            var cursors = new SortedDictionary<string, ulong>(StringComparer.Ordinal);
            var cursorCount = reader.Count(12);
            for (var c = 0; c < cursorCount; c++)
            {
                cursors[reader.String()] = reader.U64();
            }

            var channel = new EventChannel(stableId, name, size, offsets);
            channel.Load(baseSequence, frameMark, count, bytes, cursors);
            if (!_events.TryAdd(stableId, channel))
            {
                throw new InvalidDataException($"The Snapshot is damaged: Event {name} is listed twice.");
            }
        }

        if (reader.Remaining == 0)
        {
            return;
        }

        var stateCount = reader.Count(8);
        for (var i = 0; i < stateCount; i++)
        {
            var name = reader.String();
            var length = reader.Count(1);
            if (!_pendingStates.TryAdd(name, reader.Bytes(length).ToArray()))
            {
                throw new InvalidDataException($"The Snapshot is damaged: the engine state {name} is listed twice.");
            }
        }
    }

    private sealed class ResourceCell
    {
        public ResourceCell(ulong stableId, string name, int size, int[] textOffsets, byte[] data)
        {
            StableId = stableId;
            Name = name;
            Size = size;
            TextOffsets = textOffsets;
            Data = data;
        }

        public ulong StableId { get; }

        public string Name { get; }

        public int Size { get; }

        public int[] TextOffsets { get; }

        public byte[] Data { get; }
    }
}
