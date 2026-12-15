using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace DotNetGE.Rhi.CommandStream;

/// <summary>Thrown when bytes are not a valid Command Stream: an unknown opcode (fatal by design, ADR 0021), a truncated or mis-sized record or bad text.</summary>
public sealed class CommandStreamException : Exception
{
    /// <summary>Creates the exception.</summary>
    public CommandStreamException(string message)
        : base(message)
    {
    }
}

/// <summary>One decoded record: the opcode and its fields by name. Values are plain data, so tests assert on them without the encoder's help.</summary>
public sealed class DecodedCommand
{
    private readonly object[] _values;

    internal DecodedCommand(CommandSpec spec, object[] values)
    {
        Spec = spec;
        _values = values;
    }

    /// <summary>The opcode's layout.</summary>
    public CommandSpec Spec { get; }

    /// <summary>The opcode.</summary>
    public Opcode Opcode => Spec.Opcode;

    /// <summary>The opcode's name.</summary>
    public string Name => Spec.Name;

    /// <summary>A 32-bit field.</summary>
    public uint U32(string field) => Get<uint>(field, FieldKind.U32);

    /// <summary>A 64-bit field.</summary>
    public ulong U64(string field) => Get<ulong>(field, FieldKind.U64);

    /// <summary>A float field.</summary>
    public float F32(string field) => Get<float>(field, FieldKind.F32);

    /// <summary>A string field.</summary>
    public string Utf8(string field) => Get<string>(field, FieldKind.Utf8);

    /// <summary>A byte blob field.</summary>
    public ReadOnlySpan<byte> Bytes(string field) => Get<byte[]>(field, FieldKind.Bytes);

    /// <summary>An array-of-u32 field.</summary>
    public ReadOnlySpan<uint> U32Array(string field) => Get<uint[]>(field, FieldKind.U32Array);

    /// <summary>An array-of-u64 field.</summary>
    public ReadOnlySpan<ulong> U64Array(string field) => Get<ulong[]>(field, FieldKind.U64Array);

    /// <summary>An array-of-float field.</summary>
    public ReadOnlySpan<float> F32Array(string field) => Get<float[]>(field, FieldKind.F32Array);

    /// <summary>One line such as <c>Draw(vertexCount=3, instanceCount=1, firstVertex=0, firstInstance=0)</c>, for failure messages and dumps.</summary>
    public override string ToString()
    {
        var text = new StringBuilder(Name).Append('(');
        for (var i = 0; i < _values.Length; i++)
        {
            if (i > 0)
            {
                text.Append(", ");
            }

            text.Append(Spec.Fields[i].Name).Append('=');
            switch (_values[i])
            {
                case string s:
                    text.Append('"').Append(s).Append('"');
                    break;
                case byte[] b:
                    text.Append('<').Append(b.Length.ToString(CultureInfo.InvariantCulture)).Append(" bytes>");
                    break;
                case uint[] a:
                    text.Append('[').Append(string.Join(',', a)).Append(']');
                    break;
                case ulong[] a:
                    text.Append('[').Append(string.Join(',', a)).Append(']');
                    break;
                case float[] a:
                    text.Append('[').Append(string.Join(',', a)).Append(']');
                    break;
                default:
                    text.Append(Convert.ToString(_values[i], CultureInfo.InvariantCulture));
                    break;
            }
        }

        return text.Append(')').ToString();
    }

    private T Get<T>(string field, FieldKind kind)
    {
        var index = Spec.IndexOf(field);
        if (index < 0)
        {
            throw new ArgumentException($"{Name} has no field '{field}'.", nameof(field));
        }

        if (Spec.Fields[index].Kind != kind)
        {
            throw new ArgumentException($"{Name}.{field} is {Spec.Fields[index].Kind}, not {kind}.", nameof(field));
        }

        return (T)_values[index];
    }
}

