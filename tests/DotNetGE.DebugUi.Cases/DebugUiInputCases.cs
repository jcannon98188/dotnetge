using System.Collections.Generic;
using DotNetGE.DebugUi;
using DotNetGE.Hosting;
using DotNetGE.Input;
using DotNetGE.Testing.Cases;

namespace DotNetGE.DebugUi.Cases;

/// <summary>
/// The Debug UI's share of the input (ADR 0012, ADR 0031): what the Game is and is not shown once the overlay has taken its part. Every Case runs a real headless Game, so the expectations are about what the Input
/// Service really lets through. The test window is 200 by 48 at (100, 100) with a title bar 100 to 120 and its one row below; the overlay is hit-tested against where it was drawn in the previous Frame, so each Case
/// runs a Frame first.
/// </summary>
public static class DebugUiInputCases
{
    private static readonly InputControl F3 = InputControl.Key(60);
    private static readonly InputControl Primary = InputControl.PointerButton(1);

    [Case]
    public static void The_toggle_key_shows_and_hides_the_overlay_and_the_Game_never_sees_it()
    {
        using var rig = Window();
        rig.Ui.Visible = false;
        rig.Step();

        rig.KeyDown(5, 60);
        rig.KeyUp(10, 60);
        rig.Step();

        Assert.True(rig.Ui.Visible);
        Assert.Equal((0, 0), rig.Saw(F3), "the Game saw neither the press nor the release of the toggle key");

        rig.KeyDown(5, 60);
        rig.KeyUp(10, 60);
        rig.Step();

        Assert.False(rig.Ui.Visible);
        Assert.Equal((0, 0), rig.Saw(F3));
    }

    [Case]
    public static void A_repeat_of_the_toggle_key_is_taken_but_does_not_toggle_again()
    {
        using var rig = Window();
        rig.Ui.Visible = false;
        rig.Step();

        rig.KeyDown(5, 60);
        rig.KeyDown(10, 60, repeat: true);
        rig.KeyDown(15, 60, repeat: true);
        rig.KeyUp(18, 60);
        rig.Step();

        Assert.True(rig.Ui.Visible, "one press, however long it is held");
        Assert.Equal((0, 0), rig.Saw(F3));
    }

    [Case]
    public static void Another_key_is_left_to_the_Game()
    {
        using var rig = Window();
        rig.Step();

        rig.KeyDown(5, 61);
        rig.KeyUp(10, 61);
        rig.Step();

        Assert.Equal((1, 1), rig.Saw(InputControl.Key(61)));
    }

    [Case]
    public static void The_toggle_key_can_be_moved_to_another_key()
    {
        using var rig = Window(ui => ui.ToggleScancode = 59);
        rig.Ui.Visible = false;
        rig.Step();

        rig.KeyDown(5, 60);
        rig.KeyUp(10, 60);
        rig.KeyDown(12, 59);
        rig.KeyUp(14, 59);
        rig.Step();

        Assert.True(rig.Ui.Visible);
        Assert.Equal((1, 1), rig.Saw(F3), "the old toggle key is an ordinary key now");
    }

    [Case]
    public static void A_press_over_a_window_is_taken_with_its_release_and_a_press_outside_is_the_Games()
    {
        using var rig = Window();
        rig.Step();

        rig.Click(150, 140, 5);
        Assert.Equal((0, 0), rig.Saw(Primary), "a press over the window, and its release, are hidden from the Game");

        rig.Click(50, 50, 5);
        Assert.Equal((1, 1), rig.Saw(Primary), "a press outside every window reaches the Game");
    }

    [Case]
    public static void A_hidden_overlay_takes_nothing()
    {
        using var rig = Window();
        rig.Ui.Visible = false;
        rig.Step();

        rig.Click(150, 140, 5);

        Assert.Equal((1, 1), rig.Saw(Primary));
        Assert.Equal(0, rig.Commands.Count);
    }

    [Case]
    public static void A_press_in_the_gap_beside_a_window_is_the_Games()
    {
        using var rig = Window();
        rig.Step();

        rig.Click(301, 140, 5);
        rig.Click(150, 149, 5);
        rig.Click(99, 140, 5);

        Assert.Equal((3, 3), rig.Saw(Primary), "the window is from 100 to 300 across and 100 to 148 down");
    }

