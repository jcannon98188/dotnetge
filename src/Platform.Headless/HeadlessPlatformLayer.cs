using System;
using System.Collections.Generic;
using DotNetGE.Hosting;

namespace DotNetGE.Platform.Headless;

/// <summary>
/// The headless Platform Layer (ADR 0016): purely managed, no window, no native code. Its clock is virtual and advances only when the caller
/// calls <see cref="Step(TimeSpan)"/>, so a run depends on nothing but the sequence of steps and the scripted input: it is the reference layer
/// tests, dedicated servers and Recordings use. <see cref="Run"/> returns at once; the Game thread is whichever thread calls <see cref="Step(TimeSpan)"/>.
/// </summary>
[UnstableApi]
public sealed class HeadlessPlatformLayer : IPlatformLayer, IStartupPresenter
{
    private readonly List<Scripted> _script = [];
    private readonly List<PlatformCommand> _commands = [];
    private readonly List<InputEvent> _batch = [];
    private readonly List<char> _arena = [];
    private long _sequence;
    private Game? _game;
    private PlatformService? _platform;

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

    /// <summary>Every Platform Command the Game has issued so far, in order. Nothing is executed: a headless layer has no window to act on.</summary>
    public IReadOnlyList<PlatformCommand> Commands => _commands;

    /// <summary>True once the Game has issued a <see cref="PlatformCommandKind.Quit"/> command. The layer does not stop by itself; the caller decides.</summary>
    public bool QuitRequested { get; private set; }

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

    /// <summary>Changes the Surface. The generation increases so a Game can tell the Surface changed and rebuild what depends on it.</summary>
    public void Resize(int width, int height, float displayScale = 1f) =>
        Surface = new SurfaceDescription(width, height, displayScale, Surface.Generation + 1);

    /// <summary>Advances the virtual clock by <paramref name="delta"/> and runs one Frame at the new time with the input scripted up to it.</summary>
    /// <exception cref="InvalidOperationException">No Game is attached.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="delta"/> is negative.</exception>
    public void Step(TimeSpan delta)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(delta, TimeSpan.Zero);
        var game = _game ?? throw new InvalidOperationException("Call Run(game) before Step.");
        var next = Clock + delta;

        _batch.Clear();
        _arena.Clear();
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
            game.Frame(new FrameRequest(next, Surface), new InputBatch(_batch.ToArray(), _arena.ToArray()));
        }
        finally
        {
            Collect();
        }

        // A refused Frame (a re-entrant one, say) leaves the clock and the scripted input untouched.
        _script.RemoveRange(0, taken);
        Clock = next;
        FrameCount++;
    }

    private void Collect()
    {
        var first = _commands.Count;
        _platform!.DrainCommands(_commands);
        for (var i = first; i < _commands.Count; i++)
        {
            if (_commands[i].Kind == PlatformCommandKind.Quit)
            {
                QuitRequested = true;
            }
        }
    }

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
}
