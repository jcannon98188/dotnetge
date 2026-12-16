using System;
using System.Buffers.Binary;
using System.Runtime.InteropServices;

namespace DotNetGE.Audio.Browser;

/// <summary>
/// The wire format between the WebAudio Backend and its engine (ADR 0025): the Game, possibly in a Worker, sends the engine on the page a few kinds of message
/// and reads fixed-size completion records back. Everything is little-endian. The bytes are pinned by <c>tests/DotNetGE.Audio.Cases/webaudio-wire.json</c>, which
/// the C# and the JavaScript Cases both read.
/// <list type="bullet">
/// <item><description><b>Add clip</b> (20 bytes and the samples): kind 1, three zero bytes, the clip number, the channel count, the sample rate, the frame count (all <c>int32</c>), then the interleaved 16-bit samples.</description></item>
/// <item><description><b>Remove clip</b> (8 bytes): kind 2, three zero bytes, the clip number.</description></item>
/// <item><description><b>Commands</b> (16 bytes and 64 per command): kind 3, three zero bytes, the command count (<c>int32</c>), the Frame's time in ticks (<c>int64</c>), then each command as its kind, its flags, two zero bytes, the clip (<c>int32</c>), the Voice (<c>uint64</c>), its time in ticks (<c>int64</c>), the pitch (<c>float32</c>), eight gains (<c>float32</c>) and four reserved zero bytes.</description></item>
/// <item><description><b>Completion</b> (24 bytes, engine to Game): the completion kind, three zero bytes, the value (<c>int32</c>), the Voice (<c>uint64</c>) and the mix frame (<c>int64</c>).</description></item>
/// </list>
/// </summary>
[UnstableApi]
public static class WebAudioProtocol
{
    /// <summary>The kind byte of an add-clip message.</summary>
    public const byte AddClipKind = 1;

    /// <summary>The kind byte of a remove-clip message.</summary>
    public const byte RemoveClipKind = 2;

    /// <summary>The kind byte of a command batch.</summary>
    public const byte CommandsKind = 3;

    /// <summary>The size of the add-clip header, before the samples.</summary>
    public const int AddClipHeaderSize = 20;

    /// <summary>The size of a remove-clip message.</summary>
    public const int RemoveClipSize = 8;

    /// <summary>The size of the command batch header, before the commands.</summary>
    public const int CommandsHeaderSize = 16;

    /// <summary>The size of one command in a batch.</summary>
    public const int CommandSize = 64;

    /// <summary>The size of one completion record.</summary>
    public const int CompletionSize = 24;

    /// <summary>The number of bytes <see cref="WriteAddClip"/> writes for <paramref name="clip"/>.</summary>
    public static int AddClipSize(AudioClip clip)
    {
        ArgumentNullException.ThrowIfNull(clip);
        return AddClipHeaderSize + (clip.Samples.Length * sizeof(short));
    }

    /// <summary>The number of bytes <see cref="WriteCommands"/> writes for <paramref name="count"/> commands.</summary>
    public static int CommandsSize(int count) => CommandsHeaderSize + (count * CommandSize);

    /// <summary>Writes the add-clip message of <paramref name="data"/> as clip number <paramref name="clip"/> and returns its length.</summary>
    public static int WriteAddClip(Span<byte> destination, int clip, AudioClip data)
    {
        var size = AddClipSize(data);
        var target = destination[..size];
        target[..AddClipHeaderSize].Clear();
        target[0] = AddClipKind;
        BinaryPrimitives.WriteInt32LittleEndian(target[4..], clip);
        BinaryPrimitives.WriteInt32LittleEndian(target[8..], data.Channels);
        BinaryPrimitives.WriteInt32LittleEndian(target[12..], data.SampleRate);
        BinaryPrimitives.WriteInt32LittleEndian(target[16..], data.FrameCount);
        var samples = data.Samples;
        var body = target[AddClipHeaderSize..];
        if (BitConverter.IsLittleEndian)
        {
            MemoryMarshal.AsBytes(samples).CopyTo(body);
        }
        else
        {
            for (var i = 0; i < samples.Length; i++)
            {
                BinaryPrimitives.WriteInt16LittleEndian(body[(i * sizeof(short))..], samples[i]);
            }
        }

        return size;
    }

    /// <summary>Writes the remove-clip message of clip number <paramref name="clip"/> and returns its length.</summary>
    public static int WriteRemoveClip(Span<byte> destination, int clip)
    {
        var target = destination[..RemoveClipSize];
        target.Clear();
        target[0] = RemoveClipKind;
        BinaryPrimitives.WriteInt32LittleEndian(target[4..], clip);
        return RemoveClipSize;
    }

    /// <summary>Writes the batch of <paramref name="commands"/> for the Frame at <paramref name="ticks"/> and returns its length.</summary>
    public static int WriteCommands(Span<byte> destination, ReadOnlySpan<AudioCommand> commands, long ticks)
    {
        var size = CommandsSize(commands.Length);
        var target = destination[..size];
        target.Clear();
        target[0] = CommandsKind;
        BinaryPrimitives.WriteInt32LittleEndian(target[4..], commands.Length);
        BinaryPrimitives.WriteInt64LittleEndian(target[8..], ticks);
        for (var i = 0; i < commands.Length; i++)
        {
            ref readonly var command = ref commands[i];
            var record = target.Slice(CommandsHeaderSize + (i * CommandSize), CommandSize);
            record[0] = (byte)command.Kind;
            record[1] = (byte)command.Flags;
            BinaryPrimitives.WriteInt32LittleEndian(record[4..], command.Clip);
            BinaryPrimitives.WriteUInt64LittleEndian(record[8..], command.Voice);
            BinaryPrimitives.WriteInt64LittleEndian(record[16..], command.Ticks);
            BinaryPrimitives.WriteSingleLittleEndian(record[24..], command.Pitch);
            for (var c = 0; c < AudioFormat.MaxChannels; c++)
            {
                BinaryPrimitives.WriteSingleLittleEndian(record[(28 + (c * sizeof(float)))..], command.Gains[c]);
            }
        }

        return size;
    }

    /// <summary>Reads the completion record at the start of <paramref name="source"/>. Returns false when fewer than <see cref="CompletionSize"/> bytes are there.</summary>
    public static bool TryReadCompletion(ReadOnlySpan<byte> source, out AudioCompletion completion)
    {
        if (source.Length < CompletionSize)
        {
            completion = default;
            return false;
        }

        completion = new AudioCompletion
        {
            Kind = (AudioCompletionKind)source[0],
            Value = BinaryPrimitives.ReadInt32LittleEndian(source[4..]),
            Voice = BinaryPrimitives.ReadUInt64LittleEndian(source[8..]),
            Frame = BinaryPrimitives.ReadInt64LittleEndian(source[16..]),
        };
        return true;
    }

    /// <summary>Writes <paramref name="completion"/> as a completion record and returns its length. The engine writes these in JavaScript; a host that stands in for it, such as a test's, writes them here.</summary>
    public static int WriteCompletion(Span<byte> destination, in AudioCompletion completion)
    {
        var target = destination[..CompletionSize];
        target.Clear();
        target[0] = (byte)completion.Kind;
        BinaryPrimitives.WriteInt32LittleEndian(target[4..], completion.Value);
        BinaryPrimitives.WriteUInt64LittleEndian(target[8..], completion.Voice);
        BinaryPrimitives.WriteInt64LittleEndian(target[16..], completion.Frame);
        return CompletionSize;
    }
}
