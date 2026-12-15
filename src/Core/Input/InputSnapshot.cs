using System;
using System.Collections.Generic;

namespace DotNetGE.Input;

/// <summary>What a routed event did to a control.</summary>
[UnstableApi]
public enum RoutedKind
{
    /// <summary>A button went down.</summary>
    Press = 1,

    /// <summary>A button went up.</summary>
    Release = 2,

    /// <summary>An analogue control moved to <see cref="RoutedEvent.Value"/>.</summary>
    Axis = 3,

    /// <summary>A relative control (the wheel, pointer movement) moved by <see cref="RoutedEvent.Value"/>.</summary>
    Delta = 4,

    /// <summary>The pointer is at (<see cref="RoutedEvent.X"/>, <see cref="RoutedEvent.Y"/>).</summary>
    Move = 5,

    /// <summary>The platform answered a pointer lock request: <see cref="RoutedEvent.Value"/> is 1 when the pointer is now locked and 0 when it is not.</summary>
    PointerLock = 6,
}

/// <summary>
/// One event after the Input Service has routed it (ADR 0031): consumption has been applied, a device belongs to a Local Player, and the releases it made up
/// when focus was lost or a gamepad went away are in the list, flagged <see cref="Synthetic"/>. An Input Snapshot lists the ones that fell in its slice.
/// </summary>
[UnstableApi]
public readonly struct RoutedEvent
{
    /// <summary>Creates a routed event.</summary>
    public RoutedEvent(long timestampTicks, InputDevice device, InputControl control, RoutedKind kind, float value = 0f, bool synthetic = false, int x = 0, int y = 0)
    {
        TimestampTicks = timestampTicks;
        Device = device;
        Control = control;
        Kind = kind;
        Value = value;
        Synthetic = synthetic;
        X = x;
        Y = y;
    }

    /// <summary>The time on the Platform Layer's clock, in <see cref="TimeSpan.Ticks"/>.</summary>
    public long TimestampTicks { get; }

    /// <summary>The device.</summary>
    public InputDevice Device { get; }

    /// <summary>The control.</summary>
    public InputControl Control { get; }

    /// <summary>What it did.</summary>
    public RoutedKind Kind { get; }

    /// <summary>The new position of an axis, or the movement of a relative control.</summary>
    public float Value { get; }

    /// <summary>True for a release (or a zeroed axis) the Input Service made up because focus was lost, the application suspended or a gamepad disconnected.</summary>
    public bool Synthetic { get; }

    /// <summary>The pointer's X for <see cref="RoutedKind.Move"/>.</summary>
    public int X { get; }

    /// <summary>The pointer's Y for <see cref="RoutedKind.Move"/>.</summary>
    public int Y { get; }
}

/// <summary>
/// An immutable view of the input over one slice of time (ADR 0031): one Fixed Update's, or one Frame's. It holds the level of every control at the end of the slice,
/// the press and release edges and the relative movement within it, and the routed events that fell in it. A Fixed Update System reads the tick's snapshot and an
/// Update System the Frame's; <see cref="InputService.Snapshot"/> picks by the Phase that is running. Reads are replay-identical and are neither predicted nor replicated.
/// </summary>
/// <remarks>V1 keeps the snapshot as a managed object over a dictionary; the blittable layout ADR 0031 describes arrives with the networking message that needs it.</remarks>
[UnstableApi]
public sealed class InputSnapshot
{
    private readonly Dictionary<ControlKey, ControlSlice> _controls;
    private readonly RoutedEvent[] _events;

    internal InputSnapshot(bool isFrame, long timestampTicks, Dictionary<ControlKey, ControlSlice> controls, RoutedEvent[] events, int pointerX, int pointerY, bool pointerLocked)
    {
        IsFrame = isFrame;
        TimestampTicks = timestampTicks;
        _controls = controls;
        _events = events;
        PointerX = pointerX;
        PointerY = pointerY;
        PointerLocked = pointerLocked;
    }

    /// <summary>An empty snapshot, which every read answers neutrally.</summary>
    public static InputSnapshot Empty { get; } = new(false, 0, [], [], 0, 0, false);

    /// <summary>True for a Frame's snapshot, false for a Fixed Update's.</summary>
    public bool IsFrame { get; }

    /// <summary>The end of the slice on the Platform Layer's clock, in <see cref="TimeSpan.Ticks"/>.</summary>
    public long TimestampTicks { get; }

    /// <summary>The routed events of the slice, in order.</summary>
    public IReadOnlyList<RoutedEvent> Events => _events;

    /// <summary>The pointer's X in physical pixels at the end of the slice; it does not move while the pointer is locked.</summary>
    public int PointerX { get; }

    /// <summary>The pointer's Y in physical pixels at the end of the slice.</summary>
    public int PointerY { get; }

