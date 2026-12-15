using System;
using System.Linq;
using System.Numerics;
using DotNetGE.Hosting;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Input.Cases;

/// <summary>Actions as Systems see them: keys become held, pressed and released Actions at the right Fixed Update, and axes read from the Bindings (ADR 0031).</summary>
public static class ActionCases
{
    private static long Millis(Sample sample) => sample.Timestamp / TimeSpan.TicksPerMillisecond;

    [Case]
    public static void A_key_held_across_Fixed_Updates_is_pressed_once_held_and_released_once()
    {
        using var rig = new Rig();

        rig.KeyDown(30, Keys.Space);
        rig.KeyUp(90, Keys.Space);
        rig.Step(20, 7);

        // Frames of 20 ms: the first has no elapsed time, so it runs no Fixed Update; the rest run one each, stamped with their time. A press at 30 ms is seen by the
        // tick at 40 ms and the release at 90 ms by the one at 100 ms.
        Assert.Equal(6, rig.Ticks.Count);
        Assert.Equal("PHHR..", Rig.Pattern(rig.Ticks, s => s.Jump));
        Assert.SequenceEqual(new long[] { 40, 60, 80, 100, 120, 140 }, rig.Ticks.Select(Millis));
        Assert.SequenceEqual(new[] { 1, 2, 3, 0, 0, 0 }, rig.Ticks.Select(s => s.Jump.HeldTicks));
    }

    [Case]
    public static void A_tap_shorter_than_a_Fixed_Update_shows_both_edges_in_that_tick()
    {
        using var rig = new Rig();

        rig.Step(0);
        rig.Tap(23, 27, Keys.Space);
        rig.Step(20, 3);

        Assert.Equal(3, rig.Ticks.Count);
        Assert.Equal(".T.", Rig.Pattern(rig.Ticks, s => s.Jump));
        Assert.False(rig.Ticks[1].Jump.Held, "the key is up again by the end of the tick");
        Assert.Equal("..T.", Rig.Pattern(rig.Frames, s => s.Jump));
    }

    [Case]
    public static void The_events_of_a_long_Frame_spread_across_the_Fixed_Updates_it_runs_by_timestamp()
    {
        using var rig = new Rig();

        rig.Step(0);
        rig.KeyDown(35, Keys.Space);
        rig.KeyUp(75, Keys.Space);
        rig.Step(100);

        // One Frame of 100 ms runs five Fixed Updates, at 20, 40, 60, 80 and 100 ms. The press at 35 ms belongs to the tick at 40 and the release at 75 to the one at 80.
        Assert.Equal(5, rig.Ticks.Count);
        Assert.Equal(".PHR.", Rig.Pattern(rig.Ticks, s => s.Jump));
        Assert.Equal(".T", Rig.Pattern(rig.Frames, s => s.Jump));
    }

    [Case]
    public static void An_event_newer_than_the_last_Fixed_Update_carries_to_the_next_Frame()
    {
        using var rig = new Rig();

        rig.Step(0);
        rig.KeyDown(48, Keys.Space);
        rig.Step(50);
        rig.Step(20);

        // The Frame ending at 50 ms ran the ticks at 20 and 40 ms only: the press at 48 ms is for the tick at 60, which the next Frame runs. The Frame's own view already shows it.
        Assert.SequenceEqual(new long[] { 20, 40, 60 }, rig.Ticks.Select(Millis));
        Assert.Equal("..P", Rig.Pattern(rig.Ticks, s => s.Jump));
        Assert.Equal(".PH", Rig.Pattern(rig.Frames, s => s.Jump));
    }

    [Case]
    public static void A_Frame_that_runs_no_Fixed_Update_carries_its_events_so_no_edge_is_lost()
    {
        using var rig = new Rig();

        rig.Step(0);
        rig.Tap(7, 13, Keys.Space);
        rig.Step(5, 6);

        // Frames of 5 ms: the tick at 20 ms is the first to run. Both edges fall in its slice, and it shows both; the Variable Updates in between saw them as they came.
        Assert.Equal(1, rig.Ticks.Count);
        Assert.Equal("T", Rig.Pattern(rig.Ticks, s => s.Jump));
        Assert.Equal("..PR...", Rig.Pattern(rig.Frames, s => s.Jump));
    }

    [Case]
    public static void Fixed_Update_Actions_do_not_depend_on_how_the_layer_chunks_time()
    {
        var reference = Run(20);

        foreach (var chunk in new[] { 30, 40, 60, 100, 15 })
        {
            var other = Run(chunk);
            var shared = Math.Min(reference.Count, other.Count);
            Assert.True(shared >= 25, $"chunks of {chunk} ms ran {other.Count} Fixed Updates");
            Assert.SequenceEqual(reference.Take(shared), other.Take(shared), $"chunks of {chunk} ms");
        }

        static System.Collections.Generic.List<Sample> Run(int chunk)
        {
            using var rig = new Rig();
            rig.Step(0);
            rig.KeyDown(33, Keys.Space);
            rig.KeyUp(91, Keys.Space);
            rig.KeyDown(110, Keys.W);
            rig.KeyDown(130, Keys.D);
            rig.Tap(171, 174, Keys.Enter);
            rig.KeyUp(250, Keys.W);
            rig.KeyUp(250, Keys.D);
            rig.KeyDown(300, Keys.Up);
            rig.PadConnect(310, 1);
            rig.PadAxis(320, 1, 0, 20000);
            rig.PadButton(330, 1, 0, true);
            rig.PadAxis(400, 1, 0, 0);
            rig.PadButton(405, 1, 0, false);
            rig.KeyUp(420, Keys.Up);
            rig.Step(chunk, 600 / chunk);
            return rig.Ticks;
        }
    }

