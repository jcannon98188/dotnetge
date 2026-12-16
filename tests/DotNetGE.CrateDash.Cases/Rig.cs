using System;
using System.Collections.Generic;
using DotNetGE.Ecs;
using DotNetGE.Hosting;
using DotNetGE.Platform.Headless;
using DotNetGE.Recordings;

namespace CrateDash.Cases;

/// <summary>
/// One Crate Dash session on the headless layer's virtual clock: the Game as a player's machine runs it (the Input bridge, the HUD and the audio cues on), fed scripted input
/// in milliseconds of virtual time. Every Frame is noted, from outside through the Platform seam the recorder uses, so a session turns into a Recording without the recorder
/// (a Release build has none).
/// </summary>
public sealed class Rig : IDisposable
{
    /// <summary>One Frame is one Fixed Update at the Game's 50 Hz.</summary>
    public const double FrameMs = 1000.0 / CrateDashHost.Hz;

    private readonly List<RecordedFrame> _recorded = [];
    private readonly ReadOnlyMemory<byte> _snapshot;
    private (FrameRequest Request, InputEvent[] Events, char[] Text, byte[] Data)? _seen;

    /// <summary>Creates the Game and the layer; no Frame has run.</summary>
    public Rig(Action<CrateDashOptions>? configure = null)
    {
        var options = new CrateDashOptions
        {
            OnInput = platform =>
            {
                var input = platform.Input;
                _seen = (platform.Request, input.Events.ToArray(), input.TextArena.ToArray(), input.DataArena.ToArray());
            },
        };
        configure?.Invoke(options);
        Options = CrateDashHost.DefaultOptions();
        Host = new CrateDashHost(Options, options);
        _snapshot = Host.Game.World.EntityCount > 0 ? Host.Game.World.TakeSnapshot().Bytes.ToArray() : default(ReadOnlyMemory<byte>);
        Layer = new HeadlessPlatformLayer();
        Layer.Run(Host.Game);
    }

    public GameOptions Options { get; }

    public CrateDashHost Host { get; }

    public Game Game => Host.Game;

    public World World => Host.Game.World;

    public HeadlessPlatformLayer Layer { get; }

    /// <summary>Virtual milliseconds as a time span, exactly.</summary>
    public static TimeSpan Ms(double milliseconds) => TimeSpan.FromTicks((long)Math.Round(milliseconds * TimeSpan.TicksPerMillisecond));

    /// <summary>Runs <paramref name="count"/> Frames of one Fixed Update each, noting each.</summary>
    public void Step(int count = 1)
    {
        for (var i = 0; i < count; i++)
        {
            Frame(() => Layer.Step(Ms(FrameMs)));
        }
    }

    /// <summary>Runs one operation that may produce a Frame and, when it did, notes the Frame with the commands it issued and the World hash after it.</summary>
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

    /// <summary>The Recording of the Frames run so far.</summary>
    public Recording Record() => new(new RecordingStart(Options.FixedUpdatesPerSecond, Options.MaxFixedUpdatesPerFrame, _snapshot), _recorded.ToArray());

    /// <summary>Holds a key down from <paramref name="downMs"/> to <paramref name="upMs"/> of virtual time.</summary>
    public void Hold(double downMs, double upMs, int scancode)
    {
        Layer.ScriptInput(Ms(downMs), new InputEvent(InputEventKind.KeyDown, Ms(downMs), scancode, 0));
        Layer.ScriptInput(Ms(upMs), new InputEvent(InputEventKind.KeyUp, Ms(upMs), scancode));
    }

    /// <summary>Presses a pointer button down and up at <paramref name="x"/>, <paramref name="y"/> (physical pixels).</summary>
    public void Click(double atMs, int x, int y)
    {
        Layer.ScriptInput(Ms(atMs), new InputEvent(InputEventKind.PointerMove, Ms(atMs), x, y));
        Layer.ScriptInput(Ms(atMs + 1), new InputEvent(InputEventKind.PointerDown, Ms(atMs + 1), 0, x, y, 1));
        Layer.ScriptInput(Ms(atMs + 2), new InputEvent(InputEventKind.PointerUp, Ms(atMs + 2), 0, x, y, 1));
    }

    public void Dispose() => Host.Dispose();
}
