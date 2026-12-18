using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace DotNetGE.Renderer2D;

/// <summary>
/// One thing to draw as the sort sees it: the primary key (sort layer, then depth, farther first), the Entity that orders things the primary key ties on, where the thing is in the batcher's
/// staging (which the entry keeps through the sort) and which page it samples. 24 bytes.
/// </summary>
[StructLayout(LayoutKind.Sequential)]
internal struct SpriteSortEntry
{
    public ulong Key;
    public ulong Entity;
    public int Source;
    public int PageId;
}

/// <summary>
/// The order sprites draw in, made from one packed 64-bit key per sprite instead of a comparison per step: sort layer in the high half, depth (farther first) in the low half, then the Entity, and last
/// the order the entries were made in, so two sprites that tie on all of those keep their input order. It returns the entries already in order when they were, and otherwise sorts them with a stable
/// least-significant-digit radix sort over the 11-bit digits that actually differ between entries: a scene whose sprites all sit at one depth sorts on the layer alone, and one whose Entities were made in
/// order does not look at the Entity at all. A few entries are sorted by insertion.
/// </summary>
internal static class SpriteSort
{
    private const int DigitBits = 11;
    private const int DigitCount = 1 << DigitBits;
    private const int DigitsPerField = 6;
    private const int SmallSort = 32;

    /// <summary>The primary key of a sprite or tile layer: <paramref name="sortLayer"/> first, then <paramref name="distance"/> larger first (a NaN last, and -0 level with +0, as <see cref="float.CompareTo(float)"/> orders them).</summary>
    public static ulong Key(int sortLayer, float distance)
    {
        uint depth;
        if (float.IsNaN(distance))
        {
            depth = uint.MaxValue;
        }
        else
        {
            var bits = distance == 0f ? 0u : BitConverter.SingleToUInt32Bits(distance);

            // Ascending order of these bits is ascending order of the float; the complement makes it descending.
            depth = ~((bits & 0x8000_0000u) != 0 ? ~bits : bits | 0x8000_0000u);
        }

        return ((ulong)((uint)sortLayer ^ 0x8000_0000u) << 32) | depth;
    }

    /// <summary>
    /// Puts the first <paramref name="count"/> of <paramref name="items"/> in drawing order and returns the array they are in: <paramref name="items"/> itself when they were in order already or were sorted by
    /// insertion, otherwise <paramref name="scratch"/> or <paramref name="items"/> by how many passes it took. Both must hold <paramref name="count"/> entries; <paramref name="histograms"/> is the counts
    /// the radix passes use, grown here when it is too small.
    /// </summary>
    public static SpriteSortEntry[] Sort(SpriteSortEntry[] items, SpriteSortEntry[] scratch, int count, ref int[] histograms)
    {
        if (count < 2)
        {
            return items;
        }

        ref var first = ref MemoryMarshal.GetArrayDataReference(items);
        var keyAnd = first.Key;
        var keyOr = first.Key;
        var entityAnd = first.Entity;
        var entityOr = first.Entity;
        var previousKey = first.Key;
        var previousEntity = first.Entity;
        var sorted = true;
        var entitiesAscend = true;
        for (var i = 1; i < count; i++)
        {
            ref var entry = ref Unsafe.Add(ref first, i);
            var key = entry.Key;
            var entity = entry.Entity;
            keyAnd &= key;
            keyOr |= key;
            entityAnd &= entity;
            entityOr |= entity;
            if (entity < previousEntity)
            {
                entitiesAscend = false;
                sorted &= key > previousKey;
            }
            else
            {
                sorted &= key >= previousKey;
            }

            previousKey = key;
            previousEntity = entity;
        }

        if (sorted)
        {
            return items;
        }

        if (count <= SmallSort)
        {
            InsertionSort(items, count);
            return items;
        }

        // The digits to sort on, least significant first: the Entity's that differ (unless the Entities already ascend, which a stable sort on the key then keeps), then the key's.
        Span<int> plan = stackalloc int[2 * DigitsPerField];
        var passes = 0;
        if (!entitiesAscend)
        {
            passes = PlanDigits(entityAnd ^ entityOr, plan, passes, 0);
        }

        passes = PlanDigits(keyAnd ^ keyOr, plan, passes, 1 << 8);
        if (histograms.Length < passes * DigitCount)
        {
            histograms = new int[passes * DigitCount];
        }
        else
        {
            Array.Clear(histograms, 0, passes * DigitCount);
        }

        ref var counts = ref MemoryMarshal.GetArrayDataReference(histograms);
        for (var i = 0; i < count; i++)
        {
            ref var entry = ref Unsafe.Add(ref first, i);
            for (var p = 0; p < passes; p++)
            {
                var step = plan[p];
                var value = (step & (1 << 8)) != 0 ? entry.Key : entry.Entity;
                Unsafe.Add(ref counts, (p * DigitCount) + (int)((value >> (step & 0xFF)) & (DigitCount - 1)))++;
            }
        }

        var from = items;
        var to = scratch;
        for (var p = 0; p < passes; p++)
        {
            ref var bucket = ref Unsafe.Add(ref counts, p * DigitCount);
            var total = 0;
            for (var d = 0; d < DigitCount; d++)
            {
                var n = Unsafe.Add(ref bucket, d);
                Unsafe.Add(ref bucket, d) = total;
                total += n;
            }

            var step = plan[p];
            var shift = step & 0xFF;
            var onKey = (step & (1 << 8)) != 0;
            ref var source = ref MemoryMarshal.GetArrayDataReference(from);
            ref var target = ref MemoryMarshal.GetArrayDataReference(to);
            for (var i = 0; i < count; i++)
            {
                ref var entry = ref Unsafe.Add(ref source, i);
                var value = onKey ? entry.Key : entry.Entity;
                var slot = Unsafe.Add(ref bucket, (int)((value >> shift) & (DigitCount - 1)))++;
                Unsafe.Add(ref target, slot) = entry;
            }

            (from, to) = (to, from);
        }

        return from;
    }

    private static int PlanDigits(ulong differing, Span<int> plan, int passes, int field)
    {
        for (var digit = 0; digit < DigitsPerField; digit++)
        {
            var shift = digit * DigitBits;
            if (((differing >> shift) & (DigitCount - 1)) != 0)
            {
                plan[passes++] = shift | field;
            }
        }

        return passes;
    }

    private static void InsertionSort(SpriteSortEntry[] items, int count)
    {
        for (var i = 1; i < count; i++)
        {
            var entry = items[i];
            var j = i - 1;
            while (j >= 0 && After(items[j], entry))
            {
                items[j + 1] = items[j];
                j--;
            }

            items[j + 1] = entry;
        }
    }

    private static bool After(in SpriteSortEntry a, in SpriteSortEntry b) =>
        a.Key != b.Key ? a.Key > b.Key : a.Entity != b.Entity ? a.Entity > b.Entity : a.Source > b.Source;
}
