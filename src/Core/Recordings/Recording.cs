using System;
using System.Collections.Generic;
using DotNetGE.Hosting;

namespace DotNetGE.Recordings;

/// <summary>
/// A Recording (ADR 0020): a captured Game session that replays on the headless layer. It holds a start state, then every Frame Request and Input
/// Batch in order, each Frame optionally followed by the Platform Commands the Game was expected to issue and a World-hash checkpoint. The bytes are an
/// append-only record stream (see <see cref="ToBytes"/>): each record type has its own version, so a Recording written by an older engine still reads and
/// replays, and a record type this engine does not know is skipped.
/// </summary>
[UnstableApi]
public sealed class Recording
{
    /// <summary>The version of the container (magic and record framing). The record types inside carry their own versions.</summary>
    public const uint FormatVersion = 1;

    /// <summary>Creates a Recording.</summary>
    /// <param name="start">How the session began.</param>
    /// <param name="frames">The Frames in order.</param>
    /// <param name="skippedRecords">How many records of a type this engine does not know were skipped when the bytes were read.</param>
    public Recording(RecordingStart start, IReadOnlyList<RecordedFrame> frames, int skippedRecords = 0)
    {
        ArgumentNullException.ThrowIfNull(start);
        ArgumentNullException.ThrowIfNull(frames);
        Start = start;
        Frames = frames;
        SkippedRecords = skippedRecords;
    }

    /// <summary>How the session began.</summary>
    public RecordingStart Start { get; }

    /// <summary>The Frames in the order they ran.</summary>
    public IReadOnlyList<RecordedFrame> Frames { get; }

    /// <summary>How many records of an unknown type were skipped when the bytes were read; zero for a Recording made in memory.</summary>
    public int SkippedRecords { get; }

    /// <summary>The Recording as bytes in the engine's append-only format, always written with the newest version of every record type.</summary>
    public byte[] ToBytes() => RecordingFormat.Write(this);

    /// <summary>Reads a Recording from <paramref name="bytes"/>, whatever versions its record types carry (up to the newest this engine knows).</summary>
    /// <exception cref="System.IO.InvalidDataException">The bytes are not a Recording, are damaged, or hold a record of a newer version than this engine reads.</exception>
    public static Recording FromBytes(ReadOnlySpan<byte> bytes) => RecordingFormat.Read(bytes);
}

/// <summary>How a Recording's session began (ADR 0020): the launcher configuration the Game was created with and, optionally, a Snapshot of its World.</summary>
[UnstableApi]
public sealed class RecordingStart
{
    /// <summary>Creates a start state.</summary>
    /// <param name="fixedUpdatesPerSecond">The Fixed Update rate the Game ran at.</param>
    /// <param name="maxFixedUpdatesPerFrame">The cap on Fixed Updates in one Frame.</param>
    /// <param name="snapshot">The bytes of a <see cref="DotNetGE.Ecs.Snapshot"/> of the default World taken before the first Frame, or empty for an empty World.</param>
    public RecordingStart(int fixedUpdatesPerSecond = GameOptions.DefaultFixedUpdatesPerSecond, int maxFixedUpdatesPerFrame = GameOptions.DefaultMaxFixedUpdatesPerFrame, ReadOnlyMemory<byte> snapshot = default)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(fixedUpdatesPerSecond, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(fixedUpdatesPerSecond, 1000);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxFixedUpdatesPerFrame, 1);
        FixedUpdatesPerSecond = fixedUpdatesPerSecond;
        MaxFixedUpdatesPerFrame = maxFixedUpdatesPerFrame;
        Snapshot = snapshot;
    }

    /// <summary>The Fixed Update rate the Game ran at.</summary>
    public int FixedUpdatesPerSecond { get; }

    /// <summary>The cap on Fixed Updates in one Frame.</summary>
    public int MaxFixedUpdatesPerFrame { get; }

    /// <summary>The bytes of a Snapshot of the default World to start from; empty when the session began with an empty World.</summary>
    public ReadOnlyMemory<byte> Snapshot { get; }

    /// <summary>True when the session began from a Snapshot.</summary>
    public bool HasSnapshot => !Snapshot.IsEmpty;

    /// <summary>The <see cref="GameOptions"/> that recreate the launcher configuration. The caller adds what a Recording does not hold (the Executor, a Content Area).</summary>
    public GameOptions CreateOptions() => new() { FixedUpdatesPerSecond = FixedUpdatesPerSecond, MaxFixedUpdatesPerFrame = MaxFixedUpdatesPerFrame };
}

/// <summary>One Frame of a Recording: the Frame Request and Input Batch the Game was given, and what it was seen to do (ADR 0020).</summary>
[UnstableApi]
public sealed class RecordedFrame
{
    /// <summary>Creates a recorded Frame. The arrays are not copied.</summary>
    /// <param name="request">The Frame Request.</param>
    /// <param name="events">The events of the Input Batch.</param>
    /// <param name="textArena">The Input Batch's text arena.</param>
    /// <param name="dataArena">The Input Batch's data arena.</param>
    /// <param name="expectedCommands">The Platform Commands the Game issued in this Frame, or null when they were not recorded.</param>
    /// <param name="worldHash">The <see cref="Recordings.WorldHash"/> of the Game after this Frame, or null when this Frame is not a checkpoint.</param>
    public RecordedFrame(FrameRequest request, ReadOnlyMemory<InputEvent> events, ReadOnlyMemory<char> textArena = default, ReadOnlyMemory<byte> dataArena = default, IReadOnlyList<PlatformCommand>? expectedCommands = null, ulong? worldHash = null)
    {
        Request = request;
        Events = events;
        TextArena = textArena;
        DataArena = dataArena;
        ExpectedCommands = expectedCommands;
        WorldHash = worldHash;
    }

    /// <summary>The Frame Request.</summary>
    public FrameRequest Request { get; }

    /// <summary>The events of the Input Batch.</summary>
    public ReadOnlyMemory<InputEvent> Events { get; }

    /// <summary>The Input Batch's text arena.</summary>
    public ReadOnlyMemory<char> TextArena { get; }

    /// <summary>The Input Batch's data arena.</summary>
    public ReadOnlyMemory<byte> DataArena { get; }

    /// <summary>The Input Batch of this Frame.</summary>
    public InputBatch Input => new(Events, TextArena, DataArena);

    /// <summary>The Platform Commands the Game issued in this Frame, in order, or null when they were not recorded.</summary>
    public IReadOnlyList<PlatformCommand>? ExpectedCommands { get; }

    /// <summary>The <see cref="Recordings.WorldHash"/> of the Game after this Frame, or null when this Frame is not a checkpoint.</summary>
    public ulong? WorldHash { get; }
}
