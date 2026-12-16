using System;
using System.Collections.Generic;
using System.Numerics;
using DotNetGE.Ecs;
using DotNetGE.Gui.Layout;
using DotNetGE.Sampling;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Gui.Cases;

/// <summary>
/// GUI tweens (ADR 0012, ADR 0028): the Tween Component moves a node's opacity, offset or scale from one value to another over a duration with an easing, on unscaled time, built on the shared sampling library.
/// The values are checked against a naive double-precision reference over random curves (<see cref="TweenReference"/>); the time rules are checked on a headless Game.
/// </summary>
public static class GuiTweenCases
{
    private static readonly double Tolerance = OracleRecordings.Tolerance("tween-value");

    private static (World World, Entity Node) Node()
    {
        var world = new World();
        var root = GuiNodes.CreateRoot(world, 100f, 100f, LayoutStyle.Default);
        var node = GuiNodes.Create(world, root, GuiRole.Container, LayoutStyle.Default, id: 7);
        return (world, node);
    }

    private static double RandomIn(ref SeededRandom random, double low, double high) => low + (random.NextDouble() * (high - low));

    /// <summary>The value a property is allowed to hold, as the reference says: opacity from the floor to 1, scale from the floor up, offset anything.</summary>
    private static (double X, double Y) Allowed(GuiTweenProperty property, (double X, double Y) value) => property switch
    {
        GuiTweenProperty.Opacity => (Math.Clamp(value.X, GuiTweens.MinValue, 1.0), 0),
        GuiTweenProperty.Scale => (Math.Max(value.X, GuiTweens.MinValue), Math.Max(value.Y, GuiTweens.MinValue)),
        _ => value,
    };

    private static (double X, double Y) Current(World world, Entity node, GuiTweenProperty property) => property switch
    {
        GuiTweenProperty.Opacity => (world.Get<GuiLook>(node).Opacity, 0),
        GuiTweenProperty.Offset => (world.Get<GuiTransform>(node).Offset.X, world.Get<GuiTransform>(node).Offset.Y),
        _ => (world.Get<GuiTransform>(node).Scale.X, world.Get<GuiTransform>(node).Scale.Y),
    };

    [Case]
    public static void Tween_values_match_the_reference_over_random_curves_durations_delays_and_frame_times()
    {
        var random = new SeededRandom(CaseSeed.Use());
        var kinds = Enum.GetValues<EasingKind>();
        for (var trial = 0; trial < 300; trial++)
        {
            var (world, node) = Node();
            var property = (GuiTweenProperty)random.NextInt(3);
            var (low, high) = property == GuiTweenProperty.Offset ? (-4.0, 4.0) : property == GuiTweenProperty.Opacity ? (0.0, 1.0) : (0.1, 3.0);
            var from = new Vector2((float)RandomIn(ref random, low, high), (float)RandomIn(ref random, low, high));
            var to = new Vector2((float)RandomIn(ref random, low, high), (float)RandomIn(ref random, low, high));
            var duration = RandomIn(ref random, 0.05, 2.0);
            var delay = random.NextInt(3) == 0 ? RandomIn(ref random, 0.0, 0.5) : 0.0;
            var useBezier = random.NextInt(3) == 0;
            var kind = kinds[random.NextInt(kinds.Length)];
            var (x1, y1, x2, y2) = ((float)random.NextDouble(), (float)RandomIn(ref random, -1.0, 2.0), (float)random.NextDouble(), (float)RandomIn(ref random, -1.0, 2.0));
            GuiTween tween = useBezier
                ? GuiTween.Create(property, from, to, duration, new CubicBezierEasing(x1, y1, x2, y2), delay)
                : GuiTween.Create(property, from, to, duration, kind, delay);
            GuiTweens.Start(world, node, tween);
            var label = $"trial {trial}: {property} {(useBezier ? $"bezier({x1}, {y1}, {x2}, {y2})" : kind)} over {duration}s after {delay}s";

            var events = new List<GuiEvent>();
            var time = 0.0;
            var frames = 0;
            while (time < delay + duration + 0.3 && frames++ < 2000)
            {
                var step = RandomIn(ref random, 0.001, 0.2);
                time += step;
                GuiTweens.Update(world, step, events);
                var progress = TweenReference.Progress(time, delay, duration);
                var eased = useBezier ? TweenReference.Bezier(x1, y1, x2, y2, progress) : TweenReference.Ease(kind, progress);
                var expected = Allowed(property, TweenReference.Value(from, to, eased));
                var actual = Current(world, node, property);
                Assert.Near(expected.X, actual.X, Tolerance, $"{label}, at {time:0.####}s, x");
                if (property != GuiTweenProperty.Opacity)
                {
                    Assert.Near(expected.Y, actual.Y, Tolerance, $"{label}, at {time:0.####}s, y");
                }
            }

            Assert.False(world.Has<GuiTween>(node), label + ": the Tween is gone once it is over");
            Assert.Equal(1, events.Count, label + ": one TweenFinished");
            world.Dispose();
        }
    }

