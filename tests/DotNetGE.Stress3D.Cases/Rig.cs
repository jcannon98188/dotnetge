using System;
using System.Collections.Generic;
using DotNetGE.Ecs;
using DotNetGE.Hosting;
using DotNetGE.Platform.Headless;
using DotNetGE.Recordings;

namespace Stress3D.Cases;

/// <summary>
/// One stress session on the headless layer's virtual clock: the Game as a player's machine runs it (the Input bridge on), fed scripted input in milliseconds of virtual time. Every Frame is
/// noted, from outside through the Platform seam the recorder uses, so a session turns into a Recording without the recorder (a Release build has none).
/// </summary>
public sealed class Rig : IDisposable
{
    /// <summary>One Frame is one Fixed Update at the Game's 50 Hz.</summary>
    public const double FrameMs = 1000.0 / StressHost.Hz;

    private readonly List<RecordedFrame> _recorded = [];
    private readonly ReadOnlyMemory<byte> _snapshot;
    private (FrameRequest Request, InputEvent[] Events, char[] Text, byte[] Data)? _seen;

    /// <summary>Creates the Game and the layer; no Frame has run.</summary>
    public Rig(Action<StressOptions>? configure = null)
    {
        var options = new StressOptions
        {
            OnInput = platform =>
            {
                var input = platform.Input;
                _seen = (platform.Request, input.Events.ToArray(), input.TextArena.ToArray(), input.DataArena.ToArray());
            },
        };
        configure?.Invoke(options);
        Options = StressHost.DefaultOptions();
        Host = new StressHost(Options, options);
        _snapshot = Host.Game.World.EntityCount > 0 ? Host.Game.World.TakeSnapshot().Bytes.ToArray() : default(ReadOnlyMemory<byte>);
        Layer = new HeadlessPlatformLayer();
        Layer.Run(Host.Game);
    }

    public GameOptions Options { get; }

    public StressHost Host { get; }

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

    public void Dispose() => Host.Dispose();
}
