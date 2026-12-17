using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;
using DotNetGE.Ecs;

namespace DotNetGE.Input;

/// <summary>What a button Action reads as over one tick (or one Frame): held at its end, pressed and released within it, and for how many Fixed Updates it has been held.</summary>
[UnstableApi]
public readonly struct ButtonState : IEquatable<ButtonState>
{
    /// <summary>Creates a button state.</summary>
    public ButtonState(bool held, bool pressed, bool released, int heldTicks)
    {
        Held = held;
        Pressed = pressed;
        Released = released;
        HeldTicks = heldTicks;
    }

    /// <summary>True when the Action is held at the end of the slice.</summary>
    public bool Held { get; }

    /// <summary>True when the Action went down at least once in the slice. A tap shorter than a tick is both pressed and released and not held.</summary>
    public bool Pressed { get; }

    /// <summary>True when the Action went up at least once in the slice.</summary>
    public bool Released { get; }

    /// <summary>The number of Fixed Updates in a row the Action has been held at the end of, zero when it is not held.</summary>
    public int HeldTicks { get; }

    /// <inheritdoc />
    public bool Equals(ButtonState other) => Held == other.Held && Pressed == other.Pressed && Released == other.Released && HeldTicks == other.HeldTicks;

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is ButtonState other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(Held, Pressed, Released, HeldTicks);

    /// <summary>True when both are the same state.</summary>
    public static bool operator ==(ButtonState left, ButtonState right) => left.Equals(right);

    /// <summary>True when they differ.</summary>
    public static bool operator !=(ButtonState left, ButtonState right) => !left.Equals(right);

    /// <inheritdoc />
    public override string ToString() => (Held ? "held" : "up") + (Pressed ? " pressed" : string.Empty) + (Released ? " released" : string.Empty) + " x" + HeldTicks;
}

/// <summary>The value of one Action for one player in one view.</summary>
internal struct ActionValue
{
    public float X;
    public float Y;
    public bool Held;
    public bool Pressed;
    public bool Released;
    public int HeldTicks;
}

/// <summary>A value an engine or game feature wrote into an Action State instead of a device (a remote player's input, an on-screen control, a test).</summary>
internal struct Injection
{
    public bool Active;
    public bool Held;
    public float X;
    public float Y;
    public bool TickPressed;
    public bool TickReleased;
    public bool FramePressed;
    public bool FrameReleased;
}

/// <summary>
/// The Action State of one World (ADR 0031): the value of every declared Action for every player, in a view per Fixed Update tick and a view per Frame, evaluated from the
/// Input Snapshots through the Bindings of the Action Maps that are active. A Fixed Update System reads the tick's values and any other Phase the Frame's, through the
/// same handles. Obtained from <see cref="InputService.Register(DotNetGE.Ecs.World, ActionCatalog, BindingSet)"/>.
/// </summary>
/// <remarks>
/// It is a Resource of its World (ADR 0034): a System takes it as an <c>in ActionStates</c> parameter (read) or <c>ref ActionStates</c> (the Systems that inject
/// input) and the scheduler orders it like any Resource. It is held as an object because the Input Service evaluates it, so the World writes it into every
/// Snapshot, which puts it in the World hash and in a Recording's checkpoints, and loads it again on a restore.
/// A Server or a prediction re-run writes the same entries with the <c>Inject</c> methods, which is also how on-screen controls will feed Actions.
/// </remarks>
[UnstableApi]
public sealed class ActionStates : IWorldState
{
    private readonly InputService _service;
    private readonly ActionCatalog _catalog;
    private readonly BindingSet _defaults;
    private readonly int _players;
    private readonly ActionValue[] _tick;
    private readonly ActionValue[] _frame;
    private readonly bool[] _tickPrevious;
    private readonly bool[] _framePrevious;
    private readonly Injection[] _injections;
    private readonly List<StackEntry> _stack = [];
    private readonly List<MapRequest> _requests = [];
    private readonly List<int>[] _mapActions;
    private readonly List<(int Action, Binding Binding)> _visible = [];
    private readonly HashSet<long> _hidden = [];
    private readonly Dictionary<long, int> _chord = [];
    private readonly float[] _bx;
    private readonly float[] _by;
    private readonly float[] _best;
    private readonly bool[] _held;
    private readonly bool[] _pressEdge;
    private readonly bool[] _releaseEdge;

    // A Binding held through the whole slice keeps the Action down: the edges of its other Bindings do not make the Action press or release.
    private readonly bool[] _steady;
    private Binding[][] _effective = [];