    [Case]
    public static void A_wheel_over_a_window_is_taken_and_one_outside_is_the_Games()
    {
        using var rig = Window();
        rig.Step();

        rig.Wheel(5, 150, 140);
        rig.Step();
        Assert.Equal(0, rig.Saw(RoutedKind.Delta), "the wheel over the window is the overlay's");

        rig.Wheel(5, 20, 20);
        rig.Step();
        Assert.Equal(1, rig.Saw(RoutedKind.Delta), "the wheel elsewhere is the Game's");
    }

    [Case]
    public static void Clicking_a_title_bar_collapses_the_window_and_clicking_it_again_opens_it()
    {
        using var rig = Window();
        rig.Step();

        rig.Click(150, 110, 5);
        Assert.True(rig.Ui.IsCollapsed("test"));
        Assert.Equal(20f, rig.Ui.WindowBounds("test").Height, "a collapsed window is its title bar");

        rig.Click(150, 110, 5);
        Assert.False(rig.Ui.IsCollapsed("test"));
        Assert.Equal(48f, rig.Ui.WindowBounds("test").Height);
        Assert.Equal((0, 0), rig.Saw(Primary));
    }

    [Case]
    public static void Dragging_a_title_bar_moves_the_window_by_the_pointers_movement_and_does_not_collapse_it()
    {
        var seen = new List<InputEventKind>();
        using var rig = Window(behind: (in InputBatch batch, InputConsumption consumption) =>
        {
            foreach (var e in batch.Events.Span)
            {
                seen.Add(e.Kind);
            }
        });
        rig.Step();
        seen.Clear();

        rig.Down(5, 150, 110);
        rig.Move(8, 160, 115);
        rig.Move(11, 190, 130);
        rig.Up(14, 190, 130);
        rig.Step();

        Assert.Equal(new System.Numerics.Vector2(140, 120), rig.Ui.WindowPosition("test"));
        Assert.False(rig.Ui.IsCollapsed("test"));
        Assert.SequenceEqual(new[] { InputEventKind.None, InputEventKind.None, InputEventKind.None, InputEventKind.PointerUp }, seen.ToArray(), "the press and the moves of the drag are the overlay's; the release is not marked");
        Assert.Equal((0, 0), rig.Saw(Primary));
        rig.Step();
        Assert.Equal(140f, rig.Ui.WindowBounds("test").X, "the window is drawn where it was dropped");
    }

    [Case]
    public static void A_drag_is_in_logical_units_so_it_follows_the_pointer_at_any_display_scale()
    {
        using var rig = new DebugRig(ui => ui.AddPanel("test", "Test", f => f.Label("hello"), x: 100, y: 100, width: 200), displayScale: 2f);
        rig.Ui.Visible = true;
        rig.Step();
        Assert.Equal(200f, rig.Ui.WindowBounds("test").X);

        rig.Down(5, 250, 220);
        rig.Move(8, 290, 240);
        rig.Up(11, 290, 240);
        rig.Step();

        Assert.Equal(new System.Numerics.Vector2(120, 110), rig.Ui.WindowPosition("test"), "40 pixels across is 20 logical units at a scale of 2");
    }

    [Case]
    public static void The_pointer_moves_that_are_not_part_of_a_drag_are_the_Games()
    {
        using var rig = Window();
        rig.Step();

        rig.Move(5, 150, 140);
        rig.Move(8, 160, 150);
        rig.Step();

        Assert.Equal(2, rig.Saw(RoutedKind.Move), "hover over a window is not taken");
    }

    [Case]
    public static void A_button_answers_true_in_the_Frame_after_it_is_pressed_and_once()
    {
        var presses = 0;
        using var rig = new DebugRig(ui => ui.AddPanel("test", "Test", f =>
        {
            if (f.Button("go", "Go"))
            {
                presses++;
            }
        }, x: 100, y: 100, width: 200));
        rig.Ui.Visible = true;
        rig.Step();
        Assert.Equal(0, presses);

        rig.Click(150, 134, 5);
        Assert.Equal(1, presses);

        rig.Step(20, 3);
        Assert.Equal(1, presses, "one press, one answer");
        Assert.Equal((0, 0), rig.Saw(Primary), "the click on a button is the overlay's");
    }

