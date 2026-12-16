using System;
using DotNetGE.Ecs;

namespace DotNetGE.Particles;

/// <summary>State bits of an <see cref="Emitter"/>.</summary>
[Flags]
[UnstableApi]
public enum EmitterFlags : byte
{
    /// <summary>Nothing set: the Emitter is paused and never started.</summary>
    None = 0,

    /// <summary>Playing: emitter time advances each Frame. Clear it to pause, set it to resume.</summary>
    Playing = 1,

    /// <summary><see cref="Emitter.Stop"/> was called: nothing more spawns and the Emitter completes once its Particles have died.</summary>
    Stopped = 2,

    /// <summary>Every Particle has spawned and died: the Emitter is done. <see cref="Emitter.CompletedFrame"/> says in which Frame that was.</summary>
    Completed = 4,

    /// <summary>The Update System destroys the Entity in the Frame its Emitter completes.</summary>
    DestroyOnComplete = 8,

    /// <summary>The Emitter has advanced at least once, so the spawns at time 0 have been counted.</summary>
    Started = 16,

    /// <summary>The Emitter's slice of the pool has been cleared on the GPU and is ready to simulate in. The Update System manages it.</summary>
    SliceReady = 32,
}

/// <summary>
/// The Emitter Component (ADR 0014): it plays one <see cref="EmitterDefinition"/> on an Entity that has a <see cref="DotNetGE.Transforms.WorldTransform"/>. It is plain unmanaged data and cosmetic: a Server
/// never needs it, and it is never replicated or predicted. Everything the Game can observe of it (<see cref="Time"/>, <see cref="Spawned"/>, <see cref="SpawnCount"/>, <see cref="Flags"/>, <see cref="CompletedFrame"/>) is
/// computed on the CPU from the Definition by <see cref="EmitterPlayback"/>, never read back from the GPU. A Particle is never an Entity. Make one with <see cref="Create"/>.
/// </summary>
[Component]
[UnstableApi]
public partial struct Emitter
{
    /// <summary>The Definition this Emitter plays.</summary>
    public EmitterHandle Definition;

    /// <summary>The seed of the Emitter's Particles: the same seed and Definition give the same Particles on every machine.</summary>
    public uint Seed;

    /// <summary>What the Emitter is doing.</summary>
    public EmitterFlags Flags;

    /// <summary>The Emitter's own time in seconds: the sum of the time it has been playing.</summary>
    public double Time;

    /// <summary>The emitter time at which <see cref="Stop"/> was called.</summary>
    public double StopTime;

    /// <summary>How many Particles the Emitter has spawned in all. Spawn indices count up from 0.</summary>
    public long Spawned;

    /// <summary>The spawn index (modulo 2^32) of the first Particle that spawned in the last Frame.</summary>
    public uint SpawnStart;

    /// <summary>How many Particles spawned in the last Frame and still fit the slice: when more spawn than the slice holds, the newest are kept.</summary>
    public uint SpawnCount;

    /// <summary>The Frame (the Time Service's <c>FrameCount</c>) in which the Emitter completed, or -1.</summary>
    public long CompletedFrame;

    /// <summary>The first block of the Emitter's slice of the pool, or -1 when it has none. The Update System manages it.</summary>
    public int FirstBlock;

    /// <summary>An Emitter that plays <paramref name="definition"/> from its start with <paramref name="seed"/>.</summary>
    public static Emitter Create(EmitterHandle definition, uint seed, bool destroyOnComplete = false) => new()
    {
        Definition = definition,
        Seed = seed,
        Flags = EmitterFlags.Playing | (destroyOnComplete ? EmitterFlags.DestroyOnComplete : EmitterFlags.None),
        CompletedFrame = -1,
        FirstBlock = -1,
    };

    /// <summary>Stops spawning from the next Frame on; the Particles already alive live out their lives and the Emitter then completes.</summary>
    public void Stop()
    {
        if ((Flags & (EmitterFlags.Stopped | EmitterFlags.Completed)) == 0)
        {
            Flags |= EmitterFlags.Stopped;
            StopTime = Time;
        }
    }
}
