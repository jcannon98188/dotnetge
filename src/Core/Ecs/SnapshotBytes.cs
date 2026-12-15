using System;
using System.Buffers.Binary;
using System.IO;

namespace DotNetGE.Ecs;

/// <summary>Appends little-endian values to a growing byte array: the one writer of the Snapshot format, so the bytes are the same on every platform.</summary>
internal sealed class ByteWriter
{
    private byte[] _data = new byte[1024];

    public int Length { get; private set; }

    public byte[] ToArray() => _data.AsSpan(0, Length).ToArray();

    public void U8(byte value) => Span(1)[0] = value;

    public void U16(ushort value) => BinaryPrimitives.WriteUInt16LittleEndian(Span(2), value);

    public void U32(uint value) => BinaryPrimitives.WriteUInt32LittleEndian(Span(4), value);

    public void I32(int value) => BinaryPrimitives.WriteInt32LittleEndian(Span(4), value);

    public void U64(ulong value) => BinaryPrimitives.WriteUInt64LittleEndian(Span(8), value);

    public void F32(float value) => BinaryPrimitives.WriteSingleLittleEndian(Span(4), value);

    public void Bytes(ReadOnlySpan<byte> bytes) => bytes.CopyTo(Span(bytes.Length));

    /// <summary>A UTF-16 string as its length in code units and then each code unit, so no encoder is involved.</summary>
    public void String(string value)
    {
        I32(value.Length);
        var target = Span(value.Length * 2);
        for (var i = 0; i < value.Length; i++)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(target.Slice(i * 2, 2), value[i]);
        }
    }

    /// <summary>Reserves <paramref name="count"/> bytes at the end and returns them for the caller to fill.</summary>
    public Span<byte> Reserve(int count) => Span(count);

    private Span<byte> Span(int count)
    {
        if (Length + count > _data.Length)
        {
            Array.Resize(ref _data, Math.Max(_data.Length * 2, Length + count));
        }

        var span = _data.AsSpan(Length, count);
        Length += count;
        return span;
    }
}

/// <summary>Reads what <see cref="ByteWriter"/> wrote and refuses, with a clear error, anything that runs past the end or is not a plausible size.</summary>
internal sealed class ByteReader
{
    private readonly byte[] _data;

    public ByteReader(byte[] data)
    {
        _data = data;
    }

    public int Position { get; private set; }

    public int Remaining => _data.Length - Position;

    public byte U8() => Take(1)[0];

    public ushort U16() => BinaryPrimitives.ReadUInt16LittleEndian(Take(2));

    public uint U32() => BinaryPrimitives.ReadUInt32LittleEndian(Take(4));

    public int I32() => BinaryPrimitives.ReadInt32LittleEndian(Take(4));

    public ulong U64() => BinaryPrimitives.ReadUInt64LittleEndian(Take(8));

    public float F32() => BinaryPrimitives.ReadSingleLittleEndian(Take(4));

    public ReadOnlySpan<byte> Bytes(int count) => Take(count);

    /// <summary>A count that must be non-negative and cannot exceed the bytes left when each item needs at least <paramref name="minimumItemBytes"/>.</summary>
    public int Count(int minimumItemBytes)
    {
        var count = I32();
        if (count < 0 || (long)count * minimumItemBytes > Remaining)
        {
            throw new InvalidDataException($"The Snapshot is damaged: a count of {count} at byte {Position - 4} does not fit the bytes that follow.");
        }

        return count;
    }

    public string String()
    {
        var length = Count(2);
        var source = Take(length * 2);
        return string.Create(length, source.ToArray(), static (chars, bytes) =>
        {
            for (var i = 0; i < chars.Length; i++)
            {
                chars[i] = (char)BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(i * 2, 2));
            }
        });
    }

    private ReadOnlySpan<byte> Take(int count)
    {
        if (count < 0 || count > Remaining)
        {
            throw new InvalidDataException($"The Snapshot is damaged: it ends at byte {_data.Length} but {count} more bytes were expected at byte {Position}.");
        }

        var span = new ReadOnlySpan<byte>(_data, Position, count);
        Position += count;
        return span;
    }
}
