using System;
using System.Collections.Generic;
using DotNetGE.Assets;
using DotNetGE.Ecs;
using DotNetGE.Input;
using DotNetGE.Scenes;
using DotNetGE.Systems;

namespace DotNetGE.Hosting;

/// <summary>
/// The object a game author creates to host their game (ADR 0001). It owns the Worlds and the Services and is advanced one Frame at a time by a
/// Platform Layer calling <see cref="Frame"/>; it has no loop of its own and no per-frame overrides, because gameplay lives in Systems.
/// The Game never reads a clock: all time arrives in the Frame Requests. The Game thread is whichever thread calls <see cref="Frame"/>; the
/// Game is not safe for concurrent use and refuses a Frame that starts while another is running.
/// </summary>
public sealed partial class Game : IDisposable
{
    private readonly List<WorldSlot> _slots = [];
    private readonly List<World> _worlds = [];
    private readonly ISystemExecutor? _executor;
    private readonly int _maxFixedUpdatesPerFrame;
    private readonly TimeService _time;
    private readonly PlatformService _platform;
    private long _accumulator;
    private TimeSpan _previousTimestamp;
    private bool _hasPrevious;
    private bool _inFrame;
    private bool _disposed;

    /// <summary>Creates a Game whose default World runs <paramref name="systems"/>.</summary>
    /// <param name="systems">The Systems of the default World (for generated Systems, <c>GeneratedSystems.All</c>).</param>
    /// <param name="options">How time is stepped; null means the defaults.</param>
    /// <exception cref="ScheduleException">The Systems cannot be ordered.</exception>
    public Game(IEnumerable<SystemDescriptor> systems, GameOptions? options = null)
    {
        options ??= new GameOptions();
        _executor = options.Executor;
        _maxFixedUpdatesPerFrame = options.MaxFixedUpdatesPerFrame;
        _time = new TimeService(options.FixedUpdatesPerSecond);
        Services = new Services();
        Services.Add(_time);
        _platform = new PlatformService();
        Services.Add(_platform);
        Input = new InputService(_platform, _worlds, options.Input ?? new InputOptions());
        Services.Add(Input);
        if (options.ContentArea is { } contentArea)
        {
            Assets = new AssetService(contentArea, options.AssetBudget, options.ExpectedContentBuildId);
            Services.Add(Assets);
            if (options.Components is { } components)
            {
                Scenes = new SceneService(Assets, new ComponentCatalog(components));
                Services.Add(Scenes);
            }

            Assets.Mount();
        }

        AddWorld(systems);
    }

    /// <summary>The Services every World of this Game shares.</summary>
    public Services Services { get; }

    /// <summary>The Asset Service, or null when the Game was created without a <see cref="GameOptions.ContentArea"/>. It is also in <see cref="Services"/>.</summary>
    [UnstableApi]
    public AssetService? Assets { get; }

    /// <summary>The Input Service: Local Players, Input Snapshots, Actions, Gestures, rebinding, rumble and pointer lock (ADR 0031). It is also in <see cref="Services"/>.</summary>
    [UnstableApi]
    public InputService Input { get; }

    /// <summary>The Scene Service, or null when the Game was created without both a <see cref="GameOptions.ContentArea"/> and <see cref="GameOptions.Components"/>. It is also in <see cref="Services"/>.</summary>
    [UnstableApi]
    public SceneService? Scenes { get; }

    /// <summary>The default World, the first one the Game was created with.</summary>
    public World World => _worlds[0];

    /// <summary>Every World of the Game, the default World first, in the order they were added.</summary>
    public IReadOnlyList<World> Worlds => _worlds;

    /// <summary>
    /// Adds another World with its own Systems and its own Schedule. Worlds run independently: each has its own Entities and its own Systems,
    /// and they share only the Services. A World added between Frames runs its Startup Phase at the start of the next Frame.
    /// </summary>
    /// <exception cref="ScheduleException">The Systems cannot be ordered.</exception>
    public World AddWorld(IEnumerable<SystemDescriptor> systems)
    {
        ArgumentNullException.ThrowIfNull(systems);
        ThrowIfDisposed();
        var schedule = new Schedule(systems);
        var world = new World { Services = Services };
        if (Scenes is not null)
        {
            world.Scenes.Host = Scenes;
        }

        _worlds.Add(world);
        _slots.Add(new WorldSlot(world, schedule));
        return world;
    }

