using System;
using System.Collections.Generic;

namespace DotNetGE.Sampling;

/// <summary>What a clock does when it runs past the end of what it plays.</summary>
[UnstableApi]
public enum LoopMode : byte
{
    /// <summary>Plays once and holds the last time.</summary>
    Once = 0,

    /// <summary>Starts again from zero.</summary>
    Loop = 1,

    /// <summary>Plays back and forth: forward to the end, then backward to zero, and so on.</summary>
    PingPong = 2,
}

/// <summary>Loop and time maths shared by the animation drivers (ADR 0028).</summary>
[UnstableApi]
public static class TimeMath
{
    /// <summary>
    /// Maps a clock that only ever counts up onto a position from 0 to <paramref name="duration"/> as <paramref name="mode"/> says: <see cref="LoopMode.Once"/> holds the ends, <see cref="LoopMode.Loop"/> wraps
    /// (the end itself reads as the end only for a clock of exactly the duration, never after) and <see cref="LoopMode.PingPong"/> folds time back and forth with a period of twice the duration.
    /// A time before zero is zero.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="duration"/> is not above zero, or <paramref name="mode"/> is not defined.</exception>
    public static double Wrap(double time, double duration, LoopMode mode)
    {
        if (!(duration > 0) || double.IsInfinity(duration))
        {
            throw new ArgumentOutOfRangeException(nameof(duration), duration, "The duration is above zero and finite.");
        }

        if (!(time > 0))
        {
            return 0;
        }

        switch (mode)
        {
            case LoopMode.Once:
                return Math.Min(time, duration);
            case LoopMode.Loop:
                return Positive(time % duration);
            case LoopMode.PingPong:
                var phase = Positive(time % (2 * duration));
                return phase <= duration ? phase : 2 * duration - phase;
            default:
                throw new ArgumentOutOfRangeException(nameof(mode));
        }
    }

    /// <summary>True when a clock of <paramref name="time"/> seconds has played a <see cref="LoopMode.Once"/> clip of <paramref name="duration"/> seconds to its end. A looping clock never finishes.</summary>
    public static bool IsFinished(double time, double duration, LoopMode mode) => mode == LoopMode.Once && time >= duration;

    private static double Positive(double value) => value < 0 ? 0 : value;
}

/// <summary>Which way a <see cref="Playback"/> moves through its clip.</summary>
[UnstableApi]
public enum PlaybackDirection : byte
{
    /// <summary>From the start of the clip to its end.</summary>
    Forward = 0,

    /// <summary>From the end of the clip to its start.</summary>
    Reverse = 1,

    /// <summary>Forward, then back again; one round trip is twice the duration.</summary>
    PingPong = 2,
}

