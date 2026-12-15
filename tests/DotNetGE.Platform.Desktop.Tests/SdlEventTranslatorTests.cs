using System;
using System.Linq;
using DotNetGE.Bindings.Sdl3;
using DotNetGE.Hosting;
using DotNetGE.Platform.Desktop;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace DotNetGE.Platform.Desktop.Tests;

/// <summary>The SDL event to Input Batch mapping, on hand-built native events: no SDL library, no window.</summary>
[TestClass]
public sealed class SdlEventTranslatorTests
{
    private static readonly TimeSpan Now = TimeSpan.FromMilliseconds(250);

    [TestMethod]
    public void A_key_down_carries_the_scancode_the_keycode_the_modifiers_and_the_repeat_flag()
    {
        var e = new SDL_Event();
        e.key.type = SDL_EventType.SDL_EVENT_KEY_DOWN;
        e.key.scancode = SDL_Scancode.SDL_SCANCODE_A;
        e.key.key = 0x61;
        e.key.mod = (ushort)(SDL_KMOD_LSHIFT_RCTRL());
        e.key.down = 1;
        e.key.repeat = 1;
        var input = new InputCollector();

        var produced = SdlEventTranslator.Translate(in e, Now, 1f, input);

        Assert.IsTrue(produced);
        var translated = Single(input);
        Assert.AreEqual(InputEventKind.KeyDown, translated.Kind);
        Assert.AreEqual(4, translated.A, "the physical scancode is the USB HID usage (A is 4)");
        Assert.AreEqual(0x61, translated.B, "the logical key is the SDL keycode");
        Assert.AreEqual((int)(KeyModifiers.Shift | KeyModifiers.Control), translated.C);
        Assert.AreEqual(1, translated.D & 1, "bit 0 marks a repeat");
        Assert.AreEqual(Now, translated.Timestamp);
    }

    [TestMethod]
    public void A_key_up_is_a_KeyUp_and_never_a_repeat()
    {
        var e = new SDL_Event();
        e.key.type = SDL_EventType.SDL_EVENT_KEY_UP;
        e.key.scancode = SDL_Scancode.SDL_SCANCODE_SPACE;
        e.key.key = 0x20;
        e.key.mod = (ushort)(Sdl3.SDL_KMOD_LALT | Sdl3.SDL_KMOD_RGUI);
        var input = new InputCollector();

        Assert.IsTrue(SdlEventTranslator.Translate(in e, Now, 1f, input));

        var translated = Single(input);
        Assert.AreEqual(InputEventKind.KeyUp, translated.Kind);
        Assert.AreEqual(44, translated.A);
        Assert.AreEqual((int)(KeyModifiers.Alt | KeyModifiers.Meta), translated.C);
        Assert.AreEqual(0, translated.D);
    }

    [TestMethod]
    public unsafe void Committed_text_is_decoded_from_UTF8_into_the_text_arena()
    {
        var e = new SDL_Event();
        var input = new InputCollector();
        fixed (byte* text = "aé\U0001F600\0"u8)
        {
            e.text.type = SDL_EventType.SDL_EVENT_TEXT_INPUT;
            e.text.text = text;

            Assert.IsTrue(SdlEventTranslator.Translate(in e, Now, 1f, input));
        }

        var batch = input.ToBatch();
        var translated = Single(input);
        Assert.AreEqual(InputEventKind.Text, translated.Kind);
        Assert.AreEqual("aé\U0001F600", batch.TextOf(in translated).ToString());
        Assert.AreEqual(4, translated.B, "the length is in UTF-16 units: the emoji is a surrogate pair");
    }

    [TestMethod]
    public void Two_text_events_share_one_arena_without_overlap()
    {
        var input = new InputCollector();
        input.AddText(Now, "ab");
        input.AddText(Now, "cde");

        var batch = input.ToBatch();
        var texts = input.Events.Select(ev => batch.TextOf(in ev).ToString()).ToArray();

        CollectionAssert.AreEqual(new[] { "ab", "cde" }, texts);
    }

