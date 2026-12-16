#if DOTNETGE_PARTICLE_READBACK
using System;
using System.Numerics;
using System.Runtime.InteropServices;
using DotNetGE.Rhi;

namespace DotNetGE.Particles;

// The test-only readback hook (ADR 0014, ADR 0020). It exists so the image Cases can compare the GPU's pool with the reference simulator slot by slot; a running Game never reads Particles back, and the
// project defines DOTNETGE_PARTICLE_READBACK in every configuration but Release, so this file contributes nothing to a Release build. It is internal: only the image Cases see it.

/// <summary>One slot of the pool as the kernel leaves it.</summary>
internal readonly record struct ParticleSlot(Vector3 Position, float Age, Vector3 Velocity, float Life, float Rotation, float AngularVelocity, float Size, Vector4 Color)
{
    /// <summary>The bytes of a slot in the pool.</summary>
    public const int Bytes = 64;

    /// <summary>True while the Particle is alive.</summary>
    public bool Alive => Age < Life;
}

public sealed partial class ParticleRenderer
{
    /// <summary>Asks for <paramref name="slots"/> slots of the pool from slot <paramref name="firstSlot"/>; the bytes arrive some Frames later, as for any <see cref="Readback"/>.</summary>
    internal Readback ReadPool(int firstSlot, int slots) =>
        Device.Queue.ReadBuffer(_pool, (ulong)firstSlot * ParticleSlot.Bytes, (ulong)slots * ParticleSlot.Bytes);
}

/// <summary>Reads the slots out of the bytes of a pool readback.</summary>
internal static class ParticleReadback
{
    /// <summary>The slots held in <paramref name="bytes"/>.</summary>
    public static ParticleSlot[] Parse(ReadOnlySpan<byte> bytes)
    {
        var floats = MemoryMarshal.Cast<byte, float>(bytes);
        var slots = new ParticleSlot[floats.Length / 16];
        for (var i = 0; i < slots.Length; i++)
        {
            var f = floats.Slice(i * 16, 16);
            slots[i] = new ParticleSlot(
                new Vector3(f[0], f[1], f[2]),
                f[3],
                new Vector3(f[4], f[5], f[6]),
                f[7],
                f[8],
                f[9],
                f[10],
                new Vector4(f[12], f[13], f[14], f[15]));
        }

        return slots;
    }
}
#endif
