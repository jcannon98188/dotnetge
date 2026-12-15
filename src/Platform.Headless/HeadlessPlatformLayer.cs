using System;
using System.Collections.Generic;
using DotNetGE.Hosting;
using DotNetGE.Recordings;

namespace DotNetGE.Platform.Headless;

/// <summary>
/// The headless Platform Layer (ADR 0016): purely managed, no window, no native code. Its clock is virtual and advances only when the caller
/// calls <see cref="Step(TimeSpan)"/>, so a run depends on nothing but the sequence of steps and the scripted input: it is the reference layer
/// tests, dedicated servers and Recordings use. <see cref="Run"/> returns at once; the Game thread is whichever thread calls <see cref="Step(TimeSpan)"/>.
/// It also plays the operating system's lifecycle (<see cref="Suspend"/>, <see cref="Resume"/>, ADR 0033) and keeps both Storage Areas in memory.
/// </summary>
[UnstableApi]
public sealed class HeadlessPlatformLayer : IPlatformLayer, IStartupPresenter
{
    private readonly List<Scripted> _script = [];
    private readonly List<PlatformCommand> _commands = [];
    private readonly List<InputEvent> _batch = [];
    private readonly List<char> _arena = [];
    private readonly List<byte> _data = [];
    private readonly List<Completion> _completions = [];
    private readonly List<int> _lockAnswers = [];
    private readonly Dictionary<(StorageArea Area, string Name), byte[]> _storage = [];
    private long _sequence;
    private Game? _game;
    private PlatformService? _platform;
    private bool _resumed;
    private bool _failNextWrite;

    /// <inheritdoc />
    public int InterfaceVersion => PlatformInterface.Version;

    /// <inheritdoc />
    public PlatformInfo Info { get; } = new("Headless", PlatformKind.Headless);

    /// <summary>The virtual clock: the sum of every step so far. It is the timestamp of the latest Frame Request.</summary>
    public TimeSpan Clock { get; private set; }

    /// <summary>The number of Frames this layer has run.</summary>
    public long FrameCount { get; private set; }

    /// <summary>The Game being driven, or null before <see cref="Run"/>.</summary>
    public Game? Game => _game;

    /// <summary>The Surface description sent with every Frame Request (default 1280 by 720 at scale 1); <see cref="Resize"/> changes it.</summary>
    public SurfaceDescription Surface { get; private set; } = new(1280, 720, 1f, 1);

    /// <summary>Every Platform Command the Game has issued so far, in order. Window commands are only recorded: a headless layer has no window to act on. Storage commands are also carried out.</summary>
    public IReadOnlyList<PlatformCommand> Commands => _commands;

    /// <summary>True once the Game has issued a <see cref="PlatformCommandKind.Quit"/> command. The layer does not stop by itself; the caller decides.</summary>
    public bool QuitRequested { get; private set; }

    /// <summary>True between <see cref="Suspend"/> and <see cref="Resume"/>: the layer withholds Frames.</summary>
    public bool IsSuspended { get; private set; }

    /// <summary>Attaches <paramref name="game"/>. It returns at once: nothing runs until <see cref="Step(TimeSpan)"/>.</summary>
    /// <exception cref="InvalidOperationException">A Game is already attached.</exception>
    public void Run(Game game)
    {
        ArgumentNullException.ThrowIfNull(game);
        if (_game is not null)
        {
            throw new InvalidOperationException("The headless layer is already driving a Game.");
        }

        _game = game;
        _platform = game.Services.Get<PlatformService>();
    }

    /// <summary>The headless layer has no screen, so it reports a Start-up Failure (ADR 0022) by throwing <see cref="StartupFailedException"/> with its Reason Code and detail.</summary>
    /// <exception cref="StartupFailedException">Always.</exception>
    public void Present(StartupFailure failure) => throw new StartupFailedException(failure);

    /// <summary>
    /// Scripts an input event: it is delivered in the first Frame whose Frame Request time has reached <paramref name="at"/>, in time order
    /// (events with the same time keep the order they were scripted in), and never again.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="at"/> is earlier than the virtual clock.</exception>
    public void ScriptInput(TimeSpan at, InputEvent inputEvent) => Add(at, inputEvent, null);

    /// <summary>Scripts committed text as an <see cref="InputEventKind.Text"/> event whose characters travel in the batch's text arena.</summary>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="at"/> is earlier than the virtual clock.</exception>
    public void ScriptText(TimeSpan at, string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        Add(at, new InputEvent(InputEventKind.Text, at), text);
    }

