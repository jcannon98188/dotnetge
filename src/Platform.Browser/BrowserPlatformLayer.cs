using System;
using System.Collections.Generic;
using DotNetGE.Hosting;

namespace DotNetGE.Platform.Browser;

/// <summary>
/// The browser Platform Layer (ADR 0016, ADR 0006, ADR 0021): the managed half that runs next to the Game inside the Mono WASM runtime, in a Web
/// Worker or, as the fallback, on the page's own thread. It owns no loop and no clock. The Worker Host (the JavaScript beside the runtime) posts it
/// the binary messages of <see cref="BrowserProtocol"/> with <see cref="Post"/> as they arrive, at event time, and calls <see cref="Frame"/> from
/// <c>requestAnimationFrame</c> with that callback's timestamp; the layer hands the Game one Frame at a time and gives the Platform Commands the Frame
/// issued to <see cref="CommandSink"/> as one <see cref="PlatformCommandCodec"/> message, after the Frame has finished and the layer is consistent
/// again, so a host that answers a Storage command at once (re-entering <see cref="CompleteStorageWrite"/>) is safe. Everything here is plain managed
/// code with no JavaScript in it, so the layer runs, and passes the Platform Layer Conformance Suite, on any runtime.
/// </summary>
[UnstableApi]
public sealed class BrowserPlatformLayer : IPlatformLayer, IStartupPresenter
{
    private readonly List<InputEvent> _events = [];
    private readonly List<char> _text = [];
    private readonly List<Completion> _completions = [];
    private readonly List<PlatformCommand> _commands = [];
    private readonly HashSet<int> _pendingStorage = [];
    private Game? _game;
    private PlatformService? _platform;
    private TimeSpan _clock;
    private bool _resumed;

    /// <summary>The window every Surface of this layer names: the page's one canvas (ADR 0021), which its executor presents to. The handle is 1 because a window with no handle is no window.</summary>
    public static SurfaceWindow PageCanvas { get; } = new(SurfaceWindowKind.Canvas, 0, 1);

    /// <summary>Creates a layer whose Surface starts as <paramref name="surface"/> (default 1280 by 720 at scale 1); the Shim sends the real size first thing. Whatever it is, the Surface's window is the page's canvas.</summary>
    public BrowserPlatformLayer(SurfaceDescription? surface = null) => Surface = (surface ?? new SurfaceDescription(1280, 720, 1f, 1)).WithWindow(PageCanvas);

    /// <inheritdoc />
    public int InterfaceVersion => PlatformInterface.Version;

    /// <inheritdoc />
    public PlatformInfo Info { get; } = new("Browser", PlatformKind.Browser);

    /// <summary>The Game being driven, or null before <see cref="Run"/>.</summary>
    public Game? Game => _game;

    /// <summary>The timestamp of the latest Frame: the host's clock, never moving backwards.</summary>
    public TimeSpan Clock => _clock;

    /// <summary>The number of Frames this layer has run.</summary>
    public long FrameCount { get; private set; }

    /// <summary>The Surface sent with every Frame Request; a Surface message from the Shim changes it and raises its generation.</summary>
    public SurfaceDescription Surface { get; private set; }

    /// <summary>True between a Suspend and a Resume message: <see cref="Frame"/> runs nothing.</summary>
    public bool IsSuspended { get; private set; }

    /// <summary>True once the Game has issued a <see cref="PlatformCommandKind.Quit"/> command. The host decides what that means for the page.</summary>
    public bool QuitRequested { get; private set; }

    /// <summary>
    /// Receives the encoded Platform Commands (<see cref="PlatformCommandCodec"/>) of each Frame that issued any, after the Frame. The host applies
    /// them (title, Storage) and answers Storage commands later with <see cref="CompleteStorageWrite"/> and <see cref="CompleteStorageRead"/>.
    /// </summary>
    public Action<byte[]>? CommandSink { get; set; }