    /// <summary>True when the pointer was locked at the end of the slice: only relative movement is reported.</summary>
    public bool PointerLocked { get; }

    /// <summary>The level of <paramref name="control"/> at the end of the slice: 1 or 0 for a button, the position of an axis. A raw read of the device, before Action Maps and Bindings.</summary>
    public float Level(InputControl control, InputDevice device = default) => _controls.TryGetValue(new ControlKey(device, control), out var slice) ? slice.Level : 0f;

    /// <summary>True when the control is down (or off centre) at the end of the slice.</summary>
    public bool IsDown(InputControl control, InputDevice device = default) => Level(control, device) != 0f;

    /// <summary>True when the button went down at least once in the slice.</summary>
    public bool Pressed(InputControl control, InputDevice device = default) => _controls.TryGetValue(new ControlKey(device, control), out var slice) && slice.Presses > 0;

    /// <summary>True when the button went up at least once in the slice.</summary>
    public bool Released(InputControl control, InputDevice device = default) => _controls.TryGetValue(new ControlKey(device, control), out var slice) && slice.Releases > 0;

    /// <summary>The sum of the movement of a relative control (the wheel in notches, the pointer in pixels) in the slice.</summary>
    public float Delta(InputControl control, InputDevice device = default) => _controls.TryGetValue(new ControlKey(device, control), out var slice) ? slice.Delta : 0f;

    internal ControlSlice Slice(ControlKey key) => _controls.TryGetValue(key, out var slice) ? slice : default;
}

/// <summary>What a slice saw of one control.</summary>
internal struct ControlSlice
{
    public float Level;
    public int Presses;
    public int Releases;
    public float Delta;
}

/// <summary>A device and a control: the key the Input Service tracks state under.</summary>
internal readonly record struct ControlKey(InputDevice Device, InputControl Control) : IComparable<ControlKey>
{
    public int CompareTo(ControlKey other)
    {
        var byDevice = ((int)Device.Kind).CompareTo((int)other.Device.Kind);
        if (byDevice != 0)
        {
            return byDevice;
        }

        byDevice = Device.Id.CompareTo(other.Device.Id);
        if (byDevice != 0)
        {
            return byDevice;
        }

        var byKind = ((int)Control.Kind).CompareTo((int)other.Control.Kind);
        return byKind != 0 ? byKind : Control.Code.CompareTo(other.Control.Code);
    }
}

/// <summary>Follows the routed events of one timeline: the level of every control, and, for the slice being built, the edges, the relative movement and the events.</summary>
internal sealed class ControlTimeline
{
    private readonly Dictionary<ControlKey, float> _levels = [];
    private Dictionary<ControlKey, ControlSlice> _slice = [];
    private readonly List<RoutedEvent> _events = [];
    private int _pointerX;
    private int _pointerY;

    public bool PointerLocked { get; set; }

    public bool IsHeld(InputDevice device, InputControl control) => _levels.ContainsKey(new ControlKey(device, control));

    public float Level(InputDevice device, InputControl control) => _levels.TryGetValue(new ControlKey(device, control), out var level) ? level : 0f;

    /// <summary>The controls that are down or off centre, in a fixed order.</summary>
    public List<ControlKey> Held()
    {
        var held = new List<ControlKey>(_levels.Keys);
        held.Sort();
        return held;
    }

    public void Apply(in RoutedEvent e)
    {
        _events.Add(e);
        var key = new ControlKey(e.Device, e.Control);
        _slice.TryGetValue(key, out var slice);
        switch (e.Kind)
        {
            case RoutedKind.Press:
                _levels[key] = 1f;
                slice.Presses++;
                break;
            case RoutedKind.Release:
                _levels.Remove(key);
                slice.Releases++;
                break;
            case RoutedKind.Axis:
                if (e.Value == 0f)
                {
                    _levels.Remove(key);
                }
                else
                {
                    _levels[key] = e.Value;
                }

                break;
            case RoutedKind.Delta:
                slice.Delta += e.Value;
                break;
            case RoutedKind.Move:
                _pointerX = e.X;
                _pointerY = e.Y;
                return;
            case RoutedKind.PointerLock:
                PointerLocked = e.Value != 0f;
                return;
        }

        _slice[key] = slice;
    }

    /// <summary>Closes the slice: returns what it saw and the levels now, and starts the next slice empty.</summary>
    public InputSnapshot Freeze(bool isFrame, long timestampTicks)
    {
        var controls = _slice;
        foreach (var (key, level) in _levels)
        {
            controls.TryGetValue(key, out var slice);
            slice.Level = level;
            controls[key] = slice;
        }

        var snapshot = new InputSnapshot(isFrame, timestampTicks, controls, _events.ToArray(), _pointerX, _pointerY, PointerLocked);
        _slice = [];
        _events.Clear();
        return snapshot;
    }
}