    /// <summary>
    /// Runs one Frame (ADR 0001, ADR 0016): the Startup Phase of any World that has not started, then the Input Phase once, then the Fixed
    /// Updates the elapsed time owes (at most <see cref="GameOptions.MaxFixedUpdatesPerFrame"/>), then one Variable Update, then Render.
    /// The first Frame has no earlier timestamp, so its elapsed time is zero. Excess time beyond the cap is dropped.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The timestamp is earlier than the previous Frame's.</exception>
    /// <exception cref="InvalidOperationException">A Frame is already running (the Game is called from one thread only).</exception>
    [UnstableApi]
    public void Frame(in FrameRequest request, in InputBatch input)
    {
        ThrowIfDisposed();
        if (_hasPrevious && request.Timestamp < _previousTimestamp)
        {
            throw new ArgumentOutOfRangeException(nameof(request), "The timestamp of a Frame Request must not be earlier than the previous one: a Platform Layer's clock is monotonic.");
        }

        Enter();
        try
        {
            var delta = _hasPrevious ? request.Timestamp - _previousTimestamp : TimeSpan.Zero;
            var previousTicks = _hasPrevious ? _previousTimestamp.Ticks : request.Timestamp.Ticks;
            _previousTimestamp = request.Timestamp;
            _hasPrevious = true;

            _time.FrameCount++;
            _time.Timestamp = request.Timestamp;
            _time.Delta = delta;
            _platform.Request = request;
            _platform.Input = input;
            OnFrameStarted(in request, in input);

            // Asset loading advances here, before any System runs, so a Frame sees one consistent set of Asset states (ADR 0017).
            Assets?.Pump();
            foreach (var world in _worlds)
            {
                world.SceneSpawnerIfCreated?.BeginFrame();
            }

            Scenes?.Pump(_worlds);

            foreach (var slot in _slots)
            {
                if (!slot.Started)
                {
                    slot.Started = true;
                    slot.Schedule.Run(Phase.Startup, slot.World, _executor);
                }
            }

            // The Input Service routes the batch and splits it across the Fixed Updates this Frame owes, so it needs to know how many there are before the Input Phase.
            var accumulatorBefore = _accumulator;
            var steps = Accumulate(delta, out var owed);
            Input.BeginFrame(in request, in input, previousTicks, accumulatorBefore, _time.FixedUpdatesPerSecond, owed, steps);
            RunPhase(Phase.Input);

            for (var step = 0; step < steps; step++)
            {
                _time.FixedUpdateCount++;
                Input.BeginTick(step + 1);
                RunPhase(Phase.FixedUpdate);
                foreach (var slot in _slots)
                {
                    slot.World.RecordTick(_time.FixedUpdateCount);
                }
            }

            _time.InterpolationAlpha = (double)_accumulator / TimeSpan.TicksPerSecond;

            Input.BeginFrameView();
            RunPhase(Phase.Update);
            var boundaries = Services.RenderBoundaries;
            for (var i = 0; i < boundaries.Count; i++)
            {
                boundaries[i].BeginRender(in request);
            }

            RunPhase(Phase.Render);
            for (var i = 0; i < boundaries.Count; i++)
            {
                boundaries[i].EndRender();
            }

            EndEventFrame();
            SweepText();
            OnFrameFinished();
        }
        finally
        {
            _inFrame = false;
        }
    }

    /// <summary>
    /// Replaces the default World with the one <paramref name="snapshot"/> holds, so a Recording that starts from a Snapshot (ADR 0020) begins from that state.
    /// It is only allowed before the first Frame: the Startup Phase still runs on the restored World, and time and the Services start as in any new Game.
    /// </summary>
    /// <param name="snapshot">A Snapshot of a World of this build.</param>
    /// <param name="components">The Component descriptors the Snapshot may hold (for generated Components, <c>GeneratedComponents.All</c>).</param>
    /// <exception cref="InvalidOperationException">A Frame has already run, or one is running.</exception>
    /// <exception cref="System.IO.InvalidDataException">The Snapshot is damaged or holds a Component <paramref name="components"/> does not have at that size.</exception>
    [UnstableApi]
    public void RestoreWorld(Snapshot snapshot, IEnumerable<ComponentDescriptor> components)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentNullException.ThrowIfNull(components);
        ThrowIfDisposed();
        if (_hasPrevious || _inFrame)
        {
            throw new InvalidOperationException("A Game's World can be restored from a Snapshot only before its first Frame.");
        }