    [TestMethod]
    public void The_pointer_position_is_scaled_to_physical_Surface_pixels()
    {
        var e = new SDL_Event();
        e.motion.type = SDL_EventType.SDL_EVENT_MOUSE_MOTION;
        e.motion.x = 100.5f;
        e.motion.y = 50f;
        var input = new InputCollector();

        Assert.IsTrue(SdlEventTranslator.Translate(in e, Now, 2f, input));

        var translated = Single(input);
        Assert.AreEqual(InputEventKind.PointerMove, translated.Kind);
        Assert.AreEqual(201, translated.A);
        Assert.AreEqual(100, translated.B);
    }

    [TestMethod]
    public void Buttons_use_the_DOM_numbering_and_carry_the_position_and_the_click_count()
    {
        var input = new InputCollector();
        var expected = new[] { (Sdl3.SDL_BUTTON_LEFT, 0), (Sdl3.SDL_BUTTON_MIDDLE, 1), (Sdl3.SDL_BUTTON_RIGHT, 2), (Sdl3.SDL_BUTTON_X1, 3), (Sdl3.SDL_BUTTON_X2, 4) };
        foreach (var (sdlButton, _) in expected)
        {
            var e = new SDL_Event();
            e.button.type = SDL_EventType.SDL_EVENT_MOUSE_BUTTON_DOWN;
            e.button.button = (byte)sdlButton;
            e.button.down = 1;
            e.button.clicks = 2;
            e.button.x = 10;
            e.button.y = 20;
            Assert.IsTrue(SdlEventTranslator.Translate(in e, Now, 1f, input));
        }

        var up = new SDL_Event();
        up.button.type = SDL_EventType.SDL_EVENT_MOUSE_BUTTON_UP;
        up.button.button = (byte)Sdl3.SDL_BUTTON_LEFT;
        up.button.x = 3;
        up.button.y = 4;
        Assert.IsTrue(SdlEventTranslator.Translate(in up, Now, 1f, input));

        CollectionAssert.AreEqual(new[] { 0, 1, 2, 3, 4, 0 }, input.Events.Select(ev => ev.A).ToArray());
        Assert.IsTrue(input.Events.Take(5).All(ev => ev.Kind == InputEventKind.PointerDown && ev.B == 10 && ev.C == 20 && ev.D == 2));
        Assert.AreEqual(InputEventKind.PointerUp, input.Events[5].Kind);
        Assert.AreEqual(3, input.Events[5].B);
    }

    [TestMethod]
    public void The_wheel_is_in_thousandths_of_a_notch_positive_right_and_away_from_the_user()
    {
        var e = new SDL_Event();
        e.wheel.type = SDL_EventType.SDL_EVENT_MOUSE_WHEEL;
        e.wheel.x = -0.5f;
        e.wheel.y = 2f;
        e.wheel.mouse_x = 30f;
        e.wheel.mouse_y = 40f;
        var input = new InputCollector();

        Assert.IsTrue(SdlEventTranslator.Translate(in e, Now, 2f, input));

        var translated = Single(input);
        Assert.AreEqual(InputEventKind.Wheel, translated.Kind);
        Assert.AreEqual(-500, translated.A);
        Assert.AreEqual(2000, translated.B);
        Assert.AreEqual(60, translated.C);
        Assert.AreEqual(80, translated.D);
    }

    [TestMethod]
    public void A_flipped_wheel_direction_is_undone_so_the_Game_always_sees_the_same_sign()
    {
        var e = new SDL_Event();
        e.wheel.type = SDL_EventType.SDL_EVENT_MOUSE_WHEEL;
        e.wheel.direction = SDL_MouseWheelDirection.SDL_MOUSEWHEEL_FLIPPED;
        e.wheel.x = 1f;
        e.wheel.y = 1f;
        var input = new InputCollector();

        Assert.IsTrue(SdlEventTranslator.Translate(in e, Now, 1f, input));

        var translated = Single(input);
        Assert.AreEqual(-1000, translated.A);
        Assert.AreEqual(-1000, translated.B);
    }

