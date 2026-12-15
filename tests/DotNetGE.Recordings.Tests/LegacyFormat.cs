#if DOTNETGE_RECORDER
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using DotNetGE.Hosting;
using DotNetGE.Recordings;

namespace DotNetGE.Recordings.Tests;

/// <summary>
/// An independent writer of the Recording format as it was when the Frame record was at version 1: a Frame Request carried its time and Surface size and
/// scale but not the Surface generation or the lifecycle. It exists to make the committed legacy Recording of the corpus, so the current reader is
/// checked against bytes it did not itself write (ADR 0020: an older record-type version still replays). It shares no code with the engine's writer.
/// </summary>
internal static class LegacyFormat
{
    public static byte[] WriteFrameVersion1(Recording recording)
    {
        var output = new List<byte>();
        U32(output, 0x43524E44);
        U32(output, 1);

        var start = new List<byte>();
        I32(start, recording.Start.FixedUpdatesPerSecond);
        I32(start, recording.Start.MaxFixedUpdatesPerFrame);
        Record(output, 1, 1, start);
        if (recording.Start.HasSnapshot)
        {
            var snapshot = new List<byte>();
            I32(snapshot, recording.Start.Snapshot.Length);
            snapshot.AddRange(recording.Start.Snapshot.ToArray());
            Record(output, 2, 1, snapshot);
        }

        foreach (var frame in recording.Frames)
        {
            if (frame.Request.Lifecycle != LifecycleState.Active)
            {
                throw new InvalidOperationException("Frame version 1 has no lifecycle: only Active Frames can be written.");
            }

            var payload = new List<byte>();
            U64(payload, (ulong)frame.Request.Timestamp.Ticks);
            I32(payload, frame.Request.Surface.Width);
            I32(payload, frame.Request.Surface.Height);
            F32(payload, frame.Request.Surface.DisplayScale);
            I32(payload, frame.Events.Length);
            foreach (var e in frame.Events.Span)
            {
                I32(payload, (int)e.Kind);
                U64(payload, (ulong)e.TimestampTicks);
                I32(payload, e.A);
                I32(payload, e.B);
                I32(payload, e.C);
                I32(payload, e.D);
            }

            I32(payload, frame.TextArena.Length);
            foreach (var c in frame.TextArena.Span)
            {
                U16(payload, c);
            }

            I32(payload, frame.DataArena.Length);
            payload.AddRange(frame.DataArena.ToArray());
            Record(output, 16, 1, payload);

            if (frame.ExpectedCommands is { } commands)
            {
                var list = new List<byte>();
                I32(list, commands.Count);
                foreach (var command in commands)
                {
                    I32(list, (int)command.Kind);
                    if (command.Text is { } text)
                    {
                        list.Add(1);
                        I32(list, text.Length);
                        foreach (var c in text)
                        {
                            U16(list, c);
                        }
                    }
                    else
                    {
                        list.Add(0);
                    }

                    I32(list, (int)command.Area);
                    I32(list, command.Id);
                    I32(list, command.Data.Length);
                    list.AddRange(command.Data.ToArray());
                }

                Record(output, 17, 1, list);
            }

            if (frame.WorldHash is { } hash)
            {
                var checkpoint = new List<byte>();
                U64(checkpoint, hash);
                Record(output, 18, 1, checkpoint);
            }
        }

        return output.ToArray();
    }

    private static void Record(List<byte> output, ushort type, ushort version, List<byte> payload)
    {
        U16(output, type);
        U16(output, version);
        I32(output, payload.Count);
        output.AddRange(payload);
    }

    private static void U16(List<byte> o, ushort v)
    {
        Span<byte> b = stackalloc byte[2];
        BinaryPrimitives.WriteUInt16LittleEndian(b, v);
        o.AddRange(b.ToArray());
    }

    private static void U32(List<byte> o, uint v)
    {
        Span<byte> b = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(b, v);
        o.AddRange(b.ToArray());
    }

    private static void I32(List<byte> o, int v) => U32(o, (uint)v);

    private static void U64(List<byte> o, ulong v)
    {
        Span<byte> b = stackalloc byte[8];
        BinaryPrimitives.WriteUInt64LittleEndian(b, v);
        o.AddRange(b.ToArray());
    }

    private static void F32(List<byte> o, float v) => U32(o, BitConverter.SingleToUInt32Bits(v));
}
#endif
