using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;

namespace DotNetGE.Ecs;

/// <summary>
/// Sends Events of type <typeparamref name="T"/> from a System (ADR 0003 amendment). The scheduler never runs two Systems that send the same Event at
/// once, so the events of a channel are appended in the order a serial run would append them. While a Prediction Set is re-run (ADR 0013) a writer
/// sends nothing: the events of a re-run are discarded.
/// </summary>
[UnstableApi]
public readonly struct EventWriter<T>
    where T : unmanaged, IEvent
{
    private readonly EventChannel? _channel;

    internal EventWriter(EventChannel? channel)
    {
        _channel = channel;
    }

    /// <summary>Sends <paramref name="value"/>. Readers see it from their next run on, and it stays readable until the end of the next Frame (see <see cref="World.EndEventFrame"/>).</summary>
    public void Send(in T value) => _channel?.Append(in value);

    /// <summary>Sends an Event that carries no data (the type has no fields).</summary>
    public void Send() => _channel?.Append(default(T));
}

/// <summary>
/// Reads the Events of type <typeparamref name="T"/> a System has not seen yet: everything sent, and not yet cleared, since this System last ran.
/// The range is fixed when the reader is made and counted as read at once, so a System that takes a reader consumes what it was given (a re-run of a
/// Prediction Set reads the same range without consuming it). Readers of one Event do not conflict, so they may run at the same time.
/// </summary>
[UnstableApi]
public readonly struct EventReader<T>
    where T : unmanaged, IEvent
{
    private readonly byte[]? _data;
    private readonly int _first;

    internal EventReader(byte[]? data, int first, int count)
    {
        _data = data;
        _first = first;
        Count = count;
    }

    /// <summary>The number of Events to read.</summary>
    public int Count { get; }

    /// <summary>True when there is nothing to read.</summary>
    public bool IsEmpty => Count == 0;

    /// <summary>The Event at <paramref name="index"/>, oldest first.</summary>
    public T this[int index]
    {
        get
        {
            if ((uint)index >= (uint)Count)
            {
                throw new ArgumentOutOfRangeException(nameof(index));
            }

            var size = Unsafe.SizeOf<T>();
            return size == 0 ? default : Unsafe.ReadUnaligned<T>(ref _data![(_first + index) * size]);
        }
    }

    /// <summary>Enumerates the Events, oldest first.</summary>
    public Enumerator GetEnumerator() => new(this);

    /// <summary>Enumerates an <see cref="EventReader{T}"/>.</summary>
    public struct Enumerator
    {
        private readonly EventReader<T> _reader;
        private int _index;

        internal Enumerator(EventReader<T> reader)
        {
            _reader = reader;
            _index = -1;
        }

        /// <summary>The current Event.</summary>
        public readonly T Current => _reader[_index];

        /// <summary>Moves to the next Event.</summary>
        public bool MoveNext() => ++_index < _reader.Count;
    }
}

/// <summary>The in-flight Events of one type in a World: raw bytes with a sequence number per Event, and a read cursor per reader System.</summary>
internal sealed class EventChannel
{
    private static readonly byte[] NoData = [];

    private readonly object _lock = new();
    private readonly SortedDictionary<string, ulong> _cursors = new(StringComparer.Ordinal);
    private byte[] _data = NoData;

    public EventChannel(ulong stableId, string name, int size, int[] textOffsets)
    {
        StableId = stableId;
        Name = name;
        Size = size;
        TextOffsets = textOffsets;
    }

    public ulong StableId { get; }

    public string Name { get; }

    public int Size { get; }

    public int[] TextOffsets { get; }

    /// <summary>The sequence number of the first retained Event.</summary>
    public ulong BaseSequence { get; private set; }

    /// <summary>The sequence number the next Event gets, which is also one past the last retained one.</summary>
    public ulong NextSequence => BaseSequence + (ulong)Count;

    /// <summary>The number of retained Events.</summary>
    public int Count { get; private set; }

    /// <summary>The sequence number at the end of the previous Frame: Events before it are dropped at the next Frame boundary.</summary>
    public ulong FrameMark { get; private set; }

    public ReadOnlySpan<byte> Bytes => new(_data, 0, Count * Size);

    public IReadOnlyDictionary<string, ulong> Cursors => _cursors;

    public void Append<T>(in T value)
        where T : unmanaged
    {
        var size = Unsafe.SizeOf<T>();
        if (size != Size)
        {
            throw new InvalidOperationException($"Event {Name} is {Size} bytes in this World and {size} bytes in this build.");
        }

        var needed = (Count + 1) * Size;
        if (needed > _data.Length)
        {
            Array.Resize(ref _data, Math.Max(Math.Max(needed, 4 * Size), _data.Length * 2));
        }

        if (Size > 0)
        {
            Unsafe.WriteUnaligned(ref _data[Count * Size], value);
        }

        Count++;
    }

    /// <summary>Hands the reader its range: everything from its cursor (or the oldest retained Event) to the newest. With <paramref name="consume"/> the cursor moves to the end.</summary>
    public EventReader<T> Read<T>(string reader, bool consume)
        where T : unmanaged, IEvent
    {
        lock (_lock)
        {
            _cursors.TryGetValue(reader, out var cursor);
            var from = Math.Max(cursor, BaseSequence);
            var first = (int)(from - BaseSequence);
            var count = Count - first;
            if (consume)
            {
                _cursors[reader] = NextSequence;
            }

            return new EventReader<T>(_data, first, count);
        }
    }

    /// <summary>Drops the Events sent before the previous Frame boundary and marks the end of this Frame.</summary>
    public void EndFrame()
    {
        lock (_lock)
        {
            var drop = (int)Math.Min((ulong)Count, FrameMark > BaseSequence ? FrameMark - BaseSequence : 0UL);
            if (drop > 0)
            {
                Array.Copy(_data, drop * Size, _data, 0, (Count - drop) * Size);
                Array.Clear(_data, (Count - drop) * Size, drop * Size);
                Count -= drop;
                BaseSequence += (ulong)drop;
            }

            FrameMark = NextSequence;
        }
    }

    public void Load(ulong baseSequence, ulong frameMark, int count, ReadOnlySpan<byte> bytes, SortedDictionary<string, ulong> cursors)
    {
        BaseSequence = baseSequence;
        FrameMark = frameMark;
        Count = count;
        _data = bytes.ToArray();
        _cursors.Clear();
        foreach (var pair in cursors)
        {
            _cursors[pair.Key] = pair.Value;
        }
    }
}
