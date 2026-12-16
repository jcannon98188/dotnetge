using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Text;

namespace DotNetGE.Rhi.WebGpu;

/// <summary>The kinds of Completion Record the JS executor appends to the completion ring (ADR 0021): everything WebGPU reports asynchronously.</summary>
public enum CompletionKind : ushort
{
    /// <summary>An asynchronously created pipeline is ready.</summary>
    PipelineReady = 1,

    /// <summary>An asynchronously created pipeline failed to compile.</summary>
    PipelineFailed = 2,

    /// <summary>The bytes a buffer or texture readback asked for.</summary>
    Readback = 3,

    /// <summary>A Frame has finished on the GPU (<c>onSubmittedWorkDone</c>).</summary>
    FrameDone = 4,

    /// <summary>A WebGPU validation, out-of-memory or uncaptured error.</summary>
    Error = 5,

    /// <summary>The device was lost.</summary>
    DeviceLost = 6,
}

/// <summary>Which table a pipeline Completion Record's slot indexes.</summary>
public enum PipelineKind : uint
{
    /// <summary>A render pipeline.</summary>
    Render = 1,

    /// <summary>A compute pipeline.</summary>
    Compute = 2,
}

/// <summary>One decoded Completion Record. Which properties are meaningful depends on <see cref="Kind"/>.</summary>
public sealed class CompletionRecord
{
    internal CompletionRecord(CompletionKind kind)
    {
        Kind = kind;
    }

    /// <summary>The kind.</summary>
    public CompletionKind Kind { get; }

    /// <summary>For pipeline records, which pipeline table <see cref="Slot"/> indexes.</summary>
    public PipelineKind Pipeline { get; internal set; }

    /// <summary>For pipeline records, the slot of the handle the pipeline was created under.</summary>
    public uint Slot { get; internal set; }

    /// <summary>For <see cref="CompletionKind.Readback"/>, the ticket of the request.</summary>
    public uint Ticket { get; internal set; }

    /// <summary>For <see cref="CompletionKind.FrameDone"/>, the Frame index.</summary>
    public ulong Frame { get; internal set; }

    /// <summary>For failures and errors, the message; for <see cref="CompletionKind.DeviceLost"/>, the reason.</summary>
    public string? Message { get; internal set; }

    /// <summary>For <see cref="CompletionKind.DeviceLost"/>, the device's own message.</summary>
    public string? Detail { get; internal set; }

    /// <summary>For <see cref="CompletionKind.Readback"/>, the bytes.</summary>
    public byte[]? Data { get; internal set; }

    /// <inheritdoc />
    public override string ToString() => Kind switch
    {
        CompletionKind.PipelineReady => $"PipelineReady({Pipeline} slot {Slot})",
        CompletionKind.PipelineFailed => $"PipelineFailed({Pipeline} slot {Slot}: {Message})",
        CompletionKind.Readback => $"Readback(ticket {Ticket}, {Data?.Length ?? 0} bytes)",
        CompletionKind.FrameDone => $"FrameDone({Frame})",
        CompletionKind.Error => $"Error({Message})",
        _ => $"DeviceLost({Message}: {Detail})",
    };
}

/// <summary>
/// Reads the completion ring (ADR 0021): each record is a little-endian u32 header (kind in the low 16 bits, length in words in the high 16) and a payload
/// of u32 words, strings and blobs padded to a word as in the Command Stream. The JS executor writes it; the Backend drains it at Frame start.
/// </summary>
public static class CompletionRecords
{
    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    /// <summary>Decodes a run of whole records.</summary>
    /// <exception cref="FormatException">The bytes are not whole, valid records.</exception>
    public static IReadOnlyList<CompletionRecord> Decode(ReadOnlySpan<byte> bytes)
    {
        var records = new List<CompletionRecord>();
        var position = 0;
        while (position < bytes.Length)
        {
            if (bytes.Length - position < 4)
            {
                throw new FormatException("Truncated completion record header.");
            }

            var header = BinaryPrimitives.ReadUInt32LittleEndian(bytes[position..]);
            var kind = (CompletionKind)(header & 0xFFFF);
            var words = (int)(header >> 16);
            if (words < 1 || (long)words * 4 > bytes.Length - position)
            {
                throw new FormatException($"Completion record {kind} claims {words} words but fewer remain.");
            }

            var payload = bytes.Slice(position + 4, (words - 1) * 4);
            records.Add(DecodeOne(kind, payload));
            position += words * 4;
        }

        return records;
    }

    private static CompletionRecord DecodeOne(CompletionKind kind, ReadOnlySpan<byte> payload)
    {
        var cursor = 0;
        var record = new CompletionRecord(kind);
        switch (kind)
        {
            case CompletionKind.PipelineReady:
                record.Pipeline = (PipelineKind)Word(payload, ref cursor);
                record.Slot = Word(payload, ref cursor);
                break;
            case CompletionKind.PipelineFailed:
                record.Pipeline = (PipelineKind)Word(payload, ref cursor);
                record.Slot = Word(payload, ref cursor);
                record.Message = Text(payload, ref cursor);
                break;
            case CompletionKind.Readback:
                record.Ticket = Word(payload, ref cursor);
                record.Data = Blob(payload, ref cursor).ToArray();
                break;
            case CompletionKind.FrameDone:
                record.Frame = Word(payload, ref cursor) | ((ulong)Word(payload, ref cursor) << 32);
                break;
            case CompletionKind.Error:
                record.Message = Text(payload, ref cursor);
                break;
            case CompletionKind.DeviceLost:
                record.Message = Text(payload, ref cursor);
                record.Detail = Text(payload, ref cursor);
                break;
            default:
                throw new FormatException($"Unknown completion record kind {(ushort)kind}.");
        }

        if (cursor != payload.Length)
        {
            throw new FormatException($"Completion record {kind} has {payload.Length - cursor} bytes beyond its layout.");
        }

        return record;
    }

    private static uint Word(ReadOnlySpan<byte> payload, ref int cursor)
    {
        if (payload.Length - cursor < 4)
        {
            throw new FormatException("A completion record ends before its fields do.");
        }

        var value = BinaryPrimitives.ReadUInt32LittleEndian(payload[cursor..]);
        cursor += 4;
        return value;
    }

    private static ReadOnlySpan<byte> Blob(ReadOnlySpan<byte> payload, ref int cursor)
    {
        var length = Word(payload, ref cursor);
        var padded = ((long)length + 3) & ~3L;
        if (padded > payload.Length - cursor)
        {
            throw new FormatException("A completion record's blob does not fit.");
        }

        var bytes = payload.Slice(cursor, (int)length);
        cursor += (int)padded;
        return bytes;
    }

    private static string Text(ReadOnlySpan<byte> payload, ref int cursor)
    {
        try
        {
            return StrictUtf8.GetString(Blob(payload, ref cursor));
        }
        catch (ArgumentException)
        {
            throw new FormatException("A completion record's text is not valid UTF-8.");
        }
    }
}
