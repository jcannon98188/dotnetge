using System;
using System.Collections.Generic;
using DotNetGE.Hosting;

namespace PlatformLayerStub;

/// <summary>
/// A callback-driven Platform Layer: the shape of a browser or mobile layer, where the host calls you. <see cref="Run"/> only attaches the Game and
/// returns; nothing runs until the (fake) operating system calls <see cref="OnVsync"/>, <see cref="OnSuspend"/>, <see cref="OnResume"/> or
/// <see cref="OnSurfaceChanged"/>. The Game thread is whichever thread makes those calls. Storage is asynchronous the way a real disk is: a write
/// is carried out and reported at the next vsync, except that the final Frame's writes are flushed before suspension is acknowledged.
/// </summary>
public sealed class StubPlatformLayer : IPlatformLayer
{
    private readonly StubDisk _disk;
    private readonly StubDefects _defects;
    private readonly List<PlatformCommand> _commands = [];
    private readonly List<PlatformCommand> _inFlight = [];
    private readonly List<Completion> _completions = [];
    private readonly List<InputEvent> _events = [];
    private readonly List<byte> _data = [];
    private Game? _game;
    private PlatformService? _platform;
    private SurfaceDescription _surface = new(1280, 720, 1f, 1);
    private bool _suspended;
    private bool _resumed;

    /// <summary>Creates the layer over a disk, optionally with deliberate bugs.</summary>
    public StubPlatformLayer(StubDisk disk, StubDefects defects = StubDefects.None)
    {
        _disk = disk;
        _defects = defects;
    }

    /// <inheritdoc />
    public int InterfaceVersion => PlatformInterface.Version;

    /// <inheritdoc />
    public PlatformInfo Info { get; } = new("Stub", PlatformKind.Other);

    /// <inheritdoc />
    public void Run(Game game)
    {
        ArgumentNullException.ThrowIfNull(game);
        _game = game;
        _platform = game.Services.Get<PlatformService>();
    }

    /// <summary>The display refreshed: finish the storage work in flight and run one Frame at <paramref name="now"/>. Returns false when no Frame ran (suspended).</summary>
    public bool OnVsync(TimeSpan now)
    {
        if (_suspended && !Has(StubDefects.FramesWhileSuspended))
        {
            return false;
        }

        FinishStorage();
        RunFrame(now, LifecycleState.Active);
        return true;
    }

    /// <summary>The operating system is about to freeze the application: one final Frame, then every write it issued is stored before this returns.</summary>
    public void OnSuspend(TimeSpan now)
    {
        if (_suspended)
        {
            return;
        }

        if (!Has(StubDefects.NoFinalFrame))
        {
            RunFrame(now, Has(StubDefects.FinalFrameNotSuspending) ? LifecycleState.Active : LifecycleState.Suspending);
        }

        if (!Has(StubDefects.SuspendWithoutFlush))
        {
            FinishStorage();
        }

        _suspended = true;
    }

    /// <summary>The application is back in the foreground; the next vsync runs a Frame again, led by a Resumed event.</summary>
    public void OnResume()
    {
        if (_suspended)
        {
            _suspended = false;
            _resumed = !Has(StubDefects.NoResumedEvent);
        }
    }

    /// <summary>The window or platform surface changed size; zero by zero means there is no surface to draw into.</summary>
    public void OnSurfaceChanged(int width, int height)
    {
        if (Has(StubDefects.ClampsZeroSurface))
        {
            width = Math.Max(width, 1);
            height = Math.Max(height, 1);
        }

        _surface = new SurfaceDescription(width, height, _surface.DisplayScale, _surface.Generation + 1);
    }

    private bool Has(StubDefects defect) => (_defects & defect) != 0;

    private void RunFrame(TimeSpan now, LifecycleState lifecycle)
    {
        var game = _game ?? throw new InvalidOperationException("Run(game) has not been called.");
        _events.Clear();
        _data.Clear();
        if (_resumed)
        {
            _events.Add(new InputEvent(InputEventKind.Resumed, now));
            _resumed = false;
        }

        foreach (var completion in _completions)
        {
            if (completion.IsRead)
            {
                _events.Add(new InputEvent(InputEventKind.StorageReadCompleted, now, completion.Id, (int)completion.Status, _data.Count, completion.Bytes.Length));
                _data.AddRange(completion.Bytes);
            }
            else if (!Has(StubDefects.NoWriteCompletion))
            {
                _events.Add(new InputEvent(InputEventKind.StorageWriteCompleted, now, completion.Id, (int)completion.Status));
            }
        }

        _completions.Clear();
        game.Frame(new FrameRequest(now, _surface, lifecycle), new InputBatch(_events.ToArray(), default, _data.ToArray()));

        // What the Game asked for during the Frame: storage requests start now and are finished at the next vsync (or flushed by a suspension).
        _commands.Clear();
        _platform!.DrainCommands(_commands);
        foreach (var command in _commands)
        {
            if (command.Kind is PlatformCommandKind.StorageWrite or PlatformCommandKind.StorageRead)
            {
                _inFlight.Add(command);
            }
        }
    }

    private void FinishStorage()
    {
        foreach (var command in _inFlight)
        {
            if (command.Kind == PlatformCommandKind.StorageWrite)
            {
                var status = _disk.Write(command.Area, command.Text!, command.Data.Span, inPlace: Has(StubDefects.NonAtomicReplace));
                _completions.Add(new Completion(false, command.Id, status, []));
            }
            else
            {
                var bytes = _disk.Read(command.Area, command.Text!);
                _completions.Add(new Completion(true, command.Id, bytes is null ? StorageStatus.NotFound : StorageStatus.Ok, bytes ?? []));
            }
        }

        _inFlight.Clear();
    }

    private readonly record struct Completion(bool IsRead, int Id, StorageStatus Status, byte[] Bytes);
}
