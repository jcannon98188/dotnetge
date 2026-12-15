using System;
using System.Collections.Generic;
using System.Linq;
using DotNetGE.Rhi.CommandStream;

namespace DotNetGE.Rhi.Null;

/// <summary>
/// One Frame's Command Stream as the null Backend recorded it (ADR 0021): the Queue segment (resource creation and destruction and Queue writes, in call order)
/// followed by each submitted encoder's segment in submission order. Tests assert on the decoded commands.
/// </summary>
public sealed class RecordedFrame
{
    private IReadOnlyList<DecodedCommand>? _commands;

    internal RecordedFrame(ulong index, byte[] stream)
    {
        Index = index;
        Stream = stream;
    }

    /// <summary>The Frame number, from the Device's <see cref="Device.FrameIndex"/>.</summary>
    public ulong Index { get; }

    /// <summary>The raw bytes: the exact stream a browser Backend would replay.</summary>
    public ReadOnlyMemory<byte> Stream { get; }

    /// <summary>Every record, decoded.</summary>
    public IReadOnlyList<DecodedCommand> Commands => _commands ??= CommandStreamReader.Decode(Stream.Span);

    /// <summary>The opcode names in order, the quickest thing to assert on.</summary>
    public IReadOnlyList<string> Names => Commands.Select(c => c.Name).ToArray();

    /// <summary>The records with a given opcode.</summary>
    public IReadOnlyList<DecodedCommand> Of(Opcode opcode) => Commands.Where(c => c.Opcode == opcode).ToArray();

    /// <summary>One line per record, for failure messages.</summary>
    public string Dump() => string.Join(Environment.NewLine, Commands.Select(c => c.ToString()));
}