    internal ActionStates(InputService service, ActionCatalog catalog, BindingSet defaults, int players)
    {
        _service = service;
        _catalog = catalog;
        _defaults = defaults;
        _players = players;
        var size = players * catalog.Count;
        _tick = new ActionValue[size];
        _frame = new ActionValue[size];
        _tickPrevious = new bool[size];
        _framePrevious = new bool[size];
        _injections = new Injection[size];
        _bx = new float[catalog.Count];
        _by = new float[catalog.Count];
        _best = new float[catalog.Count];
        _held = new bool[catalog.Count];
        _pressEdge = new bool[catalog.Count];
        _releaseEdge = new bool[catalog.Count];
        _steady = new bool[catalog.Count];
        _mapActions = new List<int>[catalog.Maps.Count];
        for (var m = 0; m < _mapActions.Length; m++)
        {
            _mapActions[m] = [];
            _stack.Add(new StackEntry(m, false, true));
        }

        foreach (var action in catalog.Actions)
        {
            _mapActions[catalog.IndexOfMap(action.Map)].Add(action.Index);
        }

        Rebuild();
    }

    /// <summary>The Actions this state holds.</summary>
    public ActionCatalog Catalog => _catalog;

    /// <summary>The default Bindings it was registered with.</summary>
    public BindingSet Defaults => _defaults;

    /// <summary>How many players it has an entry for: the Local Players, or more when remote players' input is written into it.</summary>
    public int PlayerCount => _players;

    /// <summary>The names of the Action Maps that are in the stack and enabled, the one below all the others first.</summary>
    public IReadOnlyList<string> ActiveMaps
    {
        get
        {
            var names = new List<string>();
            foreach (var entry in _stack)
            {
                if (entry.Enabled)
                {
                    names.Add(_catalog.Maps[entry.Map]);
                }
            }

            return names;
        }
    }

    /// <summary>Reads a button Action of <paramref name="player"/> in the view of the running Phase.</summary>
    public ButtonState Get(ButtonAction action, int player = 0)
    {
        var value = Value(action.Index, player);
        return new ButtonState(value.Held, value.Pressed, value.Released, value.HeldTicks);
    }

    /// <summary>Reads a one-dimensional axis Action of <paramref name="player"/> in the view of the running Phase.</summary>
    public float Get(Axis1DAction action, int player = 0) => Value(action.Index, player).X;

    /// <summary>Reads a two-dimensional axis Action of <paramref name="player"/> in the view of the running Phase.</summary>
    public Vector2 Get(Axis2DAction action, int player = 0)
    {
        var value = Value(action.Index, player);
        return new Vector2(value.X, value.Y);
    }

    /// <summary>
    /// Pushes the Action Map <paramref name="map"/> on top of the stack, enabled, moving it up when it is already in it. The request is recorded and applied at
    /// the start of the next Fixed Update.
    /// </summary>
    /// <param name="map">The Action Map's name.</param>
    /// <param name="exclusive">True to hide the controls it binds from the maps below it.</param>
    public void PushMap(string map, bool exclusive = false) => Request(MapRequestKind.Push, map, exclusive);

    /// <summary>Removes the Action Map from the stack at the start of the next Fixed Update; its Actions then read neutral.</summary>
    public void PopMap(string map) => Request(MapRequestKind.Pop, map, false);

    /// <summary>Enables or disables the Action Map at the start of the next Fixed Update; enabling a map that is not in the stack pushes it. A disabled map reads neutral and hides nothing.</summary>
    public void SetMapEnabled(string map, bool enabled) => Request(MapRequestKind.Enable, map, enabled);