    private static GuiRig Rig(double gameTimeScale)
    {
        var rig = new GuiRig();
        rig.Host.GameTimeScale = gameTimeScale;
        rig.Step(0);
        return rig;
    }

    private static Vector2 OffsetOf(GuiRig rig, Entity node) => rig.World.Get<GuiTransform>(node).Offset;

    [Case]
    public static void Tweens_advance_on_unscaled_time_and_game_time_scaling_does_not_reach_them()
    {
        // The same half-second slide on three Games whose game clock is paused, normal and four times fast. The Frames are 125 ms of real time, so 0.5 s is exactly four of them.
        var (paused, normal, fast) = (Rig(0), Rig(1), Rig(4));
        var rigs = new[] { paused, normal, fast };
        foreach (var rig in rigs)
        {
            GuiTweens.Start(rig.World, rig.Host.Button1, GuiTween.Create(GuiTweenProperty.Offset, Vector2.Zero, new Vector2(100f, 40f), 0.5));
        }

        foreach (var rig in rigs)
        {
            rig.Step(125, 2);
        }

        Assert.Near(0.0, paused.Host.GameSeconds, 1e-9, "a paused Game's clock has not moved");
        Assert.Near(0.25, normal.Host.GameSeconds, 1e-9);
        Assert.Near(1.0, fast.Host.GameSeconds, 1e-9, "a fast Game's clock ran four times as far");
        foreach (var rig in rigs)
        {
            Assert.Equal(new Vector2(50f, 20f), OffsetOf(rig, rig.Host.Button1), "halfway after 0.25 s of real time, on every Game");
            Assert.Equal(string.Empty, rig.EventLog(), "no Event while it runs");
        }

        foreach (var rig in rigs)
        {
            rig.Step(125, 2);
        }

        foreach (var rig in rigs)
        {
            Assert.Equal(new Vector2(100f, 40f), OffsetOf(rig, rig.Host.Button1), "at the end after 0.5 s of real time, on every Game");
            Assert.False(rig.World.Has<GuiTween>(rig.Host.Button1), "and gone");
            Assert.Equal("TweenFinished:1", GuiRig.Log(rig.Gui.Events), "the Frame it ended in sent TweenFinished with the node's id");
            rig.Dispose();
        }
    }

    [Case]
    public static void A_tween_reaches_the_same_value_whatever_the_Frame_lengths_that_add_up_to_its_time()
    {
        using var coarse = Rig(1);
        using var fine = Rig(1);
        foreach (var rig in new[] { coarse, fine })
        {
            GuiTweens.Start(rig.World, rig.Host.Button1, GuiTween.Create(GuiTweenProperty.Offset, new Vector2(-8f, 0f), new Vector2(8f, 0f), 1.0, EasingKind.CubicInOut, delay: 0.25));
        }

        coarse.Step(500, 2);
        fine.Step(125, 4);
        fine.Step(50, 10);

        Assert.Near(OffsetOf(coarse, coarse.Host.Button1).X, OffsetOf(fine, fine.Host.Button1).X, 1e-4f, "after 1 s of a 1.25 s tween that ran 0.25 s of delay first");
        Assert.True(OffsetOf(coarse, coarse.Host.Button1).X > -8f && OffsetOf(coarse, coarse.Host.Button1).X < 8f, "and it is still moving");
    }

    [Case]
    public static void A_tween_shows_its_start_value_during_its_delay_and_a_zero_opacity_end_draws_as_nothing_not_as_opaque()
    {
        using var rig = Rig(1);
        GuiTweens.Start(rig.World, rig.Host.Button2, GuiTween.Create(GuiTweenProperty.Opacity, new Vector2(1f, 0f), Vector2.Zero, 0.5, delay: 0.25));
        Assert.Equal(1f, rig.World.Get<GuiLook>(rig.Host.Button2).Opacity, "Start shows the start value at once");

        rig.Step(125, 2);
        Assert.Equal(1f, rig.World.Get<GuiLook>(rig.Host.Button2).Opacity, "still the start value when the delay has just run out");

        rig.Step(125, 4);
        var opacity = rig.World.Get<GuiLook>(rig.Host.Button2).Opacity;
        Assert.True(opacity > 0f && opacity <= GuiTweens.MinValue, "fully faded holds the floor, because a GuiLook opacity of 0 would mean opaque");
        Assert.Equal("TweenFinished:2", GuiRig.Log(rig.Gui.Events));
    }

