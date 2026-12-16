using System;
using System.Collections.Generic;
using DotNetGE.DebugUi;
using DotNetGE.Ecs;
using DotNetGE.Gui.Renderer;
using DotNetGE.Hosting;
using DotNetGE.Input;
using DotNetGE.Platform.Headless;
using DotNetGE.Systems;

namespace DotNetGE.DebugUi.Cases;

/// <summary>
/// A headless 50 Hz Game with a Debug UI attached, the way the GUI Renderer's System would drive it: each Frame the input is routed first, then, in the Update Phase, the service appends the Frame's draw commands.
/// <see cref="GameSaw"/> is what the Game itself was shown of the input, after the overlay took its share.
/// </summary>
internal sealed class DebugRig : IDisposable
{
    private readonly HeadlessPlatformLayer _layer = new();

    public DebugRig(Action<DebugUiService>? setup = null, InputRouter? behind = null, float displayScale = 1f)
    {
        Ui = new DebugUiService { Font = 7 };
        var systems = new List<SystemDescriptor>
        {
            new("Probe.Update", Phase.Update, (_, _) =>
            {
                foreach (var e in Game!.Input.FrameSnapshot.Events)
                {
                    GameSaw.Add(e);
                }
            }),
            new("DebugUi.Draw", Phase.Update, (world, _) =>
            {
                Commands.Clear();
                Ui.Append(world, displayScale, Commands);
            }),
        };
        Game = new Game(systems, new GameOptions { FixedUpdatesPerSecond = 50 });
        _layer.Run(Game);
        if (displayScale != 1f)
        {
            _layer.Resize(1280, 720, displayScale);
        }

        if (behind is not null)
        {
            Game.Input.GuiRouter = behind;
        }

        Ui.Attach(Game);
        setup?.Invoke(Ui);
    }

    public Game Game { get; }

    public World World => Game.World;

    public DebugUiService Ui { get; }

    /// <summary>The draw commands of the last Frame.</summary>
    public List<GuiDrawCommand> Commands { get; } = [];

    /// <summary>Every routed event of every Frame that the Game saw, in order.</summary>
    public List<RoutedEvent> GameSaw { get; } = [];

    public static TimeSpan Ms(double milliseconds) => TimeSpan.FromTicks((long)Math.Round(milliseconds * TimeSpan.TicksPerMillisecond));

    /// <summary>Runs <paramref name="count"/> Frames of <paramref name="milliseconds"/> each.</summary>
    public void Step(double milliseconds = 20, int count = 1)
    {
        for (var i = 0; i < count; i++)
        {
            _layer.Step(Ms(milliseconds));
        }
    }

    /// <summary>Scripts an event <paramref name="atMs"/> milliseconds after the layer's clock now, so inside the next Frame when that is under its length.</summary>
    public void At(double atMs, InputEventKind kind, int a = 0, int b = 0, int c = 0, int d = 0)
    {
        var at = _layer.Clock + Ms(atMs);
        _layer.ScriptInput(at, new InputEvent(kind, at, a, b, c, d));
    }

    public void Move(double atMs, int x, int y) => At(atMs, InputEventKind.PointerMove, x, y);

    public void Down(double atMs, int x, int y) => At(atMs, InputEventKind.PointerDown, 0, x, y, 1);

    public void Up(double atMs, int x, int y) => At(atMs, InputEventKind.PointerUp, 0, x, y, 1);

    public void Wheel(double atMs, int x, int y) => At(atMs, InputEventKind.Wheel, 0, 1000, x, y);

    public void KeyDown(double atMs, int scancode, bool repeat = false) => At(atMs, InputEventKind.KeyDown, scancode, 0, 0, repeat ? 1 : 0);

    public void KeyUp(double atMs, int scancode) => At(atMs, InputEventKind.KeyUp, scancode);

    /// <summary>A click of the primary button at (x, y), scripted <paramref name="atMs"/> into the next Frame, run as one Frame.</summary>
    public void Click(int x, int y, double atMs)
    {
        Move(atMs, x, y);
        Down(atMs + 2, x, y);
        Up(atMs + 4, x, y);
        Step(20);
    }

    /// <summary>How many presses and releases of <paramref name="control"/> the Game saw.</summary>
    public (int Presses, int Releases) Saw(InputControl control)
    {
        var presses = 0;
        var releases = 0;
        foreach (var e in GameSaw)
        {
            if (e.Control.Kind != control.Kind || e.Control.Code != control.Code)
            {
                continue;
            }

            if (e.Kind == RoutedKind.Press)
            {
                presses++;
            }
            else if (e.Kind == RoutedKind.Release)
            {
                releases++;
            }
        }

        return (presses, releases);
    }

    /// <summary>How many routed events of <paramref name="kind"/> the Game saw.</summary>
    public int Saw(RoutedKind kind)
    {
        var count = 0;
        foreach (var e in GameSaw)
        {
            if (e.Kind == kind)
            {
                count++;
            }
        }

        return count;
    }

    /// <summary>The text of every text command of the last Frame, in order.</summary>
    public List<string> Texts()
    {
        var texts = new List<string>();
        foreach (var command in Commands)
        {
            if (command.Kind == GuiDrawKind.Text)
            {
                texts.Add(command.Literal!.Text);
            }
        }

        return texts;
    }

    public void Dispose() => Game.Dispose();
}
