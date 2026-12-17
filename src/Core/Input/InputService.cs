using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Text;
using DotNetGE.Ecs;
using DotNetGE.Hosting;
using DotNetGE.Systems;

namespace DotNetGE.Input;

/// <summary>Decides whether the GUI takes a press (ADR 0031). Called during the Input Phase, once per press, with the control, the device and, for a pointer press, where the pointer is.</summary>
/// <param name="press">The press; its <see cref="RoutedEvent.X"/> and <see cref="RoutedEvent.Y"/> are the pointer's position.</param>
/// <returns>True to consume the press: the game then sees neither it nor its release.</returns>
[UnstableApi]
public delegate bool InputConsumer(in RoutedEvent press);

/// <summary>What happened to a device's assignment.</summary>
[UnstableApi]
public enum PlayerChangeKind
{
    /// <summary>A device was given to the player's slot.</summary>
    Joined = 1,

    /// <summary>A device was taken from the player's slot.</summary>
    Left = 2,

    /// <summary>The player's gamepad went away; the slot keeps it.</summary>
    Disconnected = 3,

    /// <summary>The player's gamepad came back and took its slot again.</summary>
    Reconnected = 4,
}

/// <summary>One change in the assignment of devices to Local Players in a Frame: for a lobby, a "player 2 joined" prompt, or a "reconnect your controller" pause.</summary>
[UnstableApi]
public readonly struct PlayerChange
{
    /// <summary>Creates a change.</summary>
    public PlayerChange(PlayerChangeKind kind, int player, InputDevice device, long timestampTicks)
    {
        Kind = kind;
        Player = player;
        Device = device;
        TimestampTicks = timestampTicks;
    }

    /// <summary>What happened.</summary>
    public PlayerChangeKind Kind { get; }

    /// <summary>The Local Player's index.</summary>
    public int Player { get; }

    /// <summary>The device.</summary>
    public InputDevice Device { get; }

    /// <summary>When, on the Platform Layer's clock, in <see cref="TimeSpan.Ticks"/>.</summary>
    public long TimestampTicks { get; }
}

/// <summary>One Local Player slot (ADR 0031): the devices it owns and what it used last.</summary>
[UnstableApi]
public sealed class LocalPlayer
{
    internal LocalPlayer(int index)
    {
        Index = index;
    }

    /// <summary>The slot's index, from zero.</summary>
    public int Index { get; }

    /// <summary>True when the player owns the keyboard and the pointer.</summary>
    public bool HasKeyboardMouse { get; internal set; }

    /// <summary>True when the player owns the touch screen.</summary>
    public bool HasTouch { get; internal set; }

    /// <summary>The kind of device the player last pressed a button or pushed a stick on, which decides the prompt glyphs the game shows.</summary>
    public DeviceKind LastUsedDevice { get; internal set; }

    /// <summary>The ids of the player's gamepads that are connected now.</summary>
    public IReadOnlyList<int> Gamepads
    {
        get
        {
            var ids = new List<int>();
            foreach (var slot in PadSlots)
            {
                if (slot.Connected)
                {
                    ids.Add(slot.Id);
                }
            }

            return ids;
        }
    }

    /// <summary>True when the player has a gamepad that is disconnected; its slot waits for it.</summary>
    public bool HasDisconnectedGamepad
    {
        get
        {
            foreach (var slot in PadSlots)
            {
                if (!slot.Connected)
                {
                    return true;
                }
            }

            return false;
        }
    }

    internal List<PadSlot> PadSlots { get; } = [];
}

internal sealed class PadSlot
{
    public int Id;
    public int Identity;
    public bool Connected;
}

/// <summary>
/// The Input Service (ADR 0031): it turns each Frame's Input Batch into what Systems read. At the start of a Frame's Input Phase it routes every event (assigning devices to
/// Local Players, applying consumption, making up the releases a lost focus or a disconnected gamepad owes), splits the result across the Fixed Updates the Frame runs
/// by the events' timestamps, and freezes an Input Snapshot for each tick and one for the Frame. It also recognises Gestures, evaluates Bindings into the
/// <see cref="ActionStates"/> of each registered World, and does rebinding, rumble and pointer lock. Reached as <see cref="Game.Input"/>; it is in the Game's Services.
/// </summary>
[UnstableApi]
[Service]
public sealed class InputService
{
    private readonly PlatformService _platform;
    private readonly IReadOnlyList<World> _worlds;
    private readonly LocalPlayer[] _players;
    private readonly List<ActionStates> _stateList = [];
    private readonly Dictionary<World, ActionStates> _states = [];
    private readonly GestureSettings _gestureSettings = new();
    private readonly GestureRecognizer _gestures;
    private readonly List<GestureEvent> _gestureEvents = [];
    private readonly List<PlayerChange> _playerChanges = [];
    private readonly List<RebindResult> _rebindResults = [];
    private readonly ControlTimeline _frameTimeline = new();
    private readonly ControlTimeline _tickTimeline = new();
    private readonly List<RoutedEvent> _carry = [];
    private readonly Dictionary<ControlKey, Owner> _owners = [];
    private readonly Dictionary<ControlKey, float> _axes = [];
    private readonly Dictionary<ControlKey, float> _rawAxes = [];
    private readonly Dictionary<int, int> _logicalOf = [];
    private readonly Dictionary<int, int> _connectedPads = [];
    private readonly Dictionary<int, RebindSession> _rebinds = [];
    private readonly List<RebindRequest> _rebindRequests = [];
    private readonly List<Action<BindingOverrides>> _editsBeforeLoad = [];
    private List<RoutedEvent>[] _buckets = [];
    private BindingOverrides _overrides = new();
    private InputSnapshot _frameSnapshot = InputSnapshot.Empty;
    private InputSnapshot _tickSnapshot = InputSnapshot.Empty;
    private Phase _phase = Phase.Startup;
    private int _overridesRead;
    private bool _overridesLoaded;
    private bool _savePending;
    private long _now;
    private long _previous;
    private long _accumulatorBefore;
    private long _owed;
    private int _hz = 1;
    private int _run;
    private int _pointerX;
    private int _pointerY;
    private bool _havePointer;
    private bool _pointerLocked;
    private bool _suspended;

