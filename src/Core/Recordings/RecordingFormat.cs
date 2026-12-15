using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using DotNetGE.Ecs;
using DotNetGE.Hosting;

namespace DotNetGE.Recordings;

/// <summary>
/// The byte format of a Recording (ADR 0020, versioned by the append-only record types of ADR 0016). All integers are little-endian.
/// <code>
/// "DNRC"  u32 container version
/// record* : u16 type, u16 version, u32 payload length, payload
/// </code>
/// Records, in order: <c>Start</c> (the launcher configuration), an optional <c>StartSnapshot</c>, then per Frame a <c>Frame</c> record that may be
/// followed by a <c>SurfaceDpi</c> (written only when the display density is not the default), a <c>Commands</c> and a <c>Checkpoint</c> record for that Frame. A record type this reader does not know is skipped; a known type
/// with a version newer than this reader knows is refused, because skipping it would change what the Game is shown. Every older version of every
/// record type stays readable: Frame version 1 had no lifecycle and no Surface generation, so the lifecycle reads as Active and the generation is
/// derived (it advances whenever the Surface size or display scale differs from the previous Frame's).
/// </summary>
internal static class RecordingFormat
{
    internal const uint Magic = 0x43524E44; // "DNRC" read as little-endian bytes.

    internal const ushort StartType = 1;
    internal const ushort StartSnapshotType = 2;
    internal const ushort FrameType = 16;
    internal const ushort CommandsType = 17;
    internal const ushort CheckpointType = 18;
    internal const ushort SurfaceDpiType = 19;

    internal const ushort StartVersion = 1;
    internal const ushort StartSnapshotVersion = 1;
    internal const ushort FrameVersion = 2;
    internal const ushort CommandsVersion = 1;
    internal const ushort CheckpointVersion = 1;
    internal const ushort SurfaceDpiVersion = 1;

    private const int EventSize = 28;

    public static byte[] Write(Recording recording)
    {
        var output = new ByteWriter();
        output.U32(Magic);
        output.U32(Recording.FormatVersion);

        var start = new ByteWriter();
        start.I32(recording.Start.FixedUpdatesPerSecond);
        start.I32(recording.Start.MaxFixedUpdatesPerFrame);
        Append(output, StartType, StartVersion, start);

        if (recording.Start.HasSnapshot)
        {
            var snapshot = new ByteWriter();
            snapshot.I32(recording.Start.Snapshot.Length);
            snapshot.Bytes(recording.Start.Snapshot.Span);
            Append(output, StartSnapshotType, StartSnapshotVersion, snapshot);
        }

        foreach (var frame in recording.Frames)
        {
            Append(output, FrameType, FrameVersion, WriteFrame(frame));

            // The display density (ADR 0033) is its own record, written only when it is not the default, so a Recording of a Game that never sees one is byte for byte what it was.
            if (frame.Request.Surface.PhysicalDpi != SurfaceDescription.DefaultPhysicalDpi)
            {
                var dpi = new ByteWriter();
                dpi.F32(frame.Request.Surface.PhysicalDpi);
                Append(output, SurfaceDpiType, SurfaceDpiVersion, dpi);
            }

            if (frame.ExpectedCommands is { } commands)
            {
                Append(output, CommandsType, CommandsVersion, WriteCommands(commands));
            }

            if (frame.WorldHash is { } hash)
            {
                var checkpoint = new ByteWriter();
                checkpoint.U64(hash);
                Append(output, CheckpointType, CheckpointVersion, checkpoint);
            }
        }

        return output.ToArray();
    }