    /// <summary>Shows a Start-up Failure (the Shim's failure screen). When null, <see cref="Present"/> throws <see cref="StartupFailedException"/> like the headless layer.</summary>
    public Action<StartupFailure>? FailureSink { get; set; }

    /// <summary>Attaches <paramref name="game"/>. It returns at once: nothing runs until the host calls <see cref="Frame"/>.</summary>
    /// <exception cref="InvalidOperationException">A Game is already attached.</exception>
    public void Run(Game game)
    {
        ArgumentNullException.ThrowIfNull(game);
        if (_game is not null)
        {
            throw new InvalidOperationException("The browser layer is already driving a Game.");
        }

        _game = game;
        _platform = game.Services.Get<PlatformService>();
    }

    /// <summary>Shows <paramref name="failure"/> through <see cref="FailureSink"/>, or throws <see cref="StartupFailedException"/> when there is none.</summary>
    public void Present(StartupFailure failure)
    {
        ArgumentNullException.ThrowIfNull(failure);
        if (FailureSink is null)
        {
            throw new StartupFailedException(failure);
        }

        FailureSink(failure);
    }

    /// <summary>
    /// Takes one message from the Shim: an Input Batch (<see cref="InputMessageCodec"/>), whose events wait for the next Frame, or a lifecycle message
    /// (<see cref="ShimMessageCodec"/>). A Surface message changes the Surface; Suspend runs the one final <see cref="LifecycleState.Suspending"/> Frame
    /// at once and then withholds Frames; Resume lets Frames flow again, the first with a <see cref="InputEventKind.Resumed"/> event. Events a Shim has no
    /// business sending (<see cref="InputEventKind.Resumed"/> and the Storage completions are the layer's own) are dropped.
    /// </summary>
    /// <returns>False, changing nothing, when the message is not valid on a known channel; true otherwise.</returns>
    /// <exception cref="InvalidOperationException">No Game is attached and the message is a Suspend (which needs one to run its final Frame).</exception>
    public bool Post(ReadOnlySpan<byte> message)
    {
        if (InputMessageCodec.TryDecode(message, out var events, out var text, out _))
        {
            var rebase = _text.Count;
            foreach (var e in events)
            {
                switch (e.Kind)
                {
                    case InputEventKind.Resumed:
                    case InputEventKind.StorageWriteCompleted:
                    case InputEventKind.StorageReadCompleted:
                        continue;
                    case InputEventKind.Text:
                        _events.Add(new InputEvent(e.Kind, e.Timestamp, e.A + rebase, e.B, e.C, e.D));
                        break;
                    default:
                        _events.Add(e);
                        break;
                }
            }

            _text.AddRange(text);
            return true;
        }

        if (!ShimMessageCodec.TryDecode(message, out var shim))
        {
            return false;
        }

        switch (shim.Kind)
        {
            case ShimMessageKind.Surface:
                Surface = new SurfaceDescription(shim.Width, shim.Height, shim.Scale, Surface.Generation + 1).WithWindow(PageCanvas);
                break;
            case ShimMessageKind.Suspend:
                Suspend();
                break;
            case ShimMessageKind.Resume:
                if (IsSuspended)
                {
                    IsSuspended = false;
                    _resumed = true;
                }

                break;
        }

        return true;
    }

    /// <summary>
    /// Runs one Frame at <paramref name="timestamp"/> (the host's <c>requestAnimationFrame</c> time; a time earlier than the last Frame's is raised to it so the
    /// clock never goes backwards) with the input posted since the last Frame. While suspended nothing runs.
    /// </summary>
    /// <returns>True when a Frame ran; false when the layer is suspended.</returns>
    /// <exception cref="InvalidOperationException">No Game is attached.</exception>
    public bool Frame(TimeSpan timestamp)
    {
        var game = _game ?? throw new InvalidOperationException("Call Run(game) before Frame.");
        if (IsSuspended)
        {
            return false;
        }

        RunFrame(game, timestamp < _clock ? _clock : timestamp, LifecycleState.Active);
        return true;
    }

