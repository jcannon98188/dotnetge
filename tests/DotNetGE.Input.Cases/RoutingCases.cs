using System.Collections.Generic;
using System.Linq;
using DotNetGE.Hosting;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Input.Cases;

/// <summary>Who gets a press: the GUI, a rebind, or the Game; and the releases a device owes when it goes away (ADR 0031).</summary>
public static class RoutingCases
{
    private const string WheelBindings = """
        {
          "actions": {
            "Gameplay.Jump": [ { "id": "kb", "control": "key:Space" } ],
            "Gameplay.Throttle": [ { "id": "wheel", "control": "wheel:Y" } ],
            "Gameplay.Look": [ { "id": "mouse", "x": "pointer:DeltaX", "y": "pointer:DeltaY" } ]
          }
        }
        """;

    [Case]
    public static void A_press_the_GUI_consumes_never_reaches_the_Game_and_nor_does_its_release()
    {
        using var rig = new Rig();
        rig.Input.GuiConsumer = (in RoutedEvent press) => press.Control == InputControl.Key(Keys.Space);

        rig.Step(0);
        rig.Tap(10, 50, Keys.Space);
        rig.Tap(70, 90, Keys.Enter);
        rig.Step(20, 6);

        Assert.Equal("......", Rig.Pattern(rig.Ticks, s => s.Jump), "Space went to the GUI, so the Game saw neither the press nor the release");
        Assert.Equal("...PR.", Rig.Pattern(rig.Ticks, s => s.Confirm), "Enter was the Game's");
    }

    [Case]
    public static void The_release_of_a_control_the_Game_holds_is_never_consumed()
    {
        using var rig = new Rig();

        rig.Step(0);
        rig.KeyDown(10, Keys.Space);
        rig.Step(20);
        rig.Input.GuiConsumer = (in RoutedEvent _) => true;
        rig.KeyUp(30, Keys.Space);
        rig.Step(20, 2);

        Assert.Equal("PR.", Rig.Pattern(rig.Ticks, s => s.Jump), "a GUI that takes everything from now on still does not leave the Game with a stuck key");
    }

    [Case]
    public static void A_release_is_never_made_up_for_a_press_the_Game_did_not_get()
    {
        using var rig = new Rig();
        var consuming = true;
        rig.Input.GuiConsumer = (in RoutedEvent _) => consuming;

        rig.Step(0);
        rig.KeyDown(10, Keys.Space);
        rig.Step(20);
        consuming = false;
        rig.KeyUp(30, Keys.Space);
        rig.Step(20, 2);

        Assert.Equal("...", Rig.Pattern(rig.Ticks, s => s.Jump));
        Assert.False(rig.Ticks.Any(s => s.Jump.Released), "no release for a press that was never the Game's");
    }

    [Case]
    public static void Pointer_movement_is_consumed_only_while_the_GUI_has_the_pointer_captured()
    {
        using var rig = new Rig(bindings: WheelBindings);

        rig.Step(0);
        rig.PointerMove(5, 100, 100);
        rig.PointerMove(10, 110, 100);
        rig.Step(20);
        rig.Input.PointerCaptured = true;
        rig.PointerMove(30, 150, 100);
        rig.Step(20);
        rig.Input.PointerCaptured = false;
        rig.PointerMove(50, 160, 100);
        rig.Step(20);

        Assert.Equal(10f, rig.Ticks[0].Look.X);
        Assert.Equal(0f, rig.Ticks[1].Look.X, "captured: the GUI took the movement");
        Assert.Equal(10f, rig.Ticks[2].Look.X, "released: the Game continues from where the pointer is now, not from before the capture");
    }

    [Case]
    public static void The_wheel_is_read_in_thousandths_of_a_notch_and_is_the_GUI_s_while_it_captures_the_pointer()
    {
        using var rig = new Rig(bindings: WheelBindings);

        rig.Step(0);
        rig.At(10, InputEventKind.Wheel, 0, 2500);
        rig.Step(20);
        rig.Input.PointerCaptured = true;
        rig.At(30, InputEventKind.Wheel, 0, 1000);
        rig.Step(20);

        Assert.Equal(2.5f, rig.Ticks[0].Throttle);
        Assert.Equal(0f, rig.Ticks[1].Throttle);
    }

    [Case]
    public static void Losing_focus_releases_everything_the_Game_holds_and_a_key_still_down_afterwards_stays_neutral()
    {
        using var rig = new Rig();

        rig.Step(0);
        rig.KeyDown(10, Keys.Space);
        rig.KeyDown(10, Keys.Up);
        rig.Step(20);
        rig.At(30, InputEventKind.FocusLost);
        rig.Step(20);
        rig.KeyUp(70, Keys.Space);
        rig.Step(20, 2);

        Assert.Equal("PR..", Rig.Pattern(rig.Ticks, s => s.Jump));
        Assert.SequenceEqual(new[] { 1f, 0f, 0f, 0f }, rig.Ticks.Select(s => s.Throttle));
    }

