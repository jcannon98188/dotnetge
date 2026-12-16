using System;
using System.Collections.Generic;
using DotNetGE.Bindings.D3D12;
using Dev = DotNetGE.Bindings.D3D12.Device;

namespace DotNetGE.Rhi.D3D12;

/// <summary>A run of descriptors in one of an allocator's heaps.</summary>
internal readonly record struct DescriptorBlock(int Heap, uint Index, uint Count);

/// <summary>
/// CPU-only descriptor heaps with a first-fit range allocator: descriptors that live as long as the object they describe (render target and depth views, a bind group's
/// views and samplers). Shader-visible heaps are separate (<see cref="DescriptorRing"/>) because a Frame copies from here into them.
/// </summary>
internal sealed unsafe class CpuDescriptorAllocator : IDisposable
{
    private sealed class HeapRecord
    {
        public void* Heap;
        public nuint Base;
        public readonly List<(uint Start, uint Count)> Free = [];
    }

    private readonly D3D12Context _cx;
    private readonly DescriptorHeapType _type;
    private readonly uint _capacity;
    private readonly uint _increment;
    private readonly List<HeapRecord> _heaps = [];
    private readonly object _gate = new();

    public CpuDescriptorAllocator(D3D12Context cx, DescriptorHeapType type, uint heapCapacity)
    {
        _cx = cx;
        _type = type;
        _capacity = heapCapacity;
        _increment = Dev.GetDescriptorHandleIncrementSize(cx.Device, type);
    }

    /// <summary>Reserves <paramref name="count"/> contiguous descriptors.</summary>
    public DescriptorBlock Allocate(uint count)
    {
        if (count == 0)
        {
            return new DescriptorBlock(0, 0, 0);
        }

        lock (_gate)
        {
            if (count > _capacity)
            {
                throw new InvalidOperationException($"A descriptor block of {count} does not fit a heap of {_capacity}.");
            }

            for (var h = 0; h < _heaps.Count; h++)
            {
                if (TryTake(_heaps[h], count, out var start))
                {
                    return new DescriptorBlock(h, start, count);
                }
            }

            var record = NewHeap();
            _heaps.Add(record);
            TryTake(record, count, out var first);
            return new DescriptorBlock(_heaps.Count - 1, first, count);
        }
    }

    /// <summary>Returns a block to its heap.</summary>
    public void Free(DescriptorBlock block)
    {
        if (block.Count == 0)
        {
            return;
        }

        lock (_gate)
        {
            var free = _heaps[block.Heap].Free;
            var at = 0;
            while (at < free.Count && free[at].Start < block.Index)
            {
                at++;
            }

            free.Insert(at, (block.Index, block.Count));
            if (at + 1 < free.Count && free[at].Start + free[at].Count == free[at + 1].Start)
            {
                free[at] = (free[at].Start, free[at].Count + free[at + 1].Count);
                free.RemoveAt(at + 1);
            }

            if (at > 0 && free[at - 1].Start + free[at - 1].Count == free[at].Start)
            {
                free[at - 1] = (free[at - 1].Start, free[at - 1].Count + free[at].Count);
                free.RemoveAt(at);
            }
        }
    }

    /// <summary>The CPU handle of descriptor <paramref name="offset"/> of <paramref name="block"/>.</summary>
    public CpuDescriptorHandle Handle(DescriptorBlock block, uint offset = 0)
    {
        lock (_gate)
        {
            return new CpuDescriptorHandle { Ptr = (nuint)(_heaps[block.Heap].Base + (nuint)((block.Index + offset) * _increment)) };
        }
    }

    public void Dispose()
    {
        foreach (var record in _heaps)
        {
            Com.Release(record.Heap);
        }

        _heaps.Clear();
    }

