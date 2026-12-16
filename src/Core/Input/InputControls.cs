using System;
using System.Collections.Generic;
using System.Globalization;

namespace DotNetGE.Input;

/// <summary>The kinds of physical control a Binding can name (ADR 0031).</summary>
[UnstableApi]
public enum ControlKind
{
    /// <summary>A key by physical scancode, the default for keys: the same place on every keyboard layout.</summary>
    Key = 1,

    /// <summary>A key by its layout-dependent logical value, opt-in.</summary>
    LogicalKey = 2,

    /// <summary>A pointer button: 1 left, 2 middle, 3 right, 4 and 5 the extra buttons.</summary>
    PointerButton = 3,

    /// <summary>Horizontal wheel movement in the slice, in notches.</summary>
    WheelX = 4,

    /// <summary>Vertical wheel movement in the slice, in notches.</summary>
    WheelY = 5,

    /// <summary>Horizontal pointer movement in the slice, in physical pixels.</summary>
    PointerDeltaX = 6,

    /// <summary>Vertical pointer movement in the slice, in physical pixels, down positive.</summary>
    PointerDeltaY = 7,

    /// <summary>A standard gamepad button of the player's gamepad.</summary>
    GamepadButton = 8,

    /// <summary>A standard gamepad axis of the player's gamepad, from -1 to 1 (triggers 0 to 1).</summary>
    GamepadAxis = 9,
}

/// <summary>The standard physical scancodes the engine names (the values SDL3 uses). Any other scancode is written <c>key:#number</c> in a Binding.</summary>
[UnstableApi]
public static class Keys
{
    /// <summary>The A key; B to Z follow in order.</summary>
    public const int A = 4;

    /// <summary>The D key.</summary>
    public const int D = 7;

    /// <summary>The S key.</summary>
    public const int S = 22;

    /// <summary>The W key.</summary>
    public const int W = 26;

    /// <summary>The Z key.</summary>
    public const int Z = 29;

    /// <summary>The 1 key of the number row; 2 to 9 follow in order, then 0.</summary>
    public const int Digit1 = 30;

    /// <summary>The Enter key.</summary>
    public const int Enter = 40;

    /// <summary>The Escape key.</summary>
    public const int Escape = 41;

    /// <summary>The Backspace key.</summary>
    public const int Backspace = 42;

    /// <summary>The Tab key.</summary>
    public const int Tab = 43;

    /// <summary>The Space bar.</summary>
    public const int Space = 44;

    /// <summary>The F1 key; F2 to F12 follow in order.</summary>
    public const int F1 = 58;

    /// <summary>The right arrow.</summary>
    public const int Right = 79;

    /// <summary>The left arrow.</summary>
    public const int Left = 80;

    /// <summary>The down arrow.</summary>
    public const int Down = 81;

    /// <summary>The up arrow.</summary>
    public const int Up = 82;

    /// <summary>The left Control key.</summary>
    public const int LeftControl = 224;

    /// <summary>The left Shift key.</summary>
    public const int LeftShift = 225;

    /// <summary>The left Alt key.</summary>
    public const int LeftAlt = 226;

    /// <summary>The left system key (Windows, Command).</summary>
    public const int LeftGui = 227;

    /// <summary>The right Control key.</summary>
    public const int RightControl = 228;

    /// <summary>The right Shift key.</summary>
    public const int RightShift = 229;

    /// <summary>The right Alt key.</summary>
    public const int RightAlt = 230;

    /// <summary>The right system key.</summary>
    public const int RightGui = 231;

    /// <summary>True for the Control, Shift, Alt and system keys: the modifiers a chord is made of and a rebind capture waits past.</summary>
    public static bool IsModifier(int scancode) => scancode is >= LeftControl and <= RightGui;
}

