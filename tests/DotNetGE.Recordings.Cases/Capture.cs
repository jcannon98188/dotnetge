using System;
using System.Collections.Generic;
using DotNetGE.Hosting;
using DotNetGE.Platform.Headless;

namespace DotNetGE.Recordings.Cases;

/// <summary>
/// Makes a Recording of a Tally Game run on the headless layer without the recorder, which a Release build does not have: it notes the Frame Request and
/// Input Batch the Game saw and the Platform Commands it issued from outside, through the same seam the recorder uses. This lets the portable Cases
/// (which run in Release on NativeAOT and WASM) build their own Recordings; the recorder itself is covered by the Debug-only tests.
/// </summary>
public sealed class Capture : IDisposable
{
    private readonly List<RecordedFrame> _frames = [];
    private readonly ReadOnlyMemory<byte> _snapshot;
    private (FrameRequest Request, InputEvent[] Events, char[] Text, byte[] Data)? _seen;

    /// <summary>Creates the Game and the layer, before any Frame has run.</summary>
    /// <param name="spawnInStartup">See <see cref="TallyGame.Create"/>; without it the Recording starts from a Snapshot.</param>
    /// <param name="options">The Game's options; null means the defaults.</param>
    public Capture(bool spawnInStartup, GameOptions? options = null)
        : this((gameOptions, notice) => TallyGame.Create(gameOptions, spawnInStartup, notice), options, startFromSnapshot: false)
    {
    }

    /// <summary>Creates a layer and a Game made by <paramref name="create"/>, before any Frame has run.</summary>
    /// <param name="create">Makes the Game; it must call the callback it is given first thing in the Input Phase of every Frame, as <see cref="TallyGame.Create"/> does.</param>
    /// <param name="options">The Game's options; null means the defaults.</param>
    /// <param name="startFromSnapshot">Whether the Recording starts from a Snapshot even when the World holds no Entity (the World may hold only Resources and Events).</param>
    public Capture(Func<GameOptions, Action<PlatformService>, Game> create, GameOptions? options, bool startFromSnapshot)
    {
        Options = options ?? new GameOptions();
        Game = create(Options, platform =>
        {
            var input = platform.Input;
            _seen = (platform.Request, input.Events.ToArray(), input.TextArena.ToArray(), input.DataArena.ToArray());
        });
        _snapshot = startFromSnapshot || Game.World.EntityCount > 0 ? Game.World.TakeSnapshot().Bytes.ToArray() : default(ReadOnlyMemory<byte>);
        Layer = new HeadlessPlatformLayer();
        Layer.Run(Game);
    }

    public GameOptions Options { get; }

    public Game Game { get; }

    public HeadlessPlatformLayer Layer { get; }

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

        _frames.Add(new RecordedFrame(seen.Request, seen.Events, seen.Text, seen.Data, commands, WorldHash.Of(Game)));
    }

    /// <summary>Plays <see cref="Scenario"/> and returns the Recording of it.</summary>
    public Recording RunScenario()
    {
        Scenario.Run(Layer, Frame);
        return new Recording(new RecordingStart(Options.FixedUpdatesPerSecond, Options.MaxFixedUpdatesPerFrame, _snapshot), _frames.ToArray());
    }

    public void Dispose() => Game.Dispose();
}
