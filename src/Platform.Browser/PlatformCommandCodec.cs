using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Text;
using DotNetGE.Hosting;

namespace DotNetGE.Platform.Browser;

/// <summary>
/// The binary layout of the Platform Commands of one Frame (ADR 0021, ADR 0016), little-endian: <c>u32 channel = 3</c>, then records of
/// <c>u32 opcode, u32 payloadBytes</c> and the payload (always a whole number of words). Opcodes (append-only): 1 Quit (no payload);
/// 2 SetWindowTitle (<c>u32 utf8Length</c>, the UTF-8 bytes padded to 4); 3 StorageWrite (<c>u32 id, u32 area, u32 nameUtf8Length, u32 dataLength</c>,
/// the name padded to 4, the data padded to 4); 4 StorageRead (<c>u32 id, u32 area, u32 nameUtf8Length</c>, the name padded to 4).
/// A record with an opcode the decoder does not know is skipped by its length. The decoder is strict and never throws.
/// </summary>
[UnstableApi]
public static class PlatformCommandCodec
{
    private const uint Quit = 1;
    private const uint SetWindowTitle = 2;
    private const uint StorageWrite = 3;
    private const uint StorageRead = 4;

    private static readonly UTF8Encoding Utf8 = new(false, true);

    /// <summary>Encodes the commands of one Frame, in order.</summary>
    /// <exception cref="ArgumentException">A command has a kind this codec does not know.</exception>
    public static byte[] Encode(IReadOnlyList<PlatformCommand> commands)
    {
        ArgumentNullException.ThrowIfNull(commands);
        var size = 4;
        foreach (var command in commands)
        {
            size += 8 + PayloadSize(command);
        }

        var bytes = new byte[size];
        var span = bytes.AsSpan();
        BinaryPrimitives.WriteUInt32LittleEndian(span, BrowserProtocol.CommandChannel);
        var offset = 4;
        foreach (var command in commands)
        {
            var payload = PayloadSize(command);
            BinaryPrimitives.WriteUInt32LittleEndian(span[offset..], Opcode(command.Kind));
            BinaryPrimitives.WriteUInt32LittleEndian(span[(offset + 4)..], (uint)payload);
            var body = span.Slice(offset + 8, payload);
            switch (command.Kind)
            {
                case PlatformCommandKind.SetWindowTitle:
                    WriteString(body, 0, 4, command.Text!);
                    break;
                case PlatformCommandKind.StorageWrite:
                    var nameLength = Utf8.GetByteCount(command.Text!);
                    BinaryPrimitives.WriteUInt32LittleEndian(body, (uint)command.Id);
                    BinaryPrimitives.WriteUInt32LittleEndian(body[4..], (uint)command.Area);
                    BinaryPrimitives.WriteUInt32LittleEndian(body[8..], (uint)nameLength);
                    BinaryPrimitives.WriteUInt32LittleEndian(body[12..], (uint)command.Data.Length);
                    Utf8.GetBytes(command.Text!, body[16..]);
                    command.Data.Span.CopyTo(body[(16 + Pad4(nameLength))..]);
                    break;
                case PlatformCommandKind.StorageRead:
                    BinaryPrimitives.WriteUInt32LittleEndian(body, (uint)command.Id);
                    BinaryPrimitives.WriteUInt32LittleEndian(body[4..], (uint)command.Area);
                    WriteString(body, 8, 12, command.Text!);
                    break;
            }

            offset += 8 + payload;
        }

        return bytes;
    }

