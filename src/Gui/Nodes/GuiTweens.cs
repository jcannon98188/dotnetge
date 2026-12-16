using System;
using System.Collections.Generic;
using System.Numerics;
using DotNetGE.Ecs;
using DotNetGE.Sampling;

namespace DotNetGE.Gui;

/// <summary>
/// The GUI tween driver (ADR 0012, ADR 0028): it starts <see cref="GuiTween"/>s and advances them, with curves from the shared sampling library (<see cref="Easing"/>, <see cref="CubicBezierEasing"/> and
/// <see cref="TimeMath"/>) and not from the Animation package. It knows no clock: the caller says how much unscaled time passed, and the <see cref="GuiService"/> passes the Time Service's real
/// <c>Delta</c>, so game time scaling and pausing never reach it.
/// </summary>
[UnstableApi]
public static class GuiTweens
{
    /// <summary>
    /// The smallest opacity and scale a tween writes. A zero opacity or scale in <see cref="GuiLook"/> and <see cref="GuiTransform"/> means "not set" (fully opaque, unscaled), so a tween that reaches 0 holds this
    /// instead, which draws as nothing.
    /// </summary>
    public const float MinValue = 1e-6f;

    /// <summary>The name of the System the <see cref="GuiService"/> returns for tweens.</summary>
    public const string SystemName = "DotNetGE.Gui.Tweens";

    /// <summary>
    /// Starts a tween on a node and shows its start value at once, so a faded-in node is never seen at full opacity for a Frame. A tween the node already has is replaced.
    /// </summary>
    /// <param name="world">The World.</param>
    /// <param name="node">The GUI node, a live Entity.</param>
    /// <param name="tween">The tween; its <see cref="GuiTween.Elapsed"/> is reset to 0.</param>
    /// <exception cref="ArgumentException"><paramref name="node"/> is not a live Entity.</exception>
    public static void Start(World world, Entity node, in GuiTween tween)
    {
        ArgumentNullException.ThrowIfNull(world);
        if (!world.IsAlive(node))
        {
            throw new ArgumentException("The node must be a live Entity.", nameof(node));
        }

        var started = tween;
        started.Elapsed = 0;
        if (world.Has<GuiTween>(node))
        {
            world.Get<GuiTween>(node) = started;
        }
        else
        {
            world.Add(node, started);
        }

        Apply(world, node, started, ValueAt(started, 0));
    }

    /// <summary>
    /// The value of <paramref name="tween"/> after <paramref name="elapsed"/> seconds since it was started, before it is held to the range of its property: the start value during the delay, the end value
    /// once it is over, and between them the start plus the distance times the eased progress.
    /// </summary>
    public static Vector2 ValueAt(in GuiTween tween, double elapsed)
    {
        var progress = Progress(tween, elapsed);
        float eased;
        if ((tween.Flags & GuiTweenFlags.CubicBezier) != 0)
        {
            eased = new CubicBezierEasing(tween.Curve.X, tween.Curve.Y, tween.Curve.Z, tween.Curve.W).Evaluate(progress);
        }
        else
        {
            eased = Easing.Evaluate(tween.Easing, progress);
        }

        return new Vector2(tween.From.X + ((tween.To.X - tween.From.X) * eased), tween.From.Y + ((tween.To.Y - tween.From.Y) * eased));
    }

    /// <summary>
    /// Advances every tween of <paramref name="world"/> by <paramref name="deltaSeconds"/> of unscaled time, writes each value to its node and, for each tween that ends, removes it and appends a
    /// <see cref="GuiEventKind.TweenFinished"/> to <paramref name="events"/>, in Entity order. It is what the System runs, public for Cases and tools.
    /// </summary>
    /// <param name="world">The World.</param>
    /// <param name="deltaSeconds">Unscaled seconds since the previous call; a negative or not-a-number value counts as 0.</param>
    /// <param name="events">Where the Events go.</param>
    public static void Update(World world, double deltaSeconds, List<GuiEvent> events) => Update(world, deltaSeconds, events, []);

    /// <summary>The same, with the caller's scratch list so a System allocates nothing per Frame.</summary>
    internal static void Update(World world, double deltaSeconds, List<GuiEvent> events, List<Entity> running)
    {
        ArgumentNullException.ThrowIfNull(world);
        ArgumentNullException.ThrowIfNull(events);
        if (!(deltaSeconds > 0))
        {
            deltaSeconds = 0;
        }

        running.Clear();
        for (var a = 0; a < world.ArchetypeCount; a++)
        {
            var archetype = world.GetArchetype(a);
            if (!archetype.Has(GuiTween.Descriptor))
            {
                continue;
            }

            for (var c = 0; c < archetype.ChunkCount; c++)
            {
                var chunk = archetype.GetChunk(c);
                var entities = chunk.Entities;
                for (var i = 0; i < entities.Length; i++)
                {
                    running.Add(entities[i]);
                }
            }
        }

        // Archetype order is an accident of how the World was built; Events go out in Entity order so a replay sends them the same way.
        running.Sort(static (x, y) => x.Index.CompareTo(y.Index));
        foreach (var node in running)
        {
            ref var tween = ref world.Get<GuiTween>(node);
            tween.Elapsed += deltaSeconds;
            var value = ValueAt(tween, tween.Elapsed);
            var finished = IsFinished(tween);
            var snapshot = tween;
            if (finished)
            {
                world.Remove<GuiTween>(node);
            }

            Apply(world, node, snapshot, value);
            if (finished)
            {
                var id = world.Has<GuiNode>(node) ? world.Get<GuiNode>(node).Id : 0;
                events.Add(new GuiEvent(GuiEventKind.TweenFinished, node, id, snapshot.To.X));
            }
        }

        running.Clear();
    }

    private static bool IsFinished(in GuiTween tween) =>
        tween.Duration > 0 ? TimeMath.IsFinished(tween.Elapsed - tween.Delay, tween.Duration, LoopMode.Once) : tween.Elapsed >= tween.Delay;

    private static float Progress(in GuiTween tween, double elapsed)
    {
        if (!(tween.Duration > 0))
        {
            return elapsed >= tween.Delay ? 1f : 0f;
        }

        return (float)(TimeMath.Wrap(elapsed - tween.Delay, tween.Duration, LoopMode.Once) / tween.Duration);
    }

    private static void Apply(World world, Entity node, in GuiTween tween, Vector2 value)
    {
        switch (tween.Property)
        {
            case GuiTweenProperty.Opacity:
                if (!world.Has<GuiLook>(node))
                {
                    world.Add(node, default(GuiLook));
                }

                world.Get<GuiLook>(node).Opacity = Math.Clamp(value.X, MinValue, 1f);
                break;
            case GuiTweenProperty.Offset:
                EnsureTransform(world, node);
                world.Get<GuiTransform>(node).Offset = value;
                break;
            case GuiTweenProperty.Scale:
                EnsureTransform(world, node);
                world.Get<GuiTransform>(node).Scale = new Vector2(Math.Max(value.X, MinValue), Math.Max(value.Y, MinValue));
                break;
        }
    }

    private static void EnsureTransform(World world, Entity node)
    {
        if (!world.Has<GuiTransform>(node))
        {
            world.Add(node, default(GuiTransform));
        }
    }
}
