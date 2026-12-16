using System;
using System.Numerics;
using DotNetGE.Ecs;
using DotNetGE.Sampling;

namespace DotNetGE.Gui;

/// <summary>Which property of a GUI node a <see cref="GuiTween"/> moves (ADR 0012, ADR 0028).</summary>
[UnstableApi]
public enum GuiTweenProperty : byte
{
    /// <summary>The node's <see cref="GuiLook.Opacity"/>, from the X of the endpoints (Y is ignored). The tween keeps it from <see cref="GuiTweens.MinValue"/> to 1, because 0 means fully opaque in a <see cref="GuiLook"/>.</summary>
    Opacity = 0,

    /// <summary>The node's <see cref="GuiTransform.Offset"/>, in logical units.</summary>
    Offset = 1,

    /// <summary>The node's <see cref="GuiTransform.Scale"/>, X and Y, about the centre of the node. The tween keeps both from <see cref="GuiTweens.MinValue"/> up.</summary>
    Scale = 2,
}

/// <summary>Switches of a <see cref="GuiTween"/>.</summary>
[Flags]
[UnstableApi]
public enum GuiTweenFlags : byte
{
    /// <summary>The tween eases with its named <see cref="GuiTween.Easing"/>.</summary>
    None = 0,

    /// <summary>The tween eases with the cubic Bezier in <see cref="GuiTween.Curve"/> (as CSS writes <c>cubic-bezier(x1, y1, x2, y2)</c>) and ignores <see cref="GuiTween.Easing"/>.</summary>
    CubicBezier = 1,
}

/// <summary>
/// A visual transform of a GUI node and its subtree (ADR 0012): it moves and scales what the GUI Renderer draws and leaves layout, hit testing and Focus where they are, so it is cosmetic. A node
/// without the Component is drawn where layout put it. A <see cref="GuiTween"/> of <see cref="GuiTweenProperty.Offset"/> or <see cref="GuiTweenProperty.Scale"/> writes it.
/// </summary>
[Component]
[UnstableApi]
public partial struct GuiTransform
{
    /// <summary>How far the node and everything below it is moved right and down, in logical units, after it is scaled.</summary>
    public Vector2 Offset;

    /// <summary>The factor the node and everything below it is scaled by about the node's centre; an axis of 0 counts as 1, so a default node is drawn at its size.</summary>
    public Vector2 Scale;
}

/// <summary>
/// The Tween Component (ADR 0012, ADR 0028, glossary): it moves one property of its GUI node from <see cref="From"/> to <see cref="To"/> over <see cref="Duration"/> seconds with an easing, after an
/// optional <see cref="Delay"/>. It runs on unscaled time: the GUI Service advances it by the real time between Frames, never by a game clock that is paused or scaled, so a pause menu fades in while the
/// game's time scale is zero. When it ends it holds the end value, sends <see cref="GuiEventKind.TweenFinished"/> and removes itself. A node has one Tween at a time; starting another replaces it.
/// It is plain unmanaged data, so a Snapshot restores a running tween and it carries on from the same time. Make one with <see cref="Create(GuiTweenProperty, Vector2, Vector2, double, EasingKind, double)"/>
/// and start it with <see cref="GuiTweens.Start"/>.
/// </summary>
[Component]
[UnstableApi]
public partial struct GuiTween
{
    /// <summary>What the tween moves.</summary>
    public GuiTweenProperty Property;

    /// <summary>The named easing curve, unless <see cref="GuiTweenFlags.CubicBezier"/> is set.</summary>
    public EasingKind Easing;

    /// <summary>Switches.</summary>
    public GuiTweenFlags Flags;

    /// <summary>The value at the start; the node shows it during the delay.</summary>
    public Vector2 From;

    /// <summary>The value at the end.</summary>
    public Vector2 To;

    /// <summary>The control points of the cubic Bezier easing as <c>(x1, y1, x2, y2)</c>, used when <see cref="GuiTweenFlags.CubicBezier"/> is set.</summary>
    public Vector4 Curve;

    /// <summary>Seconds to wait before the tween starts moving.</summary>
    public double Delay;

    /// <summary>Seconds the move takes; 0 jumps to the end value when the delay is over.</summary>
    public double Duration;

    /// <summary>Seconds of real time since the tween was started, counted from the start of its delay. The GUI Service advances it.</summary>
    public double Elapsed;

    /// <summary>A tween that eases with a named curve.</summary>
    /// <param name="property">What to move.</param>
    /// <param name="from">The start value (X only for opacity).</param>
    /// <param name="to">The end value (X only for opacity).</param>
    /// <param name="duration">Seconds the move takes, from 0 up.</param>
    /// <param name="easing">The curve.</param>
    /// <param name="delay">Seconds to wait first, from 0 up.</param>
    /// <exception cref="ArgumentOutOfRangeException">The duration or delay is negative, not a number or infinite.</exception>
    public static GuiTween Create(GuiTweenProperty property, Vector2 from, Vector2 to, double duration, EasingKind easing = EasingKind.Linear, double delay = 0)
    {
        Check(duration, nameof(duration));
        Check(delay, nameof(delay));
        if (!Enum.IsDefined(property))
        {
            throw new ArgumentOutOfRangeException(nameof(property));
        }

        if (!Enum.IsDefined(easing))
        {
            throw new ArgumentOutOfRangeException(nameof(easing));
        }

        return new GuiTween { Property = property, From = from, To = to, Duration = duration, Easing = easing, Delay = delay };
    }

    /// <summary>A tween that eases with a cubic Bezier.</summary>
    /// <param name="property">What to move.</param>
    /// <param name="from">The start value (X only for opacity).</param>
    /// <param name="to">The end value (X only for opacity).</param>
    /// <param name="duration">Seconds the move takes, from 0 up.</param>
    /// <param name="curve">The curve.</param>
    /// <param name="delay">Seconds to wait first, from 0 up.</param>
    /// <exception cref="ArgumentOutOfRangeException">The duration or delay is negative, not a number or infinite.</exception>
    public static GuiTween Create(GuiTweenProperty property, Vector2 from, Vector2 to, double duration, CubicBezierEasing curve, double delay = 0)
    {
        var tween = Create(property, from, to, duration, EasingKind.Linear, delay);
        tween.Flags = GuiTweenFlags.CubicBezier;
        tween.Curve = new Vector4(curve.X1, curve.Y1, curve.X2, curve.Y2);
        return tween;
    }

    private static void Check(double seconds, string name)
    {
        if (!(seconds >= 0) || double.IsInfinity(seconds))
        {
            throw new ArgumentOutOfRangeException(name, seconds, "Seconds are from 0 up and finite.");
        }
    }
}
