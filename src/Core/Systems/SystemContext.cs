using System;
using DotNetGE.Ecs;

namespace DotNetGE.Systems;

/// <summary>
/// The time a System sees while a Prediction Set is re-run (ADR 0013): the replayed tick number and the fixed step, never the Time Service,
/// so a re-run does not depend on the Frame it happens in.
/// </summary>
public readonly struct TickTime
{
    /// <summary>Creates a tick-scoped time.</summary>
    public TickTime(long tick, TimeSpan fixedStep)
    {
        Tick = tick;
        FixedStep = fixedStep;
    }

    /// <summary>The Fixed Update tick being replayed.</summary>
    public long Tick { get; }

    /// <summary>The duration of one Fixed Update.</summary>
    public TimeSpan FixedStep { get; }
}

/// <summary>
/// What the scheduler tells the System body it is running, on the thread the body runs on (so it is right under the parallel executor too).
/// Outside a body run by the scheduler every value is its default. Generated Systems read it for the <c>Changed</c> filter and for the narrowing
/// of write Queries during a re-run (ADR 0013).
/// </summary>
public static class SystemContext
{
    [ThreadStatic]
    private static State? s_current;

    /// <summary>
    /// The Change Version this System was assigned the last time the scheduler ran it in this World, 0 before its first run. Pass it to
    /// <see cref="Chunk.Changed{T}(ulong)"/> to see what was written since this System last ran.
    /// </summary>
    public static ulong LastRunVersion => s_current?.LastRunVersion ?? 0;

    /// <summary>True while a Prediction Set is being re-run. Write Queries are then narrowed to Entities tagged <see cref="Predicted"/>.</summary>
    public static bool IsReRun => s_current?.IsReRun ?? false;

    /// <summary>The tick-scoped time of a re-run; the default value (tick 0, no step) outside one.</summary>
    public static TickTime Time => s_current?.Time ?? default;

    /// <summary>The full name of the System the scheduler is running on this thread; empty outside one. An <see cref="EventReader{T}"/> keeps its read cursor under it.</summary>
    public static string SystemName => s_current?.SystemName ?? string.Empty;

    /// <summary>
    /// True when a write Query may visit the Entities of <paramref name="archetype"/>: always in the live pass, and only for archetypes of
    /// <see cref="Predicted"/> Entities during a re-run. Read-only Queries do not ask and always see the whole World. Generated Systems with write
    /// access call it per archetype.
    /// </summary>
    public static bool AllowsWrite(Archetype archetype)
    {
        ArgumentNullException.ThrowIfNull(archetype);
        return !IsReRun || archetype.Has(Predicted.Descriptor);
    }

    internal static State? Enter(State? state)
    {
        var previous = s_current;
        s_current = state;
        return previous;
    }

    internal static void Leave(State? previous) => s_current = previous;

    internal sealed class State
    {
        public ulong LastRunVersion;
        public bool IsReRun;
        public TickTime Time;
        public string SystemName = string.Empty;
    }
}
