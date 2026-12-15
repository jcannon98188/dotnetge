using System;
using System.Buffers.Binary;
using System.Runtime.InteropServices;
using DotNetGE.Hosting;

namespace DotNetGE.Platform.Browser;

/// <summary>
/// The binary layout of an Input Batch message (ADR 0021, ADR 0016), all little-endian and 4-byte aligned. A 16-byte header
/// (<c>u32 channel = 1, u32 eventCount, u32 textUnits, u32 dataBytes</c>) is followed by <c>eventCount</c> records of
/// <see cref="BrowserProtocol.InputEventSize"/> bytes (<c>u32 kind, u32 zero, i64 ticks, i32 a, b, c, d</c>, exactly the layout of
/// <see cref="InputEvent"/> in memory), then the UTF-16 text arena (<c>textUnits</c> chars, padded with zeros to 4 bytes), then the data arena
/// (<c>dataBytes</c> bytes, padded the same way). The decoder is strict: any inconsistency is a rejected message, never an exception, and a
/// text or data reference outside its arena is rejected so a Game cannot be handed an out-of-bounds slice.
/// </summary>
[UnstableApi]
public static class InputMessageCodec
{
    private const int HeaderSize = 16;

    /// <summary>Encodes a message.</summary>
    public static byte[] Encode(ReadOnlySpan<InputEvent> events, ReadOnlySpan<char> text, ReadOnlySpan<byte> data)
    {
        var textBytes = Pad4(text.Length * 2L);
        var dataBytes = Pad4(data.Length);
        var bytes = new byte[HeaderSize + events.Length * BrowserProtocol.InputEventSize + textBytes + dataBytes];
        var span = bytes.AsSpan();
        BinaryPrimitives.WriteUInt32LittleEndian(span, BrowserProtocol.InputChannel);
        BinaryPrimitives.WriteUInt32LittleEndian(span[4..], (uint)events.Length);
        BinaryPrimitives.WriteUInt32LittleEndian(span[8..], (uint)text.Length);
        BinaryPrimitives.WriteUInt32LittleEndian(span[12..], (uint)data.Length);

        var offset = HeaderSize;
        foreach (var e in events)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(span[offset..], unchecked((uint)(int)e.Kind));
            BinaryPrimitives.WriteInt64LittleEndian(span[(offset + 8)..], e.TimestampTicks);
            BinaryPrimitives.WriteInt32LittleEndian(span[(offset + 16)..], e.A);
            BinaryPrimitives.WriteInt32LittleEndian(span[(offset + 20)..], e.B);
            BinaryPrimitives.WriteInt32LittleEndian(span[(offset + 24)..], e.C);
            BinaryPrimitives.WriteInt32LittleEndian(span[(offset + 28)..], e.D);
            offset += BrowserProtocol.InputEventSize;
        }

        MemoryMarshal.AsBytes(text).CopyTo(span[offset..]);
        if (!BitConverter.IsLittleEndian)
        {
            for (var i = 0; i < text.Length; i++)
            {
                BinaryPrimitives.WriteUInt16LittleEndian(span[(offset + i * 2)..], text[i]);
            }
        }

        offset += textBytes;
        data.CopyTo(span[offset..]);
        return bytes;
    }

    /// <summary>Decodes a message, or returns false (with empty outputs) when it is not exactly a valid Input Batch message.</summary>
    public static bool TryDecode(ReadOnlySpan<byte> message, out InputEvent[] events, out char[] text, out byte[] data)
    {
        events = [];
        text = [];
        data = [];
        if (message.Length < HeaderSize || BinaryPrimitives.ReadUInt32LittleEndian(message) != BrowserProtocol.InputChannel)
        {
            return false;
        }

        var eventCount = (ulong)BinaryPrimitives.ReadUInt32LittleEndian(message[4..]);
        var textUnits = (ulong)BinaryPrimitives.ReadUInt32LittleEndian(message[8..]);
        var dataBytes = (ulong)BinaryPrimitives.ReadUInt32LittleEndian(message[12..]);
        var expected = HeaderSize + eventCount * BrowserProtocol.InputEventSize + Pad4(textUnits * 2) + Pad4(dataBytes);
        if (expected != (ulong)message.Length)
        {
            return false;
        }

        var parsed = new InputEvent[(int)eventCount];
        var offset = HeaderSize;
        for (var i = 0; i < parsed.Length; i++)
        {
            var record = message.Slice(offset, BrowserProtocol.InputEventSize);
            offset += BrowserProtocol.InputEventSize;
            if (BinaryPrimitives.ReadUInt32LittleEndian(record[4..]) != 0)
            {
                return false;
            }

            var kind = (InputEventKind)BinaryPrimitives.ReadInt32LittleEndian(record);
            var a = BinaryPrimitives.ReadInt32LittleEndian(record[16..]);
            var b = BinaryPrimitives.ReadInt32LittleEndian(record[20..]);
            var c = BinaryPrimitives.ReadInt32LittleEndian(record[24..]);
            var d = BinaryPrimitives.ReadInt32LittleEndian(record[28..]);
            if (kind == InputEventKind.Text && !InRange(a, b, textUnits))
            {
                return false;
            }

            if (kind == InputEventKind.StorageReadCompleted && !InRange(c, d, dataBytes))
            {
                return false;
            }

            parsed[i] = new InputEvent(kind, TimeSpan.FromTicks(BinaryPrimitives.ReadInt64LittleEndian(record[8..])), a, b, c, d);
        }

        var chars = new char[(int)textUnits];
        for (var i = 0; i < chars.Length; i++)
        {
            chars[i] = (char)BinaryPrimitives.ReadUInt16LittleEndian(message[(offset + i * 2)..]);
        }

        var textEnd = offset + chars.Length * 2;
        var textPaddedEnd = offset + (int)Pad4(textUnits * 2);
        if (!ZeroPadding(message[textEnd..textPaddedEnd]))
        {
            return false;
        }

        var bytes = message.Slice(textPaddedEnd, (int)dataBytes).ToArray();
        if (!ZeroPadding(message[(textPaddedEnd + bytes.Length)..]))
        {
            return false;
        }

        events = parsed;
        text = chars;
        data = bytes;
        return true;
    }

    private static bool InRange(int offset, int length, ulong arena) => offset >= 0 && length >= 0 && (ulong)offset + (ulong)length <= arena;

    private static bool ZeroPadding(ReadOnlySpan<byte> padding)
    {
        foreach (var b in padding)
        {
            if (b != 0)
            {
                return false;
            }
        }

        return true;
    }

    private static int Pad4(long value) => (int)((value + 3) & ~3L);

    private static ulong Pad4(ulong value) => (value + 3) & ~3UL;
}