/// <summary>
/// One physical control a Binding can read, as a plain value: a <see cref="ControlKind"/> and a code. Gamepad controls name the control, not the gamepad:
/// a Binding reads the gamepads assigned to the Local Player. Written in Binding files as <c>key:W</c>, <c>lkey:w</c>, <c>mouse:Left</c>, <c>wheel:Y</c>,
/// <c>pointer:DeltaX</c>, <c>pad:South</c> and <c>padaxis:LeftX</c>.
/// </summary>
[UnstableApi]
public readonly struct InputControl : IEquatable<InputControl>
{
    private static readonly (string Name, int Code)[] KeyNames = BuildKeyNames();
    private static readonly string[] PointerButtonNames = ["Left", "Middle", "Right", "X1", "X2"];
    private static readonly string[] PadButtonNames =
    [
        "South", "East", "West", "North", "Back", "Guide", "Start", "LeftStick", "RightStick", "LeftShoulder", "RightShoulder", "DpadUp", "DpadDown", "DpadLeft", "DpadRight",
    ];

    private static readonly string[] PadAxisNames = ["LeftX", "LeftY", "RightX", "RightY", "LeftTrigger", "RightTrigger"];

    /// <summary>Creates a control.</summary>
    public InputControl(ControlKind kind, int code = 0)
    {
        Kind = kind;
        Code = code;
    }

    /// <summary>What sort of control it is.</summary>
    public ControlKind Kind { get; }

    /// <summary>The scancode, logical key, button number or axis number, depending on <see cref="Kind"/>; zero for the wheel and the pointer delta.</summary>
    public int Code { get; }

    /// <summary>A key by physical scancode.</summary>
    public static InputControl Key(int scancode) => new(ControlKind.Key, scancode);

    /// <summary>A key by logical value.</summary>
    public static InputControl LogicalKey(int logical) => new(ControlKind.LogicalKey, logical);

    /// <summary>A pointer button (1 is the left button).</summary>
    public static InputControl PointerButton(int button) => new(ControlKind.PointerButton, button);

    /// <summary>A gamepad button by its standard number (0 is South).</summary>
    public static InputControl GamepadButton(int button) => new(ControlKind.GamepadButton, button);

    /// <summary>A gamepad axis by its standard number (0 is LeftX).</summary>
    public static InputControl GamepadAxis(int axis) => new(ControlKind.GamepadAxis, axis);

    /// <summary>The vertical wheel.</summary>
    public static InputControl WheelY => new(ControlKind.WheelY);

    /// <summary>The horizontal wheel.</summary>
    public static InputControl WheelX => new(ControlKind.WheelX);

    /// <summary>Horizontal pointer movement.</summary>
    public static InputControl PointerDeltaX => new(ControlKind.PointerDeltaX);

    /// <summary>Vertical pointer movement.</summary>
    public static InputControl PointerDeltaY => new(ControlKind.PointerDeltaY);

    /// <summary>Reads a control from its text, such as <c>key:Space</c>.</summary>
    /// <returns>True when the text names a control.</returns>
    public static bool TryParse(string? text, out InputControl control)
    {
        control = default;
        if (text is null)
        {
            return false;
        }

        var colon = text.IndexOf(':', StringComparison.Ordinal);
        if (colon <= 0 || colon == text.Length - 1)
        {
            return false;
        }

        var family = text.AsSpan(0, colon);
        var name = text[(colon + 1)..];
        if (family.SequenceEqual("key"))
        {
            if (TryRaw(name, out var raw))
            {
                control = Key(raw);
                return true;
            }

            foreach (var (keyName, code) in KeyNames)
            {
                if (string.Equals(keyName, name, StringComparison.OrdinalIgnoreCase))
                {
                    control = Key(code);
                    return true;
                }
            }

            return false;
        }

        if (family.SequenceEqual("lkey"))
        {
            if (TryRaw(name, out var raw))
            {
                control = LogicalKey(raw);
                return true;
            }

            if (name.Length == 1)
            {
                control = LogicalKey(char.ToLowerInvariant(name[0]));
                return true;
            }

            return false;
        }

        if (family.SequenceEqual("mouse"))
        {
            return Named(PointerButtonNames, name, 1, ControlKind.PointerButton, out control);
        }

        if (family.SequenceEqual("pad"))
        {
            return Named(PadButtonNames, name, 0, ControlKind.GamepadButton, out control);
        }

        if (family.SequenceEqual("padaxis"))
        {
            return Named(PadAxisNames, name, 0, ControlKind.GamepadAxis, out control);
        }

        if (family.SequenceEqual("wheel"))
        {
            if (name.Equals("X", StringComparison.OrdinalIgnoreCase))
            {
                control = WheelX;
                return true;
            }

            if (name.Equals("Y", StringComparison.OrdinalIgnoreCase))
            {
                control = WheelY;
                return true;
            }

            return false;
        }

        if (family.SequenceEqual("pointer"))
        {
            if (name.Equals("DeltaX", StringComparison.OrdinalIgnoreCase))
            {
                control = PointerDeltaX;
                return true;
            }

            if (name.Equals("DeltaY", StringComparison.OrdinalIgnoreCase))
            {
                control = PointerDeltaY;
                return true;
            }
        }

        return false;
    }

    /// <summary>True when this control is a Control, Shift, Alt or system key.</summary>
    public bool IsModifier => Kind == ControlKind.Key && Keys.IsModifier(Code);

    /// <inheritdoc />
    public bool Equals(InputControl other) => Kind == other.Kind && Code == other.Code;

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is InputControl other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine((int)Kind, Code);

    /// <summary>True when both name the same control.</summary>
    public static bool operator ==(InputControl left, InputControl right) => left.Equals(right);

    /// <summary>True when they name different controls.</summary>
    public static bool operator !=(InputControl left, InputControl right) => !left.Equals(right);

    /// <summary>The control as text in the form <see cref="TryParse"/> reads.</summary>
    public override string ToString()
    {
        switch (Kind)
        {
            case ControlKind.Key:
                foreach (var (name, code) in KeyNames)
                {
                    if (code == Code)
                    {
                        return "key:" + name;
                    }
                }

                return "key:#" + Code.ToString(CultureInfo.InvariantCulture);
            case ControlKind.LogicalKey:
                return Code is > 32 and < 127 && char.IsLetterOrDigit((char)Code) ? "lkey:" + (char)Code : "lkey:#" + Code.ToString(CultureInfo.InvariantCulture);
            case ControlKind.PointerButton:
                return "mouse:" + NameOf(PointerButtonNames, Code, 1);
            case ControlKind.WheelX:
                return "wheel:X";
            case ControlKind.WheelY:
                return "wheel:Y";
            case ControlKind.PointerDeltaX:
                return "pointer:DeltaX";
            case ControlKind.PointerDeltaY:
                return "pointer:DeltaY";
            case ControlKind.GamepadButton:
                return "pad:" + NameOf(PadButtonNames, Code, 0);
            case ControlKind.GamepadAxis:
                return "padaxis:" + NameOf(PadAxisNames, Code, 0);
            default:
                return "?";
        }
    }

    /// <summary>The identity of the control as one number (kind and code), the key the engine tracks its state under.</summary>
    internal long Identity => ((long)(int)Kind << 32) | (uint)Code;

    private static string NameOf(string[] names, int code, int first)
    {
        var index = code - first;
        return index >= 0 && index < names.Length ? names[index] : "#" + code.ToString(CultureInfo.InvariantCulture);
    }

    private static bool Named(string[] names, string name, int first, ControlKind kind, out InputControl control)
    {
        if (TryRaw(name, out var raw))
        {
            control = new InputControl(kind, raw);
            return true;
        }

        for (var i = 0; i < names.Length; i++)
        {
            if (string.Equals(names[i], name, StringComparison.OrdinalIgnoreCase))
            {
                control = new InputControl(kind, first + i);
                return true;
            }
        }

        control = default;
        return false;
    }

    private static bool TryRaw(string name, out int value)
    {
        value = 0;
        return name.Length > 1 && name[0] == '#' && int.TryParse(name.AsSpan(1), NumberStyles.None, CultureInfo.InvariantCulture, out value);
    }

    private static (string Name, int Code)[] BuildKeyNames()
    {
        var names = new List<(string, int)>();
        for (var i = 0; i < 26; i++)
        {
            names.Add((((char)('A' + i)).ToString(), Keys.A + i));
        }

        for (var i = 1; i <= 9; i++)
        {
            names.Add((i.ToString(CultureInfo.InvariantCulture), Keys.Digit1 + i - 1));
        }

        names.Add(("0", 39));
        names.Add(("Enter", Keys.Enter));
        names.Add(("Escape", Keys.Escape));
        names.Add(("Backspace", Keys.Backspace));
        names.Add(("Tab", Keys.Tab));
        names.Add(("Space", Keys.Space));
        for (var i = 1; i <= 12; i++)
        {
            names.Add(("F" + i.ToString(CultureInfo.InvariantCulture), Keys.F1 + i - 1));
        }

        names.Add(("Right", Keys.Right));
        names.Add(("Left", Keys.Left));
        names.Add(("Down", Keys.Down));
        names.Add(("Up", Keys.Up));
        names.Add(("LeftControl", Keys.LeftControl));
        names.Add(("LeftShift", Keys.LeftShift));
        names.Add(("LeftAlt", Keys.LeftAlt));
        names.Add(("LeftGui", Keys.LeftGui));
        names.Add(("RightControl", Keys.RightControl));
        names.Add(("RightShift", Keys.RightShift));
        names.Add(("RightAlt", Keys.RightAlt));
        names.Add(("RightGui", Keys.RightGui));
        return [.. names];
    }
}

