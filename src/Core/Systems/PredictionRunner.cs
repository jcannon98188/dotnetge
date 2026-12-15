using System;
using DotNetGE.Ecs;

namespace DotNetGE.Systems;

/// <summary>
/// Re-runs a Prediction Set over a range of past ticks (ADR 0013). An Exclusive System, which declares whole-World access and so runs alone,
/// creates one for its World and calls <see cref="Run"/>; the Frame, the Phase clock and every Service stay where they are.
/// A re-run runs the set's sub-schedule on the executor given here, narrows every write Query to <see cref="Predicted"/> Entities (read-only
/// Queries still see the whole World), discards the Command Buffers its Systems recorded, gives the Systems a tick-scoped
/// <see cref="SystemContext.Time"/>, and bumps Change Versions from the World's counter without touching the tick-to-version table.
/// </summary>
[UnstableApi]
public sealed class PredictionRunner
{
    private readonly Schedule _schedule;
    private readonly World _world;
    private readonly TimeSpan _fixedStep;
    private readonly ISystemExecutor _executor;

    /// <summary>Creates a runner for <paramref name="world"/>.</summary>
    /// <param name="schedule">The Schedule whose Prediction Sets are re-run.</param>
    /// <param name="world">The World the Systems run against.</param>
    /// <param name="fixedStep">The duration of one Fixed Update, which the Systems see as the tick-scoped step.</param>
    /// <param name="executor">The executor to run the sub-schedule on: the one the main schedule uses. Null means <see cref="SystemExecutors.Default"/>.</param>
    public PredictionRunner(Schedule schedule, World world, TimeSpan fixedStep, ISystemExecutor? executor = null)
    {
        ArgumentNullException.ThrowIfNull(schedule);
        ArgumentNullException.ThrowIfNull(world);
        _schedule = schedule;
        _world = world;
        _fixedStep = fixedStep;
        _executor = executor ?? SystemExecutors.Default;
    }

    /// <summary>
    /// Runs Prediction Set <paramref name="set"/> once for each tick from <paramref name="firstTick"/> to <paramref name="lastTick"/> inclusive.
    /// When <paramref name="ring"/> is given, the state at the start of each tick is captured into it first, so the ring ends up holding the corrected ticks.
    /// </summary>
    /// <exception cref="ArgumentException">There is no such Prediction Set.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The last tick is before the first.</exception>
    public void Run(string set, long firstTick, long lastTick, RewindRing? ring = null)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(lastTick, firstTick);
        var batches = _schedule.PredictionBatches(set);
        for (var tick = firstTick; tick <= lastTick; tick++)
        {
            ring?.Capture(_world, tick);
            var time = new TickTime(tick, _fixedStep);
            foreach (var batch in batches)
            {
                batch.Begin(_world, reRun: true, time);
                _executor.Execute(batch, _world);
                batch.Finish(_world, discardCommands: true);
            }
        }
    }
}
