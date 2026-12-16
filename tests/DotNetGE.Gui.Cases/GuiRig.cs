using System;
using System.Collections.Generic;
using DotNetGE.Ecs;
using DotNetGE.Gui.Layout;
using DotNetGE.Hosting;
using DotNetGE.Input;
using DotNetGE.Platform.Headless;
using DotNetGE.Recordings;
using DotNetGE.Systems;

namespace DotNetGE.Gui.Cases;

/// <summary>
/// The Game the interaction Cases use: a headless 50 Hz Game with a small menu, laid out in a 400 by 300 root at the top-left of the Surface:
/// button 1 (y 0-40), button 2 (y 40-80), a toggle 3 (y 80-120), a slider 4 (value 5 of 0 to 10, y 120-160) and a scroll area 5 (y 160-220) with three 40-high items inside.
/// </summary>
public sealed class GuiHost
{
    public const int Hz = 50;

    /// <summary>Creates the Game. With a <paramref name="restore"/> Snapshot the menu is not built: the Game starts from the World the Snapshot holds, as a Recording that begins from a Snapshot does.</summary>
    public GuiHost(GameOptions options, Snapshot? restore = null)
    {
        Gui = new GuiService();
        var systems = new List<SystemDescriptor>
        {
            new("Probe.Input", Phase.Input, (_, _) => InputPhaseNote?.Invoke()),
            new("Probe.GameClock", Phase.Update, (_, _) => GameSeconds += Game!.Services.Get<TimeService>().Delta.TotalSeconds * GameTimeScale),
            new("Probe.Update", Phase.Update, (_, _) =>
            {
                Events.AddRange(Gui.Events);
                foreach (var e in Game!.Input.FrameSnapshot.Events)
                {
                    GameSaw.Add(e);
                }
            }),
        };
        if (restore is null)
        {
            systems.Add(new SystemDescriptor("Menu.Startup", Phase.Startup, (world, _) => Build(world)));
        }

        systems.AddRange(Gui.Systems());
        Game = new Game(systems, options);
        if (restore is { } snapshot)
        {
            Game.RestoreWorld(snapshot, GeneratedComponents.All);
        }

        Gui.Attach(Game);
    }

    /// <summary>Takes the Entities of the menu from another Game's host: a restored World keeps its Entity handles.</summary>
    public void Adopt(GuiHost other)
    {
        Root = other.Root;
        Button1 = other.Button1;
        Button2 = other.Button2;
        Toggle = other.Toggle;
        Slider = other.Slider;
        Scroll = other.Scroll;
        other.Items.CopyTo(Items, 0);
    }

    public Game Game { get; }

    public GuiService Gui { get; }

    public Entity Root { get; private set; }

    public Entity Button1 { get; private set; }

    public Entity Button2 { get; private set; }

    public Entity Toggle { get; private set; }

    public Entity Slider { get; private set; }

    public Entity Scroll { get; private set; }

    public Entity[] Items { get; } = new Entity[3];

    /// <summary>Every GUI Event of every Frame, in order.</summary>
    public List<GuiEvent> Events { get; } = [];

    /// <summary>Every press, release and wheel record the Game saw, in order: what the GUI did not consume.</summary>
    public List<RoutedEvent> GameSaw { get; } = [];

    public Action? InputPhaseNote { get; set; }

    /// <summary>How fast the game's own clock runs: 1 is real time, 0 is a paused game. The Time Service has no scale yet, so the Cases model one: <see cref="GameSeconds"/> counts the time a game System would see.</summary>
    public double GameTimeScale { get; set; } = 1;

    /// <summary>Seconds of game time so far: each Frame's real <c>Delta</c> times <see cref="GameTimeScale"/>.</summary>
    public double GameSeconds { get; private set; }

    private static LayoutStyle Row(float height)
    {
        var style = LayoutStyle.Default;
        style.Height = Length.Px(height);
        style.FlexShrink = 0f;
        return style;
    }

    private void Build(World world)
    {
        var column = LayoutStyle.Default;
        column.FlexDirection = FlexDirection.Column;
        Root = GuiNodes.CreateRoot(world, 400f, 300f, column);
        Button1 = GuiNodes.Create(world, Root, GuiRole.Button, Row(40f), id: 1);
        Button2 = GuiNodes.Create(world, Root, GuiRole.Button, Row(40f), id: 2);
        Toggle = GuiNodes.Create(world, Root, GuiRole.Toggle, Row(40f), id: 3);
        Slider = GuiNodes.Create(world, Root, GuiRole.Slider, Row(40f), id: 4);
        world.Get<GuiValue>(Slider) = new GuiValue { Value = 5f, Min = 0f, Max = 10f };
        var scroll = Row(60f);
        scroll.FlexDirection = FlexDirection.Column;
        Scroll = GuiNodes.Create(world, Root, GuiRole.ScrollArea, scroll, id: 5);
        for (var i = 0; i < Items.Length; i++)
        {
            Items[i] = GuiNodes.Create(world, Scroll, GuiRole.Button, Row(40f), id: 10 + i);
        }
    }
}

/// <summary>A <see cref="GuiHost"/> on the headless layer's virtual clock with scripted input, noting every Frame so the session can be turned into a Recording.</summary>
public sealed class GuiRig : IDisposable
{
    private readonly List<RecordedFrame> _recorded = [];
    private (FrameRequest Request, InputEvent[] Events, char[] Text, byte[] Data)? _seen;