    [Case]
    public static void Tweens_that_end_in_the_same_Frame_send_their_Events_in_Entity_order_and_a_new_tween_replaces_a_running_one()
    {
        using var rig = Rig(1);
        GuiTweens.Start(rig.World, rig.Host.Button2, GuiTween.Create(GuiTweenProperty.Scale, Vector2.One, new Vector2(2f, 2f), 0.25));
        GuiTweens.Start(rig.World, rig.Host.Button1, GuiTween.Create(GuiTweenProperty.Offset, Vector2.Zero, Vector2.One, 1.0));
        GuiTweens.Start(rig.World, rig.Host.Toggle, GuiTween.Create(GuiTweenProperty.Opacity, Vector2.One, new Vector2(0.5f, 0f), 0.5));
        rig.Step(125);
        GuiTweens.Start(rig.World, rig.Host.Button1, GuiTween.Create(GuiTweenProperty.Offset, Vector2.Zero, new Vector2(10f, 0f), 0.125));

        rig.Step(125);

        Assert.Equal("TweenFinished:1 TweenFinished:2", GuiRig.Log(rig.Gui.Events), "Button 1 (restarted, 0.125 s) and Button 2 (0.25 s) end together, in Entity order although Button 2 started first");
        Assert.Equal(new Vector2(10f, 0f), OffsetOf(rig, rig.Host.Button1), "the replacement ran, not the first tween");
        Assert.Equal(new Vector2(2f, 2f), rig.World.Get<GuiTransform>(rig.Host.Button2).Scale);
        Assert.True(rig.World.Has<GuiTween>(rig.Host.Toggle), "the third is still running");
    }

    [Case]
    public static void A_running_tween_survives_a_Snapshot_restore_and_carries_on_from_the_same_time()
    {
        using var first = Rig(1);
        GuiTweens.Start(first.World, first.Host.Button1, GuiTween.Create(GuiTweenProperty.Offset, Vector2.Zero, new Vector2(80f, 0f), 1.0, EasingKind.QuadOut));
        first.Step(125, 3);
        var snapshot = first.World.TakeSnapshot();

        using var restored = new GuiRig(restore: snapshot);
        restored.Host.Adopt(first.Host);
        restored.Step(0);
        first.Step(0);
        Assert.Equal(first.World.Get<GuiTween>(first.Host.Button1), restored.World.Get<GuiTween>(restored.Host.Button1), "the Tween Component came back as it was");

        first.Step(125, 5);
        restored.Step(125, 5);

        Assert.Equal(OffsetOf(first, first.Host.Button1), OffsetOf(restored, restored.Host.Button1), "both reach the same end");
        Assert.Equal(new Vector2(80f, 0f), OffsetOf(restored, restored.Host.Button1));
        Assert.Equal("TweenFinished:1", GuiRig.Log(restored.Gui.Events), "the restored Game sends the Event the original does");
        Assert.Equal(GuiRig.Log(first.Gui.Events), GuiRig.Log(restored.Gui.Events));
    }

    [Case]
    public static void Starting_a_tween_checks_its_arguments()
    {
        var (world, node) = Node();
        Assert.Throws<ArgumentOutOfRangeException>(() => GuiTween.Create(GuiTweenProperty.Opacity, Vector2.One, Vector2.Zero, -1.0));
        Assert.Throws<ArgumentOutOfRangeException>(() => GuiTween.Create(GuiTweenProperty.Opacity, Vector2.One, Vector2.Zero, double.NaN));
        Assert.Throws<ArgumentOutOfRangeException>(() => GuiTween.Create(GuiTweenProperty.Opacity, Vector2.One, Vector2.Zero, 1.0, delay: -0.5));
        Assert.Throws<ArgumentOutOfRangeException>(() => GuiTween.Create((GuiTweenProperty)9, Vector2.One, Vector2.Zero, 1.0));
        Assert.Throws<ArgumentException>(() => GuiTweens.Start(world, default, GuiTween.Create(GuiTweenProperty.Opacity, Vector2.One, Vector2.Zero, 1.0)));

        // A zero duration is a jump: at once with no delay (its Event comes with the next update), at the end of the delay with one.
        GuiTweens.Start(world, node, GuiTween.Create(GuiTweenProperty.Offset, Vector2.Zero, new Vector2(3f, 4f), 0.0));
        Assert.Equal(new Vector2(3f, 4f), world.Get<GuiTransform>(node).Offset);
        Assert.True(world.Has<GuiTween>(node), "still there until it has been updated");
        var events = new List<GuiEvent>();
        GuiTweens.Update(world, 0.0, events);
        Assert.Equal(1, events.Count);
        Assert.False(world.Has<GuiTween>(node));
        GuiTweens.Start(world, node, GuiTween.Create(GuiTweenProperty.Offset, Vector2.Zero, new Vector2(3f, 4f), 0.0, delay: 1.0));
        Assert.Equal(Vector2.Zero, world.Get<GuiTransform>(node).Offset, "held at the start value during the delay");
        GuiTweens.Update(world, 1.0, events);
        Assert.Equal(new Vector2(3f, 4f), world.Get<GuiTransform>(node).Offset);
        Assert.Equal(2, events.Count);
        events.Clear();

        // A negative or not-a-number delta never moves a tween backwards.
        GuiTweens.Start(world, node, GuiTween.Create(GuiTweenProperty.Offset, Vector2.Zero, new Vector2(8f, 0f), 1.0));
        GuiTweens.Update(world, 0.5, events);
        GuiTweens.Update(world, -3.0, events);
        GuiTweens.Update(world, double.NaN, events);
        Assert.Equal(new Vector2(4f, 0f), world.Get<GuiTransform>(node).Offset);
        world.Dispose();
    }
}