    /// <summary>True when the map is in the stack and enabled right now (requests are applied at the start of a Fixed Update).</summary>
    public bool IsMapActive(string map)
    {
        var index = _catalog.IndexOfMap(map);
        foreach (var entry in _stack)
        {
            if (entry.Map == index && entry.Enabled)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Makes <paramref name="player"/>'s button Action read as <paramref name="held"/> from now on, as if a device did it, until <see cref="ClearInjected"/>. This is the one
    /// path remote input from the network and on-screen controls feed Actions through; the value is combined with what the player's devices do (held if either is).
    /// It is visible to the Systems of the running tick or Frame at once and to every later tick.
    /// </summary>
    public void Inject(ButtonAction action, bool held, int player = 0)
    {
        var index = InjectionIndex(action.Index, player, ActionKind.Button);
        ref var injection = ref _injections[index];
        injection.Active = true;
        injection.Held = held;
        var view = Current();
        ref var value = ref view[index];
        if (held && !value.Held)
        {
            value.Held = true;
            value.Pressed = true;
            value.HeldTicks = Math.Max(value.HeldTicks, 1);
        }
    }

    /// <summary>Presses and releases a button Action once, within one tick, for <paramref name="player"/>: a tap shorter than a Fixed Update.</summary>
    public void InjectTap(ButtonAction action, int player = 0)
    {
        var index = InjectionIndex(action.Index, player, ActionKind.Button);
        ref var injection = ref _injections[index];
        injection.Active = true;
        injection.TickPressed = true;
        injection.TickReleased = true;
        injection.FramePressed = true;
        injection.FrameReleased = true;
        ref var value = ref Current()[index];
        value.Pressed = true;
        value.Released = true;
    }

    /// <summary>Makes <paramref name="player"/>'s one-dimensional axis Action read as <paramref name="value"/> (or the device's value, when that is larger) until <see cref="ClearInjected"/>.</summary>
    public void Inject(Axis1DAction action, float value, int player = 0)
    {
        var index = InjectionIndex(action.Index, player, ActionKind.Axis1D);
        ref var injection = ref _injections[index];
        injection.Active = true;
        injection.X = value;
        ref var current = ref Current()[index];
        if (Math.Abs(value) > Math.Abs(current.X))
        {
            current.X = value;
        }
    }

    /// <summary>Makes <paramref name="player"/>'s two-dimensional axis Action read as <paramref name="value"/> (or the device's value, when it is longer) until <see cref="ClearInjected"/>.</summary>
    public void Inject(Axis2DAction action, Vector2 value, int player = 0)
    {
        var index = InjectionIndex(action.Index, player, ActionKind.Axis2D);
        ref var injection = ref _injections[index];
        injection.Active = true;
        injection.X = value.X;
        injection.Y = value.Y;
        ref var current = ref Current()[index];
        if (value.LengthSquared() > (current.X * current.X) + (current.Y * current.Y))
        {
            current.X = value.X;
            current.Y = value.Y;
        }
    }

    /// <summary>Stops injecting into <paramref name="player"/>'s Actions (every player's when <paramref name="player"/> is negative); the next tick reads the devices alone.</summary>
    public void ClearInjected(int player = -1)
    {
        var count = _catalog.Count;
        for (var p = 0; p < _players; p++)
        {
            if (player >= 0 && p != player)
            {
                continue;
            }

            Array.Clear(_injections, p * count, count);
        }
    }

    /// <summary>The Bindings of an Action as they are now: the defaults with the Binding Overrides laid over them by Binding id. Empty for an Action that is not declared.</summary>
    /// <param name="fullName">The Action's full name, <c>Map.Action</c>.</param>
    public IReadOnlyList<Binding> BindingsOf(string fullName)
    {
        ArgumentNullException.ThrowIfNull(fullName);
        var action = _catalog.Find(fullName);
        return action is null ? [] : _effective[action.Index];
    }

    /// <summary>Overrides the Binding with <paramref name="binding"/>'s id of the Action <paramref name="fullName"/> (or adds one) and writes the Binding Overrides to the user-data Storage Area.</summary>
    /// <exception cref="ArgumentException">The Action is not declared.</exception>
    public void SetBinding(string fullName, Binding binding)
    {
        ArgumentNullException.ThrowIfNull(binding);
        RequireAction(fullName);
        _service.SetOverride(fullName, binding);
    }

    /// <summary>Drops the override of a Binding so its default applies again, and writes the Binding Overrides.</summary>
    /// <returns>True when there was an override.</returns>
    public bool ResetBinding(string fullName, string bindingId)
    {
        RequireAction(fullName);
        return _service.RemoveOverride(fullName, bindingId);
    }

    /// <summary>Drops every override, in every World, and writes the Binding Overrides.</summary>
    public void ResetAllBindings() => _service.ClearOverrides();

    /// <summary>
    /// Applies a captured rebind: the Binding the capture was for takes the captured control (and modifiers), the change is written as an override and takes effect
    /// at the next tick. Conflicts are the game's to settle first; this does not look at them.
    /// </summary>
    /// <returns>False for a cancelled capture or when the Binding does not exist.</returns>
    public bool ApplyRebind(RebindResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        if (!result.Captured)
        {
            return false;
        }

        var action = _catalog.Find(result.Action);
        if (action is null)
        {
            return false;
        }

        foreach (var binding in _effective[action.Index])
        {
            if (string.Equals(binding.Id, result.BindingId, StringComparison.Ordinal))
            {
                SetBinding(result.Action, binding.WithControl(result.Part, result.Control, result.Modifiers));
                return true;
            }
        }

        return false;
    }

    /// <summary>The name the Action State is attached to its World under, and so the name of its section in a Snapshot.</summary>
    internal const string StateName = "DotNetGE.Input.ActionStates";

    /// <inheritdoc />
    void IWorldState.Save(ByteWriter writer)
    {
        writer.I32(_players);
        writer.I32(_catalog.Count);
        writer.I32(_catalog.Maps.Count);
        SaveValues(writer, _tick);
        SaveValues(writer, _frame);
        SaveFlags(writer, _tickPrevious);
        SaveFlags(writer, _framePrevious);
        foreach (var injection in _injections)
        {
            writer.U8((byte)((injection.Active ? 1 : 0) | (injection.Held ? 2 : 0) | (injection.TickPressed ? 4 : 0) | (injection.TickReleased ? 8 : 0) | (injection.FramePressed ? 16 : 0) | (injection.FrameReleased ? 32 : 0)));
            writer.F32(injection.X);
            writer.F32(injection.Y);
        }

        writer.I32(_stack.Count);
        foreach (var entry in _stack)
        {
            writer.I32(entry.Map);
            writer.U8((byte)((entry.Exclusive ? 1 : 0) | (entry.Enabled ? 2 : 0)));
        }

        writer.I32(_requests.Count);
        foreach (var request in _requests)
        {
            writer.U8((byte)request.Kind);
            writer.I32(request.Map);
            writer.U8(request.Flag ? (byte)1 : (byte)0);
        }
    }

    /// <inheritdoc />
    void IWorldState.Load(ByteReader reader)
    {
        var players = reader.I32();
        var count = reader.I32();
        var maps = reader.I32();
        if (players != _players || count != _catalog.Count || maps != _catalog.Maps.Count)
        {
            throw new InvalidDataException($"The Snapshot's Action State is for {players} players, {count} Actions and {maps} Action Maps; this Game registered {_players}, {_catalog.Count} and {_catalog.Maps.Count}.");
        }

        LoadValues(reader, _tick);
        LoadValues(reader, _frame);
        LoadFlags(reader, _tickPrevious);
        LoadFlags(reader, _framePrevious);
        for (var i = 0; i < _injections.Length; i++)
        {
            var bits = reader.U8();
            _injections[i] = new Injection
            {
                Active = (bits & 1) != 0,
                Held = (bits & 2) != 0,
                TickPressed = (bits & 4) != 0,
                TickReleased = (bits & 8) != 0,
                FramePressed = (bits & 16) != 0,
                FrameReleased = (bits & 32) != 0,
                X = reader.F32(),
                Y = reader.F32(),
            };
        }

        _stack.Clear();
        var stackCount = reader.Count(5);
        for (var i = 0; i < stackCount; i++)
        {
            var map = reader.I32();
            var bits = reader.U8();
            if ((uint)map >= (uint)maps)
            {
                throw new InvalidDataException($"The Snapshot's Action State names the Action Map {map}, which does not exist.");
            }

            _stack.Add(new StackEntry(map, (bits & 1) != 0, (bits & 2) != 0));
        }

        _requests.Clear();
        var requestCount = reader.Count(6);
        for (var i = 0; i < requestCount; i++)
        {
            var kind = reader.U8();
            var map = reader.I32();
            var flag = reader.U8() != 0;
            if (kind > (byte)MapRequestKind.Enable || (uint)map >= (uint)maps)
            {
                throw new InvalidDataException("The Snapshot's Action State holds a damaged Action Map request.");
            }

            _requests.Add(new MapRequest((MapRequestKind)kind, map, flag));
        }
    }

    private static void SaveValues(ByteWriter writer, ActionValue[] values)
    {
        foreach (var value in values)
        {
            writer.F32(value.X);
            writer.F32(value.Y);
            writer.U8((byte)((value.Held ? 1 : 0) | (value.Pressed ? 2 : 0) | (value.Released ? 4 : 0)));
            writer.I32(value.HeldTicks);
        }
    }

    private static void LoadValues(ByteReader reader, ActionValue[] values)
    {
        for (var i = 0; i < values.Length; i++)
        {
            var x = reader.F32();
            var y = reader.F32();
            var bits = reader.U8();
            values[i] = new ActionValue { X = x, Y = y, Held = (bits & 1) != 0, Pressed = (bits & 2) != 0, Released = (bits & 4) != 0, HeldTicks = reader.I32() };
        }
    }

    private static void SaveFlags(ByteWriter writer, bool[] flags)
    {
        foreach (var flag in flags)
        {
            writer.U8(flag ? (byte)1 : (byte)0);
        }
    }

    private static void LoadFlags(ByteReader reader, bool[] flags)
    {
        for (var i = 0; i < flags.Length; i++)
        {
            flags[i] = reader.U8() != 0;
        }
    }

    internal void Rebuild()
    {
        var overrides = _service.Overrides;
        var effective = new Binding[_catalog.Count][];
        foreach (var action in _catalog.Actions)
        {
            var list = new List<Binding>(_defaults.BindingsOf(action.FullName));
            for (var i = 0; i < list.Count; i++)
            {
                if (overrides.Find(action.FullName, list[i].Id) is { } replacement)
                {
                    list[i] = replacement;
                }
            }

            foreach (var ((overrideAction, id), binding) in overrides.Entries)
            {
                if (!string.Equals(overrideAction, action.FullName, StringComparison.Ordinal))
                {
                    continue;
                }

                var known = false;
                foreach (var existing in list)
                {
                    known |= string.Equals(existing.Id, id, StringComparison.Ordinal);
                }

                if (!known)
                {
                    list.Add(binding);
                }
            }

            effective[action.Index] = [.. list];
        }

        _effective = effective;
    }

    /// <summary>Collects the other Bindings in the Action Map of the Action that already read the control the capture found.</summary>
    internal void FindConflicts(string fullName, string bindingId, InputControl control, IReadOnlyList<InputControl> modifiers, List<BindingConflict> into)
    {
        var target = _catalog.Find(fullName);
        if (target is null)
        {
            return;
        }

        foreach (var index in _mapActions[_catalog.IndexOfMap(target.Map)])
        {
            var action = _catalog.Actions[index];
            foreach (var binding in _effective[index])
            {
                if (action == target && string.Equals(binding.Id, bindingId, StringComparison.Ordinal))
                {
                    continue;
                }

                var same = binding.Shape == BindingShape.Control
                    ? binding.Controls[0] == control && SameModifiers(binding.Modifiers, modifiers)
                    : modifiers.Count == 0 && binding.Uses(control);
                if (same)
                {
                    into.Add(new BindingConflict(action.FullName, binding.Id));
                }
            }
        }
    }

    internal bool Has(string fullName) => _catalog.Find(fullName) is not null;

    internal void EvaluateTick(InputSnapshot snapshot)
    {
        ApplyRequests();
        Evaluate(snapshot, _tick, _tickPrevious, true);
        for (var i = 0; i < _tick.Length; i++)
        {
            _tickPrevious[i] = _tick[i].Held;
            _injections[i].TickPressed = false;
            _injections[i].TickReleased = false;
        }
    }

    internal void EvaluateFrame(InputSnapshot snapshot, bool commit)
    {
        Evaluate(snapshot, _frame, _framePrevious, false);
        if (!commit)
        {
            return;
        }

        for (var i = 0; i < _frame.Length; i++)
        {
            _framePrevious[i] = _frame[i].Held;
            _injections[i].FramePressed = false;
            _injections[i].FrameReleased = false;
        }
    }

    private static bool SameModifiers(IReadOnlyList<InputControl> a, IReadOnlyList<InputControl> b)
    {
        if (a.Count != b.Count)
        {
            return false;
        }

        foreach (var control in a)
        {
            var found = false;
            foreach (var other in b)
            {
                found |= control == other;
            }

            if (!found)
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsButton(InputControl control) => control.Kind is ControlKind.Key or ControlKind.LogicalKey or ControlKind.PointerButton or ControlKind.GamepadButton;

    private static float ValueOf(InputControl control, in ControlSlice slice) =>
        control.Kind is ControlKind.WheelX or ControlKind.WheelY or ControlKind.PointerDeltaX or ControlKind.PointerDeltaY ? slice.Delta : slice.Level;

    private static bool Is2D(Binding binding) => binding.Shape is BindingShape.Pair or BindingShape.Composite;

    private ActionValue[] Current() => _service.InFixedUpdate ? _tick : _frame;

    private ref ActionValue Value(int action, int player)
    {
        if ((uint)player >= (uint)_players)
        {
            throw new ArgumentOutOfRangeException(nameof(player), player, "The Action State has no entry for that player.");
        }

        if ((uint)action >= (uint)_catalog.Count)
        {
            throw new ArgumentOutOfRangeException(nameof(action), action, "The Action handle is not from this Action State's catalog.");
        }

        return ref Current()[(player * _catalog.Count) + action];
    }

    private int InjectionIndex(int action, int player, ActionKind kind)
    {
        if ((uint)player >= (uint)_players)
        {
            throw new ArgumentOutOfRangeException(nameof(player), player, "The Action State has no entry for that player.");
        }

        if ((uint)action >= (uint)_catalog.Count)
        {
            throw new ArgumentOutOfRangeException(nameof(action), action, "The Action handle is not from this Action State's catalog.");
        }

        if (_catalog.Actions[action].Kind != kind)
        {
            throw new ArgumentException($"The Action {_catalog.Actions[action].FullName} is a {_catalog.Actions[action].Kind} Action, not a {kind} one.", nameof(action));
        }

        return (player * _catalog.Count) + action;
    }

    private void RequireAction(string fullName)
    {
        ArgumentNullException.ThrowIfNull(fullName);
        if (_catalog.Find(fullName) is null)
        {
            throw new ArgumentException($"The Action {fullName} is not declared.", nameof(fullName));
        }
    }

    private void Request(MapRequestKind kind, string map, bool flag)
    {
        ArgumentNullException.ThrowIfNull(map);
        if (_catalog.IndexOfMap(map) < 0)
        {
            throw new ArgumentException($"There is no Action Map called '{map}'.", nameof(map));
        }

        _requests.Add(new MapRequest(kind, _catalog.IndexOfMap(map), flag));
    }

    private void ApplyRequests()
    {
        foreach (var request in _requests)
        {
            var at = _stack.FindIndex(e => e.Map == request.Map);
            switch (request.Kind)
            {
                case MapRequestKind.Push:
                    if (at >= 0)
                    {
                        _stack.RemoveAt(at);
                    }

                    _stack.Add(new StackEntry(request.Map, request.Flag, true));
                    break;
                case MapRequestKind.Pop:
                    if (at >= 0)
                    {
                        _stack.RemoveAt(at);
                    }

                    break;
                default:
                    if (at >= 0)
                    {
                        _stack[at] = _stack[at] with { Enabled = request.Flag };
                    }
                    else if (request.Flag)
                    {
                        _stack.Add(new StackEntry(request.Map, false, true));
                    }

                    break;
            }
        }

        _requests.Clear();
    }

    /// <summary>Walks the stack from the top, listing the Bindings that can be read: the maps that are enabled, minus the controls an exclusive map above has taken.</summary>
    private void BuildVisible()
    {
        _visible.Clear();
        _hidden.Clear();
        for (var s = _stack.Count - 1; s >= 0; s--)
        {
            var entry = _stack[s];
            if (!entry.Enabled)
            {
                continue;
            }

            var taken = entry.Exclusive ? new List<long>() : null;
            foreach (var action in _mapActions[entry.Map])
            {
                foreach (var binding in _effective[action])
                {
                    if (taken is not null)
                    {
                        foreach (var control in binding.Controls)
                        {
                            taken.Add(control.Identity);
                        }

                        foreach (var control in binding.Modifiers)
                        {
                            taken.Add(control.Identity);
                        }
                    }

                    if (!UsesHidden(binding))
                    {
                        _visible.Add((action, binding));
                    }
                }
            }

            if (taken is not null)
            {
                foreach (var identity in taken)
                {
                    _hidden.Add(identity);
                }
            }
        }
    }

    private bool UsesHidden(Binding binding)
    {
        if (_hidden.Count == 0)
        {
            return false;
        }

        foreach (var control in binding.Controls)
        {
            if (_hidden.Contains(control.Identity))
            {
                return true;
            }
        }

        foreach (var control in binding.Modifiers)
        {
            if (_hidden.Contains(control.Identity))
            {
                return true;
            }
        }

        return false;
    }

    private ControlSlice Read(InputSnapshot snapshot, LocalPlayer? player, InputControl control)
    {
        if (player is null)
        {
            return default;
        }

        if (control.Kind is ControlKind.GamepadButton or ControlKind.GamepadAxis)
        {
            var best = default(ControlSlice);
            foreach (var pad in player.PadSlots)
            {
                if (!pad.Connected)
                {
                    continue;
                }

                var slice = snapshot.Slice(new ControlKey(InputDevice.Gamepad(pad.Id), control));
                best.Presses += slice.Presses;
                best.Releases += slice.Releases;
                if (Math.Abs(slice.Level) > Math.Abs(best.Level))
                {
                    best.Level = slice.Level;
                }
            }

            return best;
        }

        return player.HasKeyboardMouse ? snapshot.Slice(new ControlKey(InputDevice.KeyboardMouse, control)) : default;
    }

    private bool ModifiersActive(Binding binding, InputSnapshot snapshot, LocalPlayer? player)
    {
        foreach (var modifier in binding.Modifiers)
        {
            var slice = Read(snapshot, player, modifier);
            if (slice.Level == 0f && slice.Presses == 0 && slice.Releases == 0)
            {
                return false;
            }
        }

        return true;
    }

    private void Evaluate(InputSnapshot snapshot, ActionValue[] values, bool[] previous, bool tickView)
    {
        var count = _catalog.Count;
        var threshold = _service.Options.ButtonThreshold;
        BuildVisible();
        for (var p = 0; p < _players; p++)
        {
            var player = p < _service.PlayerCount ? _service.Players[p] : null;
            Array.Clear(_bx);
            Array.Clear(_by);
            Array.Clear(_best);
            Array.Clear(_held);
            Array.Clear(_pressEdge);
            Array.Clear(_releaseEdge);
            Array.Clear(_steady);

            _chord.Clear();
            foreach (var (_, binding) in _visible)
            {
                if (binding.Shape == BindingShape.Control && binding.Modifiers.Count > 0 && ModifiersActive(binding, snapshot, player))
                {
                    var identity = binding.Controls[0].Identity;
                    _chord[identity] = Math.Max(_chord.GetValueOrDefault(identity), binding.Modifiers.Count);
                }
            }

            foreach (var (action, binding) in _visible)
            {
                if (binding.Shape == BindingShape.Control && _chord.TryGetValue(binding.Controls[0].Identity, out var most) && binding.Modifiers.Count < most)
                {
                    continue;
                }

                Eval(binding, snapshot, player, out var x, out var y, out var pressed, out var released, out var steady);
                switch (_catalog.Actions[action].Kind)
                {
                    case ActionKind.Button:
                        var magnitude = Is2D(binding) ? MathF.Sqrt((x * x) + (y * y)) : x;
                        _held[action] |= magnitude >= threshold;
                        _pressEdge[action] |= pressed;
                        _releaseEdge[action] |= released;
                        _steady[action] |= steady;
                        break;
                    case ActionKind.Axis1D:
                        if (Math.Abs(x) > Math.Abs(_bx[action]))
                        {
                            _bx[action] = x;
                        }

                        break;
                    default:
                        var length = (x * x) + (y * y);
                        if (length > _best[action])
                        {
                            _best[action] = length;
                            _bx[action] = x;
                            _by[action] = y;
                        }

                        break;
                }
            }

            for (var a = 0; a < count; a++)
            {
                var index = (p * count) + a;
                var injection = _injections[index];
                var held = _held[a];
                var pressEdge = _pressEdge[a];
                var releaseEdge = _releaseEdge[a];
                if (_steady[a])
                {
                    pressEdge = false;
                    releaseEdge = false;
                }

                var x = _bx[a];
                var y = _by[a];
                if (injection.Active)
                {
                    switch (_catalog.Actions[a].Kind)
                    {
                        case ActionKind.Button:
                            if (injection.Held)
                            {
                                // Held on from outside the whole time: what the devices do on top of that is no new press or release.
                                pressEdge = false;
                                releaseEdge = false;
                            }

                            held |= injection.Held;
                            pressEdge |=tickView ? injection.TickPressed : injection.FramePressed;
                            releaseEdge |= tickView ? injection.TickReleased : injection.FrameReleased;
                            break;
                        case ActionKind.Axis1D:
                            if (Math.Abs(injection.X) > Math.Abs(x))
                            {
                                x = injection.X;
                            }

                            break;
                        default:
                            if ((injection.X * injection.X) + (injection.Y * injection.Y) > (x * x) + (y * y))
                            {
                                x = injection.X;
                                y = injection.Y;
                            }

                            break;
                    }
                }

                ref var value = ref values[index];
                var wasHeld = previous[index];
                value.X = x;
                value.Y = y;
                value.Held = held;
                value.Pressed = pressEdge || (held && !wasHeld);
                value.Released = releaseEdge || (!held && wasHeld);
                value.HeldTicks = tickView ? (held ? value.HeldTicks + 1 : 0) : _tick[index].HeldTicks;
            }
        }
    }

    private void Eval(Binding binding, InputSnapshot snapshot, LocalPlayer? player, out float x, out float y, out bool pressed, out bool released, out bool steady)
    {
        x = 0f;
        y = 0f;
        pressed = false;
        released = false;
        steady = false;
        var controls = binding.Controls;
        switch (binding.Shape)
        {
            case BindingShape.Control:
                if (!ModifiersActive(binding, snapshot, player))
                {
                    return;
                }

                var slice = Read(snapshot, player, controls[0]);
                x = ValueOf(controls[0], slice);
                if (IsButton(controls[0]))
                {
                    pressed = slice.Presses > 0;
                    released = slice.Releases > 0;
                    steady = slice.Level > 0f && !pressed && !released;
                }

                break;
            case BindingShape.Axis:
                x = Level(snapshot, player, controls[1]) - Level(snapshot, player, controls[0]);
                break;
            case BindingShape.Pair:
                x = Level(snapshot, player, controls[0]);
                y = Level(snapshot, player, controls[1]);
                break;
            default:
                y = Level(snapshot, player, controls[0]) - Level(snapshot, player, controls[1]);
                x = Level(snapshot, player, controls[3]) - Level(snapshot, player, controls[2]);
                break;
        }

        var twoD = Is2D(binding);
        foreach (var processor in binding.Processors)
        {
            Process(processor, twoD, ref x, ref y);
        }
    }

    private float Level(InputSnapshot snapshot, LocalPlayer? player, InputControl control) => ValueOf(control, Read(snapshot, player, control));

    private static void Process(BindingProcessor processor, bool twoD, ref float x, ref float y)
    {
        switch (processor.Kind)
        {
            case ProcessorKind.Deadzone:
                var span = processor.Second - processor.First;
                if (twoD)
                {
                    var length = MathF.Sqrt((x * x) + (y * y));
                    if (length < processor.First || length == 0f)
                    {
                        x = 0f;
                        y = 0f;
                    }
                    else
                    {
                        var scaled = MathF.Min(1f, (length - processor.First) / span) / length;
                        x *= scaled;
                        y *= scaled;
                    }
                }
                else
                {
                    var magnitude = Math.Abs(x);
                    x = magnitude < processor.First ? 0f : MathF.CopySign(MathF.Min(1f, (magnitude - processor.First) / span), x);
                }

                break;
            case ProcessorKind.Scale:
                x *= processor.First;
                if (twoD)
                {
                    y *= processor.Second;
                }

                break;
            case ProcessorKind.Invert:
                x = -x;
                y = -y;
                break;
            case ProcessorKind.InvertX:
                x = -x;
                break;
            case ProcessorKind.InvertY:
                y = -y;
                break;
            default:
                if (twoD)
                {
                    var length = MathF.Sqrt((x * x) + (y * y));
                    if (length > 0f)
                    {
                        x /= length;
                        y /= length;
                    }
                }
                else
                {
                    x = x > 0f ? 1f : x < 0f ? -1f : 0f;
                }

                break;
        }
    }

    private readonly record struct StackEntry(int Map, bool Exclusive, bool Enabled);

    private enum MapRequestKind
    {
        Push,
        Pop,
        Enable,
    }

    private readonly record struct MapRequest(MapRequestKind Kind, int Map, bool Flag);
}

/// <summary>Another Binding that already reads the control a rebind captured, reported so the game can swap, clear or refuse; the Input Service never resolves it.</summary>
[UnstableApi]
public readonly struct BindingConflict : IEquatable<BindingConflict>
{
    /// <summary>Creates a conflict.</summary>
    public BindingConflict(string action, string bindingId)
    {
        Action = action;
        BindingId = bindingId;
    }

    /// <summary>The full name of the Action whose Binding conflicts.</summary>
    public string Action { get; }

    /// <summary>The id of the conflicting Binding.</summary>
    public string BindingId { get; }

    /// <inheritdoc />
    public bool Equals(BindingConflict other) => string.Equals(Action, other.Action, StringComparison.Ordinal) && string.Equals(BindingId, other.BindingId, StringComparison.Ordinal);

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is BindingConflict other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(Action, BindingId);

    /// <summary>True when both name the same Binding.</summary>
    public static bool operator ==(BindingConflict left, BindingConflict right) => left.Equals(right);

    /// <summary>True when they name different Bindings.</summary>
    public static bool operator !=(BindingConflict left, BindingConflict right) => !left.Equals(right);

    /// <inheritdoc />
    public override string ToString() => Action + "/" + BindingId;
}

/// <summary>How a rebind capture ended: the control the player pressed (with the modifiers held), or a cancel, and the Bindings that already use the control (ADR 0031).</summary>
[UnstableApi]
public sealed class RebindResult
{
    internal RebindResult(int player, string action, string bindingId, string? part, bool captured, InputControl control, IReadOnlyList<InputControl> modifiers, IReadOnlyList<BindingConflict> conflicts)
    {
        Player = player;
        Action = action;
        BindingId = bindingId;
        Part = part;
        Captured = captured;
        Control = control;
        Modifiers = modifiers;
        Conflicts = conflicts;
    }

    /// <summary>The Local Player whose input was captured.</summary>
    public int Player { get; }

    /// <summary>The full name of the Action being rebound.</summary>
    public string Action { get; }

    /// <summary>The id of the Binding being rebound.</summary>
    public string BindingId { get; }

    /// <summary>The part of the Binding being rebound, or null for a single-control Binding.</summary>
    public string? Part { get; }

    /// <summary>True when a control was captured (<c>RebindCaptured</c>); false when the player cancelled (<c>RebindCancelled</c>).</summary>
    public bool Captured { get; }

    /// <summary>The captured control; meaningless when cancelled.</summary>
    public InputControl Control { get; }

    /// <summary>The modifier keys that were held, which make the new Binding a chord.</summary>
    public IReadOnlyList<InputControl> Modifiers { get; }

    /// <summary>The other Bindings of the Action Map that read the same control, left for the game to resolve.</summary>
    public IReadOnlyList<BindingConflict> Conflicts { get; }
}