    [Case]
    public static void The_Variable_Update_sees_the_edges_of_the_whole_Frame_and_the_level_at_its_end()
    {
        using var rig = new Rig();

        rig.Step(0);
        rig.KeyDown(30, Keys.Space);
        rig.KeyUp(50, Keys.Space);
        rig.KeyDown(70, Keys.Space);
        rig.Step(100);

        var frame = rig.Frames[1];
        Assert.True(frame.Jump.Held, "the key is down at the end of the Frame");
        Assert.True(frame.Jump.Pressed, "it was pressed during the Frame");
        Assert.True(frame.Jump.Released, "it was also released during the Frame");
    }

    [Case]
    public static void Four_keys_make_a_normalised_two_dimensional_axis()
    {
        using var rig = new Rig();

        rig.Step(0);
        rig.KeyDown(10, Keys.D);
        rig.KeyDown(50, Keys.W);
        rig.KeyDown(90, Keys.A);
        rig.Step(20, 5);

        Assert.Equal(new Vector2(1f, 0f), rig.Ticks[0].Move);
        var diagonal = rig.Ticks[2].Move;
        Assert.Near(MathF.Sqrt(0.5f), diagonal.X, 0.0001f);
        Assert.Near(MathF.Sqrt(0.5f), diagonal.Y, 0.0001f);
        Assert.Equal(new Vector2(0f, 1f), rig.Ticks[4].Move);
    }

    [Case]
    public static void Two_keys_make_a_one_dimensional_axis_and_cancel_when_both_are_down()
    {
        using var rig = new Rig();

        rig.Step(0);
        rig.KeyDown(10, Keys.Up);
        rig.KeyDown(30, Keys.Down);
        rig.KeyUp(50, Keys.Up);
        rig.Step(20, 3);

        Assert.SequenceEqual(new[] { 1f, 0f, -1f }, rig.Ticks.Select(s => s.Throttle));
    }

    [Case]
    public static void Pointer_movement_is_a_per_tick_delta_that_the_scale_processor_stretches()
    {
        using var rig = new Rig();

        rig.Step(0);
        rig.PointerMove(5, 100, 100);
        rig.PointerMove(10, 110, 120);
        rig.PointerMove(30, 106, 120);
        rig.Step(20, 3);

        // The first movement only says where the pointer is. Then the pointer moves by (10, 20) in the first tick and (-4, 0) in the second; scale(0.5) halves them.
        Assert.Equal(new Vector2(5f, 10f), rig.Ticks[0].Look);
        Assert.Equal(new Vector2(-2f, 0f), rig.Ticks[1].Look);
        Assert.Equal(Vector2.Zero, rig.Ticks[2].Look);
    }

    [Case]
    public static void A_stick_goes_through_the_deadzone_and_a_trigger_becomes_a_button_at_the_threshold()
    {
        using var rig = new Rig();

        rig.Step(0);
        rig.PadConnect(5, 7);
        rig.PadAxis(10, 7, 0, 3277);
        rig.PadAxis(30, 7, 0, 16384);
        rig.PadAxis(50, 7, 5, 8000);
        rig.PadAxis(70, 7, 5, 32767);
        rig.Step(20, 4);

        Assert.Equal(Vector2.Zero, rig.Ticks[0].Move);
        Assert.Near(0.375f, rig.Ticks[1].Move.X, 0.001f);
        Assert.False(rig.Ticks[2].Fire.Held, "a quarter pull stays under the button threshold");
        Assert.True(rig.Ticks[3].Fire.Held && rig.Ticks[3].Fire.Pressed, "a full pull is a press");
    }

    [Case]
    public static void An_Action_with_several_Bindings_is_held_while_any_of_them_is()
    {
        using var rig = new Rig();

        rig.Step(0);
        rig.PadConnect(1, 3);
        rig.KeyDown(10, Keys.Space);
        rig.PadButton(30, 3, 0, true);
        rig.KeyUp(50, Keys.Space);
        rig.PadButton(70, 3, 0, false);
        rig.Step(20, 4);

        Assert.Equal("PHHR", Rig.Pattern(rig.Ticks, s => s.Jump));
    }

    [Case]
    public static void A_chord_needs_its_modifiers_and_keeps_the_plain_Binding_of_the_same_key_quiet()
    {
        const string chords = """
            {
              "actions": {
                "Gameplay.Jump": [ { "id": "chord", "control": "key:Space", "with": ["key:LeftShift"] } ],
                "Menu.Confirm": [ { "id": "plain", "control": "key:Space" } ]
              }
            }
            """;
        using var rig = new Rig(bindings: chords);

        rig.Step(0);
        rig.KeyDown(10, Keys.Space);
        rig.KeyUp(30, Keys.Space);
        rig.KeyDown(50, Keys.LeftShift);
        rig.KeyDown(50, Keys.Space);
        rig.KeyUp(70, Keys.Space);
        rig.KeyUp(70, Keys.LeftShift);
        rig.Step(20, 4);

        // Space alone is only the plain Binding; with Shift it is only the chord, because the plain Binding of the same key is suppressed while a chord holds.
        Assert.Equal("..PR", Rig.Pattern(rig.Ticks, s => s.Jump));
        Assert.Equal("PR..", Rig.Pattern(rig.Ticks, s => s.Confirm));
    }
}