    public static Recording Read(ReadOnlySpan<byte> bytes)
    {
        var reader = new Cursor(bytes.ToArray());
        if (bytes.Length < 8 || reader.U32() != Magic)
        {
            throw new InvalidDataException("The bytes are not a Recording.");
        }

        var container = reader.U32();
        if (container != Recording.FormatVersion)
        {
            throw new InvalidDataException($"The Recording has container version {container}; this engine reads version {Recording.FormatVersion}.");
        }

        var startFixed = 0;
        var startMax = 0;
        byte[]? snapshot = null;
        var frames = new List<RecordedFrame>();
        var skipped = 0;
        Pending? pending = null;
        var generation = 0u;
        (int Width, int Height, float Scale) lastSurface = (-1, -1, 0f);

        while (reader.Remaining > 0)
        {
            var type = reader.U16();
            var version = reader.U16();
            var length = reader.I32();
            if (length < 0 || length > reader.Remaining)
            {
                throw new InvalidDataException($"The Recording is damaged: a record of type {type} claims {length} bytes but {reader.Remaining} remain.");
            }

            var payload = new Cursor(reader.Take(length).ToArray());
            switch (type)
            {
                case StartType:
                    CheckVersion("Start", version, StartVersion);
                    if (startFixed != 0)
                    {
                        throw new InvalidDataException("The Recording is damaged: a second Start record.");
                    }

                    startFixed = payload.I32();
                    startMax = payload.I32();
                    if (startFixed is < 1 or > 1000 || startMax < 1)
                    {
                        throw new InvalidDataException($"The Recording is damaged: a Start record with {startFixed} Fixed Updates per second and a cap of {startMax}.");
                    }

                    break;
                case StartSnapshotType:
                    CheckVersion("StartSnapshot", version, StartSnapshotVersion);
                    if (startFixed == 0 || snapshot is not null || frames.Count > 0 || pending is not null)
                    {
                        throw new InvalidDataException("The Recording is damaged: a StartSnapshot record that is not directly after the Start record.");
                    }

                    snapshot = payload.Take(payload.Count(1)).ToArray();
                    break;
                case FrameType:
                    CheckVersion("Frame", version, FrameVersion);
                    if (startFixed == 0)
                    {
                        throw new InvalidDataException("The Recording is damaged: a Frame record before the Start record.");
                    }

                    Flush(frames, ref pending);
                    pending = ReadFrame(payload, version, ref generation, ref lastSurface);
                    break;
                case SurfaceDpiType:
                    CheckVersion("SurfaceDpi", version, SurfaceDpiVersion);
                    if (pending is null || pending.Dpi is not null)
                    {
                        throw new InvalidDataException("The Recording is damaged: a SurfaceDpi record that does not follow a Frame record.");
                    }

                    pending.Dpi = payload.F32();
                    break;
                case CommandsType:
                    CheckVersion("Commands", version, CommandsVersion);
                    if (pending is null || pending.Commands is not null)
                    {
                        throw new InvalidDataException("The Recording is damaged: a Commands record that does not follow a Frame record.");
                    }

                    pending.Commands = ReadCommands(payload);
                    break;
                case CheckpointType:
                    CheckVersion("Checkpoint", version, CheckpointVersion);
                    if (pending is null || pending.Hash is not null)
                    {
                        throw new InvalidDataException("The Recording is damaged: a Checkpoint record that does not follow a Frame record.");
                    }

                    pending.Hash = payload.U64();
                    break;
                default:
                    skipped++;
                    continue;
            }

            if (payload.Remaining != 0)
            {
                throw new InvalidDataException($"The Recording is damaged: a record of type {type} has {payload.Remaining} bytes left over.");
            }
        }

        Flush(frames, ref pending);
        if (startFixed == 0)
        {
            throw new InvalidDataException("The Recording is damaged: it has no Start record.");
        }

        return new Recording(new RecordingStart(startFixed, startMax, snapshot ?? default), frames, skipped);
    }

    private static void CheckVersion(string name, ushort version, ushort newest)
    {
        if (version == 0 || version > newest)
        {
            throw new InvalidDataException($"The Recording has a {name} record of version {version}; this engine reads versions 1 to {newest}. It was made by a newer engine.");
        }
    }

    private static void Flush(List<RecordedFrame> frames, ref Pending? pending)
    {
        if (pending is { } done)
        {
            var request = done.Request;
            if (done.Dpi is { } dpi)
            {
                var surface = request.Surface;
                request = new FrameRequest(request.Timestamp, new SurfaceDescription(surface.Width, surface.Height, surface.DisplayScale, surface.Generation, dpi), request.Lifecycle);
            }

            frames.Add(new RecordedFrame(request, done.Events, done.Text, done.Data, done.Commands, done.Hash));
            pending = null;
        }
    }

    private static void Append(ByteWriter output, ushort type, ushort version, ByteWriter payload)
    {
        output.U16(type);
        output.U16(version);
        output.I32(payload.Length);
        output.Bytes(payload.ToArray());
    }

    private static ByteWriter WriteFrame(RecordedFrame frame)
    {
        var w = new ByteWriter();
        var request = frame.Request;
        w.U64((ulong)request.Timestamp.Ticks);
        w.I32(request.Surface.Width);
        w.I32(request.Surface.Height);
        w.F32(request.Surface.DisplayScale);
        w.U32(request.Surface.Generation);
        w.U8((byte)request.Lifecycle);

        var events = frame.Events.Span;
        w.I32(events.Length);
        foreach (var e in events)
        {
            w.I32((int)e.Kind);
            w.U64((ulong)e.TimestampTicks);
            w.I32(e.A);
            w.I32(e.B);
            w.I32(e.C);
            w.I32(e.D);
        }

        var text = frame.TextArena.Span;
        w.I32(text.Length);
        foreach (var c in text)
        {
            w.U16(c);
        }

        w.I32(frame.DataArena.Length);
        w.Bytes(frame.DataArena.Span);
        return w;
    }

