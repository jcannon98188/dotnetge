using System;

namespace DotNetGE.Particles;

/// <summary>
/// The CPU's book of the GPU Particle pool (ADR 0014): the pool is a run of blocks of <see cref="EmitterDefinition.BlockSize"/> slots and each Emitter takes a fixed run of them, its slice, for as long as it
/// plays. A slice goes to the first run of free blocks that fits it. An Emitter that cannot get one does not spawn and is counted in <see cref="Rejected"/>. The pool never touches the GPU: the renderer owns the
/// buffer, and the Update System keeps this book with the Emitters, taking back the slices of Emitters that are gone (<see cref="BeginSweep"/>, <see cref="Keep"/>, <see cref="EndSweep"/>).
/// </summary>
[UnstableApi]
public sealed class ParticlePool
{
    private readonly int[] _length;
    private readonly bool[] _kept;
    private int _used;

    /// <summary>Makes a pool of <paramref name="blocks"/> blocks.</summary>
    public ParticlePool(int blocks)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(blocks, 1);
        Blocks = blocks;
        _length = new int[blocks];
        _kept = new bool[blocks];
    }

    /// <summary>The number of blocks in the pool.</summary>
    public int Blocks { get; }

    /// <summary>The number of blocks taken by slices.</summary>
    public int UsedBlocks => _used;

    /// <summary>One past the last block a slice uses: the number of blocks the kernel has to run over.</summary>
    public int HighWater { get; private set; }

    /// <summary>How many times a slice was asked for and did not fit.</summary>
    public int Rejected { get; private set; }

    /// <summary>Takes a slice of <paramref name="blocks"/> blocks from the first run of free blocks that fits, or returns false (and counts a refusal) when none does.</summary>
    public bool TryAllocate(int blocks, out int firstBlock)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(blocks, 1);
        var run = 0;
        var start = 0;
        for (var i = 0; i < Blocks && blocks <= Blocks; i++)
        {
            if (Occupied(i, out var length))
            {
                i += length - 1;
                run = 0;
                start = i + 1;
                continue;
            }

            run++;
            if (run == blocks)
            {
                _length[start] = blocks;
                _used += blocks;
                HighWater = Math.Max(HighWater, start + blocks);
                firstBlock = start;
                return true;
            }
        }

        Rejected++;
        firstBlock = -1;
        return false;
    }

    /// <summary>Gives back the slice that starts at <paramref name="firstBlock"/>; throws <see cref="ArgumentException"/> when no slice starts there.</summary>
    public void Free(int firstBlock)
    {
        if ((uint)firstBlock >= (uint)Blocks || _length[firstBlock] == 0)
        {
            throw new ArgumentException($"No slice starts at block {firstBlock}.", nameof(firstBlock));
        }

        _used -= _length[firstBlock];
        _length[firstBlock] = 0;
        _kept[firstBlock] = false;
        HighWater = 0;
        for (var i = Blocks - 1; i >= 0; i--)
        {
            if (Occupied(i, out _))
            {
                HighWater = i + 1;
                break;
            }
        }
    }

    /// <summary>Starts a sweep: from here the Emitters that still own a slice say so with <see cref="Keep"/>.</summary>
    public void BeginSweep() => Array.Clear(_kept);

    /// <summary>Marks the slice that starts at <paramref name="firstBlock"/> as still owned.</summary>
    public void Keep(int firstBlock)
    {
        if ((uint)firstBlock < (uint)Blocks && _length[firstBlock] != 0)
        {
            _kept[firstBlock] = true;
        }
    }

    /// <summary>Frees every slice that was not kept since <see cref="BeginSweep"/> and returns how many that was.</summary>
    public int EndSweep()
    {
        var freed = 0;
        for (var i = 0; i < Blocks; i++)
        {
            if (_length[i] != 0 && !_kept[i])
            {
                Free(i);
                freed++;
            }
        }

        return freed;
    }

    // A slice starting at block s covers s .. s + length - 1, so a block belongs to one when some start at or before it reaches it. Starts are rare, so the scan walks back from the block.
    private bool Occupied(int block, out int length)
    {
        for (var start = block; start >= 0; start--)
        {
            if (_length[start] != 0)
            {
                if (start + _length[start] > block)
                {
                    // The caller wants to jump to the end of the slice from its start; from a block inside the slice the remaining length is what is left.
                    length = start + _length[start] - block;
                    return true;
                }

                break;
            }
        }

        length = 0;
        return false;
    }
}
