using System;

namespace DotNetGE.Particles;

/// <summary>
/// The CPU half of an Emitter (ADR 0014): from the Definition alone it computes the play state, the emitter time, when bursts and rate spawns fall, how many Particles spawn in each Frame, and in which Frame
/// the Emitter completes. The GPU simulates the Particles from the spawn counts this gives it and never reports back, so the Game sees the same Frames on every machine.
/// </summary>
[UnstableApi]
public static class EmitterPlayback
{
    /// <summary>
    /// Advances <paramref name="emitter"/> by <paramref name="deltaSeconds"/> of playing time, in the Frame numbered <paramref name="frame"/>, and sets <see cref="Emitter.SpawnStart"/> and <see cref="Emitter.SpawnCount"/> for the
    /// Frame. Spawns are at instants: the <c>k</c>th rate spawn of a cycle is at <c>k / Rate</c> while that is inside the duration, a burst is at its time while that is inside the duration, and a spawn at or before the
    /// Emitter's new time happens in this Frame, so the spawns at time 0 happen in the first Frame whatever its length. A paused Emitter (<see cref="EmitterFlags.Playing"/> clear), a stopped one and a completed one
    /// spawn nothing. An Emitter completes in the first Frame whose time is at or past the end of its duration plus the longest lifetime (or, when stopped, its stop time plus the longest lifetime); a looping Emitter
    /// that was never stopped never completes.
    /// </summary>
    public static void Advance(EmitterDefinition definition, ref Emitter emitter, double deltaSeconds, long frame)
    {
        ArgumentNullException.ThrowIfNull(definition);
        emitter.SpawnStart = (uint)emitter.Spawned;
        emitter.SpawnCount = 0;
        if ((emitter.Flags & (EmitterFlags.Completed | EmitterFlags.Playing)) != EmitterFlags.Playing)
        {
            return;
        }

        if (!(deltaSeconds > 0))
        {
            deltaSeconds = 0;
        }

        var time = emitter.Time + deltaSeconds;
        var total = (emitter.Flags & EmitterFlags.Stopped) != 0 ? emitter.Spawned : Math.Max(emitter.Spawned, SpawnedBy(definition, time));
        var spawned = total - emitter.Spawned;
        var kept = Math.Min(spawned, definition.Capacity);
        emitter.SpawnStart = (uint)(total - kept);
        emitter.SpawnCount = (uint)kept;
        emitter.Spawned = total;
        emitter.Time = time;
        emitter.Flags |= EmitterFlags.Started;

        double end;
        if ((emitter.Flags & EmitterFlags.Stopped) != 0)
        {
            end = emitter.StopTime + definition.Lifetime.Max;
        }
        else if (definition.Looping)
        {
            return;
        }
        else
        {
            end = definition.Duration + (double)definition.Lifetime.Max;
        }

        if (time >= end)
        {
            emitter.Flags |= EmitterFlags.Completed;
            emitter.CompletedFrame = frame;
        }
    }

    /// <summary>
    /// How many Particles an Emitter playing <paramref name="definition"/> has spawned by emitter time <paramref name="time"/>, counting every spawn at or before it. The count of a cycle is the rate spawns
    /// <c>ceil(Duration * Rate)</c> (those at <c>k / Rate &lt; Duration</c>) plus the bursts that fall inside the duration.
    /// </summary>
    public static long SpawnedBy(EmitterDefinition definition, double time)
    {
        ArgumentNullException.ThrowIfNull(definition);
        if (!(time >= 0))
        {
            return 0;
        }

        double duration = definition.Duration;
        double rate = definition.Rate;
        var rateCycle = rate > 0 ? (long)Math.Ceiling(duration * rate) : 0;
        long burstCycle = 0;
        foreach (var burst in definition.Bursts)
        {
            if (burst.Time < duration)
            {
                burstCycle += burst.Count;
            }
        }

        long cycles = 0;
        var within = time;
        if (definition.Looping)
        {
            cycles = (long)Math.Floor(time / duration);
            within = time - (cycles * duration);
        }

        var rateSoFar = rate > 0 ? Math.Min((long)Math.Floor(within * rate) + 1, rateCycle) : 0;
        if (!definition.Looping && time >= duration)
        {
            rateSoFar = rateCycle;
        }

        long burstsSoFar = 0;
        foreach (var burst in definition.Bursts)
        {
            if (burst.Time < duration && burst.Time <= within)
            {
                burstsSoFar += burst.Count;
            }
        }

        return (cycles * (rateCycle + burstCycle)) + rateSoFar + burstsSoFar;
    }
}
