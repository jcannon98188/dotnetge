using System;
using System.Buffers.Binary;
using System.Collections.Generic;

namespace DotNetGE.Audio;

/// <summary>The fixed part of one Ogg page (RFC 3533) and where its packets are.</summary>
internal readonly struct OggPage
{
    public OggPage(byte flags, long granule, int segmentCount, int headerLength, int bodyLength)
    {
        Flags = flags;
        Granule = granule;
        SegmentCount = segmentCount;
        HeaderLength = headerLength;
        BodyLength = bodyLength;
    }

    public byte Flags { get; }

    /// <summary>The granule position: for Vorbis, the number of PCM frames up to the end of the last packet that finishes on this page; -1 when no packet does.</summary>
    public long Granule { get; }

    public int SegmentCount { get; }

    public int HeaderLength { get; }

    public int BodyLength { get; }

    public int Length => HeaderLength + BodyLength;

    public bool IsContinuation => (Flags & 1) != 0;

    public bool IsEndOfStream => (Flags & 4) != 0;
}

/// <summary>Reads Ogg pages and assembles their segments into packets, keeping the start of a packet that continues on the next page.</summary>
internal sealed class OggPacketReader
{
    private static readonly uint[] CrcTable = BuildCrcTable();

    private byte[] _partial = new byte[1024];
    private int _partialLength;

    /// <summary>The number of bytes of an incomplete packet carried over from the pages read so far.</summary>
    public int PartialLength => _partialLength;

    public void Reset() => _partialLength = 0;

    public byte[] SavePartial() => _partial.AsSpan(0, _partialLength).ToArray();

    public void RestorePartial(byte[] partial)
    {
        if (_partial.Length < partial.Length)
        {
            _partial = new byte[partial.Length];
        }

        partial.CopyTo(_partial, 0);
        _partialLength = partial.Length;
    }

    /// <summary>
    /// Reads the page at the start of <paramref name="data"/> and appends the packets that finish on it to <paramref name="packets"/>. Returns false when the page is not all
    /// there yet (nothing is consumed).
    /// </summary>
    /// <exception cref="AudioDecodeException">The bytes are not an Ogg page, or the page fails its checksum.</exception>
    public bool TryReadPage(ReadOnlySpan<byte> data, List<byte[]> packets, out OggPage page)
    {
        page = default;
        if (data.Length < 27)
        {
            return false;
        }

        if (!data[..4].SequenceEqual("OggS"u8) || data[4] != 0)
        {
            throw new AudioDecodeException("The bytes are not an Ogg page (the 'OggS' capture pattern is missing).");
        }

        var segments = data[26];
        var headerLength = 27 + segments;
        if (data.Length < headerLength)
        {
            return false;
        }

        var bodyLength = 0;
        for (var i = 0; i < segments; i++)
        {
            bodyLength += data[27 + i];
        }

        if (data.Length < headerLength + bodyLength)
        {
            return false;
        }

        var stored = BinaryPrimitives.ReadUInt32LittleEndian(data[22..]);
        uint crc = 0;
        for (var i = 0; i < headerLength + bodyLength; i++)
        {
            var b = i is >= 22 and < 26 ? (byte)0 : data[i];
            crc = (crc << 8) ^ CrcTable[(byte)((crc >> 24) ^ b)];
        }

        if (crc != stored)
        {
            throw new AudioDecodeException("An Ogg page fails its checksum.");
        }

        page = new OggPage(data[5], BinaryPrimitives.ReadInt64LittleEndian(data[6..]), segments, headerLength, bodyLength);
        var offset = headerLength;
        var packetStart = offset;
        if (!page.IsContinuation)
        {
            _partialLength = 0; // a packet cut off by a lost page cannot continue
        }

        for (var i = 0; i < segments; i++)
        {
            var size = data[27 + i];
            offset += size;
            if (size == 255 && i < segments - 1)
            {
                continue;
            }

            if (size == 255)
            {
                // The packet continues on the next page.
                Append(data[packetStart..offset]);
                packetStart = offset;
                break;
            }

            var tail = data[packetStart..offset];
            if (_partialLength > 0)
            {
                Append(tail);
                packets.Add(_partial.AsSpan(0, _partialLength).ToArray());
                _partialLength = 0;
            }
            else
            {
                packets.Add(tail.ToArray());
            }

            packetStart = offset;
        }

        return true;
    }

    private void Append(ReadOnlySpan<byte> bytes)
    {
        if (_partialLength + bytes.Length > _partial.Length)
        {
            Array.Resize(ref _partial, Math.Max(_partial.Length * 2, _partialLength + bytes.Length));
        }

        bytes.CopyTo(_partial.AsSpan(_partialLength));
        _partialLength += bytes.Length;
    }

    private static uint[] BuildCrcTable()
    {
        var table = new uint[256];
        for (uint i = 0; i < 256; i++)
        {
            var r = i << 24;
            for (var bit = 0; bit < 8; bit++)
            {
                r = (r & 0x80000000) != 0 ? (r << 1) ^ 0x04C11DB7 : r << 1;
            }

            table[i] = r;
        }

        return table;
    }
}