    internal InputService(PlatformService platform, IReadOnlyList<World> worlds, InputOptions options)
    {
        _platform = platform;
        _worlds = worlds;
        Options = options;
        _players = new LocalPlayer[options.MaxLocalPlayers];
        for (var i = 0; i < _players.Length; i++)
        {
            _players[i] = new LocalPlayer(i);
        }

        if (!options.JoinByPress)
        {
            _players[0].HasKeyboardMouse = true;
            _players[0].HasTouch = true;
        }

        _gestures = new GestureRecognizer(_gestureSettings, _gestureEvents);
    }

    private enum Owner : byte
    {
        None = 0,
        Game = 1,
        Consumed = 2,
    }

    /// <summary>The options the Game was created with.</summary>
    public InputOptions Options { get; }

    /// <summary>The Local Player slots, from zero.</summary>
    public IReadOnlyList<LocalPlayer> Players => _players;

    /// <summary>The number of Local Player slots, <see cref="InputOptions.MaxLocalPlayers"/>.</summary>
    public int PlayerCount => _players.Length;

    /// <summary>
    /// The Input Snapshot of the Phase that is running: the tick's during a Fixed Update, the Frame's in every other Phase. Reads are replay-identical, in every Phase,
    /// and are neither predicted nor replicated (ADR 0031).
    /// </summary>
    public InputSnapshot Snapshot => InFixedUpdate ? _tickSnapshot : _frameSnapshot;

    /// <summary>The snapshot of the Frame: the level at its end, the edges over all of it and its events, whatever Phase is running.</summary>
    public InputSnapshot FrameSnapshot => _frameSnapshot;

    /// <summary>The snapshot of the Fixed Update being run (the last one run, outside a Fixed Update).</summary>
    public InputSnapshot TickSnapshot => _tickSnapshot;

    /// <summary>The Gesture thresholds. They take effect at once; distances are in millimetres of the physical display.</summary>
    public GestureSettings Gestures => _gestureSettings;

    /// <summary>The Gestures recognised in this Frame's Input Phase, in order; replaced every Frame.</summary>
    public IReadOnlyList<GestureEvent> GestureEvents => _gestureEvents;

    /// <summary>The changes in device assignment seen in this Frame's Input Phase, in order; replaced every Frame.</summary>
    public IReadOnlyList<PlayerChange> PlayerChanges => _playerChanges;

    /// <summary>The rebind captures that finished in this Frame's Input Phase, in order; replaced every Frame.</summary>
    public IReadOnlyList<RebindResult> RebindResults => _rebindResults;

    /// <summary>Set by the GUI to take presses before the game sees them; it hit-tests against the previous Frame's layout (ADR 0012). Null means nothing is consumed.</summary>
    public InputConsumer? GuiConsumer { get; set; }

    /// <summary>Looks at the whole Batch before the Game does and marks the events the GUI takes, in an overlay (ADR 0012, ADR 0031). Null means the GUI takes nothing this way.</summary>
    [UnstableApi]
    public InputRouter? GuiRouter { get; set; }

    private readonly InputConsumption _consumption = new();
    private bool _eventConsumed;

    /// <summary>Set by the GUI while the pointer is over one of its elements. The Service only carries it: the game reads it to decide whether a click is its own.</summary>
    public bool PointerOverGui { get; set; }

    /// <summary>Set by the GUI while it has captured the pointer (a drag in a slider): pointer motion and the wheel are then consumed.</summary>
    public bool PointerCaptured { get; set; }

    /// <summary>True when the platform has locked the pointer (it answered <see cref="SetPointerLock"/>): the pointer table then reports deltas only.</summary>
    public bool PointerLocked => _pointerLocked;

    /// <summary>The Binding Overrides in force: those read from Storage, with the changes made since.</summary>
    public BindingOverrides Overrides => _overrides;

    /// <summary>True once the Binding Overrides document has been read (or found missing or damaged); until then the defaults are in force.</summary>
    public bool OverridesLoaded => _overridesLoaded;

    /// <summary>Why the stored Binding Overrides could not be used, or null.</summary>
    public string? OverridesError { get; private set; }

    internal bool InFixedUpdate => _phase == Phase.FixedUpdate;

    /// <summary>
    /// Registers the Actions of <paramref name="world"/> and returns its Action State. Systems of that World read their Actions from it. The Binding Overrides are read
    /// from Storage in the next Frame; the defaults are in force until they arrive.
    /// </summary>
    /// <param name="world">A World of this Game.</param>
    /// <param name="actions">The Actions (for generated Actions, <c>GeneratedActions.All</c>).</param>
    /// <param name="defaults">The default Bindings, checked against the Actions here.</param>
    /// <param name="players">How many players the state has entries for; at least <see cref="PlayerCount"/> (the default). More are for remote players.</param>
    /// <exception cref="ArgumentException">The World is not the Game's, is already registered, or the Bindings name an Action that is not declared.</exception>
    public ActionStates Register(World world, IEnumerable<ActionDescriptor> actions, BindingSet defaults, int? players = null) =>
        Register(world, new ActionCatalog(actions ?? throw new ArgumentNullException(nameof(actions))), defaults, players);

