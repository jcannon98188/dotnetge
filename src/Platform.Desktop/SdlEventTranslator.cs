using System;
using System.Runtime.InteropServices;
using DotNetGE.Bindings.Sdl3;
using DotNetGE.Hosting;

namespace DotNetGE.Platform.Desktop;

/// <summary>
/// The mapping from SDL's native events to Input Batch events (ADR 0016): pure, so it is tested on hand-built events without the library or a window.
/// Coordinates are SDL window coordinates; they are scaled by the window's pixel density to physical Surface pixels.
/// </summary>
internal static unsafe class SdlEventTranslator
{
    /// <summary>
    /// Adds the Input Batch event for <paramref name="e"/> to <paramref name="input"/> and returns true, or returns false when the event produces no
    /// input (an unmapped kind, or the second of the two events SDL sends for one request to quit). <paramref name="now"/> is the layer's clock at the
    /// moment it observed the event; <paramref name="pixelDensity"/> is the window's pixels per window coordinate.
    /// </summary>
    public static bool Translate(in SDL_Event e, TimeSpan now, float pixelDensity, InputCollector input)
    {
        switch ((SDL_EventType)e.type)
        {
            case SDL_EventType.SDL_EVENT_KEY_DOWN:
                input.Add(new InputEvent(InputEventKind.KeyDown, now, (int)e.key.scancode, (int)e.key.key, (int)ToModifiers(e.key.mod), e.key.repeat != 0 ? 1 : 0));
                return true;
            case SDL_EventType.SDL_EVENT_KEY_UP:
                input.Add(new InputEvent(InputEventKind.KeyUp, now, (int)e.key.scancode, (int)e.key.key, (int)ToModifiers(e.key.mod), 0));
                return true;
            case SDL_EventType.SDL_EVENT_TEXT_INPUT:
                if (e.text.text == null)
                {
                    return false;
                }

                // SDL frees the string at the next poll, so it is decoded now.
                input.AddTextUtf8(now, MemoryMarshal.CreateReadOnlySpanFromNullTerminated(e.text.text));
                return true;
            case SDL_EventType.SDL_EVENT_MOUSE_MOTION:
                input.Add(new InputEvent(InputEventKind.PointerMove, now, Pixels(e.motion.x, pixelDensity), Pixels(e.motion.y, pixelDensity)));
                return true;
            case SDL_EventType.SDL_EVENT_MOUSE_BUTTON_DOWN:
                input.Add(new InputEvent(InputEventKind.PointerDown, now, e.button.button - 1, Pixels(e.button.x, pixelDensity), Pixels(e.button.y, pixelDensity), e.button.clicks));
                return true;
            case SDL_EventType.SDL_EVENT_MOUSE_BUTTON_UP:
                input.Add(new InputEvent(InputEventKind.PointerUp, now, e.button.button - 1, Pixels(e.button.x, pixelDensity), Pixels(e.button.y, pixelDensity), e.button.clicks));
                return true;
            case SDL_EventType.SDL_EVENT_MOUSE_WHEEL:
                // A "flipped" device (natural scrolling) already reports the direction the user sees; the Game always gets the same sign.
                var sign = e.wheel.direction == SDL_MouseWheelDirection.SDL_MOUSEWHEEL_FLIPPED ? -1f : 1f;
                input.Add(new InputEvent(
                    InputEventKind.Wheel,
                    now,
                    (int)MathF.Round(e.wheel.x * sign * 1000f),
                    (int)MathF.Round(e.wheel.y * sign * 1000f),
                    Pixels(e.wheel.mouse_x, pixelDensity),
                    Pixels(e.wheel.mouse_y, pixelDensity)));
                return true;
            case SDL_EventType.SDL_EVENT_WINDOW_FOCUS_GAINED:
                input.Add(new InputEvent(InputEventKind.FocusGained, now));
                return true;
            case SDL_EventType.SDL_EVENT_WINDOW_FOCUS_LOST:
                input.Add(new InputEvent(InputEventKind.FocusLost, now));
                return true;
            case SDL_EventType.SDL_EVENT_WINDOW_CLOSE_REQUESTED:
            case SDL_EventType.SDL_EVENT_QUIT:
                // Closing the last window sends both events for one request; a second request after other input is a new one.
                var events = input.Events;
                if (events.Count > 0 && events[^1].Kind == InputEventKind.QuitRequested)
                {
                    return false;
                }

                input.Add(new InputEvent(InputEventKind.QuitRequested, now));
                return true;
            default:
                return false;
        }
    }

    /// <summary>The modifiers the Game sees from SDL's key-modifier mask: either side counts, and the lock keys are not modifiers.</summary>
    public static KeyModifiers ToModifiers(ushort mod)
    {
        var modifiers = KeyModifiers.None;
        if ((mod & Sdl3.SDL_KMOD_SHIFT) != 0)
        {
            modifiers |= KeyModifiers.Shift;
        }

        if ((mod & Sdl3.SDL_KMOD_CTRL) != 0)
        {
            modifiers |= KeyModifiers.Control;
        }

        if ((mod & Sdl3.SDL_KMOD_ALT) != 0)
        {
            modifiers |= KeyModifiers.Alt;
        }

        if ((mod & Sdl3.SDL_KMOD_GUI) != 0)
        {
            modifiers |= KeyModifiers.Meta;
        }

        return modifiers;
    }

    private static int Pixels(float coordinate, float density) => (int)MathF.Round(coordinate * density);
}
