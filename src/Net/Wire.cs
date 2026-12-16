using System;
using System.Buffers.Binary;
using System.IO;
using System.Text;

namespace DotNetGE.Net;

/// <summary>A growable little-endian byte buffer the replication protocol writes into. Values use LEB128 variable-length integers where a number is usually small.</summary>
internal sealed class WireWriter
{
    private byte[] _data;

    public WireWriter(int capacity = 256)
    {
        _data = new byte[capacity];
    }

    public int Length { get; private set; }

    public void Clear() => Length = 0;

    public byte[] ToArray() => _data.AsSpan(0, Length).ToArray();

    public ReadOnlySpan<byte> AsSpan() => _data.AsSpan(0, Length);

    public void U8(byte value) => Take(1)[0] = value;

    public void U16(ushort value) => BinaryPrimitives.WriteUInt16LittleEndian(Take(2), value);

    public void U32(uint value) => BinaryPrimitives.WriteUInt32LittleEndian(Take(4), value);

    public void U64(ulong value) => BinaryPrimitives.WriteUInt64LittleEndian(Take(8), value);

    public void Bytes(ReadOnlySpan<byte> bytes) => bytes.CopyTo(Take(bytes.Length));

    public void Var(ulong value)
    {
        while (value >= 0x80)
        {
            U8((byte)(value | 0x80));
            value >>= 7;
        }

        U8((byte)value);
    }

    public void String(string value)
    {
        var count = Encoding.UTF8.GetByteCount(value);
        Var((ulong)count);
        Encoding.UTF8.GetBytes(value, Take(count));
    }

    private Span<byte> Take(int count)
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

/// <summary>Reads what <see cref="WireWriter"/> wrote. Anything malformed (a packet from a damaged or hostile peer) throws <see cref="InvalidDataException"/>, which the caller turns into a dropped packet.</summary>
internal ref struct WireReader
{
    private readonly ReadOnlySpan<byte> _data;
    private int _position;

    public WireReader(ReadOnlySpan<byte> data)
    {
        _data = data;
        _position = 0;
    }

    public readonly int Remaining => _data.Length - _position;

    public byte U8() => Take(1)[0];

    public ushort U16() => BinaryPrimitives.ReadUInt16LittleEndian(Take(2));

    public uint U32() => BinaryPrimitives.ReadUInt32LittleEndian(Take(4));

    public ulong U64() => BinaryPrimitives.ReadUInt64LittleEndian(Take(8));

    public ReadOnlySpan<byte> Bytes(int count) => Take(count);

    public ulong Var()
    {
        ulong result = 0;
        for (var shift = 0; shift < 64; shift += 7)
        {
            var b = U8();
            result |= (ulong)(b & 0x7F) << shift;
            if ((b & 0x80) == 0)
            {
                return result;
            }
        }

        throw new InvalidDataException("A variable-length integer is longer than 64 bits.");
    }

    /// <summary>A count that must fit in what is left: every item takes at least <paramref name="minimumItemBytes"/> bytes, so a damaged count cannot make the reader allocate or loop for ever.</summary>
    public int Count(int minimumItemBytes)
    {
        var value = Var();
        if (value > (ulong)(Remaining / Math.Max(1, minimumItemBytes)))
        {
            throw new InvalidDataException("A count is larger than the packet that holds it.");
        }

        return (int)value;
    }

    public string String()
    {
        var count = Count(1);
        return Encoding.UTF8.GetString(Take(count));
    }

    private ReadOnlySpan<byte> Take(int count)
    {
        if (count < 0 || count > _data.Length - _position)
        {
            throw new InvalidDataException("The packet ends before the value it announces.");
        }

        var span = _data.Slice(_position, count);
        _position += count;
        return span;
    }
}