    [Case]
    public static void Suspending_releases_everything_too()
    {
        using var rig = new Rig();

        rig.Step(0);
        rig.KeyDown(10, Keys.Space);
        rig.Step(20);
        rig.Frame(() => rig.Layer.Suspend());
        rig.Frame(() => rig.Layer.Resume());
        rig.Step(20);

        Assert.True(rig.Ticks.Any(s => s.Jump.Pressed));
        Assert.True(rig.Ticks.Any(s => s.Jump.Released), "the Game saw a release for the key the suspend took away");
        Assert.False(rig.Ticks[^1].Jump.Held);
    }

    [Case]
    public static void A_gamepad_that_disconnects_releases_its_buttons_and_zeros_its_axes()
    {
        using var rig = new Rig();

        rig.Step(0);
        rig.PadConnect(5, 3, 9);
        rig.PadButton(10, 3, 0, true);
        rig.PadAxis(10, 3, 0, 32000);
        rig.Step(20);
        rig.PadDisconnect(30, 3);
        rig.Step(20, 2);

        Assert.Equal("PR.", Rig.Pattern(rig.Ticks, s => s.Jump));
        Assert.True(rig.Ticks[0].Move.X > 0.9f, "the stick was pushed");
        Assert.Equal(0f, rig.Ticks[1].Move.X);
    }

    [Case]
    public static void Repeated_presses_of_a_held_key_add_no_edge()
    {
        using var rig = new Rig();

        rig.Step(0);
        rig.KeyDown(10, Keys.Space);
        rig.KeyDown(30, Keys.Space);
        rig.KeyDown(50, Keys.Space);
        rig.KeyUp(70, Keys.Space);
        rig.Step(20, 4);

        Assert.Equal("PHHR", Rig.Pattern(rig.Ticks, s => s.Jump));
    }

    [Case]
    public static void A_logical_key_binding_follows_the_layout_while_a_physical_one_follows_the_position()
    {
        const string bindings = """
            {
              "actions": {
                "Gameplay.Jump": [ { "id": "logical", "control": "lkey:z" } ],
                "Gameplay.Fire": [ { "id": "physical", "control": "key:Z" } ]
              }
            }
            """;
        using var rig = new Rig(bindings: bindings);

        // On a layout where the key at the physical Z position types "y": the logical key is 'y' (121), the position is still Z.
        rig.Step(0);
        rig.KeyDown(10, Keys.Z, logical: 'y');
        rig.KeyUp(30, Keys.Z);
        rig.KeyDown(50, Keys.Z, logical: 'z');
        rig.KeyUp(70, Keys.Z);
        rig.Step(20, 4);

        Assert.Equal("PRPR", Rig.Pattern(rig.Ticks, s => s.Fire), "the physical binding does not care what the key types");
        Assert.Equal("..PR", Rig.Pattern(rig.Ticks, s => s.Jump), "the logical binding follows the character");
    }

    [Case]
    public static void A_key_repeat_is_not_a_new_press_and_a_late_one_after_the_release_does_not_hold_the_key()
    {
        using var rig = new Rig();

        rig.Step(0);
        rig.KeyDown(10, Keys.Space);
        rig.At(30, InputEventKind.KeyDown, Keys.Space, 0, (int)KeyModifiers.Shift, 1);
        rig.At(50, InputEventKind.KeyDown, Keys.Space, 0, (int)KeyModifiers.Shift, 1);
        rig.KeyUp(70, Keys.Space);
        rig.At(90, InputEventKind.KeyDown, Keys.Space, 0, 0, 1);
        rig.Step(20, 6);

        Assert.Equal("PHHR..", Rig.Pattern(rig.Ticks, s => s.Jump), "the repeats at 30 and 50 ms add nothing, and the one at 90 ms (after the release) is not a press");
    }

    [Case]
    public static void A_router_marks_events_of_the_Batch_consumed_and_the_Game_sees_neither_a_consumed_press_nor_its_release()
    {
        using var rig = new Rig(bindings: WheelBindings);
        var seen = new List<int>();
        rig.Input.GuiRouter = (in InputBatch batch, InputConsumption consumption) =>
        {
            var events = batch.Events.Span;
            Assert.Equal(events.Length, consumption.Count);
            Assert.False(events.Length > 0 && consumption.IsConsumed(0), "nothing is consumed until the router says so");
            for (var i = 0; i < events.Length; i++)
            {
                seen.Add(i);
                if ((events[i].Kind == InputEventKind.KeyDown && events[i].A == Keys.Space && events[i].TimestampTicks < Rig.Ms(60).Ticks) || (events[i].Kind == InputEventKind.Wheel && events[i].B == 1000))
                {
                    consumption.Consume(i);
                }
            }
        };

        rig.Step(0);
        rig.Tap(10, 50, Keys.Space);
        rig.Tap(70, 90, Keys.Space);
        rig.At(100, InputEventKind.Wheel, 0, 2500);
        rig.At(110, InputEventKind.Wheel, 0, 1000);
        rig.Step(20, 6);

        Assert.Equal("...PR.", Rig.Pattern(rig.Ticks, s => s.Jump), "the first Space was consumed by the router, so the Game saw neither its press nor its release; the second was left to the Game");
        var throttle = 0f;
        foreach (var tick in rig.Ticks)
        {
            throttle += tick.Throttle;
        }

        Assert.Equal(2.5f, throttle, "only the wheel the router left alone reached the Game");
        Assert.True(seen.Count > 0, "the router ran");
    }
}
