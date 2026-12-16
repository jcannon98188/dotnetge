using DotNetGE.Ecs;
using DotNetGE.Hosting;
using DotNetGE.Input;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Gui.Cases;

/// <summary>
/// GUI input routing and focus navigation (ADR 0012, ADR 0031) on the headless layer: scripted Input Batches drive a small menu, and the Cases read the Events the GUI sends and what the Game still sees.
/// Positions are physical Surface pixels and the Surface is 1280 by 720 at display scale 1, so they equal logical units. The menu is described on <see cref="GuiHost"/>.
/// </summary>
public static class GuiInputCases
{
    private static readonly InputControl Primary = InputControl.PointerButton(1);

    private static GuiRig Started()
    {
        var rig = new GuiRig();
        rig.Step(0);
        rig.Step(20);
        return rig;
    }

    [Case]
    public static void Clicking_a_button_sends_Clicked_with_its_id_and_the_Game_sees_neither_the_press_nor_the_release()
    {
        using var rig = Started();

        rig.Click(30, 70, 200, 20);
        rig.Step(20, 5);

        Assert.Equal("Clicked:1", rig.EventLog());
        Assert.Equal((0, 0), rig.GameSaw(Primary));
    }

    [Case]
    public static void A_press_outside_the_GUI_reaches_the_Game_and_sends_nothing()
    {
        using var rig = Started();

        rig.Click(30, 70, 800, 500);
        rig.Step(20, 5);

        Assert.Equal(string.Empty, rig.EventLog());
        Assert.Equal((1, 1), rig.GameSaw(Primary));
    }

    [Case]
    public static void Releasing_off_the_button_cancels_the_click_but_the_GUI_still_owns_the_release()
    {
        using var rig = Started();

        rig.Move(29, 200, 20);
        rig.PointerDown(30, 200, 20);
        rig.Move(50, 800, 500);
        rig.PointerUp(70, 800, 500);
        rig.Step(20, 5);

        Assert.Equal(string.Empty, rig.EventLog());
        Assert.Equal((0, 0), rig.GameSaw(Primary));
        Assert.Equal(GuiStateFlags.None, rig.World.Get<GuiState>(rig.Host.Button1).Flags & GuiStateFlags.Pressed);
        Assert.True(rig.World.Get<GuiRoot>(rig.Host.Root).Capture.IsNull, "the capture ends with the release");
    }

    [Case]
    public static void Pointer_motion_is_the_Game_s_until_the_GUI_captures_the_pointer_and_PointerOverGui_follows_the_hover()
    {
        using var rig = Started();

        rig.Move(30, 800, 500);
        rig.Step(20);
        Assert.False(rig.Game.Input.PointerOverGui, "the pointer is over the game");
        Assert.Equal(800, rig.Game.Input.FrameSnapshot.PointerX);

        rig.Move(50, 200, 60);
        rig.Step(20);
        Assert.True(rig.Game.Input.PointerOverGui, "the pointer is over button 2");
        Assert.True((rig.World.Get<GuiState>(rig.Host.Button2).Flags & GuiStateFlags.Hovered) != 0, "button 2 shows its hover state");
        Assert.True(rig.World.Get<GuiRoot>(rig.Host.Root).Hover == rig.Host.Button2, "the root remembers the hover");

        rig.PointerDown(70, 200, 60);
        rig.Move(90, 900, 600);
        rig.Step(20, 2);
        Assert.True(rig.World.Get<GuiRoot>(rig.Host.Root).Capture == rig.Host.Button2, "a pressed button owns the pointer");
        Assert.True(rig.Game.Input.PointerOverGui, "and the Game knows the GUI has it");
        Assert.Equal(200, rig.Game.Input.FrameSnapshot.PointerX);

        rig.PointerUp(130, 900, 600);
        rig.Step(20, 2);
        Assert.True(rig.World.Get<GuiRoot>(rig.Host.Root).Capture.IsNull, "the release ends the capture");
        Assert.False(rig.Game.Input.PointerOverGui, "and the pointer, now at 900 by 600, is the Game's again");
        Assert.Equal(900, rig.Game.Input.FrameSnapshot.PointerX);
    }