    /// <summary>Registers the Actions of <paramref name="world"/> from a ready catalog; see <see cref="Register(World, IEnumerable{ActionDescriptor}, BindingSet, int?)"/>.</summary>
    public ActionStates Register(World world, ActionCatalog catalog, BindingSet defaults, int? players = null)
    {
        ArgumentNullException.ThrowIfNull(world);
        ArgumentNullException.ThrowIfNull(catalog);
        ArgumentNullException.ThrowIfNull(defaults);
        var owned = false;
        foreach (var candidate in _worlds)
        {
            owned |= ReferenceEquals(candidate, world);
        }

        if (!owned)
        {
            throw new ArgumentException("The World does not belong to this Game.", nameof(world));
        }

        if (_states.ContainsKey(world))
        {
            throw new ArgumentException("The World has registered its Actions already.", nameof(world));
        }

        var count = players ?? PlayerCount;
        ArgumentOutOfRangeException.ThrowIfLessThan(count, PlayerCount);
        var unknown = new List<string>();
        foreach (var name in defaults.Actions)
        {
            if (catalog.Find(name) is null)
            {
                unknown.Add(name);
            }
        }

        if (unknown.Count > 0)
        {
            throw new ArgumentException("The bindings name Actions that are not declared: " + string.Join(", ", unknown) + ".", nameof(defaults));
        }

        var states = new ActionStates(this, catalog, defaults, count);
        _states[world] = states;
        _stateList.Add(states);
        world.AttachState(ActionStates.StateName, states);
        return states;
    }

    /// <summary>Hands the Action State of <paramref name="from"/> to <paramref name="to"/> when Reload replaced the World (ADR 0004). A World that registered nothing needs nothing.</summary>
    internal void Rebind(World from, World to)
    {
        if (_states.Remove(from, out var states))
        {
            _states[to] = states;
            from.DetachState(ActionStates.StateName);
            to.AttachState(ActionStates.StateName, states);
        }
    }

    /// <summary>The Action State <paramref name="world"/> registered.</summary>
    /// <exception cref="InvalidOperationException">The World has not registered its Actions.</exception>
    public ActionStates StatesOf(World world)
    {
        ArgumentNullException.ThrowIfNull(world);
        return _states.TryGetValue(world, out var states) ? states : throw new InvalidOperationException("The World has not registered its Actions with the Input Service.");
    }

    /// <summary>The Action State <paramref name="world"/> registered, or null.</summary>
    internal ActionStates? FindStatesOf(World world) => _states.GetValueOrDefault(world);

    /// <summary>The Local Player that owns <paramref name="device"/>, or -1.</summary>
    public int PlayerOf(InputDevice device)
    {
        foreach (var player in _players)
        {
            switch (device.Kind)
            {
                case DeviceKind.KeyboardMouse when player.HasKeyboardMouse:
                case DeviceKind.Touch when player.HasTouch:
                    return player.Index;
                case DeviceKind.Gamepad:
                    foreach (var slot in player.PadSlots)
                    {
                        if (slot.Connected && slot.Id == device.Id)
                        {
                            return player.Index;
                        }
                    }

                    break;
            }
        }

        return -1;
    }

    /// <summary>Gives <paramref name="device"/> to the Local Player <paramref name="player"/>, taking it from whoever had it. A gamepad must be connected.</summary>
    /// <exception cref="ArgumentOutOfRangeException">There is no such Local Player.</exception>
    /// <exception cref="ArgumentException">The gamepad is not connected.</exception>
    public void AssignDevice(int player, InputDevice device)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(player);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(player, _players.Length);
        if (device.Kind == DeviceKind.Gamepad && !_connectedPads.ContainsKey(device.Id))
        {
            throw new ArgumentException("The gamepad is not connected.", nameof(device));
        }

        if (PlayerOf(device) == player)
        {
            return;
        }

        ReleaseDevice(device);
        var target = _players[player];
        switch (device.Kind)
        {
            case DeviceKind.KeyboardMouse:
                target.HasKeyboardMouse = true;
                break;
            case DeviceKind.Touch:
                target.HasTouch = true;
                break;
            default:
                target.PadSlots.Add(new PadSlot { Id = device.Id, Identity = _connectedPads[device.Id], Connected = true });
                break;
        }

