#if DOTNETGE_RECORDER
using System;
using System.Collections.Generic;
using DotNetGE.Hosting;

namespace DotNetGE.Recordings;

/// <summary>What a <see cref="FrameRecorder"/> captures besides the Frame Requests and Input Batches.</summary>
[UnstableApi]
public sealed class RecorderOptions
{
    /// <summary>Every this many Frames the recorder stores a <see cref="WorldHash"/> checkpoint; 1 (the default) checks every Frame and 0 stores none.</summary>
    public int CheckpointEvery { get; set; } = 1;

    /// <summary>Whether to store the Platform Commands the Game issues in each Frame, so a replay can check them. The default is true.</summary>
    public bool RecordCommands { get; set; } = true;
}

/// <summary>
/// The recorder of ADR 0020: it watches one <see cref="Game"/> from before its first Frame and captures every Frame Request and Input Batch it is
/// given, with the Platform Commands it issued and World-hash checkpoints, as a <see cref="Recording"/> the headless layer can replay. A dev launcher
/// attaches it to a live session. It is a dev tool: the Sdk defines <c>DOTNETGE_RECORDER</c> in every configuration except Release, and without the
/// symbol this type, its API lines and the Game's hooks are not compiled at all.
/// </summary>
[UnstableApi]
public sealed class FrameRecorder : IDisposable
{
    private readonly Game _game;
    private readonly RecorderOptions _options;
    private readonly RecordingStart _start;
    private readonly List<RecordedFrame> _frames = [];
    private FrameRequest _request;
    private InputEvent[] _events = [];
    private char[] _text = [];
    private byte[] _data = [];
    private bool _inFrame;
    private bool _attached;

    /// <summary>Starts recording <paramref name="game"/>. The Game must not have run a Frame yet.</summary>
    /// <param name="game">The Game to watch.</param>
    /// <param name="options">What to capture; null means the defaults.</param>
    /// <exception cref="InvalidOperationException">The Game has run a Frame or is already being recorded.</exception>
    /// <exception cref="NotSupportedException">A World other than the default one already holds Entities, which a start Snapshot does not capture.</exception>
    public FrameRecorder(Game game, RecorderOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(game);
        _game = game;
        _options = options ?? new RecorderOptions();
        ArgumentOutOfRangeException.ThrowIfNegative(_options.CheckpointEvery);
        if (game.HasRunFrames)
        {
            throw new InvalidOperationException("A recording starts before the Game's first Frame: the start state is the Game as created, optionally with a Snapshot of its default World.");
        }

        for (var i = 1; i < game.Worlds.Count; i++)
        {
            if (game.Worlds[i].EntityCount > 0)
            {
                throw new NotSupportedException("A Recording's start Snapshot holds the default World only, and another World already holds Entities.");
            }
        }

        var snapshot = game.World.EntityCount > 0 ? game.World.TakeSnapshot().Bytes.ToArray() : default(ReadOnlyMemory<byte>);
        _start = new RecordingStart(game.Services.Get<TimeService>().FixedUpdatesPerSecond, game.MaxFixedUpdates, snapshot);
        game.Attach(this);
        _attached = true;
    }

    /// <summary>The number of Frames recorded so far.</summary>
    public int FrameCount => _frames.Count;

    /// <summary>Stops recording and returns what was captured. A Frame that was running (or failed) when this is called is not part of it.</summary>
    public Recording Finish()
    {
        Detach();
        return new Recording(_start, _frames.ToArray());
    }

    /// <summary>Stops recording and discards what was captured.</summary>
    public void Dispose() => Detach();

    internal void FrameStarted(in FrameRequest request, in InputBatch input)
    {
        _request = request;
        _events = input.Events.ToArray();
        _text = input.TextArena.ToArray();
        _data = input.DataArena.ToArray();
        _inFrame = true;
    }

    internal void FrameFinished(IReadOnlyList<PlatformCommand> issued)
    {
        if (!_inFrame)
        {
            return;
        }

        _inFrame = false;
        var number = _frames.Count + 1;
        var commands = _options.RecordCommands ? Copy(issued) : null;
        ulong? hash = _options.CheckpointEvery > 0 && number % _options.CheckpointEvery == 0 ? WorldHash.Of(_game) : null;
        _frames.Add(new RecordedFrame(_request, _events, _text, _data, commands, hash));
    }

    private static PlatformCommand[] Copy(IReadOnlyList<PlatformCommand> commands)
    {
        var copy = new PlatformCommand[commands.Count];
        for (var i = 0; i < copy.Length; i++)
        {
            copy[i] = commands[i];
        }

        return copy;
    }

    private void Detach()
    {
        if (_attached)
        {
            _attached = false;
            _game.Detach(this);
        }
    }
}
#endif