/// <summary>Decodes Command Streams (ADR 0021). The null Backend's recording and the test assertions on it are built on it; a real Backend's executor reads the same layout.</summary>
public static class CommandStreamReader
{
    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    /// <summary>Decodes every record in <paramref name="stream"/>, which must be a whole number of valid records.</summary>
    /// <exception cref="CommandStreamException">The bytes are not a valid stream.</exception>
    public static IReadOnlyList<DecodedCommand> Decode(ReadOnlySpan<byte> stream)
    {
        if (stream.Length % 4 != 0)
        {
            throw new CommandStreamException($"The stream is {stream.Length} bytes, not a whole number of words.");
        }

        var commands = new List<DecodedCommand>();
        var position = 0;
        while (position < stream.Length)
        {
            if (stream.Length - position < 4)
            {
                throw new CommandStreamException($"Truncated record header at byte {position}.");
            }

            var header = BinaryPrimitives.ReadUInt32LittleEndian(stream[position..]);
            var opcode = (ushort)(header & 0xFFFF);
            var words = (int)(header >> 16);
            if (!CommandSchema.TryGet(opcode, out var spec))
            {
                throw new CommandStreamException($"Unknown opcode {opcode} at byte {position}.");
            }

            if (words < 1 || (long)words * 4 > stream.Length - position)
            {
                throw new CommandStreamException($"{spec.Name} at byte {position} claims {words} words but only {(stream.Length - position) / 4} remain.");
            }

            commands.Add(DecodeRecord(spec, stream.Slice(position + 4, (words - 1) * 4), position));
            position += words * 4;
        }

        return commands;
    }

    private static DecodedCommand DecodeRecord(CommandSpec spec, ReadOnlySpan<byte> payload, int position)
    {
        var values = new object[spec.Fields.Count];
        var cursor = 0;
        for (var i = 0; i < values.Length; i++)
        {
            var field = spec.Fields[i];
            try
            {
                values[i] = ReadField(field.Kind, payload, ref cursor);
            }
            catch (ArgumentException e) when (e is not ArgumentNullException)
            {
                throw new CommandStreamException($"{spec.Name} at byte {position}: field '{field.Name}' is not valid text.");
            }
            catch (CommandStreamException e)
            {
                throw new CommandStreamException($"{spec.Name} at byte {position}: field '{field.Name}': {e.Message}");
            }
        }

        if (cursor != payload.Length)
        {
            throw new CommandStreamException($"{spec.Name} at byte {position} has {payload.Length - cursor} bytes beyond its schema.");
        }

        return new DecodedCommand(spec, values);
    }

    private static object ReadField(FieldKind kind, ReadOnlySpan<byte> payload, ref int cursor)
    {
        switch (kind)
        {
            case FieldKind.U32:
                return Word(payload, ref cursor);
            case FieldKind.U64:
            {
                var low = Word(payload, ref cursor);
                return low | ((ulong)Word(payload, ref cursor) << 32);
            }

            case FieldKind.F32:
                return BitConverter.UInt32BitsToSingle(Word(payload, ref cursor));
            case FieldKind.Utf8:
                return StrictUtf8.GetString(Blob(payload, ref cursor));
            case FieldKind.Bytes:
                return Blob(payload, ref cursor).ToArray();
            case FieldKind.U32Array:
            {
                var values = new uint[Count(payload, ref cursor, 4)];
                for (var i = 0; i < values.Length; i++)
                {
                    values[i] = Word(payload, ref cursor);
                }

                return values;
            }

            case FieldKind.U64Array:
            {
                var values = new ulong[Count(payload, ref cursor, 8)];
                for (var i = 0; i < values.Length; i++)
                {
                    var low = Word(payload, ref cursor);
                    values[i] = low | ((ulong)Word(payload, ref cursor) << 32);
                }

                return values;
            }

            case FieldKind.F32Array:
            {
                var values = new float[Count(payload, ref cursor, 4)];
                for (var i = 0; i < values.Length; i++)
                {
                    values[i] = BitConverter.UInt32BitsToSingle(Word(payload, ref cursor));
                }

                return values;
            }

            default:
                throw new CommandStreamException("Unknown field kind " + kind);
        }
    }

    private static uint Word(ReadOnlySpan<byte> payload, ref int cursor)
    {
        if (payload.Length - cursor < 4)
        {
            throw new CommandStreamException("the record ends before the field does");
        }

        var value = BinaryPrimitives.ReadUInt32LittleEndian(payload[cursor..]);
        cursor += 4;
        return value;
    }

    private static int Count(ReadOnlySpan<byte> payload, ref int cursor, int elementSize)
    {
        var count = Word(payload, ref cursor);
        if ((long)count * elementSize > payload.Length - cursor)
        {
            throw new CommandStreamException($"an array of {count} elements does not fit the record");
        }

        return (int)count;
    }

    private static ReadOnlySpan<byte> Blob(ReadOnlySpan<byte> payload, ref int cursor)
    {
        var length = Word(payload, ref cursor);
        var padded = ((long)length + 3) & ~3L;
        if (padded > payload.Length - cursor)
        {
            throw new CommandStreamException($"a blob of {length} bytes does not fit the record");
        }

        var bytes = payload.Slice(cursor, (int)length);
        cursor += (int)padded;
        return bytes;
    }
}