    private static Pending ReadFrame(Cursor c, ushort version, ref uint generation, ref (int Width, int Height, float Scale) lastSurface)
    {
        var timestamp = TimeSpan.FromTicks((long)c.U64());
        var width = c.I32();
        var height = c.I32();
        var scale = c.F32();
        uint surfaceGeneration;
        var lifecycle = LifecycleState.Active;
        if (version >= 2)
        {
            surfaceGeneration = c.U32();
            var raw = c.U8();
            if (!Enum.IsDefined((LifecycleState)raw))
            {
                throw new InvalidDataException($"The Recording is damaged: a Frame has lifecycle {raw}.");
            }

            lifecycle = (LifecycleState)raw;
            generation = surfaceGeneration;
        }
        else
        {
            // Version 1 had no Surface generation: derive one that advances with every change of the Surface, starting at the headless layer's 1.
            if (generation == 0)
            {
                generation = 1;
            }
            else if (lastSurface != (width, height, scale))
            {
                generation++;
            }

            surfaceGeneration = generation;
        }

        lastSurface = (width, height, scale);

        var eventCount = c.Count(EventSize);
        var events = new InputEvent[eventCount];
        for (var i = 0; i < eventCount; i++)
        {
            var kind = (InputEventKind)c.I32();
            var ticks = (long)c.U64();
            events[i] = new InputEvent(kind, TimeSpan.FromTicks(ticks), c.I32(), c.I32(), c.I32(), c.I32());
        }

        var textLength = c.Count(2);
        var text = new char[textLength];
        for (var i = 0; i < textLength; i++)
        {
            text[i] = (char)c.U16();
        }

        var data = c.Take(c.Count(1)).ToArray();
        return new Pending(new FrameRequest(timestamp, new SurfaceDescription(width, height, scale, surfaceGeneration), lifecycle), events, text, data);
    }

    private static ByteWriter WriteCommands(IReadOnlyList<PlatformCommand> commands)
    {
        var w = new ByteWriter();
        w.I32(commands.Count);
        foreach (var command in commands)
        {
            w.I32((int)command.Kind);
            if (command.Text is { } text)
            {
                w.U8(1);
                w.String(text);
            }
            else
            {
                w.U8(0);
            }

            w.I32((int)command.Area);
            w.I32(command.Id);
            w.I32(command.Data.Length);
            w.Bytes(command.Data.Span);
        }

        return w;
    }

    private static PlatformCommand[] ReadCommands(Cursor c)
    {
        var count = c.Count(17);
        var commands = new PlatformCommand[count];
        for (var i = 0; i < count; i++)
        {
            var kind = (PlatformCommandKind)c.I32();
            var text = c.U8() != 0 ? c.String() : null;
            var area = (StorageArea)c.I32();
            var id = c.I32();
            var data = c.Take(c.Count(1)).ToArray();
            commands[i] = new PlatformCommand(kind, text, area, id, data);
        }

        return commands;
    }

    private sealed class Pending
    {
        public Pending(FrameRequest request, InputEvent[] events, char[] text, byte[] data)
        {
            Request = request;
            Events = events;
            Text = text;
            Data = data;
        }

        public FrameRequest Request { get; }

        public InputEvent[] Events { get; }

        public char[] Text { get; }

        public byte[] Data { get; }

        public PlatformCommand[]? Commands { get; set; }

        public ulong? Hash { get; set; }

        public float? Dpi { get; set; }
    }

    /// <summary>Reads little-endian values and refuses, with a Recording-specific error, anything that runs past the end.</summary>
    private sealed class Cursor
    {
        private readonly byte[] _data;
        private int _position;

        public Cursor(byte[] data)
        {
            _data = data;
        }

        public int Remaining => _data.Length - _position;

        public byte U8() => Take(1)[0];

        public ushort U16() => BinaryPrimitives.ReadUInt16LittleEndian(Take(2));

        public uint U32() => BinaryPrimitives.ReadUInt32LittleEndian(Take(4));

        public int I32() => BinaryPrimitives.ReadInt32LittleEndian(Take(4));

        public ulong U64() => BinaryPrimitives.ReadUInt64LittleEndian(Take(8));

        public float F32() => BinaryPrimitives.ReadSingleLittleEndian(Take(4));

        /// <summary>A count that must be non-negative and cannot exceed the bytes left when each item needs at least <paramref name="minimumItemBytes"/>.</summary>
        public int Count(int minimumItemBytes)
        {
            var count = I32();
            if (count < 0 || (long)count * minimumItemBytes > Remaining)
            {
                throw new InvalidDataException($"The Recording is damaged: a count of {count} does not fit the bytes that follow.");
            }

            return count;
        }

        public string String()
        {
            var length = Count(2);
            var source = Take(length * 2);
            var chars = new char[length];
            for (var i = 0; i < length; i++)
            {
                chars[i] = (char)BinaryPrimitives.ReadUInt16LittleEndian(source.Slice(i * 2, 2));
            }

            return new string(chars);
        }

        public ReadOnlySpan<byte> Take(int count)
        {
            if (count < 0 || count > Remaining)
            {
                throw new InvalidDataException($"The Recording is damaged: it ends early, {count} more bytes were expected.");
            }

            var span = new ReadOnlySpan<byte>(_data, _position, count);
            _position += count;
            return span;
        }
    }
}
