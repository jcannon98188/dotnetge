using System;
using System.IO;

namespace DotNetGE.Ecs;

/// <summary>
/// The World-owned, handle-addressed store of immutable text values (ADR 0018). Components stay unmanaged and hold a <see cref="TextHandle"/>;
/// changing a text creates a new value and the Component is written with the new handle, so every text change is an ordinary Component write.
/// Nothing is freed explicitly: <see cref="World.SweepText"/> marks every handle found in the World's unmanaged data and frees the rest, bumping
/// each freed slot's generation so a stale handle fails its check instead of reading another text. The store belongs to the Game thread.
/// </summary>
public sealed class TextStore
{
    internal const byte KindText = 1;
    private const ushort TextPayloadVersion = 2;
    private const int DefaultSweepThreshold = 1024;

    private Slot[] _slots = new Slot[16];
    private int _slotCount;
    private uint[] _free = new uint[16];
    private int _freeCount;
    private int _live;
    private int _allocationsSinceSweep;
    private int _sweepThreshold = DefaultSweepThreshold;
    private bool[] _marks = [];

    internal TextStore()
    {
    }

    /// <summary>The number of live values.</summary>
    public int Count => _live;

    /// <summary>The number of values created since the last sweep. The sweep trigger counts allocations and never time, so it is deterministic.</summary>
    public int AllocationsSinceSweep => _allocationsSinceSweep;