    [Case]
    public static void A_press_beside_a_button_in_the_same_window_presses_no_button()
    {
        var presses = 0;
        using var rig = new DebugRig(ui => ui.AddPanel("test", "Test", f =>
        {
            if (f.Button("go", "Go"))
            {
                presses++;
            }
        }, x: 100, y: 100, width: 200));
        rig.Ui.Visible = true;
        rig.Step();

        rig.Click(103, 134, 5);
        rig.Click(150, 144, 5);

        Assert.Equal(0, presses, "the padding around a button is not the button");
    }

    [Case]
    public static void A_click_of_another_pointer_button_over_a_window_is_taken_without_acting()
    {
        using var rig = Window();
        rig.Step();

        rig.At(5, InputEventKind.PointerDown, 2, 150, 110, 1);
        rig.At(8, InputEventKind.PointerUp, 2, 150, 110, 1);
        rig.Step();

        Assert.False(rig.Ui.IsCollapsed("test"), "only the primary button works the window");
        Assert.Equal((0, 0), rig.Saw(InputControl.PointerButton(3)));
    }

    [Case]
    public static void The_router_behind_sees_the_events_the_overlay_left_and_blanks_the_ones_it_took()
    {
        var seen = new List<InputEventKind>();
        InputRouter behind = (in InputBatch batch, InputConsumption consumption) =>
        {
            var events = batch.Events.Span;
            for (var i = 0; i < events.Length; i++)
            {
                seen.Add(events[i].Kind);
                if (events[i].Kind == InputEventKind.PointerDown && events[i].B >= 500)
                {
                    consumption.Consume(i);
                }
            }
        };
        using var rig = Window(behind: behind);
        rig.Step();
        seen.Clear();

        rig.Down(2, 150, 140);
        rig.Up(4, 150, 140);
        rig.Down(6, 50, 50);
        rig.Up(8, 50, 50);
        rig.Down(10, 600, 50);
        rig.Up(12, 600, 50);
        rig.Step();

        var up = InputEventKind.PointerUp;
        var down = InputEventKind.PointerDown;
        Assert.SequenceEqual(new[] { InputEventKind.None, up, down, up, down, up }, seen.ToArray());
        Assert.Equal((1, 1), rig.Saw(Primary), "the one click neither router took reached the Game; the ones either took did not");
    }

    [Case]
    public static void Attaching_registers_the_service_and_a_second_attach_is_refused()
    {
        using var rig = Window();

        Assert.True(ReferenceEquals(rig.Ui, rig.Game.Services.Get<DebugUiService>()));
        Assert.Throws<System.InvalidOperationException>(() => rig.Ui.Attach(rig.Game));
    }

    [Case]
    public static void Every_Frames_duration_is_recorded_for_the_frame_time_panel()
    {
        using var rig = Window();

        rig.Step(20, 3);
        rig.Step(30);

        var samples = rig.Ui.FrameTimesMs.ToArray();
        Assert.True(samples.Length >= 3, "a Frame after the first has a duration");
        Assert.Equal(30f, samples[^1]);
        Assert.Equal(20f, samples[^2]);
    }

    [Case]
    public static void Only_the_last_120_frame_times_are_kept()
    {
        var ui = new DebugUiService();
        for (var i = 1; i <= 130; i++)
        {
            ui.Record(System.TimeSpan.FromMilliseconds(i));
        }

        Assert.Equal(120, ui.FrameTimesMs.Length);
        Assert.Equal(11f, ui.FrameTimesMs[0]);
        Assert.Equal(130f, ui.FrameTimesMs[^1]);
        Assert.Throws<System.ArgumentOutOfRangeException>(() => ui.Record(System.TimeSpan.FromMilliseconds(-1)));
    }

    private static DebugRig Window(System.Action<DebugUiService>? setup = null, InputRouter? behind = null)
    {
        var rig = new DebugRig(
            ui =>
            {
                ui.AddPanel("test", "Test", f => f.Label("hello"), x: 100, y: 100, width: 200);
                setup?.Invoke(ui);
            },
            behind);
        rig.Ui.Visible = true;
        return rig;
    }
}