    /// <summary>
    /// Decodes a message and appends its commands to <paramref name="into"/>. Returns false, leaving <paramref name="into"/> unchanged, when it is not
    /// exactly a valid command message (wrong channel, a record cut short or with an inconsistent length, text that is not UTF-8, a Storage name that
    /// is not a plain key, an unknown Storage Area).
    /// </summary>
    public static bool TryDecode(ReadOnlySpan<byte> message, List<PlatformCommand> into)
    {
        ArgumentNullException.ThrowIfNull(into);
        if (message.Length < 4 || BinaryPrimitives.ReadUInt32LittleEndian(message) != BrowserProtocol.CommandChannel)
        {
            return false;
        }

        var parsed = new List<PlatformCommand>();
        var offset = 4;
        while (offset < message.Length)
        {
            if (message.Length - offset < 8)
            {
                return false;
            }

            var opcode = BinaryPrimitives.ReadUInt32LittleEndian(message[offset..]);
            var payloadLength = BinaryPrimitives.ReadUInt32LittleEndian(message[(offset + 4)..]);
            offset += 8;
            if (payloadLength % 4 != 0 || payloadLength > (uint)(message.Length - offset))
            {
                return false;
            }

            var body = message.Slice(offset, (int)payloadLength);
            offset += (int)payloadLength;
            switch (opcode)
            {
                case Quit:
                    if (body.Length != 0)
                    {
                        return false;
                    }

                    parsed.Add(new PlatformCommand(PlatformCommandKind.Quit));
                    break;
                case SetWindowTitle:
                    if (!TryReadString(body, 0, 4, out var title, out var titleEnd) || titleEnd != body.Length)
                    {
                        return false;
                    }

                    parsed.Add(new PlatformCommand(PlatformCommandKind.SetWindowTitle, title));
                    break;
                case StorageWrite:
                    if (body.Length < 16 || !TryReadArea(body, out var writeArea) || !TryReadString(body, 8, 16, out var writeName, out var writeNameEnd))
                    {
                        return false;
                    }

                    var dataLength = BinaryPrimitives.ReadUInt32LittleEndian(body[12..]);
                    if (dataLength > (uint)(body.Length - writeNameEnd) || writeNameEnd + Pad4((int)dataLength) != body.Length || !IsStorageName(writeName))
                    {
                        return false;
                    }

                    parsed.Add(new PlatformCommand(PlatformCommandKind.StorageWrite, writeName, writeArea, BinaryPrimitives.ReadInt32LittleEndian(body), body.Slice(writeNameEnd, (int)dataLength).ToArray()));
                    break;
                case StorageRead:
                    if (body.Length < 12 || !TryReadArea(body, out var readArea) || !TryReadString(body, 8, 12, out var readName, out var readNameEnd) || readNameEnd != body.Length || !IsStorageName(readName))
                    {
                        return false;
                    }

                    parsed.Add(new PlatformCommand(PlatformCommandKind.StorageRead, readName, readArea, BinaryPrimitives.ReadInt32LittleEndian(body)));
                    break;
            }
        }

        into.AddRange(parsed);
        return true;
    }

    private static uint Opcode(PlatformCommandKind kind) => kind switch
    {
        PlatformCommandKind.Quit => Quit,
        PlatformCommandKind.SetWindowTitle => SetWindowTitle,
        PlatformCommandKind.StorageWrite => StorageWrite,
        PlatformCommandKind.StorageRead => StorageRead,
        _ => throw new ArgumentException("The browser wire format has no opcode for Platform Command kind " + kind + ".", nameof(kind)),
    };

    private static int PayloadSize(PlatformCommand command) => command.Kind switch
    {
        PlatformCommandKind.Quit => 0,
        PlatformCommandKind.SetWindowTitle => 4 + Pad4(Utf8.GetByteCount(command.Text ?? string.Empty)),
        PlatformCommandKind.StorageWrite => 16 + Pad4(Utf8.GetByteCount(command.Text ?? string.Empty)) + Pad4(command.Data.Length),
        PlatformCommandKind.StorageRead => 12 + Pad4(Utf8.GetByteCount(command.Text ?? string.Empty)),
        _ => throw new ArgumentException("The browser wire format has no opcode for Platform Command kind " + command.Kind + ".", nameof(command)),
    };

    // The UTF-8 length word sits at body[lengthAt], the bytes start at body[start] and are padded to 4.
    private static void WriteString(Span<byte> body, int lengthAt, int start, string text)
    {
        BinaryPrimitives.WriteUInt32LittleEndian(body[lengthAt..], (uint)Utf8.GetByteCount(text));
        Utf8.GetBytes(text, body[start..]);
    }

    private static bool TryReadString(ReadOnlySpan<byte> body, int lengthAt, int start, out string text, out int end)
    {
        text = string.Empty;
        end = 0;
        if (body.Length < start)
        {
            return false;
        }

        var length = BinaryPrimitives.ReadUInt32LittleEndian(body[lengthAt..]);
        if (length > (uint)(body.Length - start) || Pad4((int)length) > body.Length - start)
        {
            return false;
        }

        var padded = Pad4((int)length);
        for (var i = start + (int)length; i < start + padded; i++)
        {
            if (body[i] != 0)
            {
                return false;
            }
        }

        try
        {
            text = Utf8.GetString(body.Slice(start, (int)length));
        }
        catch (DecoderFallbackException)
        {
            return false;
        }

        end = start + padded;
        return true;
    }

    private static bool TryReadArea(ReadOnlySpan<byte> body, out StorageArea area)
    {
        var value = BinaryPrimitives.ReadUInt32LittleEndian(body[4..]);
        area = (StorageArea)value;
        return value <= (uint)StorageArea.Cache;
    }

    private static bool IsStorageName(string name) => name.Length != 0 && !name.Contains('/') && !name.Contains('\\') && name is not ("." or "..");

    private static int Pad4(int value) => (value + 3) & ~3;
}
