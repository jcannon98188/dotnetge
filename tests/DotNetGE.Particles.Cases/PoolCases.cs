using System;
using System.Collections.Generic;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Particles.Cases;

/// <summary>
/// The pool's slices (ADR 0014): each Emitter takes a fixed run of blocks, an Emitter that cannot get one is counted and does not spawn, and a slice whose owner has gone is taken back. A naive model, one flag per
/// block and a linear scan, is the oracle for the random sequences.
/// </summary>
public static class PoolCases
{
    [Case]
    public static void Slices_are_first_fit_and_never_overlap_in_random_sequences_of_allocations_and_frees()
    {
        var random = new SeededRandom(CaseSeed.Use());
        for (var trial = 0; trial < 60; trial++)
        {
            var blocks = 8 + random.NextInt(120);
            var pool = new ParticlePool(blocks);
            var used = new bool[blocks];
            var live = new List<(int First, int Count)>();
            for (var step = 0; step < 200; step++)
            {
                if (live.Count > 0 && random.NextInt(3) == 0)
                {
                    var at = random.NextInt(live.Count);
                    var (first, count) = live[at];
                    live.RemoveAt(at);
                    pool.Free(first);
                    Array.Fill(used, false, first, count);
                    continue;
                }

                var want = 1 + random.NextInt(12);
                var expected = FirstFit(used, want);
                var got = pool.TryAllocate(want, out var firstBlock);
                Assert.Equal(expected >= 0, got, $"trial {trial}, step {step}: whether {want} blocks fit");
                if (got)
                {
                    Assert.Equal(expected, firstBlock, $"trial {trial}, step {step}: the first free run of {want} blocks");
                    Array.Fill(used, true, firstBlock, want);
                    live.Add((firstBlock, want));
                }

                var inUse = 0;
                var highest = 0;
                for (var i = 0; i < blocks; i++)
                {
                    if (used[i])
                    {
                        inUse++;
                        highest = i + 1;
                    }
                }

                Assert.Equal(inUse, pool.UsedBlocks, $"trial {trial}, step {step}: blocks in use");
                Assert.Equal(highest, pool.HighWater, $"trial {trial}, step {step}: one past the last block in use");
            }
        }
    }

    [Case]
    public static void A_slice_that_does_not_fit_is_refused_and_counted_and_a_freed_one_can_be_taken()
    {
        var pool = new ParticlePool(4);
        Assert.True(pool.TryAllocate(3, out var first), "3 of 4 blocks fit");
        Assert.Equal(0, first, "the first slice starts at block 0");
        Assert.False(pool.TryAllocate(2, out _), "2 more blocks do not fit in the 1 left");
        Assert.Equal(1, pool.Rejected, "one refusal is counted");
        Assert.True(pool.TryAllocate(1, out var last), "1 block fits");
        Assert.Equal(3, last, "in the block that is left");
        pool.Free(first);
        Assert.True(pool.TryAllocate(2, out var again), "2 blocks fit in the freed run");
        Assert.Equal(0, again, "at its start");
        Assert.Equal(1, pool.Rejected, "a success is not counted as a refusal");
        Assert.False(pool.TryAllocate(5, out _), "more blocks than the pool has never fit");
        Assert.Equal(2, pool.Rejected, "and counts as a refusal");
    }

    [Case]
    public static void A_sweep_frees_the_slices_nobody_kept_and_keeps_the_others()
    {
        var pool = new ParticlePool(16);
        pool.TryAllocate(2, out var a);
        pool.TryAllocate(3, out var b);
        pool.TryAllocate(4, out var c);
        pool.BeginSweep();
        pool.Keep(a);
        pool.Keep(c);
        Assert.Equal(1, pool.EndSweep(), "one slice, b's, was not kept");
        Assert.Equal(6, pool.UsedBlocks, "a and c remain");
        Assert.True(pool.TryAllocate(3, out var again), "b's blocks are free again");
        Assert.Equal(b, again, "and the first fit is where b was");
        pool.BeginSweep();
        Assert.Equal(3, pool.EndSweep(), "a sweep that keeps nothing frees every slice");
        Assert.Equal(0, pool.UsedBlocks, "so the pool is empty");
        Assert.Equal(0, pool.HighWater, "with nothing to dispatch over");
    }

    [Case]
    public static void Freeing_a_block_that_starts_no_slice_is_refused()
    {
        var pool = new ParticlePool(8);
        pool.TryAllocate(4, out _);
        // Block 2 is inside a slice, not the start of one, and block 6 is free.
        Assert.Throws<ArgumentException>(() => pool.Free(2));
        Assert.Throws<ArgumentException>(() => pool.Free(6));
        Assert.Throws<ArgumentOutOfRangeException>(() => new ParticlePool(0));
    }

    private static int FirstFit(bool[] used, int count)
    {
        for (var start = 0; start + count <= used.Length; start++)
        {
            var free = true;
            for (var i = 0; i < count; i++)
            {
                if (used[start + i])
                {
                    free = false;
                    break;
                }
            }

            if (free)
            {
                return start;
            }
        }

        return -1;
    }
}