        _playerChanges.Add(new PlayerChange(PlayerChangeKind.Joined, player, device, _now));
    }

    /// <summary>Takes <paramref name="device"/> from its Local Player. Whatever it held is released.</summary>
    /// <returns>True when it had an owner.</returns>
    public bool ReleaseDevice(InputDevice device)
    {
        var player = PlayerOf(device);
        if (player < 0)
        {
            return false;
        }

        ReleaseDeviceControls(device, _now);
        var slot = _players[player];
        switch (device.Kind)
        {
            case DeviceKind.KeyboardMouse:
                slot.HasKeyboardMouse = false;
                break;
            case DeviceKind.Touch:
                slot.HasTouch = false;
                break;
            default:
                slot.PadSlots.RemoveAll(s => s.Connected && s.Id == device.Id);
                break;
        }

        _playerChanges.Add(new PlayerChange(PlayerChangeKind.Left, player, device, _now));
        return true;
    }

    /// <summary>
    /// Starts a rebind for <paramref name="player"/>: recorded now, it takes effect at the start of the next Frame's Input Phase. The Service then consumes all of that
    /// player's input until a press of a control that is not a modifier key (the modifiers held with it make a chord) or the cancel control, and answers with a
    /// <see cref="RebindResult"/> in <see cref="RebindResults"/>.
    /// </summary>
    /// <param name="player">The Local Player.</param>
    /// <param name="action">The Action's full name, <c>Map.Action</c>.</param>
    /// <param name="bindingId">The id of the Binding to change.</param>
    /// <param name="part">The part of the Binding to replace (see <see cref="Binding.Parts"/>); null for a single-control Binding.</param>
    /// <exception cref="ArgumentException">No registered World has that Action, the Action has no such Binding or the Binding no such part.</exception>
    public void BeginRebind(int player, string action, string bindingId, string? part = null)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(player);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(player, _players.Length);
        ArgumentNullException.ThrowIfNull(action);
        ArgumentNullException.ThrowIfNull(bindingId);
        Binding? found = null;
        foreach (var states in _stateList)
        {
            if (!states.Has(action))
            {
                continue;
            }

            foreach (var binding in states.BindingsOf(action))
            {
                if (string.Equals(binding.Id, bindingId, StringComparison.Ordinal))
                {
                    found = binding;
                }
            }
        }

        if (found is null)
        {
            throw new ArgumentException($"No registered World has an Action {action} with a Binding '{bindingId}'.", nameof(bindingId));
        }

        if (part is null ? found.Shape != BindingShape.Control : Array.IndexOf([.. found.Parts], part) < 0)
        {
            throw new ArgumentException($"The Binding '{bindingId}' has no part '{part}'; its parts are {string.Join(", ", found.Parts)}.", nameof(part));
        }

        _rebindRequests.Add(new RebindRequest(player, action, bindingId, part, false));
    }

    /// <summary>Cancels the rebind of <paramref name="player"/> at the start of the next Frame's Input Phase; a <see cref="RebindResult"/> with <see cref="RebindResult.Captured"/> false follows.</summary>
    public void CancelRebind(int player)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(player);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(player, _players.Length);
        _rebindRequests.Add(new RebindRequest(player, string.Empty, string.Empty, null, true));
    }

    /// <summary>True while a rebind is capturing the input of <paramref name="player"/>.</summary>
    public bool IsRebinding(int player) => _rebinds.ContainsKey(player);

    /// <summary>
    /// Asks the platform to rumble the gamepads of <paramref name="player"/> (ADR 0031). A recorded Platform Command; rumble is cosmetic, so a layer that cannot do it
    /// ignores it, and a Prediction re-run drops it. Strengths are 0 to 1.
    /// </summary>
    /// <param name="player">The Local Player.</param>
    /// <param name="low">The low-frequency (heavy) motor's strength.</param>
    /// <param name="high">The high-frequency (light) motor's strength.</param>
    /// <param name="duration">How long; zero stops the rumble.</param>
    public void Rumble(int player, float low, float high, TimeSpan duration)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(player);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(player, _players.Length);
        if (SystemContext.IsReRun)
        {
            return;
        }

        var milliseconds = (uint)Math.Clamp(duration.TotalMilliseconds, 0.0, uint.MaxValue);
        foreach (var slot in _players[player].PadSlots)
        {
            if (!slot.Connected)
            {
                continue;
            }

            var data = new byte[8];
            BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(0, 2), Strength(low));
            BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(2, 2), Strength(high));
            BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(4, 4), milliseconds);
            _platform.Issue(new PlatformCommand(PlatformCommandKind.Rumble, null, StorageArea.UserData, slot.Id, data));
        }
    }

    /// <summary>Stops the rumble of the gamepads of <paramref name="player"/>.</summary>
    public void StopRumble(int player) => Rumble(player, 0f, 0f, TimeSpan.Zero);

    /// <summary>
    /// Asks the platform to lock the pointer (hide it and report relative motion) or release it. A recorded Platform Command; the answer arrives as an event in a
    /// later Input Batch, after which <see cref="PointerLocked"/> is true and the pointer table reports deltas only.
    /// </summary>
    public void SetPointerLock(bool locked)
    {
        if (SystemContext.IsReRun)
        {
            return;
        }

        _platform.Issue(new PlatformCommand(PlatformCommandKind.PointerLock, null, StorageArea.UserData, locked ? 1 : 0));
    }

    internal void SetOverride(string action, Binding binding)
    {
        EditOverrides(overrides => overrides.Set(action, binding));
    }

    internal bool RemoveOverride(string action, string id)
    {
        var had = _overrides.Find(action, id) is not null;
        EditOverrides(overrides => overrides.Remove(action, id));
        return had;
    }

    internal void ClearOverrides() => EditOverrides(overrides => overrides.Clear());

    internal void EnterPhase(Phase phase) => _phase = phase;

    /// <summary>Routes a Frame's Input Batch and freezes the Frame's snapshot (the start of the Input Phase).</summary>
    internal void BeginFrame(in FrameRequest request, in InputBatch input, long previousTicks, long accumulatorBefore, int fixedUpdatesPerSecond, long owed, int run)
    {
        _now = request.Timestamp.Ticks;
        _previous = Math.Min(previousTicks, _now);
        _accumulatorBefore = accumulatorBefore;
        _hz = fixedUpdatesPerSecond;
        _owed = owed;
        _run = run;
        _gestureEvents.Clear();
        _playerChanges.Clear();
        _rebindResults.Clear();
        _gestures.Dpi = request.Surface.PhysicalDpi > 0f ? request.Surface.PhysicalDpi : GestureSettings.FallbackPhysicalDpi;
        ApplyRebindRequests();
        if (_stateList.Count > 0 && _overridesRead == 0)
        {
            _overridesRead = _platform.ReadStorage(StorageArea.UserData, Options.OverridesName);
        }

        if (_buckets.Length < run + 1)
        {
            Array.Resize(ref _buckets, run + 1);
        }

        for (var i = 0; i <= run; i++)
        {
            _buckets[i] ??= [];
        }

        if (run >= 1 && _carry.Count > 0)
        {
            _buckets[1].AddRange(_carry);
            _carry.Clear();
        }

        var events = input.Events.Span;
        _consumption.Reset(events.Length);
        GuiRouter?.Invoke(in input, _consumption);
        for (var i = 0; i < events.Length; i++)
        {
            _eventConsumed = _consumption.IsConsumed(i);
            Route(in events[i], in input);
        }

        _eventConsumed = false;

        if (request.Lifecycle == LifecycleState.Suspending)
        {
            if (!_suspended)
            {
                _suspended = true;
                ReleaseAll(_now);
            }
        }
        else
        {
            _suspended = false;
        }

        _gestures.Advance(_now);
        _frameSnapshot = _frameTimeline.Freeze(true, _now);
        foreach (var states in _stateList)
        {
            states.EvaluateFrame(_frameSnapshot, false);
        }
    }

    /// <summary>Freezes the snapshot of tick <paramref name="step"/> (1-based) of the Frame and evaluates every Action State for it.</summary>
    internal void BeginTick(int step)
    {
        var bucket = _buckets[step];
        foreach (var routed in bucket)
        {
            _tickTimeline.Apply(routed);
        }

        bucket.Clear();
        var timestamp = _previous + (((step * TimeSpan.TicksPerSecond) - _accumulatorBefore) / _hz);
        _tickSnapshot = _tickTimeline.Freeze(false, timestamp);
        foreach (var states in _stateList)
        {
            states.EvaluateTick(_tickSnapshot);
        }
    }

    /// <summary>Evaluates the Action States for the Frame after its Fixed Updates, so the Variable Update sees the map stack the ticks left.</summary>
    internal void BeginFrameView()
    {
        foreach (var states in _stateList)
        {
            states.EvaluateFrame(_frameSnapshot, true);
        }
    }

    private static ushort Strength(float value) => (ushort)Math.Round(Math.Clamp(float.IsNaN(value) ? 0f : value, 0f, 1f) * ushort.MaxValue);

    private static bool IsButton(InputControl control) => control.Kind is ControlKind.Key or ControlKind.LogicalKey or ControlKind.PointerButton or ControlKind.GamepadButton;

    private void EditOverrides(Action<BindingOverrides> edit)
    {
        edit(_overrides);
        if (!_overridesLoaded)
        {
            _editsBeforeLoad.Add(edit);
            _savePending = true;
        }
        else
        {
            SaveOverrides();
        }

        foreach (var states in _stateList)
        {
            states.Rebuild();
        }
    }

    private void SaveOverrides() => _platform.WriteStorage(StorageArea.UserData, Options.OverridesName, Encoding.UTF8.GetBytes(_overrides.ToText()));

    private void LoadOverrides(StorageStatus status, ReadOnlySpan<byte> data)
    {
        var loaded = new BindingOverrides();
        if (status == StorageStatus.Ok)
        {
            try
            {
                loaded = BindingOverrides.Parse(Encoding.UTF8.GetString(data));
                OverridesError = null;
            }
            catch (FormatException exception)
            {
                OverridesError = exception.Message;
            }
        }
        else if (status == StorageStatus.Failed)
        {
            OverridesError = "The Binding Overrides could not be read from Storage.";
        }

        foreach (var edit in _editsBeforeLoad)
        {
            edit(loaded);
        }

        _editsBeforeLoad.Clear();
        _overrides = loaded;
        _overridesLoaded = true;
        foreach (var states in _stateList)
        {
            states.Rebuild();
        }

        if (_savePending)
        {
            _savePending = false;
            SaveOverrides();
        }
    }

    private void ApplyRebindRequests()
    {
        foreach (var request in _rebindRequests)
        {
            if (request.Cancel)
            {
                if (_rebinds.Remove(request.Player, out var session))
                {
                    _rebindResults.Add(new RebindResult(request.Player, session.Action, session.BindingId, session.Part, false, default, [], []));
                }
            }
            else
            {
                _rebinds[request.Player] = new RebindSession(request.Action, request.BindingId, request.Part);
            }
        }

        _rebindRequests.Clear();
    }

    private void Emit(in RoutedEvent routed)
    {
        _frameTimeline.Apply(routed);
        var relative = Math.Clamp(routed.TimestampTicks - _previous, 0L, TimeSpan.TicksPerHour);
        var tick = ((relative * _hz) + _accumulatorBefore + TimeSpan.TicksPerSecond - 1) / TimeSpan.TicksPerSecond;
        if (tick < 1)
        {
            tick = 1;
        }

        if (tick > _owed)
        {
            _carry.Add(routed);
        }
        else
        {
            _buckets[(int)Math.Min(tick, _run)].Add(routed);
        }
    }

    private void Route(in InputEvent e, in InputBatch batch)
    {
        var ts = e.TimestampTicks;
        switch (e.Kind)
        {
            case InputEventKind.KeyDown:
                KeyDown(e, ts);
                break;
            case InputEventKind.KeyUp:
                KeyUp(e, ts);
                break;
            case InputEventKind.PointerMove:
                _gestures.Advance(ts);
                if (!_eventConsumed)
                {
                    MovePointer(ts, e.A, e.B);
                }

                break;
            case InputEventKind.PointerDown:
                _gestures.Advance(ts);
                MovePointer(ts, e.B, e.C);
                if (Press(InputDevice.KeyboardMouse, InputControl.PointerButton(e.A + 1), ts, true) == Owner.Game && e.A == 0)
                {
                    _gestures.Down(-1, ts, e.B, e.C);
                }

                break;
            case InputEventKind.PointerUp:
                _gestures.Advance(ts);
                MovePointer(ts, e.B, e.C);
                Release(InputDevice.KeyboardMouse, InputControl.PointerButton(e.A + 1), ts, true);
                if (e.A == 0)
                {
                    _gestures.Up(-1, ts, e.B, e.C, e.D);
                }

                break;
            case InputEventKind.Wheel:
                if (!_eventConsumed && PointerReadable())
                {
                    Wheel(ts, InputControl.WheelX, e.A);
                    Wheel(ts, InputControl.WheelY, e.B);
                }

                break;
            case InputEventKind.PointerDelta:
                if (_pointerLocked && PointerReadable())
                {
                    Delta(ts, InputControl.PointerDeltaX, e.A);
                    Delta(ts, InputControl.PointerDeltaY, e.B);
                }

                break;
            case InputEventKind.PointerLockChanged:
                _pointerLocked = e.A != 0;
                Emit(new RoutedEvent(ts, InputDevice.KeyboardMouse, default, RoutedKind.PointerLock, _pointerLocked ? 1f : 0f));
                break;
            case InputEventKind.FocusLost:
                ReleaseAll(ts);
                break;
            case InputEventKind.GamepadConnected:
                ConnectPad(e.A, e.B, ts);
                break;
            case InputEventKind.GamepadDisconnected:
                DisconnectPad(e.A, ts);
                break;
            case InputEventKind.GamepadButtonDown:
                Press(InputDevice.Gamepad(e.A), InputControl.GamepadButton(e.B), ts, true);
                break;
            case InputEventKind.GamepadButtonUp:
                Release(InputDevice.Gamepad(e.A), InputControl.GamepadButton(e.B), ts, true);
                break;
            case InputEventKind.GamepadAxis:
                Axis(e.A, e.B, e.C, ts);
                break;
            case InputEventKind.TouchDown:
                _gestures.Advance(ts);
                if (Press(InputDevice.Touch, InputControl.PointerButton(e.A), ts, false) == Owner.Game)
                {
                    _gestures.Down(e.A, ts, e.B, e.C);
                }

                break;
            case InputEventKind.TouchMove:
                _gestures.Advance(ts);
                if (_owners.TryGetValue(new ControlKey(InputDevice.Touch, InputControl.PointerButton(e.A)), out var owner) && owner == Owner.Game)
                {
                    _gestures.Move(e.A, ts, e.B, e.C);
                }

                break;
            case InputEventKind.TouchUp:
                _gestures.Advance(ts);
                if (Release(InputDevice.Touch, InputControl.PointerButton(e.A), ts, false))
                {
                    _gestures.Up(e.A, ts, e.B, e.C, e.D);
                }

                break;
            case InputEventKind.TouchCancel:
                _gestures.Advance(ts);
                Release(InputDevice.Touch, InputControl.PointerButton(e.A), ts, false);
                _gestures.Cancel(e.A, ts);
                break;
            case InputEventKind.StorageReadCompleted:
                if (_overridesRead != 0 && e.A == _overridesRead && !_overridesLoaded)
                {
                    LoadOverrides((StorageStatus)e.B, batch.DataOf(in e));
                }

                break;
        }
    }

    private void KeyDown(in InputEvent e, long ts)
    {
        if ((e.D & 1) != 0)
        {
            // A key repeat (ADR 0033 flags bit 0): the key is already down and a repeat is neither a press nor a new key.
            return;
        }

        var owner = Press(InputDevice.KeyboardMouse, InputControl.Key(e.A), ts, true);
        if (owner == Owner.None || e.B == 0)
        {
            return;
        }

        _logicalOf[e.A] = e.B;
        MirrorPress(InputControl.LogicalKey(e.B), ts, owner);
    }

    private void KeyUp(in InputEvent e, long ts)
    {
        Release(InputDevice.KeyboardMouse, InputControl.Key(e.A), ts, true);
        if (_logicalOf.Remove(e.A, out var logical))
        {
            Release(InputDevice.KeyboardMouse, InputControl.LogicalKey(logical), ts, true);
        }
    }

    private void MirrorPress(InputControl control, long ts, Owner owner)
    {
        var key = new ControlKey(InputDevice.KeyboardMouse, control);
        if (_owners.ContainsKey(key))
        {
            return;
        }

        _owners[key] = owner;
        if (owner == Owner.Game)
        {
            Emit(new RoutedEvent(ts, key.Device, control, RoutedKind.Press, 1f, false, _pointerX, _pointerY));
        }
    }

    /// <summary>Decides who takes a press and, when it is the game, emits it. Returns the owner, or <see cref="Owner.None"/> for a press of a control that is down already (a repeat adds no edge).</summary>
    private Owner Press(InputDevice device, InputControl control, long ts, bool emit)
    {
        var key = new ControlKey(device, control);
        if (_owners.ContainsKey(key))
        {
            return Owner.None;
        }

        var owner = DecidePress(device, control, ts);
        _owners[key] = owner;
        if (owner == Owner.Game && emit)
        {
            Emit(new RoutedEvent(ts, device, control, RoutedKind.Press, 1f, false, _pointerX, _pointerY));
            Used(device);
        }

        return owner;
    }

    /// <summary>Ends a press. The game gets the release only when it had the press: a release is never consumed for a control the game holds, and never made up for one it does not.</summary>
    private bool Release(InputDevice device, InputControl control, long ts, bool emit)
    {
        if (!_owners.Remove(new ControlKey(device, control), out var owner) || owner != Owner.Game)
        {
            return false;
        }

        if (emit)
        {
            Emit(new RoutedEvent(ts, device, control, RoutedKind.Release, 0f, false, _pointerX, _pointerY));
        }

        return true;
    }

    private Owner DecidePress(InputDevice device, InputControl control, long ts)
    {
        var player = PlayerOf(device);
        if (player < 0)
        {
            if (Options.JoinByPress && IsButton(control))
            {
                Join(device, ts);
            }

            return Owner.Consumed;
        }

        if (_rebinds.TryGetValue(player, out var session))
        {
            Capture(player, session, device, control);
            return Owner.Consumed;
        }

        if (_eventConsumed)
        {
            return Owner.Consumed;
        }

        if (GuiConsumer is { } gui)
        {
            var probe = new RoutedEvent(ts, device, control, RoutedKind.Press, 1f, false, _pointerX, _pointerY);
            if (gui(in probe))
            {
                return Owner.Consumed;
            }
        }

        return Owner.Game;
    }

    private void Join(InputDevice device, long ts)
    {
        foreach (var player in _players)
        {
            var free = device.Kind switch
            {
                DeviceKind.KeyboardMouse => !player.HasKeyboardMouse,
                DeviceKind.Touch => !player.HasTouch,
                _ => player.PadSlots.Count == 0,
            };
            if (!free)
            {
                continue;
            }

            switch (device.Kind)
            {
                case DeviceKind.KeyboardMouse:
                    player.HasKeyboardMouse = true;
                    break;
                case DeviceKind.Touch:
                    player.HasTouch = true;
                    break;
                default:
                    player.PadSlots.Add(new PadSlot { Id = device.Id, Identity = _connectedPads.GetValueOrDefault(device.Id), Connected = true });
                    break;
            }

            _playerChanges.Add(new PlayerChange(PlayerChangeKind.Joined, player.Index, device, ts));
            return;
        }
    }

    private void Used(InputDevice device)
    {
        var player = PlayerOf(device);
        if (player >= 0 && device.Kind != DeviceKind.Touch)
        {
            _players[player].LastUsedDevice = device.Kind;
        }
    }

    private void Capture(int player, RebindSession session, InputDevice device, InputControl control)
    {
        if (device.Kind == DeviceKind.Touch || control.IsModifier || !IsButton(control))
        {
            return;
        }

        if (control == Options.RebindCancel)
        {
            _rebinds.Remove(player);
            _rebindResults.Add(new RebindResult(player, session.Action, session.BindingId, session.Part, false, control, [], []));
            return;
        }

        CompleteCapture(player, session, control, device.Kind == DeviceKind.KeyboardMouse ? HeldModifiers() : []);
    }

    private void CompleteCapture(int player, RebindSession session, InputControl control, IReadOnlyList<InputControl> modifiers)
    {
        _rebinds.Remove(player);
        var conflicts = new List<BindingConflict>();
        foreach (var states in _stateList)
        {
            if (states.Has(session.Action))
            {
                var found = new List<BindingConflict>();
                states.FindConflicts(session.Action, session.BindingId, control, modifiers, found);
                foreach (var conflict in found)
                {
                    if (!conflicts.Contains(conflict))
                    {
                        conflicts.Add(conflict);
                    }
                }
            }
        }

        _rebindResults.Add(new RebindResult(player, session.Action, session.BindingId, session.Part, true, control, modifiers, conflicts));
    }

    private List<InputControl> HeldModifiers()
    {
        var held = new List<InputControl>();
        foreach (var key in _owners.Keys)
        {
            if (key.Device.Kind == DeviceKind.KeyboardMouse && key.Control.IsModifier)
            {
                held.Add(key.Control);
            }
        }

        held.Sort((a, b) => a.Code.CompareTo(b.Code));
        return held;
    }

    private bool PointerReadable() => PlayerOf(InputDevice.KeyboardMouse) is var player && player >= 0 && !PointerCaptured && !_rebinds.ContainsKey(player);

    private void MovePointer(long ts, int x, int y)
    {
        var player = PlayerOf(InputDevice.KeyboardMouse);
        if (player < 0)
        {
            return;
        }

        var had = _havePointer;
        var dx = x - _pointerX;
        var dy = y - _pointerY;
        if (_pointerLocked)
        {
            return;
        }

        _pointerX = x;
        _pointerY = y;
        _havePointer = true;
        if (PointerCaptured || _rebinds.ContainsKey(player) || (had && dx == 0 && dy == 0))
        {
            return;
        }

        Emit(new RoutedEvent(ts, InputDevice.KeyboardMouse, default, RoutedKind.Move, 0f, false, x, y));
        if (had)
        {
            Delta(ts, InputControl.PointerDeltaX, dx);
            Delta(ts, InputControl.PointerDeltaY, dy);
        }

        _gestures.Move(-1, ts, x, y);
    }

    private void Wheel(long ts, InputControl control, int thousandths)
    {
        if (thousandths != 0)
        {
            Emit(new RoutedEvent(ts, InputDevice.KeyboardMouse, control, RoutedKind.Delta, thousandths / 1000f));
        }
    }

    private void Delta(long ts, InputControl control, int amount)
    {
        if (amount != 0)
        {
            Emit(new RoutedEvent(ts, InputDevice.KeyboardMouse, control, RoutedKind.Delta, amount));
        }
    }

    private void Axis(int pad, int axis, int raw, long ts)
    {
        var device = InputDevice.Gamepad(pad);
        var control = InputControl.GamepadAxis(axis);
        var key = new ControlKey(device, control);
        var value = Math.Clamp(raw / (axis >= 4 ? 32767f : 32768f), -1f, 1f);
        var before = _rawAxes.GetValueOrDefault(key);
        _rawAxes[key] = value;
        var player = PlayerOf(device);
        if (player < 0)
        {
            return;
        }

        if (_rebinds.TryGetValue(player, out var session))
        {
            if (Math.Abs(value) >= 0.5f && Math.Abs(before) < 0.5f)
            {
                CompleteCapture(player, session, control, []);
            }

            if (value != 0f || !_axes.ContainsKey(key))
            {
                return;
            }
        }

        if (value == _axes.GetValueOrDefault(key))
        {
            return;
        }

        if (value == 0f)
        {
            _axes.Remove(key);
        }
        else
        {
            _axes[key] = value;
            if (Math.Abs(value) >= 0.5f)
            {
                Used(device);
            }
        }

        Emit(new RoutedEvent(ts, device, control, RoutedKind.Axis, value));
    }

    private void ConnectPad(int id, int identity, long ts)
    {
        _connectedPads[id] = identity;
        var device = InputDevice.Gamepad(id);
        if (PlayerOf(device) >= 0)
        {
            return;
        }

        foreach (var player in _players)
        {
            foreach (var slot in player.PadSlots)
            {
                if (!slot.Connected && ((identity != 0 && slot.Identity == identity) || (identity == 0 && slot.Identity == 0)))
                {
                    slot.Id = id;
                    slot.Connected = true;
                    _playerChanges.Add(new PlayerChange(PlayerChangeKind.Reconnected, player.Index, device, ts));
                    return;
                }
            }
        }

        if (Options.JoinByPress)
        {
            return;
        }

        foreach (var player in _players)
        {
            if (player.PadSlots.Count == 0)
            {
                player.PadSlots.Add(new PadSlot { Id = id, Identity = identity, Connected = true });
                _playerChanges.Add(new PlayerChange(PlayerChangeKind.Joined, player.Index, device, ts));
                return;
            }
        }
    }

    private void DisconnectPad(int id, long ts)
    {
        _connectedPads.Remove(id);
        var device = InputDevice.Gamepad(id);
        ReleaseDeviceControls(device, ts);
        foreach (var player in _players)
        {
            foreach (var slot in player.PadSlots)
            {
                if (slot.Connected && slot.Id == id)
                {
                    slot.Connected = false;
                    _playerChanges.Add(new PlayerChange(PlayerChangeKind.Disconnected, player.Index, device, ts));
                    return;
                }
            }
        }
    }

    /// <summary>The releases a device owes when it goes away or changes hands: every control the game holds is released, flagged synthetic, and every axis zeroed.</summary>
    private void ReleaseDeviceControls(InputDevice device, long ts)
    {
        var held = new List<ControlKey>();
        foreach (var (key, owner) in _owners)
        {
            if (key.Device == device && owner == Owner.Game)
            {
                held.Add(key);
            }
        }

        held.Sort();
        foreach (var key in held)
        {
            Emit(new RoutedEvent(ts, key.Device, key.Control, RoutedKind.Release, 0f, true, _pointerX, _pointerY));
        }

        var owned = new List<ControlKey>();
        foreach (var key in _owners.Keys)
        {
            if (key.Device == device)
            {
                owned.Add(key);
            }
        }

        foreach (var key in owned)
        {
            _owners.Remove(key);
        }

        var moving = new List<ControlKey>();
        foreach (var key in _axes.Keys)
        {
            if (key.Device == device)
            {
                moving.Add(key);
            }
        }

        moving.Sort();
        foreach (var key in moving)
        {
            _axes.Remove(key);
            Emit(new RoutedEvent(ts, key.Device, key.Control, RoutedKind.Axis, 0f, true));
        }

        if (device.Kind == DeviceKind.KeyboardMouse)
        {
            _logicalOf.Clear();
        }

        if (device.Kind == DeviceKind.Touch)
        {
            _gestures.CancelAll(ts);
        }
    }

    /// <summary>Focus was lost or the application is suspending: release everything the game holds at <paramref name="ts"/>, flagged synthetic, and zero every axis. What is still down after refocus stays neutral until pressed again.</summary>
    private void ReleaseAll(long ts)
    {
        var devices = new List<ControlKey>();
        foreach (var key in _owners.Keys)
        {
            devices.Add(key);
        }

        foreach (var key in _axes.Keys)
        {
            devices.Add(key);
        }

        devices.Sort();
        InputDevice? last = null;
        foreach (var key in devices)
        {
            if (last is { } seen && seen == key.Device)
            {
                continue;
            }

            last = key.Device;
            ReleaseDeviceControls(key.Device, ts);
        }

        _owners.Clear();
        _logicalOf.Clear();
        _gestures.CancelAll(ts);
    }

    private readonly record struct RebindSession(string Action, string BindingId, string? Part);

    private readonly record struct RebindRequest(int Player, string Action, string BindingId, string? Part, bool Cancel);
}
