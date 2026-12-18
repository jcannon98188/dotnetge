// Derived from Box2D v3.1.1 (https://github.com/erincatto/box2d), Copyright (c) 2023 Erin Catto, MIT licence (see Box2D-LICENSE.txt).
// Port of the container helpers: array.h (RemoveSwap semantics), id_pool.c, bitset.c and table.c.

using System;
using System.Numerics;
using System.Runtime.CompilerServices;

namespace DotNetGE.Physics2D;

/// <summary>Growable array of value types with Box2D's array.h growth rule and RemoveSwap semantics (b2XxxArray).</summary>
internal sealed class StructList<T>
    where T : struct
{
    public T[] Data;
    public int Count;

    public StructList(int capacity = 0)
    {
        Data = capacity > 0 ? new T[capacity] : Array.Empty<T>();
    }

    public int Capacity => Data.Length;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void Grow()
    {
        int capacity = Data.Length;
        int newCapacity = capacity < 2 ? 2 : capacity + (capacity >> 1);
        Array.Resize(ref Data, newCapacity);
    }

    public void Reserve(int newCapacity)
    {
        if (newCapacity <= Data.Length)
        {
            return;
        }

        Array.Resize(ref Data, newCapacity);
    }

    /// <summary>Resize the array (b2XxxArray_Resize). New elements keep whatever was stored (zero for fresh storage).</summary>
    public void Resize(int count)
    {
        Reserve(count);
        Count = count;
    }

    /// <summary>b2XxxArray_Add: append a zeroed element and return its index. The caller then takes a ref into Data.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public int Add()
    {
        if (Count == Data.Length)
        {
            Grow();
        }

        Data[Count] = default;
        Count += 1;
        return Count - 1;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Push(in T value)
    {
        if (Count == Data.Length)
        {
            Grow();
        }

        Data[Count] = value;
        Count += 1;
    }

    /// <summary>b2XxxArray_RemoveSwap: returns the index of the element that was moved into 'index', or -1.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public int RemoveSwap(int index)
    {
        int movedIndex = Constants.NullIndex;
        if (index != Count - 1)
        {
            movedIndex = Count - 1;
            Data[index] = Data[movedIndex];
        }

        Count -= 1;
        return movedIndex;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public T Pop()
    {
        T value = Data[Count - 1];
        Count -= 1;
        return value;
    }

    public void Clear()
    {
        Count = 0;
    }
}

/// <summary>Growable int array (b2IntArray).</summary>
internal sealed class IntList
{
    public int[] Data;
    public int Count;

    public IntList(int capacity = 0)
    {
        Data = capacity > 0 ? new int[capacity] : Array.Empty<int>();
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Push(int value)
    {
        if (Count == Data.Length)
        {
            int capacity = Data.Length;
            int newCapacity = capacity < 2 ? 2 : capacity + (capacity >> 1);
            Array.Resize(ref Data, newCapacity);
        }

        Data[Count] = value;
        Count += 1;
    }

    public int Capacity => Data.Length;

    public void Reserve(int newCapacity)
    {
        if (newCapacity > Data.Length)
        {
            Array.Resize(ref Data, newCapacity);
        }
    }

    public void Resize(int count)
    {
        Reserve(count);
        Count = count;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public int Pop()
    {
        Count -= 1;
        return Data[Count];
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public int RemoveSwap(int index)
    {
        int movedIndex = Constants.NullIndex;
        if (index != Count - 1)
        {
            movedIndex = Count - 1;
            Data[index] = Data[movedIndex];
        }

        Count -= 1;
        return movedIndex;
    }

    public void Clear()
    {
        Count = 0;
    }
}

/// <summary>Id pool with a LIFO free list (b2IdPool).</summary>
internal sealed class IdPool
{
    private readonly IntList _free = new(32);
    public int NextIndex;

    public int FreeCount => _free.Count;

    public int FreeCapacity => _free.Capacity;

    /// <summary>Makes room for <paramref name="count"/> freed ids, so freeing them does not grow the list.</summary>
    public void Reserve(int count) => _free.Reserve(count);

    public int Alloc()
    {
        if (_free.Count > 0)
        {
            return _free.Pop();
        }

        int id = NextIndex;
        NextIndex += 1;
        return id;
    }

    public void Free(int id)
    {
        _free.Push(id);
    }
}

/// <summary>Bit set of 64 bit blocks (b2BitSet).</summary>
internal sealed class BitSet
{
    public ulong[] Bits = Array.Empty<ulong>();
    public int BlockCount;

    public BitSet(int bitCapacity = 0)
    {
        if (bitCapacity > 0)
        {
            Bits = new ulong[(bitCapacity + 63) / 64];
        }
    }

    /// <summary>b2SetBitCountAndClear.</summary>
    public void SetBitCountAndClear(int bitCount)
    {
        int blockCount = (bitCount + 63) / 64;
        if (Bits.Length < blockCount)
        {
            int newBitCapacity = bitCount + (bitCount >> 1);
            Bits = new ulong[(newBitCapacity + 63) / 64];
        }

        BlockCount = blockCount;
        Array.Clear(Bits, 0, BlockCount);
    }

    /// <summary>The number of bits the set holds without growing.</summary>
    public int Capacity => Bits.Length * 64;

    /// <summary>Makes room for <paramref name="bitCapacity"/> bits without changing the set: the block count and the bits stay as they are, so only a later growth is avoided.</summary>
    public void Reserve(int bitCapacity)
    {
        int blocks = (bitCapacity + 63) / 64;
        if (blocks > Bits.Length)
        {
            Array.Resize(ref Bits, blocks);
        }
    }

    public void Grow(int blockCount)
    {
        if (blockCount > Bits.Length)
        {
            int newCapacity = blockCount + blockCount / 2;
            Array.Resize(ref Bits, newCapacity);
        }

        BlockCount = blockCount;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void SetBit(int bitIndex)
    {
        Bits[bitIndex / 64] |= 1UL << (bitIndex % 64);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void SetBitGrow(int bitIndex)
    {
        int blockIndex = bitIndex / 64;
        if (blockIndex >= BlockCount)
        {
            Grow(blockIndex + 1);
        }

        Bits[blockIndex] |= 1UL << (bitIndex % 64);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void ClearBit(int bitIndex)
    {
        int blockIndex = bitIndex / 64;
        if (blockIndex >= BlockCount)
        {
            return;
        }

        Bits[blockIndex] &= ~(1UL << (bitIndex % 64));
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool GetBit(int bitIndex)
    {
        int blockIndex = bitIndex / 64;
        if (blockIndex >= BlockCount)
        {
            return false;
        }

        return (Bits[blockIndex] & (1UL << (bitIndex % 64))) != 0;
    }

    public void InPlaceUnion(BitSet other)
    {
        for (int i = 0; i < BlockCount; ++i)
        {
            Bits[i] |= other.Bits[i];
        }
    }
}

/// <summary>Open addressing hash set of non-zero 64 bit keys (b2HashSet, table.c). Membership only, so only the contents matter.</summary>
internal sealed class U64Set
{
    private struct Item
    {
        public ulong Key;
        public uint Hash;
    }

    private Item[] _items;
    private int _capacity;
    public int Count;

    public U64Set(int capacity)
    {
        _capacity = capacity > 16 ? (int)BitOperations.RoundUpToPowerOf2((uint)capacity) : 16;
        _items = new Item[_capacity];
    }

    public void Clear()
    {
        Count = 0;
        Array.Clear(_items, 0, _items.Length);
    }

    private static uint KeyHash(ulong key)
    {
        ulong h = key;
        h ^= h >> 33;
        h *= 0xff51afd7ed558ccdUL;
        h ^= h >> 33;
        h *= 0xc4ceb9fe1a85ec53UL;
        h ^= h >> 33;
        return (uint)h;
    }

    private int FindSlot(ulong key, uint hash)
    {
        int mask = _capacity - 1;
        int index = (int)(hash & (uint)mask);
        Item[] items = _items;
        while (items[index].Hash != 0 && items[index].Key != key)
        {
            index = (index + 1) & mask;
        }

        return index;
    }

    private void AddKeyHaveCapacity(ulong key, uint hash)
    {
        int index = FindSlot(key, hash);
        _items[index].Key = key;
        _items[index].Hash = hash;
        Count += 1;
    }

    /// <summary>The size of the table; it doubles when half full.</summary>
    public int Capacity => _capacity;

    /// <summary>Sizes the table so that <paramref name="count"/> keys fit without a rehash. Membership does not depend on the table size, so this changes nothing the set answers.</summary>
    public void Reserve(int count)
    {
        int target = (int)BitOperations.RoundUpToPowerOf2((uint)((2 * count) + 1));
        if (target > _capacity)
        {
            Rehash(target);
        }
    }

    private void GrowTable() => Rehash(2 * _capacity);

    private void Rehash(int newCapacity)
    {
        int oldCapacity = _capacity;
        Item[] oldItems = _items;
        Count = 0;
        _capacity = newCapacity;
        _items = new Item[_capacity];
        for (int i = 0; i < oldCapacity; ++i)
        {
            if (oldItems[i].Hash == 0)
            {
                continue;
            }

            AddKeyHaveCapacity(oldItems[i].Key, oldItems[i].Hash);
        }
    }

    public bool Contains(ulong key)
    {
        uint hash = KeyHash(key);
        int index = FindSlot(key, hash);
        return _items[index].Key == key;
    }

    /// <summary>Returns true if the key was already present (b2AddKey).</summary>
    public bool Add(ulong key)
    {
        uint hash = KeyHash(key);
        int index = FindSlot(key, hash);
        if (_items[index].Hash != 0)
        {
            return true;
        }

        if (2 * Count >= _capacity)
        {
            GrowTable();
        }

        AddKeyHaveCapacity(key, hash);
        return false;
    }

    public bool Remove(ulong key)
    {
        uint hash = KeyHash(key);
        int i = FindSlot(key, hash);
        Item[] items = _items;
        if (items[i].Hash == 0)
        {
            return false;
        }

        items[i].Key = 0;
        items[i].Hash = 0;
        Count -= 1;

        int j = i;
        int capacity = _capacity;
        for (; ; )
        {
            j = (j + 1) & (capacity - 1);
            if (items[j].Hash == 0)
            {
                break;
            }

            int k = (int)(items[j].Hash & (uint)(capacity - 1));
            if (i <= j)
            {
                if (i < k && k <= j)
                {
                    continue;
                }
            }
            else
            {
                if (i < k || k <= j)
                {
                    continue;
                }
            }

            items[i] = items[j];
            items[j].Key = 0;
            items[j].Hash = 0;
            i = j;
        }

        return true;
    }
}
