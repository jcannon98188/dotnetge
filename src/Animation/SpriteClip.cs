using System;
using System.Collections.Generic;
using DotNetGE.Assets;
using DotNetGE.Graphics;
using DotNetGE.Sampling;

namespace DotNetGE.Animation;

/// <summary>One image of a <see cref="SpriteClip"/> and how long it shows, in seconds of playback.</summary>
[UnstableApi]
public readonly struct SpriteClipFrame : IEquatable<SpriteClipFrame>
{
    /// <summary>Creates a frame.</summary>
    public SpriteClipFrame(AssetRef<SpriteAsset> image, float duration)
    {
        Image = image;
        Duration = duration;
    }

    /// <summary>The sprite to show: a Sub-asset of an atlas.</summary>
    public AssetRef<SpriteAsset> Image { get; }

    /// <summary>How long the frame shows, in seconds; above zero.</summary>
    public float Duration { get; }

    /// <inheritdoc />
    public bool Equals(SpriteClipFrame other) => Image == other.Image && Duration == other.Duration;

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is SpriteClipFrame other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(Image, Duration);

    /// <summary>Equality.</summary>
    public static bool operator ==(SpriteClipFrame left, SpriteClipFrame right) => left.Equals(right);

    /// <summary>Inequality.</summary>
    public static bool operator !=(SpriteClipFrame left, SpriteClipFrame right) => !left.Equals(right);
}

/// <summary>A marker baked into a <see cref="SpriteClip"/> (ADR 0028): the Sprite Animator raises an <see cref="AnimationEvent"/> with <see cref="Id"/> whenever playback reaches <see cref="Time"/>.</summary>
[UnstableApi]
public readonly struct ClipMarker : IEquatable<ClipMarker>
{
    /// <summary>Creates a marker.</summary>
    public ClipMarker(float time, int id)
    {
        Time = time;
        Id = id;
    }

    /// <summary>Where in the clip the marker sits, in seconds from its start, from 0 to the clip's duration.</summary>
    public float Time { get; }

    /// <summary>What the Game uses to tell the markers of a clip apart (a footstep, a hit frame); the clip's author chooses it.</summary>
    public int Id { get; }

    /// <inheritdoc />
    public bool Equals(ClipMarker other) => Time == other.Time && Id == other.Id;

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is ClipMarker other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(Time, Id);

    /// <summary>Equality.</summary>
    public static bool operator ==(ClipMarker left, ClipMarker right) => left.Equals(right);

    /// <summary>Inequality.</summary>
    public static bool operator !=(ClipMarker left, ClipMarker right) => !left.Equals(right);
}

/// <summary>
/// The Sprite Clip Asset (ADR 0028): a list of sprites each shown for a duration, the direction the clip plays in (forward, reverse or ping-pong), whether it loops, and the Animation Events baked
/// with it. It is immutable data; a <see cref="SpriteAnimator"/> plays it. The timeline maths is <see cref="Playback"/>, shared with the other animation drivers.
/// </summary>
[UnstableApi]
public sealed class SpriteClip
{
    private readonly SpriteClipFrame[] _frames;
    private readonly ClipMarker[] _markers;
    private readonly double[] _starts;

    /// <summary>Creates a clip.</summary>
    /// <param name="frames">The sprites in order, each with its duration; at least one.</param>
    /// <param name="direction">The way the clip plays.</param>
    /// <param name="loops">True when the clip starts again at the end of a pass; false when it plays one pass and holds its final frame.</param>
    /// <param name="markers">The Animation Events baked with the clip. Several may share a time.</param>
    /// <exception cref="ArgumentException">There are no frames, a duration is not above zero and finite, or a marker lies outside the clip.</exception>
    public SpriteClip(IEnumerable<SpriteClipFrame> frames, PlaybackDirection direction = PlaybackDirection.Forward, bool loops = true, IEnumerable<ClipMarker>? markers = null)
    {
        ArgumentNullException.ThrowIfNull(frames);
        if (!Enum.IsDefined(direction))
        {
            throw new ArgumentOutOfRangeException(nameof(direction));
        }

        _frames = [.. frames];
        if (_frames.Length == 0)
        {
            throw new ArgumentException("A clip needs at least one frame.", nameof(frames));
        }

        _starts = new double[_frames.Length];
        double total = 0;
        for (var i = 0; i < _frames.Length; i++)
        {
            var duration = _frames[i].Duration;
            if (!(duration > 0) || !float.IsFinite(duration))
            {
                throw new ArgumentException($"Frame {i} lasts {duration} seconds; a frame lasts more than zero and a finite time.", nameof(frames));
            }

            _starts[i] = total;
            total += duration;
        }

        Duration = total;
        _markers = markers is null ? [] : [.. markers];
        for (var i = 0; i < _markers.Length; i++)
        {
            var time = _markers[i].Time;
            if (!(time >= 0) || time > total)
            {
                throw new ArgumentException($"Marker {i} is at {time} seconds, outside the clip (0 to {total}).", nameof(markers));
            }
        }

        Direction = direction;
        Loops = loops;
        Playback = new Playback(total, direction, loops);
    }

    /// <summary>The frames in order.</summary>
    public IReadOnlyList<SpriteClipFrame> Frames => _frames;

    /// <summary>The Animation Events baked with the clip, in the order they were given.</summary>
    public IReadOnlyList<ClipMarker> Markers => _markers;

    /// <summary>The sum of the frame durations, in seconds.</summary>
    public double Duration { get; }

    /// <summary>The way the clip plays.</summary>
    public PlaybackDirection Direction { get; }

    /// <summary>True when the clip starts again after a pass.</summary>
    public bool Loops { get; }

    /// <summary>The clip's timeline: how elapsed playback time maps to a position and which markers a stretch of time crosses.</summary>
    public Playback Playback { get; }

    /// <summary>The index of the frame showing at <paramref name="position"/> seconds into the clip. A frame covers from its start up to, not including, the start of the next; the end of the clip belongs to the last frame.</summary>
    public int FrameAt(double position)
    {
        if (!(position > 0))
        {
            return 0;
        }

        var low = 0;
        var high = _frames.Length - 1;
        while (low < high)
        {
            var middle = (low + high + 1) >> 1;
            if (_starts[middle] <= position)
            {
                low = middle;
            }
            else
            {
                high = middle - 1;
            }
        }

        return low;
    }
}