    public GuiRig(Action<GameOptions>? configure = null, Snapshot? restore = null, Action<GuiHost>? prepare = null)
    {
        Options = new GameOptions { FixedUpdatesPerSecond = GuiHost.Hz };
        configure?.Invoke(Options);
        Host = new GuiHost(Options, restore);
        prepare?.Invoke(Host);
        Layer = new HeadlessPlatformLayer();
        Layer.Run(Host.Game);
        var platform = Host.Game.Services.Get<PlatformService>();
        Host.InputPhaseNote = () =>
        {
            var input = platform.Input;
            _seen = (platform.Request, input.Events.ToArray(), input.TextArena.ToArray(), input.DataArena.ToArray());
        };
    }

    public GameOptions Options { get; }

    public GuiHost Host { get; }

    public Game Game => Host.Game;

    public GuiService Gui => Host.Gui;

    public HeadlessPlatformLayer Layer { get; }

    public World World => Host.Game.World;

    public static TimeSpan Ms(double milliseconds) => TimeSpan.FromTicks((long)Math.Round(milliseconds * TimeSpan.TicksPerMillisecond));

    public void Step(double milliseconds, int count = 1)
    {
        for (var i = 0; i < count; i++)
        {
            Frame(() => Layer.Step(Ms(milliseconds)));
        }
    }

    public void Frame(Action operation)
    {
        _seen = null;
        var first = Layer.Commands.Count;
        operation();
        if (_seen is not { } seen)
        {
            return;
        }

        var commands = new PlatformCommand[Layer.Commands.Count - first];
        for (var i = 0; i < commands.Length; i++)
        {
            commands[i] = Layer.Commands[first + i];
        }

        _recorded.Add(new RecordedFrame(seen.Request, seen.Events, seen.Text, seen.Data, commands, WorldHash.Of(Game)));
    }

    public Recording Record() => new(new RecordingStart(Options.FixedUpdatesPerSecond, Options.MaxFixedUpdatesPerFrame, default(ReadOnlyMemory<byte>)), _recorded.ToArray());

    public void At(double atMs, InputEventKind kind, int a = 0, int b = 0, int c = 0, int d = 0) =>
        Layer.ScriptInput(Ms(atMs), new InputEvent(kind, Ms(atMs), a, b, c, d));

    public void Move(double atMs, int x, int y) => At(atMs, InputEventKind.PointerMove, x, y);

    public void PointerDown(double atMs, int x, int y, int button = 0) => At(atMs, InputEventKind.PointerDown, button, x, y, 1);

    public void PointerUp(double atMs, int x, int y, int button = 0) => At(atMs, InputEventKind.PointerUp, button, x, y, 1);

    /// <summary>A primary click: down at <paramref name="downMs"/>, up at <paramref name="upMs"/>, both at (x, y).</summary>
    public void Click(double downMs, double upMs, int x, int y)
    {
        Move(downMs - 1, x, y);
        PointerDown(downMs, x, y);
        PointerUp(upMs, x, y);
    }

    public void KeyDown(double atMs, int scancode, int modifiers = 0) => At(atMs, InputEventKind.KeyDown, scancode, 0, modifiers);

    public void KeyUp(double atMs, int scancode) => At(atMs, InputEventKind.KeyUp, scancode);

    public void Tap(double downMs, double upMs, int scancode, int modifiers = 0)
    {
        KeyDown(downMs, scancode, modifiers);
        KeyUp(upMs, scancode);
    }

    public void PadConnect(double atMs, int pad) => At(atMs, InputEventKind.GamepadConnected, pad, 1);

    public void PadButton(double atMs, int pad, int button, bool down) =>
        At(atMs, down ? InputEventKind.GamepadButtonDown : InputEventKind.GamepadButtonUp, pad, button);

    public void Wheel(double atMs, int x, int y, int thousandthsY) => At(atMs, InputEventKind.Wheel, 0, thousandthsY, x, y);

    public void TouchDown(double atMs, int finger, int x, int y) => At(atMs, InputEventKind.TouchDown, finger, x, y, 1);

    public void TouchMove(double atMs, int finger, int x, int y) => At(atMs, InputEventKind.TouchMove, finger, x, y);

    public void TouchUp(double atMs, int finger, int x, int y) => At(atMs, InputEventKind.TouchUp, finger, x, y, 1);

    /// <summary>The kinds of the Events the GUI has sent so far, as <c>Kind:Id</c> tokens, for compact assertions.</summary>
    public string EventLog() => Log(Host.Events);

    /// <summary>Formats GUI Events as <c>Kind:Id</c> tokens (a ValueChanged adds <c>=value</c>).</summary>
    public static string Log(IEnumerable<GuiEvent> events)
    {
        var text = new System.Text.StringBuilder();
        foreach (var e in events)
        {
            if (text.Length > 0)
            {
                text.Append(' ');
            }

            text.Append(e.Kind).Append(':').Append(e.Id);
            if (e.Kind == GuiEventKind.ValueChanged)
            {
                text.Append('=').Append(e.Value.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture));
            }
        }

        return text.ToString();
    }

    /// <summary>The Game's view of a control: how many presses and releases of it reached the Game.</summary>
    public (int Presses, int Releases) GameSaw(InputControl control, InputDevice device = default)
    {
        var presses = 0;
        var releases = 0;
        foreach (var e in Host.GameSaw)
        {
            if (e.Control == control && (device == default || e.Device == device))
            {
                presses += e.Kind == RoutedKind.Press ? 1 : 0;
                releases += e.Kind == RoutedKind.Release ? 1 : 0;
            }
        }

        return (presses, releases);
    }

    public void Dispose() => Host.Game.Dispose();
}
