using System;

namespace DotNetGE.Hosting;

/// <summary>
/// The time Service: what a System may know about time. Every value comes from the Frame Requests the Platform Layer supplied, never from a
/// clock, so a recorded sequence of Frame Requests replays identically. Registered by the <see cref="Game"/>.
/// </summary>
[Service]
public sealed class TimeService
{
    internal TimeService(int fixedUpdatesPerSecond)
    {
        FixedUpdatesPerSecond = fixedUpdatesPerSecond;
    }

    /// <summary>The Fixed Update rate in Hz.</summary>
    public int FixedUpdatesPerSecond { get; }

    /// <summary>The duration of one Fixed Update in seconds, <c>1 / FixedUpdatesPerSecond</c>.</summary>
    public double FixedDeltaSeconds => 1.0 / FixedUpdatesPerSecond;

    /// <summary>The number of Frames that have started, counting the current one (so 1 during the first Frame, 0 before any).</summary>
    public long FrameCount { get; internal set; }

    /// <summary>The number of Fixed Updates that have started, counting the current one.</summary>
    public long FixedUpdateCount { get; internal set; }

    /// <summary>
    /// The simulated time of the Fixed Updates that have started: <see cref="FixedUpdateCount"/> steps of <see cref="FixedDeltaSeconds"/>, exact to a tick.
    /// Systems of the FixedUpdate Phase see the same value on every host.
    /// </summary>
    public TimeSpan FixedElapsed => TimeSpan.FromTicks(FixedUpdateCount * TimeSpan.TicksPerSecond / FixedUpdatesPerSecond);

    /// <summary>The real time since the previous Frame's timestamp; zero in the first Frame. The Variable Update sees this.</summary>
    public TimeSpan Delta { get; internal set; }

    /// <summary>The Frame's timestamp from the Platform Layer's clock.</summary>
    public TimeSpan Timestamp { get; internal set; }

    /// <summary>How far this Frame sits between the last two Fixed Updates, from 0 up to but not including 1; the Render Phase uses it to smooth what is drawn.</summary>
    public double InterpolationAlpha { get; internal set; }
}