/// <summary>The kinds of input device a Local Player can own (ADR 0031).</summary>
[UnstableApi]
public enum DeviceKind
{
    /// <summary>The keyboard and pointer together.</summary>
    KeyboardMouse = 0,

    /// <summary>A gamepad, identified by the id the Platform Layer gives it.</summary>
    Gamepad = 1,

    /// <summary>The touch screen.</summary>
    Touch = 2,
}

/// <summary>One input device: its kind and, for a gamepad, the id the Platform Layer gave it. A Local Player's slot keeps its devices across a disconnect.</summary>
[UnstableApi]
public readonly struct InputDevice : IEquatable<InputDevice>
{
    /// <summary>Creates a device.</summary>
    public InputDevice(DeviceKind kind, int id = 0)
    {
        Kind = kind;
        Id = id;
    }

    /// <summary>The keyboard and pointer.</summary>
    public static InputDevice KeyboardMouse => new(DeviceKind.KeyboardMouse);

    /// <summary>The touch screen.</summary>
    public static InputDevice Touch => new(DeviceKind.Touch);

    /// <summary>The gamepad with the Platform Layer's id <paramref name="id"/>.</summary>
    public static InputDevice Gamepad(int id) => new(DeviceKind.Gamepad, id);

    /// <summary>What kind of device it is.</summary>
    public DeviceKind Kind { get; }

    /// <summary>The gamepad's id; zero for the other kinds.</summary>
    public int Id { get; }

    /// <inheritdoc />
    public bool Equals(InputDevice other) => Kind == other.Kind && Id == other.Id;

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is InputDevice other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine((int)Kind, Id);

    /// <summary>True when both are the same device.</summary>
    public static bool operator ==(InputDevice left, InputDevice right) => left.Equals(right);

    /// <summary>True when they are different devices.</summary>
    public static bool operator !=(InputDevice left, InputDevice right) => !left.Equals(right);

    /// <inheritdoc />
    public override string ToString() => Kind == DeviceKind.Gamepad ? "Gamepad " + Id.ToString(CultureInfo.InvariantCulture) : Kind.ToString();
}