        var restored = Ecs.World.Restore(snapshot, components);
        restored.Services = Services;
        var slot = _slots[0];
        Input.Rebind(slot.World, restored);
        _worlds[0] = restored;
        _slots[0] = new WorldSlot(restored, slot.Schedule);
        slot.World.Dispose();
    }

    /// <summary>True once the Game has run a Frame.</summary>
    internal bool HasRunFrames => _hasPrevious;

    /// <summary>The cap on Fixed Updates in one Frame this Game was created with.</summary>
    internal int MaxFixedUpdates => _maxFixedUpdatesPerFrame;

    /// <summary>The Platform Commands issued so far in the Frame being run, which the layer has not drained yet.</summary>
    internal IReadOnlyList<PlatformCommand> PendingCommands => _platform.Pending;

    // Implemented by the recorder, which is compiled only where the Sdk defines DOTNETGE_RECORDER (never in Release): without an implementation the calls are removed.
    partial void OnFrameStarted(in FrameRequest request, in InputBatch input);

    partial void OnFrameFinished();

    /// <summary>Runs the Shutdown Phase of every World that has started, once. Call it when the Platform Layer ends the Game; calling it again does nothing.</summary>
    public void Shutdown()
    {
        ThrowIfDisposed();
        Enter();
        try
        {
            foreach (var slot in _slots)
            {
                if (slot.Started && !slot.ShutDown)
                {
                    slot.ShutDown = true;
                    slot.Schedule.Run(Phase.Shutdown, slot.World, _executor);
                }
            }
        }
        finally
        {
            _inFrame = false;
        }
    }

    /// <summary>Disposes the Worlds. It does not run the Shutdown Phase; call <see cref="Shutdown"/> for that.</summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        foreach (var world in _worlds)
        {
            world.Dispose();
        }
    }

    /// <summary>
    /// Adds the elapsed time to the accumulator, in units of ticks times the Fixed Update rate so that one step costs exactly one second of
    /// ticks and a whole number of Hz never drifts. Returns the whole steps to run, capped; the whole steps beyond the cap are dropped and only the
    /// fraction of a step is kept.
    /// </summary>
    private int Accumulate(TimeSpan delta, out long owed)
    {
        // A delta is clamped to an hour: far beyond the cap's worth, and it keeps ticks times the rate far from overflow.
        var ticks = Math.Min(delta.Ticks, TimeSpan.TicksPerHour);
        _accumulator += ticks * _time.FixedUpdatesPerSecond;
        owed = _accumulator / TimeSpan.TicksPerSecond;
        var run = (int)Math.Min(owed, _maxFixedUpdatesPerFrame);
        _accumulator %= TimeSpan.TicksPerSecond;
        return run;
    }

    private void RunPhase(Phase phase)
    {
        Input.EnterPhase(phase);
        foreach (var slot in _slots)
        {
            slot.Schedule.Run(phase, slot.World, _executor);
        }
    }

    /// <summary>The Frame boundary for Events (ADR 0034): an Event stays readable through the end of the Frame after the one it was sent in, then is dropped.</summary>
    private void EndEventFrame()
    {
        foreach (var slot in _slots)
        {
            slot.World.EndEventFrame();
        }
    }

    /// <summary>The Frame boundary (ADR 0018): every World whose Text Store has seen enough new texts since its last sweep frees the ones no Component refers to. All Command Buffers are applied by now, so the World's data is the whole root set.</summary>
    private void SweepText()
    {
        foreach (var slot in _slots)
        {
            if (slot.World.Text.IsSweepDue)
            {
                slot.World.SweepText();
            }
        }
    }

    private void Enter()
    {
        if (_inFrame)
        {
            throw new InvalidOperationException("A Frame is already running: the Game is called from one thread only and Frame is not re-entrant.");
        }

        _inFrame = true;
    }

    private void ThrowIfDisposed() => ObjectDisposedException.ThrowIf(_disposed, this);

    private sealed class WorldSlot
    {
        public WorldSlot(World world, Schedule schedule)
        {
            World = world;
            Schedule = schedule;
        }

        public World World { get; }

        public Schedule Schedule { get; }

        public bool Started { get; set; }

        public bool ShutDown { get; set; }
    }
}