    /// <summary>How many allocations make <see cref="IsSweepDue"/> true. The default is 1024.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is below 1.</exception>
    public int SweepThreshold
    {
        get => _sweepThreshold;
        set
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(value, 1);
            _sweepThreshold = value;
        }
    }

    /// <summary>True when enough values were created since the last sweep that the Game sweeps at the next Frame boundary.</summary>
    public bool IsSweepDue => _allocationsSinceSweep >= _sweepThreshold;

    /// <summary>Stores a text without spans and returns its handle.</summary>
    public TextHandle Create(string text) => Create(new TextValue(text));

    /// <summary>Stores a text with <paramref name="spans"/> (copied) and returns its handle.</summary>
    /// <exception cref="ArgumentException">A span lies outside the text.</exception>
    public TextHandle Create(string text, ReadOnlySpan<TextSpan> spans) => Create(new TextValue(text, spans));

    /// <summary>Stores <paramref name="value"/> and returns its handle. The values are immutable, so they can be shared freely.</summary>
    public TextHandle Create(TextValue value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return Allocate(value);
    }

    /// <summary>True when <paramref name="handle"/> refers to a live value of this store.</summary>
    public bool IsValid(TextHandle handle)
    {
        var index = handle.Index;
        return handle.Generation != 0 && index < (uint)_slotCount && _slots[index].Generation == handle.Generation && _slots[index].Value is not null;
    }

    /// <summary>The value <paramref name="handle"/> refers to.</summary>
    /// <exception cref="StaleTextHandleException">The handle is none, was freed by a sweep, or belongs to another World.</exception>
    public TextValue Get(TextHandle handle)
    {
        return TryGet(handle, out var value) ? value : throw new StaleTextHandleException(handle);
    }

    /// <summary>Reads the value of <paramref name="handle"/>; false for a handle that is not valid.</summary>
    public bool TryGet(TextHandle handle, out TextValue value)
    {
        if (IsValid(handle))
        {
            value = _slots[handle.Index].Value!;
            return true;
        }

        value = null!;
        return false;
    }

    internal TextHandle Allocate(TextValue value)
    {
        uint index;
        if (_freeCount > 0)
        {
            index = _free[--_freeCount];
        }
        else
        {
            if (_slotCount == _slots.Length)
            {
                Array.Resize(ref _slots, _slots.Length * 2);
            }

            index = (uint)_slotCount++;
            _slots[index].Generation = 1;
        }

        _slots[index].Value = value;
        _live++;
        _allocationsSinceSweep++;
        return new TextHandle(index, _slots[index].Generation);
    }

    /// <summary>Starts a sweep with nothing marked.</summary>
    internal void BeginSweep()
    {
        if (_marks.Length < _slotCount)
        {
            _marks = new bool[Math.Max(_slotCount, _marks.Length * 2)];
        }

        Array.Clear(_marks, 0, _slotCount);
    }

    /// <summary>Marks the value a raw handle refers to as reachable. A handle that is not valid (none, stale or foreign) marks nothing.</summary>
    internal void Mark(ulong handleValue)
    {
        var handle = new TextHandle(handleValue);
        if (IsValid(handle))
        {
            _marks[handle.Index] = true;
        }
    }

    /// <summary>Frees every live value that was not marked, in ascending slot order so the free list, and so every later handle, is deterministic. Returns how many were freed.</summary>
    internal int EndSweep()
    {
        var freed = 0;
        for (var index = 0; index < _slotCount; index++)
        {
            ref var slot = ref _slots[index];
            if (slot.Value is null || _marks[index])
            {
                continue;
            }

            slot.Value = null;
            slot.Generation = slot.Generation == uint.MaxValue ? 1 : slot.Generation + 1;
            PushFree((uint)index);
            freed++;
        }

        _live -= freed;
        _allocationsSinceSweep = 0;
        return freed;
    }

    internal void Write(ByteWriter writer)
    {
        writer.U32((uint)_slotCount);
        writer.I32(_allocationsSinceSweep);
        writer.I32(_sweepThreshold);
        writer.I32(_live);
        for (var index = 0; index < _slotCount; index++)
        {
            if (_slots[index].Value is { } value)
            {
                writer.U32((uint)index);
                writer.U32(_slots[index].Generation);
                writer.U8(KindText);
                WriteText(writer, value);
            }
        }

        writer.I32(_freeCount);
        for (var i = 0; i < _freeCount; i++)
        {
            writer.U32(_free[i]);
            writer.U32(_slots[_free[i]].Generation);
        }
    }

    /// <summary>Rebuilds a store slot for slot, so handle values in restored Component bytes stay valid and every later handle comes out as it would have.</summary>
    internal static TextStore Read(ByteReader reader)
    {
        var store = new TextStore();
        var slotCount = reader.Count(8);
        store._allocationsSinceSweep = reader.I32();
        store._sweepThreshold = reader.I32();
        if (store._allocationsSinceSweep < 0 || store._sweepThreshold < 1)
        {
            throw new InvalidDataException("The Snapshot is damaged: the text sweep counters are out of range.");
        }

        var live = reader.Count(13);
        store._slots = new Slot[Math.Max(16, slotCount)];
        store._free = new uint[Math.Max(16, slotCount)];
        store._slotCount = slotCount;
        var seen = new bool[slotCount];
        for (var n = 0; n < live; n++)
        {
            var index = reader.U32();
            var generation = reader.U32();
            var kind = reader.U8();
            if (index >= (uint)slotCount || seen[index] || generation == 0 || kind != KindText)
            {
                throw new InvalidDataException($"The Snapshot is damaged: text slot {index} (generation {generation}, kind {kind}) is out of range, repeated or of an unknown kind.");
            }

            seen[index] = true;
            store._slots[index].Generation = generation;
            store._slots[index].Value = ReadText(reader);
        }

        store._live = live;
        var free = reader.Count(8);
        for (var n = 0; n < free; n++)
        {
            var index = reader.U32();
            var generation = reader.U32();
            if (index >= (uint)slotCount || seen[index] || generation == 0)
            {
                throw new InvalidDataException($"The Snapshot is damaged: free text slot {index} (generation {generation}) is out of range or repeated.");
            }

            seen[index] = true;
            store._slots[index].Generation = generation;
            store._free[store._freeCount++] = index;
        }

        if (live + free != slotCount)
        {
            throw new InvalidDataException($"The Snapshot is damaged: {live} live and {free} free text slots do not add up to {slotCount} slots.");
        }

        return store;
    }

    private void PushFree(uint index)
    {
        if (_freeCount == _free.Length)
        {
            Array.Resize(ref _free, _free.Length * 2);
        }

        _free[_freeCount++] = index;
    }

    private static void WriteText(ByteWriter writer, TextValue value)
    {
        // The payload is length-prefixed and versioned, so a kind can grow a field without breaking the sections after it.
        var payload = new ByteWriter();
        payload.U16(TextPayloadVersion);
        payload.String(value.Text);
        payload.I32(value.Spans.Length);
        foreach (var span in value.Spans)
        {
            payload.I32(span.Start);
            payload.I32(span.Length);
            payload.U32(span.Color);
            payload.F32(span.Size);
            payload.U16(span.Weight);
            payload.U64(span.Font);
            payload.U8((byte)span.Style);
            payload.F32(span.SizeMultiplier);
            payload.U64(span.Language);
            payload.U64(span.Image);
            payload.U64(span.Link);
        }

        writer.I32(payload.Length);
        writer.Bytes(payload.ToArray());
    }

    private static TextValue ReadText(ByteReader reader)
    {
        var length = reader.Count(1);
        var payload = new ByteReader(reader.Bytes(length).ToArray());
        var version = payload.U16();
        if (version is not (1 or TextPayloadVersion))
        {
            throw new InvalidDataException($"The Snapshot holds a text payload of version {version}; this engine reads versions 1 and {TextPayloadVersion}. Snapshots are session-local and are not loaded across engine versions.");
        }

        var text = payload.String();

        // Version 1 spans have colour, size, weight and font; version 2 adds style, size multiplier, language, image and link.
        var spans = new TextSpan[payload.Count(version == 1 ? 26 : 51)];
        for (var i = 0; i < spans.Length; i++)
        {
            var start = payload.I32();
            var spanLength = payload.I32();
            var color = payload.U32();
            var size = payload.F32();
            var weight = payload.U16();
            var font = payload.U64();
            spans[i] = version == 1
                ? new TextSpan(start, spanLength, color, size, weight, font)
                : new TextSpan(start, spanLength, color, size, weight, font,(TextSpanStyle)payload.U8(), payload.F32(), payload.U64(), payload.U64(), payload.U64());
        }

        try
        {
            return new TextValue(text, spans);
        }
        catch (ArgumentException exception)
        {
            throw new InvalidDataException("The Snapshot is damaged: a text span lies outside its text.", exception);
        }
    }

    private struct Slot
    {
        public uint Generation;
        public TextValue? Value;
    }
}