    [TestMethod]
    public void Window_focus_becomes_FocusGained_and_FocusLost()
    {
        var input = new InputCollector();
        var gained = new SDL_Event();
        gained.window.type = SDL_EventType.SDL_EVENT_WINDOW_FOCUS_GAINED;
        var lost = new SDL_Event();
        lost.window.type = SDL_EventType.SDL_EVENT_WINDOW_FOCUS_LOST;

        Assert.IsTrue(SdlEventTranslator.Translate(in gained, Now, 1f, input));
        Assert.IsTrue(SdlEventTranslator.Translate(in lost, Now, 1f, input));

        CollectionAssert.AreEqual(new[] { InputEventKind.FocusGained, InputEventKind.FocusLost }, input.Events.Select(ev => ev.Kind).ToArray());
    }

    [TestMethod]
    public void Closing_the_last_window_asks_to_quit_once_although_SDL_sends_two_events()
    {
        var input = new InputCollector();
        var close = new SDL_Event();
        close.window.type = SDL_EventType.SDL_EVENT_WINDOW_CLOSE_REQUESTED;
        var quit = new SDL_Event();
        quit.quit.type = SDL_EventType.SDL_EVENT_QUIT;

        Assert.IsTrue(SdlEventTranslator.Translate(in close, Now, 1f, input));
        Assert.IsFalse(SdlEventTranslator.Translate(in quit, Now, 1f, input), "the second event is the same request");

        Assert.AreEqual(1, input.Events.Count);
        Assert.AreEqual(InputEventKind.QuitRequested, input.Events[0].Kind);
    }

    [TestMethod]
    public void A_second_quit_request_after_other_input_is_reported_again()
    {
        var input = new InputCollector();
        var quit = new SDL_Event();
        quit.quit.type = SDL_EventType.SDL_EVENT_QUIT;
        var lost = new SDL_Event();
        lost.window.type = SDL_EventType.SDL_EVENT_WINDOW_FOCUS_LOST;

        SdlEventTranslator.Translate(in quit, Now, 1f, input);
        SdlEventTranslator.Translate(in lost, Now, 1f, input);
        SdlEventTranslator.Translate(in quit, Now, 1f, input);

        Assert.AreEqual(3, input.Events.Count);
    }

    [TestMethod]
    public void Events_the_layer_does_not_map_produce_no_input()
    {
        var input = new InputCollector();
        var moved = new SDL_Event();
        moved.window.type = SDL_EventType.SDL_EVENT_WINDOW_MOVED;
        var finger = new SDL_Event();
        finger.tfinger.type = SDL_EventType.SDL_EVENT_FINGER_DOWN;

        Assert.IsFalse(SdlEventTranslator.Translate(in moved, Now, 1f, input));
        Assert.IsFalse(SdlEventTranslator.Translate(in finger, Now, 1f, input));
        Assert.AreEqual(0, input.Events.Count);
    }

    [TestMethod]
    public void Every_modifier_pair_maps_to_one_flag()
    {
        Assert.AreEqual(KeyModifiers.None, SdlEventTranslator.ToModifiers(0));
        Assert.AreEqual(KeyModifiers.Shift, SdlEventTranslator.ToModifiers((ushort)Sdl3.SDL_KMOD_LSHIFT));
        Assert.AreEqual(KeyModifiers.Shift, SdlEventTranslator.ToModifiers((ushort)Sdl3.SDL_KMOD_RSHIFT));
        Assert.AreEqual(KeyModifiers.Control, SdlEventTranslator.ToModifiers((ushort)Sdl3.SDL_KMOD_RCTRL));
        Assert.AreEqual(KeyModifiers.Alt, SdlEventTranslator.ToModifiers((ushort)Sdl3.SDL_KMOD_RALT));
        Assert.AreEqual(KeyModifiers.Meta, SdlEventTranslator.ToModifiers((ushort)Sdl3.SDL_KMOD_LGUI));
        Assert.AreEqual(KeyModifiers.None, SdlEventTranslator.ToModifiers((ushort)(Sdl3.SDL_KMOD_CAPS | Sdl3.SDL_KMOD_NUM)), "lock keys are not modifiers the Game sees");
    }

    private static uint SDL_KMOD_LSHIFT_RCTRL() => Sdl3.SDL_KMOD_LSHIFT | Sdl3.SDL_KMOD_RCTRL;

    private static InputEvent Single(InputCollector input)
    {
        Assert.AreEqual(1, input.Events.Count);
        return input.Events[0];
    }
}
