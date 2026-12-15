using System;
using System.Buffers.Binary;
using System.Text;

namespace DotNetGE.Rhi.CommandStream;

/// <summary>
/// Encodes Command Stream records (ADR 0021): a little-endian sequence of 4-byte-aligned records, each a u32 header (16-bit opcode,
/// 16-bit length in words, header included) and the payload fields the opcode's <see cref="CommandSpec"/> lists, in order.
/// Every field is checked against the schema as it is written, so a layout that drifts from the schema fails at the first record.
/// A writer is not thread-safe: each Command Encoder owns one segment.
/// </summary>
public sealed class CommandStreamWriter
{
    /// <summary>The largest byte blob that fits one record. Larger Queue writes are split into several records.</summary>
    public const int MaxInlineBytes = 262_000;

    private const int MaxRecordWords = ushort.MaxValue;

    private byte[] _buffer = new byte[256];
    private int _length;
    private int _recordStart = -1;
    private CommandSpec? _spec;
    private int _field;

    /// <summary>The bytes written so far. Valid until the next write.</summary>
    public ReadOnlySpan<byte> Written => _buffer.AsSpan(0, _length);

    /// <summary>The number of bytes written so far.</summary>
    public int Length => _length;

    /// <summary>Discards everything written.</summary>
    public void Clear()
    {
        _length = 0;
        _recordStart = -1;
        _spec = null;
    }

    /// <summary>Starts a record.</summary>
    public CommandStreamWriter Begin(Opcode opcode)
    {
        if (_spec is not null)
        {
            throw new InvalidOperationException($"{_spec.Name} is still open: call End() before beginning {opcode}.");
        }

        _spec = CommandSchema.Get(opcode);
        _field = 0;
        _recordStart = _length;
        Reserve(4);
        _length += 4; // The header is filled in by End().
        return this;
    }

    /// <summary>Writes a 32-bit field.</summary>
    public CommandStreamWriter U32(uint value)
    {
        Expect(FieldKind.U32);
        Word(value);
        return this;
    }

    /// <summary>Writes a 64-bit field, low word first.</summary>
    public CommandStreamWriter U64(ulong value)
    {
        Expect(FieldKind.U64);
        Word((uint)value);
        Word((uint)(value >> 32));
        return this;
    }

    /// <summary>Writes a single-precision field.</summary>
    public CommandStreamWriter F32(float value)
    {
        Expect(FieldKind.F32);
        Word(BitConverter.SingleToUInt32Bits(value));
        return this;
    }

    /// <summary>Writes a string field as UTF-8. <see langword="null"/> is written as the empty string.</summary>
    public CommandStreamWriter Utf8(string? value)
    {
        Expect(FieldKind.Utf8);
        var text = value ?? string.Empty;
        var count = Encoding.UTF8.GetByteCount(text);
        Word((uint)count);
        var span = Padded(count);
        Encoding.UTF8.GetBytes(text, span);
        return this;
    }

    /// <summary>Writes a byte blob field.</summary>
    public CommandStreamWriter Bytes(ReadOnlySpan<byte> value)
    {
        Expect(FieldKind.Bytes);
        Word((uint)value.Length);
        value.CopyTo(Padded(value.Length));
        return this;
    }

    /// <summary>Writes an array-of-u32 field.</summary>
    public CommandStreamWriter U32Array(ReadOnlySpan<uint> values)
    {
        Expect(FieldKind.U32Array);
        Word((uint)values.Length);
        foreach (var value in values)
        {
            Word(value);
        }

        return this;
    }

    /// <summary>Writes an array-of-u64 field.</summary>
    public CommandStreamWriter U64Array(ReadOnlySpan<ulong> values)
    {
        Expect(FieldKind.U64Array);
        Word((uint)values.Length);
        foreach (var value in values)
        {
            Word((uint)value);
            Word((uint)(value >> 32));
        }

        return this;
    }

    /// <summary>Writes an array-of-float field.</summary>
    public CommandStreamWriter F32Array(ReadOnlySpan<float> values)
    {
        Expect(FieldKind.F32Array);
        Word((uint)values.Length);
        foreach (var value in values)
        {
            Word(BitConverter.SingleToUInt32Bits(value));
        }

        return this;
    }

    /// <summary>Finishes the record: checks that every field was written and fills in the header.</summary>
    public void End()
    {
        if (_spec is null)
        {
            throw new InvalidOperationException("End() without Begin().");
        }

        if (_field != _spec.Fields.Count)
        {
            throw new InvalidOperationException($"{_spec.Name} needs {_spec.Fields.Count} fields but {_field} were written (next is '{_spec.Fields[_field].Name}').");
        }

        var words = (_length - _recordStart) / 4;
        if (words > MaxRecordWords)
        {
            _length = _recordStart;
            var name = _spec.Name;
            _spec = null;
            throw new InvalidOperationException($"{name} would be {words} words; a record holds at most {MaxRecordWords}. Split large blobs.");
        }

        BinaryPrimitives.WriteUInt32LittleEndian(_buffer.AsSpan(_recordStart), (uint)_spec.Opcode | ((uint)words << 16));
        _spec = null;
        _recordStart = -1;
    }

    /// <summary>Appends whole records produced elsewhere (another encoder's segment): how a Frame's stream is assembled.</summary>
    public void Append(ReadOnlySpan<byte> records)
    {
        if (_spec is not null)
        {
            throw new InvalidOperationException($"{_spec.Name} is still open.");
        }

        if (records.Length % 4 != 0)
        {
            throw new ArgumentException("A segment is a whole number of words.", nameof(records));
        }

        Reserve(records.Length);
        records.CopyTo(_buffer.AsSpan(_length));
        _length += records.Length;
    }

    private void Expect(FieldKind kind)
    {
        if (_spec is null)
        {
            throw new InvalidOperationException($"Writing a {kind} field outside a record: call Begin() first.");
        }

        if (_field >= _spec.Fields.Count)
        {
            throw new InvalidOperationException($"{_spec.Name} has only {_spec.Fields.Count} fields.");
        }

        var expected = _spec.Fields[_field];
        if (expected.Kind != kind)
        {
            throw new InvalidOperationException($"{_spec.Name} field {_field} ('{expected.Name}') is {expected.Kind}, not {kind}.");
        }

        _field++;
    }

    private void Word(uint value)
    {
        Reserve(4);
        BinaryPrimitives.WriteUInt32LittleEndian(_buffer.AsSpan(_length), value);
        _length += 4;
    }

    /// <summary>Reserves <paramref name="count"/> bytes rounded up to a word, zero-padded, and returns the span for the bytes themselves.</summary>
    private Span<byte> Padded(int count)
    {
        var padded = (count + 3) & ~3;
        Reserve(padded);
        var start = _length;
        _buffer.AsSpan(start, padded).Clear();
        _length += padded;
        return _buffer.AsSpan(start, count);
    }

    private void Reserve(int extra)
    {
        if (_length + extra > _buffer.Length)
        {
            Array.Resize(ref _buffer, Math.Max(_buffer.Length * 2, _length + extra));
        }
    }
}