    [Case]
    public static void Tab_walks_the_Focus_through_the_focusable_nodes_and_Enter_activates_the_focused_button()
    {
        using var rig = Started();

        rig.Tap(30, 50, Keys.Tab);
        rig.Tap(70, 90, Keys.Tab);
        rig.Tap(110, 130, Keys.Tab, (int)KeyModifiers.Shift);
        rig.Tap(150, 170, Keys.Enter);
        rig.Step(20, 10);

        Assert.Equal("FocusChanged:1 FocusChanged:2 FocusChanged:1 Clicked:1", rig.EventLog());
        Assert.Equal((0, 0), rig.GameSaw(InputControl.Key(Keys.Tab)));
        Assert.Equal((0, 0), rig.GameSaw(InputControl.Key(Keys.Enter)));
        Assert.True(rig.World.Get<GuiRoot>(rig.Host.Root).Focus == rig.Host.Button1, "the root holds the Focus");
        Assert.True((rig.World.Get<GuiState>(rig.Host.Button1).Flags & GuiStateFlags.Focused) != 0, "the focused node shows its focus state");
        Assert.True((rig.World.Get<GuiState>(rig.Host.Button2).Flags & GuiStateFlags.Focused) == 0, "the node that lost the Focus does not");
    }

    [Case]
    public static void Arrow_keys_move_the_Focus_by_direction_and_the_Game_keeps_them_while_nothing_is_focused()
    {
        using var rig = Started();

        rig.Tap(30, 40, Keys.Down); // nothing is focused yet and a key alone does not start navigation: the Game gets it
        rig.Tap(50, 60, Keys.Tab);
        rig.Tap(70, 80, Keys.Down);
        rig.Tap(90, 100, Keys.Down);
        rig.Tap(110, 120, Keys.Up);
        rig.Step(20, 8);

        Assert.Equal("FocusChanged:1 FocusChanged:2 FocusChanged:3 FocusChanged:2", rig.EventLog());
        Assert.Equal((1, 1), rig.GameSaw(InputControl.Key(Keys.Down)));
        Assert.Equal((0, 0), rig.GameSaw(InputControl.Key(Keys.Up)));
    }

    [Case]
    public static void A_gamepad_navigates_with_the_D_pad_and_activates_with_the_South_button()
    {
        using var rig = Started();
        rig.PadConnect(25, 1);

        rig.PadButton(30, 1, 12, true); // D-pad down: focuses the first node
        rig.PadButton(40, 1, 12, false);
        rig.PadButton(50, 1, 12, true); // and moves to the second
        rig.PadButton(60, 1, 12, false);
        rig.PadButton(70, 1, 0, true); // South
        rig.PadButton(80, 1, 0, false);
        rig.Step(20, 6);

        Assert.Equal("FocusChanged:1 FocusChanged:2 Clicked:2", rig.EventLog());
        Assert.Equal((0, 0), rig.GameSaw(InputControl.GamepadButton(0), InputDevice.Gamepad(1)));
    }

    [Case]
    public static void Touch_taps_a_button_like_the_primary_pointer_button()
    {
        using var rig = Started();

        rig.TouchDown(30, 1, 200, 60);
        rig.TouchUp(70, 1, 200, 60);
        rig.Step(20, 5);

        Assert.Equal("Clicked:2", rig.EventLog());
        Assert.Equal((0, 0), rig.GameSaw(InputControl.PointerButton(1), InputDevice.Touch));
    }

    [Case]
    public static void A_toggle_flips_on_click_and_a_slider_follows_the_pointer_and_the_direction_keys()
    {
        using var rig = Started();

        rig.Click(30, 70, 200, 100);
        rig.Move(89, 300, 140);
        rig.PointerDown(90, 300, 140); // the slider is 400 wide and runs 0 to 10: x = 300 is 7.5
        rig.Move(110, 40, 140); // dragging keeps going outside the node, clamped to the track: x = 40 is 1
        rig.PointerUp(130, 40, 140);
        rig.Tap(150, 160, Keys.Tab); // Tab to button 1, then on to the slider
        rig.Tap(170, 180, Keys.Tab);
        rig.Tap(190, 200, Keys.Tab);
        rig.Tap(210, 220, Keys.Tab);
        rig.Tap(230, 240, Keys.Right); // a focused slider takes its own direction keys: one step is a twentieth of the range
        rig.Step(20, 14);

        Assert.True(rig.World.Get<GuiValue>(rig.Host.Toggle).Value == 1f, "the toggle is on");
        Assert.Equal("ValueChanged:3=1 ValueChanged:4=7.5 ValueChanged:4=1 FocusChanged:1 FocusChanged:2 FocusChanged:3 FocusChanged:4 ValueChanged:4=1.5", rig.EventLog());
        Assert.Near(1.5f, rig.World.Get<GuiValue>(rig.Host.Slider).Value, 0.0001f);
    }