/// <summary>
/// The timeline of a clip being played (ADR 0028): how a clock of elapsed playback seconds maps onto a position in a clip of a given duration, for a direction and a loop flag, and which markers a
/// stretch of the clock crosses. It is plain maths over doubles with no state, so the Sprite Animator, a Server that only wants Animation Events and the Cases all agree.
/// <para>
/// Elapsed time counts the seconds of playback (already scaled by the speed) from the start of the clip and never goes back. One <see cref="Length"/> is one pass: the duration for
/// <see cref="PlaybackDirection.Forward"/> and <see cref="PlaybackDirection.Reverse"/>, twice the duration for <see cref="PlaybackDirection.PingPong"/>. A playback that does not loop stops at the end of one pass
/// and holds its final position (the end of the clip going forward, the start going in reverse or back and forth).
/// </para>
/// </summary>
[UnstableApi]
public readonly struct Playback : IEquatable<Playback>
{
    /// <summary>Creates a playback of a clip of <paramref name="duration"/> seconds.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The duration is not above zero and finite, or the direction is not defined.</exception>
    public Playback(double duration, PlaybackDirection direction, bool loops)
    {
        if (!(duration > 0) || double.IsInfinity(duration))
        {
            throw new ArgumentOutOfRangeException(nameof(duration), duration, "The duration is above zero and finite.");
        }

        if (!Enum.IsDefined(direction))
        {
            throw new ArgumentOutOfRangeException(nameof(direction));
        }

        Duration = duration;
        Direction = direction;
        Loops = loops;
    }

    /// <summary>The length of the clip in seconds.</summary>
    public double Duration { get; }

    /// <summary>The way the playback moves.</summary>
    public PlaybackDirection Direction { get; }

    /// <summary>True when the playback starts again when a pass ends.</summary>
    public bool Loops { get; }

    /// <summary>The seconds of one pass: <see cref="Duration"/>, or twice it for ping-pong.</summary>
    public double Length => Direction == PlaybackDirection.PingPong ? 2 * Duration : Duration;

    /// <summary>True when a playback of <paramref name="elapsed"/> seconds has ended: it does not loop and has played one whole pass.</summary>
    public bool IsFinished(double elapsed) => !Loops && elapsed >= Length;

    /// <summary>The elapsed time to keep: <paramref name="elapsed"/> from zero, and for a playback that does not loop no more than <see cref="Length"/>.</summary>
    public double Normalize(double elapsed)
    {
        if (!(elapsed > 0))
        {
            return 0;
        }

        return Loops ? elapsed : Math.Min(elapsed, Length);
    }

    /// <summary>
    /// The position in the clip, from 0 to <see cref="Duration"/>, after <paramref name="elapsed"/> seconds of playback, and whether it is moving toward the end of the clip. A finished
    /// playback reports where it stopped and the direction it was moving when it got there.
    /// </summary>
    public double Position(double elapsed, out bool movingForward)
    {
        elapsed = Normalize(elapsed);
        if (!Loops && elapsed >= Length)
        {
            switch (Direction)
            {
                case PlaybackDirection.Forward:
                    movingForward = true;
                    return Duration;
                case PlaybackDirection.Reverse:
                    movingForward = false;
                    return 0;
                default:
                    movingForward = false;
                    return 0;
            }
        }

        var within = Loops ? elapsed % Length : elapsed;
        switch (Direction)
        {
            case PlaybackDirection.Forward:
                movingForward = true;
                return within;
            case PlaybackDirection.Reverse:
                movingForward = false;
                return Duration - within;
            default:
                if (within <= Duration)
                {
                    movingForward = true;
                    return within;
                }

                movingForward = false;
                return 2 * Duration - within;
        }
    }

    /// <summary>
    /// Appends the times on the elapsed clock at which the playback is at <paramref name="markerTime"/> (a time in the clip, 0 to <see cref="Duration"/>) within the window of the clock that
    /// <paramref name="previous"/> and <paramref name="current"/> bound. The window is open at <paramref name="previous"/> and closed at <paramref name="current"/>, so windows that follow one another
    /// count every crossing exactly once; pass <paramref name="includeStart"/> for the first window of a playback so a marker at the very start (elapsed 0) counts too. A looping playback crosses a
    /// marker once per pass (twice per round trip for ping-pong, except at the turning points and at the start, where the two meet); one that does not loop crosses it in its single pass only. Times are
    /// appended in increasing order.
    /// </summary>
    /// <param name="markerTime">The marker's time in the clip, clamped to 0 to <see cref="Duration"/>.</param>
    /// <param name="previous">The elapsed time at the start of the window.</param>
    /// <param name="current">The elapsed time at the end of the window.</param>
    /// <param name="includeStart">Whether <paramref name="previous"/> itself belongs to the window.</param>
    /// <param name="times">Receives the crossing times.</param>
    public void AppendCrossings(double markerTime, double previous, double current, bool includeStart, List<double> times)
    {
        ArgumentNullException.ThrowIfNull(times);
        markerTime = Math.Clamp(markerTime, 0, Duration);
        if (!Loops)
        {
            current = Math.Min(current, Length);
        }

        if (!(current >= previous))
        {
            return;
        }

        var length = Length;
        double first;
        double second = double.NaN;
        switch (Direction)
        {
            case PlaybackDirection.Forward:
                first = markerTime;
                break;
            case PlaybackDirection.Reverse:
                first = Duration - markerTime;
                break;
            default:
                first = markerTime;
                second = 2 * Duration - markerTime;
                if (second == first || (Loops && second >= length))
                {
                    second = double.NaN;
                }

                break;
        }

        var startPass = Loops ? Math.Max(0, Math.Floor((previous - Math.Max(first, double.IsNaN(second) ? first : second)) / length) - 1) : 0;
        var lastPass = Loops ? Math.Floor(current / length) + 1 : 0;
        for (var pass = startPass; pass <= lastPass; pass++)
        {
            var offset = pass * length;
            Consider(offset + first, previous, current, includeStart, times);
            if (!double.IsNaN(second))
            {
                Consider(offset + second, previous, current, includeStart, times);
            }
        }
    }

    /// <inheritdoc />
    public bool Equals(Playback other) => Duration == other.Duration && Direction == other.Direction && Loops == other.Loops;

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is Playback other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(Duration, Direction, Loops);

    /// <summary>Equality.</summary>
    public static bool operator ==(Playback left, Playback right) => left.Equals(right);

    /// <summary>Inequality.</summary>
    public static bool operator !=(Playback left, Playback right) => !left.Equals(right);

    private static void Consider(double time, double previous, double current, bool includeStart, List<double> times)
    {
        if (time <= current && (time > previous || (includeStart && time == previous)))
        {
            times.Add(time);
        }
    }
}
