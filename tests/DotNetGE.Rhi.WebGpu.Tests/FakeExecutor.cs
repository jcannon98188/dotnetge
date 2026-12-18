using System;
using System.Collections.Generic;
using DotNetGE.Rhi.CommandStream;
using DotNetGE.Rhi.WebGpu;

namespace DotNetGE.Rhi.WebGpu.Tests;

/// <summary>A stand-in for the JS executor: it keeps every stream it is given and answers with Completion Records the test scripts.</summary>
internal sealed class FakeExecutor : IGpuExecutor
{
    private readonly Queue<byte[]> _inbox = new();
    private readonly Queue<byte[]> _ready = new();

    /// <summary>Every call to <see cref="Execute"/>: the stream and the arena it was given.</summary>
    public List<(byte[] Stream, byte[] Arena)> Calls { get; } = [];

    /// <summary>The Features the fake device was created with, as the browser names them.</summary>
    public IReadOnlyList<string> Features { get; set; } = [];

    /// <summary>Whether <see cref="TryWaitIdle"/> can block, like the conformance host's Worker bridge.</summary>
    public bool CanBlock { get; set; }

    /// <summary>Runs after each Execute; the test answers the stream it was given by calling <see cref="Complete"/>.</summary>
    public Action<IReadOnlyList<DecodedCommand>>? OnExecute { get; set; }

    /// <summary>How many Drain calls returned a size request instead of records.</summary>
    public int SizeRequests { get; private set; }

    public void Execute(ReadOnlySpan<byte> stream, ReadOnlySpan<byte> arena)
    {
        Calls.Add((stream.ToArray(), arena.ToArray()));
        OnExecute?.Invoke(CommandStreamReader.Decode(stream));
    }

    /// <summary>Queues a Completion Record that becomes visible to Drain once the executor goes idle (or at once when <see cref="CanBlock"/> is false).</summary>
    public void Complete(byte[] record)
    {
        if (CanBlock)
        {
            _inbox.Enqueue(record);
        }
        else
        {
            _ready.Enqueue(record);
        }
    }

    public int Drain(Span<byte> destination)
    {
        if (_ready.Count == 0)
        {
            return 0;
        }

        if (_ready.Peek().Length > destination.Length)
        {
            SizeRequests++;
            return -_ready.Peek().Length;
        }

        var written = 0;
        while (_ready.Count > 0 && _ready.Peek().Length <= destination.Length - written)
        {
            var record = _ready.Dequeue();
            record.CopyTo(destination[written..]);
            written += record.Length;
        }

        return written;
    }

    public bool TryWaitIdle()
    {
        if (!CanBlock)
        {
            return false;
        }

        while (_inbox.Count > 0)
        {
            _ready.Enqueue(_inbox.Dequeue());
        }

        return true;
    }
}

/// <summary>Builds Completion Record bytes the way the JS executor does, so the codec and the Backend are tested against the wire format.</summary>
internal static class Records
{
    public static byte[] PipelineReady(PipelineKind kind, uint slot) => Record(CompletionKind.PipelineReady, Word((uint)kind), Word(slot));

    public static byte[] PipelineFailed(PipelineKind kind, uint slot, string message) => Record(CompletionKind.PipelineFailed, Word((uint)kind), Word(slot), Blob(System.Text.Encoding.UTF8.GetBytes(message)));

    public static byte[] FrameDone(ulong frame) => Record(CompletionKind.FrameDone, Word((uint)frame), Word((uint)(frame >> 32)));

    public static byte[] Readback(uint ticket, byte[] data) => Record(CompletionKind.Readback, Word(ticket), Blob(data));

    public static byte[] Error(string message) => Record(CompletionKind.Error, Blob(System.Text.Encoding.UTF8.GetBytes(message)));

    public static byte[] DeviceLost(string reason, string message) =>
        Record(CompletionKind.DeviceLost, Blob(System.Text.Encoding.UTF8.GetBytes(reason)), Blob(System.Text.Encoding.UTF8.GetBytes(message)));

    private static byte[] Word(uint value) => BitConverter.GetBytes(value);

    private static byte[] Blob(byte[] data)
    {
        var padded = new byte[4 + ((data.Length + 3) & ~3)];
        BitConverter.GetBytes((uint)data.Length).CopyTo(padded, 0);
        data.CopyTo(padded, 4);
        return padded;
    }

    private static byte[] Record(CompletionKind kind, params byte[][] parts)
    {
        var payload = 0;
        foreach (var part in parts)
        {
            payload += part.Length;
        }

        var bytes = new byte[4 + payload];
        BitConverter.GetBytes(((uint)((bytes.Length / 4) << 8)) | (uint)kind).CopyTo(bytes, 0);
        var at = 4;
        foreach (var part in parts)
        {
            part.CopyTo(bytes, at);
            at += part.Length;
        }

        return bytes;
    }
}