    /// <summary>
    /// Changes the Surface. The generation increases so a Game can tell the Surface changed and rebuild what depends on it. A size of zero is a
    /// Surface with no area (a minimised window, or the operating system's surface gone): Frames carry on and nothing is presented.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">A size is negative or the display scale is not positive.</exception>
    public void Resize(int width, int height, float displayScale = 1f)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(width);
        ArgumentOutOfRangeException.ThrowIfNegative(height);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(displayScale, 0f);
        Surface = new SurfaceDescription(width, height, displayScale, Surface.Generation + 1, Surface.Orientation, Surface.PhysicalDpi);
    }

    /// <summary>Sets the display density the Surface reports from the next Frame on (ADR 0033), so a Game's Gesture thresholds can be exercised at a phone's density and a desktop's. The Surface generation does not change: nothing has to be recreated.</summary>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="physicalDpi"/> is not positive.</exception>
    public void SetPhysicalDpi(float physicalDpi)
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(physicalDpi, 0f);
        Surface = new SurfaceDescription(Surface.Width, Surface.Height, Surface.DisplayScale, Surface.Generation, Surface.Orientation, physicalDpi);
    }

    /// <summary>
    /// Advances the virtual clock by <paramref name="delta"/> and runs one Frame at the new time with the input scripted up to it. While the layer
    /// is suspended the clock still moves (the world goes on) but no Frame runs.
    /// </summary>
    /// <returns>True when a Frame ran; false when the layer is suspended.</returns>
    /// <exception cref="InvalidOperationException">No Game is attached.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="delta"/> is negative.</exception>
    public bool Step(TimeSpan delta)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(delta, TimeSpan.Zero);
        var game = _game ?? throw new InvalidOperationException("Call Run(game) before Step.");
        var next = Clock + delta;
        if (IsSuspended)
        {
            Clock = next;
            return false;
        }

        RunFrame(game, next, LifecycleState.Active);
        return true;
    }

    /// <summary>
    /// The operating system is about to suspend the application (ADR 0033): runs the one final Frame, with <see cref="LifecycleState.Suspending"/>,
    /// at the current time, carries out the Storage writes it issued (so they are stored before this returns), then withholds Frames until
    /// <see cref="Resume"/>. Suspending a suspended layer does nothing.
    /// </summary>
    /// <exception cref="InvalidOperationException">No Game is attached.</exception>
    public void Suspend()
    {
        var game = _game ?? throw new InvalidOperationException("Call Run(game) before Suspend.");
        if (IsSuspended)
        {
            return;
        }

        RunFrame(game, Clock, LifecycleState.Suspending);
        IsSuspended = true;
    }

    /// <summary>Ends a suspension: the next <see cref="Step(TimeSpan)"/> runs a Frame again, with a <see cref="InputEventKind.Resumed"/> event first. Resuming a running layer does nothing.</summary>
    public void Resume()
    {
        if (!IsSuspended)
        {
            return;
        }

        IsSuspended = false;
        _resumed = true;
    }

    /// <summary>
    /// Runs one Frame of a Recording exactly as it was recorded (ADR 0020): the recorded Frame Request and Input Batch go to the Game unchanged, so the
    /// events the layer would have made up itself (Storage completions, <see cref="InputEventKind.Resumed"/>) are the recorded ones and nothing is
    /// scripted. The virtual clock, the Surface and the suspended state follow the Frame Request. Platform Commands are still recorded in
    /// <see cref="Commands"/>, and Storage commands are still carried out, but their completions are dropped: the recording holds the ones the Game saw.
    /// </summary>
    /// <exception cref="InvalidOperationException">No Game is attached.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The Frame Request is earlier than the previous Frame's.</exception>
    public void Play(RecordedFrame frame)
    {
        ArgumentNullException.ThrowIfNull(frame);
        var game = _game ?? throw new InvalidOperationException("Call Run(game) before Play.");
        var request = frame.Request;
        var input = frame.Input;
        try
        {
            game.Frame(in request, in input);
        }
        finally
        {
            Collect();
        }

        _completions.Clear();
        _lockAnswers.Clear();
        _resumed = false;
        Surface = request.Surface;
        Clock = request.Timestamp;
        IsSuspended = request.Lifecycle == LifecycleState.Suspending;
        FrameCount++;
    }

    /// <summary>The bytes of the blob <paramref name="name"/> in <paramref name="area"/> as the Game's writes left them (what a restart would find), or null when there is none.</summary>
    public byte[]? ReadStored(StorageArea area, string name) => _storage.TryGetValue((area, name), out var bytes) ? (byte[])bytes.Clone() : null;

    /// <summary>Makes the next Storage write fail, leaving the previous content whole, so a Game's failure path can be exercised.</summary>
    public void FailNextStorageWrite() => _failNextWrite = true;

    private void RunFrame(Game game, TimeSpan next, LifecycleState lifecycle)
    {
        _batch.Clear();
        _arena.Clear();
        _data.Clear();

        if (_resumed)
        {
            _batch.Add(new InputEvent(InputEventKind.Resumed, next));
        }

        var completed = _completions.Count;
        foreach (var completion in _completions)
        {
            if (completion.IsRead)
            {
                _batch.Add(new InputEvent(InputEventKind.StorageReadCompleted, next, completion.Id, (int)completion.Status, _data.Count, completion.Bytes.Length));
                _data.AddRange(completion.Bytes);
            }
            else
            {
                _batch.Add(new InputEvent(InputEventKind.StorageWriteCompleted, next, completion.Id, (int)completion.Status));
            }
        }

        var answered = _lockAnswers.Count;
        foreach (var locked in _lockAnswers)
        {
            _batch.Add(new InputEvent(InputEventKind.PointerLockChanged, next, locked));
        }

        var taken = 0;
        while (taken < _script.Count && _script[taken].At <= next)
        {
            var item = _script[taken++];
            if (item.Text is { } text)
            {
                _batch.Add(new InputEvent(InputEventKind.Text, item.Event.Timestamp, _arena.Count, text.Length));
                _arena.AddRange(text);
            }
            else
            {
                _batch.Add(item.Event);
            }
        }

        try
        {
            game.Frame(new FrameRequest(next, Surface, lifecycle), new InputBatch(_batch.ToArray(), _arena.ToArray(), _data.ToArray()));
        }
        finally
        {
            Collect();
        }

        // A refused Frame (a re-entrant one, say) leaves the clock, the scripted input and the undelivered events untouched.
        _script.RemoveRange(0, taken);
        _completions.RemoveRange(0, completed);
        _lockAnswers.RemoveRange(0, answered);
        _resumed = false;
        Clock = next;
        FrameCount++;
    }

    private void Collect()
    {
        var first = _commands.Count;
        _platform!.DrainCommands(_commands);
        for (var i = first; i < _commands.Count; i++)
        {
            var command = _commands[i];
            switch (command.Kind)
            {
                case PlatformCommandKind.Quit:
                    QuitRequested = true;
                    break;
                case PlatformCommandKind.StorageWrite:
                    _completions.Add(new Completion(false, command.Id, Write(command), []));
                    break;
                case PlatformCommandKind.StorageRead:
                    _completions.Add(Read(command));
                    break;
                case PlatformCommandKind.PointerLock:
                    // A real layer answers when the OS has locked (or refused to lock) the pointer; the headless one always grants it, in the next Frame.
                    _lockAnswers.Add(command.Id != 0 ? 1 : 0);
                    break;
            }
        }
    }

    // A write replaces the whole blob in one step: the old array is swapped for the new, so there is never a half-written state, and a failure changes nothing.
    private StorageStatus Write(PlatformCommand command)
    {
        if (_failNextWrite)
        {
            _failNextWrite = false;
            return StorageStatus.Failed;
        }

        _storage[(command.Area, command.Text!)] = command.Data.ToArray();
        return StorageStatus.Ok;
    }

    private Completion Read(PlatformCommand command) =>
        _storage.TryGetValue((command.Area, command.Text!), out var bytes)
            ? new Completion(true, command.Id, StorageStatus.Ok, bytes)
            : new Completion(true, command.Id, StorageStatus.NotFound, []);

    private void Add(TimeSpan at, InputEvent inputEvent, string? text)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(at, Clock);
        var entry = new Scripted(at, _sequence++, inputEvent, text);
        var index = _script.Count;
        while (index > 0 && Compare(_script[index - 1], entry) > 0)
        {
            index--;
        }

        _script.Insert(index, entry);
    }

    private static int Compare(Scripted left, Scripted right) => left.At != right.At ? left.At.CompareTo(right.At) : left.Order.CompareTo(right.Order);

    private readonly record struct Scripted(TimeSpan At, long Order, InputEvent Event, string? Text);

    private readonly record struct Completion(bool IsRead, int Id, StorageStatus Status, byte[] Bytes);
}