    /// <summary>
    /// The host finished a Storage write that a <see cref="PlatformCommandKind.StorageWrite"/> command asked for. The Game sees a
    /// <see cref="InputEventKind.StorageWriteCompleted"/> event in a later Frame. A Storage completion may arrive in the middle of the call that sent
    /// the command, or long after.
    /// </summary>
    /// <returns>False, ignoring it, when no write with that id is waiting.</returns>
    public bool CompleteStorageWrite(int id, StorageStatus status)
    {
        if (!_pendingStorage.Remove(id))
        {
            return false;
        }

        _completions.Add(new Completion(false, id, status, []));
        return true;
    }

    /// <summary>The host finished a Storage read; <paramref name="data"/> is the blob when <paramref name="status"/> is <see cref="StorageStatus.Ok"/> and is ignored otherwise.</summary>
    /// <returns>False, ignoring it, when no read with that id is waiting.</returns>
    public bool CompleteStorageRead(int id, StorageStatus status, ReadOnlySpan<byte> data)
    {
        if (!_pendingStorage.Remove(id))
        {
            return false;
        }

        _completions.Add(new Completion(true, id, status, status == StorageStatus.Ok ? data.ToArray() : []));
        return true;
    }

    private void Suspend()
    {
        var game = _game ?? throw new InvalidOperationException("Call Run(game) before a Suspend message.");
        if (IsSuspended)
        {
            return;
        }

        RunFrame(game, _clock, LifecycleState.Suspending);
        IsSuspended = true;
    }

    private void RunFrame(Game game, TimeSpan next, LifecycleState lifecycle)
    {
        var batch = new List<InputEvent>(_completions.Count + _events.Count + 1);
        var data = new List<byte>();
        if (_resumed)
        {
            batch.Add(new InputEvent(InputEventKind.Resumed, next));
        }

        var completed = _completions.Count;
        foreach (var completion in _completions)
        {
            if (completion.IsRead)
            {
                batch.Add(new InputEvent(InputEventKind.StorageReadCompleted, next, completion.Id, (int)completion.Status, data.Count, completion.Bytes.Length));
                data.AddRange(completion.Bytes);
            }
            else
            {
                batch.Add(new InputEvent(InputEventKind.StorageWriteCompleted, next, completion.Id, (int)completion.Status));
            }
        }

        var taken = _events.Count;
        batch.AddRange(_events);

        byte[]? message = null;
        try
        {
            game.Frame(new FrameRequest(next, Surface, lifecycle), new InputBatch(batch.ToArray(), _text.ToArray(), data.ToArray()));
        }
        finally
        {
            message = Collect();
        }

        // A refused Frame (a re-entrant one, say) leaves the clock, the posted input and the undelivered events untouched.
        _events.RemoveRange(0, taken);
        if (_events.Count == 0)
        {
            _text.Clear();
        }

        _completions.RemoveRange(0, completed);
        _resumed = false;
        _clock = next;
        FrameCount++;

        if (message is not null)
        {
            CommandSink?.Invoke(message);
        }
    }

    private byte[]? Collect()
    {
        _commands.Clear();
        _platform!.DrainCommands(_commands);
        if (_commands.Count == 0)
        {
            return null;
        }

        foreach (var command in _commands)
        {
            switch (command.Kind)
            {
                case PlatformCommandKind.Quit:
                    QuitRequested = true;
                    break;
                case PlatformCommandKind.StorageWrite:
                case PlatformCommandKind.StorageRead:
                    _pendingStorage.Add(command.Id);
                    break;
            }
        }

        return PlatformCommandCodec.Encode(_commands);
    }

    private readonly record struct Completion(bool IsRead, int Id, StorageStatus Status, byte[] Bytes);
}
