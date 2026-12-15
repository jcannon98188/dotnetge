using System;
using System.Collections.Generic;

namespace DotNetGE.Rhi;

/// <summary>What a handle value refers to right now.</summary>
internal enum HandleState
{
    /// <summary>The all-zero handle.</summary>
    Null,

    /// <summary>The slot was reused, released or never issued: the handle refers to nothing.</summary>
    Stale,

    /// <summary>Destroyed, with real destruction still deferred: usable by already-recorded work only.</summary>
    Destroyed,

    /// <summary>Live.</summary>
    Live,
}

internal interface IResourceTable
{
    /// <summary>Really destroys a destroyed resource: tells the Backend and releases the slot for reuse under a new generation.</summary>
    void Retire(ulong value);
}

/// <summary>
/// A dense, per-type table of live GPU objects addressed by generational handle values (ADR 0021). A slot is released only when the
/// Device retires it, after the frames-in-flight window, and its generation then increases, so a stale handle never matches a reused slot.
/// Not thread-safe: the Device serialises access.
/// </summary>
internal sealed class ResourceTable<T> : IResourceTable
    where T : class
{
    private enum SlotState : byte
    {
        Free,
        Live,
        Destroyed,
    }

    private struct Slot
    {
        public uint Generation;
        public SlotState State;
        public T? Info;
    }

    private readonly List<Slot> _slots = [];
    private readonly Stack<uint> _free = [];
    private readonly Action<ulong> _destroyInBackend;

    public ResourceTable(string kind, Action<ulong> destroyInBackend)
    {
        Kind = kind;
        _destroyInBackend = destroyInBackend;
    }

    /// <summary>A name for messages, such as <c>buffer</c>.</summary>
    public string Kind { get; }

    public ulong Allocate(T info)
    {
        if (_free.Count > 0)
        {
            var slot = _free.Pop();
            var entry = _slots[(int)slot];
            entry.State = SlotState.Live;
            entry.Info = info;
            _slots[(int)slot] = entry;
            return GpuHandle.Pack(slot, entry.Generation);
        }

        _slots.Add(new Slot { Generation = 1, State = SlotState.Live, Info = info });
        return GpuHandle.Pack((uint)(_slots.Count - 1), 1);
    }

    public HandleState Find(ulong value, out T? info)
    {
        info = null;
        if (value == 0)
        {
            return HandleState.Null;
        }

        var slot = GpuHandle.Slot(value);
        if (slot >= _slots.Count)
        {
            return HandleState.Stale;
        }

        var entry = _slots[(int)slot];
        if (entry.Generation != GpuHandle.Generation(value) || entry.State == SlotState.Free)
        {
            return HandleState.Stale;
        }

        info = entry.Info;
        return entry.State == SlotState.Live ? HandleState.Live : HandleState.Destroyed;
    }

    /// <summary>Marks a live resource destroyed. False when the handle is not live.</summary>
    public bool MarkDestroyed(ulong value)
    {
        if (Find(value, out _) != HandleState.Live)
        {
            return false;
        }

        var slot = (int)GpuHandle.Slot(value);
        var entry = _slots[slot];
        entry.State = SlotState.Destroyed;
        _slots[slot] = entry;
        return true;
    }

    public void Retire(ulong value)
    {
        if (Find(value, out _) != HandleState.Destroyed)
        {
            return;
        }

        _destroyInBackend(value);
        var slot = (int)GpuHandle.Slot(value);
        var entry = _slots[slot];
        entry.State = SlotState.Free;
        entry.Info = null;
        entry.Generation = entry.Generation == uint.MaxValue ? 1 : entry.Generation + 1;
        _slots[slot] = entry;
        _free.Push((uint)slot);
    }
}