    [Case]
    public static void The_wheel_scrolls_a_Scroll_Area_under_the_pointer_and_stays_the_Game_s_elsewhere()
    {
        using var rig = Started();

        rig.Wheel(30, 200, 190, -1000); // one notch toward the user over the scroll area: 40 units down
        rig.Wheel(50, 800, 500, -1000); // over the game
        rig.Wheel(70, 200, 190, -5000); // far past the end: clamped to the content (120 high in a 60 high area)
        rig.Step(20, 5);

        Assert.Near(60f, rig.World.Get<GuiScroll>(rig.Host.Scroll).Y, 0.001f);
        var gameWheel = 0f;
        foreach (var e in rig.Host.GameSaw)
        {
            gameWheel += e.Control == InputControl.WheelY ? e.Value : 0f;
        }

        Assert.Near(-1f, gameWheel, 0.001f); // only the notch over the game reached it
        var first = rig.World.Get<GuiRect>(rig.Host.Items[0]);
        Assert.Near(100f, first.Y, 0.001f); // laid out at 160 and scrolled up 60
    }

    [Case]
    public static void A_press_on_a_scrolled_item_hits_the_item_that_is_drawn_there()
    {
        using var rig = Started();

        rig.Wheel(30, 200, 190, -1000); // scrolled by 40: item 0 now spans y 120-160, item 1 160-200 and item 2 200-240, clipped to the area at 160-220
        rig.Step(20, 2);
        rig.Click(70, 90, 200, 170);
        rig.Click(110, 130, 200, 100); // above the area: the slider (120-160) is not here either, so this is the toggle at 80-120
        rig.Step(20, 4);

        Assert.Equal("Clicked:11 ValueChanged:3=1", rig.EventLog());
    }

    [Case]
    public static void Hidden_and_disabled_nodes_take_no_input_and_no_Focus()
    {
        using var rig = Started();
        GuiNodes.SetEnabled(rig.World, rig.Host.Button1, false);
        GuiNodes.SetVisible(rig.World, rig.Host.Button2, false);
        rig.Step(20, 2);

        rig.Tap(70, 90, Keys.Tab);
        rig.Click(110, 150, 200, 20); // the disabled button 1: still part of the GUI, so the Game does not get the click, but nothing is sent
        rig.Click(170, 210, 200, 60); // button 2 takes no space now, so the toggle is at y 40-80
        rig.Step(20, 10);

        Assert.Equal("FocusChanged:3 ValueChanged:3=1", rig.EventLog()); // Tab skips the disabled and the hidden button and lands on the toggle
        Assert.Equal((0, 0), rig.GameSaw(Primary));
        Assert.True((rig.World.Get<GuiState>(rig.Host.Button1).Flags & GuiStateFlags.Pressed) == 0, "a disabled button never shows pressed");
    }

    [Case]
    public static void Losing_the_window_s_focus_while_the_GUI_holds_the_pointer_drops_the_capture_without_a_click()
    {
        using var rig = Started();

        rig.Move(29, 200, 20);
        rig.PointerDown(30, 200, 20);
        rig.At(50, InputEventKind.FocusLost);
        rig.PointerUp(70, 200, 20);
        rig.Step(20, 5);

        Assert.Equal(string.Empty, rig.EventLog());
        Assert.True(rig.World.Get<GuiRoot>(rig.Host.Root).Capture.IsNull, "the capture ended with the focus");
        Assert.True((rig.World.Get<GuiState>(rig.Host.Button1).Flags & GuiStateFlags.Pressed) == 0, "the button is not left looking pressed");
    }

    [Case]
    public static void Focus_and_capture_of_a_node_that_goes_away_are_dropped_instead_of_left_dangling()
    {
        using var rig = Started();

        rig.Tap(30, 50, Keys.Tab);
        rig.Step(20, 3);
        GuiNodes.SetVisible(rig.World, rig.Host.Button1, false);
        rig.Step(20, 2);
        rig.Move(130, 200, 60); // button 1 is gone, so button 2 is at y 0-40 and the toggle at 40-80
        rig.PointerDown(150, 200, 60);
        rig.Step(20, 2);
        Assert.True(rig.World.Get<GuiRoot>(rig.Host.Root).Capture == rig.Host.Toggle, "the toggle holds the pointer");
        GuiNodes.SetEnabled(rig.World, rig.Host.Toggle, false);
        rig.Step(20, 2);

        Assert.Equal("FocusChanged:1 FocusChanged:0", rig.EventLog());
        Assert.True(rig.World.Get<GuiRoot>(rig.Host.Root).Focus.IsNull, "the hidden button no longer has Focus");
        Assert.True(rig.World.Get<GuiRoot>(rig.Host.Root).Capture.IsNull, "the disabled toggle no longer holds the pointer");
    }
}