    private static bool TryTake(HeapRecord record, uint count, out uint start)
    {
        for (var i = 0; i < record.Free.Count; i++)
        {
            var (at, size) = record.Free[i];
            if (size < count)
            {
                continue;
            }

            start = at;
            if (size == count)
            {
                record.Free.RemoveAt(i);
            }
            else
            {
                record.Free[i] = (at + count, size - count);
            }

            return true;
        }

        start = 0;
        return false;
    }

    private HeapRecord NewHeap()
    {
        var desc = new DescriptorHeapDesc { Type = _type, NumDescriptors = _capacity, Flags = DescriptorHeapFlags.None };
        var iid = Iid.DescriptorHeap;
        void* heap = null;
        _cx.Check(Dev.CreateDescriptorHeap(_cx.Device, &desc, &iid, &heap), "creating a descriptor heap");
        var record = new HeapRecord { Heap = heap, Base = DescriptorHeap.GetCpuDescriptorHandleForHeapStart(heap).Ptr };
        record.Free.Add((0, _capacity));
        return record;
    }
}

/// <summary>
/// A Frame's shader-visible descriptors: one or more heaps handed out sequentially. When a heap fills, the next one is taken and <see cref="Generation"/> changes so the
/// translator sets the heaps again and rebinds its groups. <see cref="Reset"/> returns to the first heap when the Frame is recycled.
/// </summary>
internal sealed unsafe class DescriptorRing : IDisposable
{
    private readonly D3D12Context _cx;
    private readonly DescriptorHeapType _type;
    private readonly uint _capacity;
    private readonly uint _increment;
    private readonly List<(nint Heap, nuint Cpu, ulong Gpu)> _heaps = [];
    private int _current;
    private uint _used;

    public DescriptorRing(D3D12Context cx, DescriptorHeapType type, uint capacity)
    {
        _cx = cx;
        _type = type;
        _capacity = capacity;
        _increment = Dev.GetDescriptorHandleIncrementSize(cx.Device, type);
        AddHeap();
    }

    /// <summary>Changes whenever the current heap changes.</summary>
    public int Generation { get; private set; }

    /// <summary>The current heap, which the command list must have set.</summary>
    public void* Heap => (void*)_heaps[_current].Heap;

    /// <summary>Reserves <paramref name="count"/> descriptors, moving to a new heap if the current one cannot hold them.</summary>
    public (CpuDescriptorHandle Cpu, GpuDescriptorHandle Gpu) Allocate(uint count)
    {
        if (count > _capacity)
        {
            throw new InvalidOperationException($"{count} descriptors do not fit one shader-visible heap of {_capacity}.");
        }

        if (_used + count > _capacity)
        {
            _current++;
            if (_current == _heaps.Count)
            {
                AddHeap();
            }

            _used = 0;
            Generation++;
        }

        var heap = _heaps[_current];
        var offset = (ulong)_used * _increment;
        _used += count;
        return (new CpuDescriptorHandle { Ptr = (nuint)(heap.Cpu + (nuint)offset) }, new GpuDescriptorHandle { Ptr = heap.Gpu + offset });
    }

    /// <summary>Starts over at the first heap (the Frame that used the ring has finished on the GPU).</summary>
    public void Reset()
    {
        if (_current != 0)
        {
            Generation++;
        }

        _current = 0;
        _used = 0;
    }

    public void Dispose()
    {
        foreach (var heap in _heaps)
        {
            Com.Release((void*)heap.Heap);
        }

        _heaps.Clear();
    }

    private void AddHeap()
    {
        var desc = new DescriptorHeapDesc { Type = _type, NumDescriptors = _capacity, Flags = DescriptorHeapFlags.ShaderVisible };
        var iid = Iid.DescriptorHeap;
        void* heap = null;
        _cx.Check(Dev.CreateDescriptorHeap(_cx.Device, &desc, &iid, &heap), "creating a shader-visible descriptor heap");
        _heaps.Add(((nint)heap, DescriptorHeap.GetCpuDescriptorHandleForHeapStart(heap).Ptr, DescriptorHeap.GetGpuDescriptorHandleForHeapStart(heap).Ptr));
    }
}
