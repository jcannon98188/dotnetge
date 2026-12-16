using System;
using System.Collections.Generic;
using System.Text;

namespace DotNetGE.Audio.Cases;

/// <summary>
/// A naive Ogg Vorbis container writer for the Cases (ADR 0020: naive test-only reference models). It lays packets out the way RFC 3533 says (lacing values, continued
/// packets, page checksums computed bit by bit) and builds the three Vorbis headers of the smallest legal stream: one codebook, one floor with no interior points, one
/// residue, one mapping and one mode, so its audio packets are one byte each and decode to silence. The expected output of such a stream follows from the packet counts
/// alone, which is what makes it an independent check of the container, header and trimming paths.
/// </summary>
internal static class VorbisWriter
{
    /// <summary>The identification header packet.</summary>
    public static byte[] Identification(int channels, int rate, int shortLog2 = 8, int longLog2 = 8, int version = 0)
    {
        var w = new LsbBits();
        w.Write(1, 8);
        w.WriteBytes("vorbis"u8);
        w.Write(version, 32);
        w.Write(channels, 8);
        w.Write(rate, 32);
        w.Write(0, 32);
        w.Write(64000, 32);
        w.Write(0, 32);
        w.Write(shortLog2 | (longLog2 << 4), 8);
        w.Write(1, 1);
        return w.ToArray();
    }

    /// <summary>A comment header packet with <paramref name="vendorLength"/> bytes of vendor string, so a big one spans several pages.</summary>
    public static byte[] Comment(int vendorLength)
    {
        var w = new LsbBits();
        w.Write(3, 8);
        w.WriteBytes("vorbis"u8);
        w.Write(vendorLength, 32);
        w.WriteBytes(Encoding.ASCII.GetBytes(new string('v', vendorLength)));
        w.Write(0, 32);
        w.Write(1, 1);
        return w.ToArray();
    }

    /// <summary>The setup header packet of the smallest legal stream.</summary>
    public static byte[] Setup(int floorType = 1)
    {
        var w = new LsbBits();
        w.Write(5, 8);
        w.WriteBytes("vorbis"u8);
        w.Write(0, 8); // one codebook: two entries of length 1, no vector lookup
        w.Write(0x564342, 24);
        w.Write(1, 16);
        w.Write(2, 24);
        w.Write(0, 1);
        w.Write(0, 1);
        w.Write(0, 5);
        w.Write(0, 5);
        w.Write(0, 4);
        w.Write(0, 6); // one time-domain placeholder
        w.Write(0, 16);
        w.Write(0, 6); // one floor
        w.Write(floorType, 16);
        if (floorType == 1)
        {
            w.Write(0, 5); // no partitions
            w.Write(0, 2); // multiplier 1
            w.Write(7, 4); // the X range is 2^7
        }
        else
        {
            w.Write(0, 8);
            w.Write(0, 16);
            w.Write(0, 16);
            w.Write(0, 6);
            w.Write(0, 8);
            w.Write(0, 4);
        }

        w.Write(0, 6); // one residue, type 1, over the first 128 bins in partitions of 16
        w.Write(1, 16);
        w.Write(0, 24);
        w.Write(128, 24);
        w.Write(15, 24);
        w.Write(0, 6);
        w.Write(0, 8);
        w.Write(0, 3);
        w.Write(0, 1);
        w.Write(0, 6); // one mapping: one submap, no coupling
        w.Write(0, 16);
        w.Write(0, 1);
        w.Write(0, 1);
        w.Write(0, 2);
        w.Write(0, 8);
        w.Write(0, 8);
        w.Write(0, 8);
        w.Write(0, 6); // one mode: short blocks, mapping 0
        w.Write(0, 1);
        w.Write(0, 16);
        w.Write(0, 16);
        w.Write(0, 8);
        w.Write(1, 1);
        return w.ToArray();
    }

    /// <summary>An audio packet of the smallest stream: one byte whose floor flag is unset, so the packet is silent.</summary>
    public static byte[] SilentPacket() => [0];

    /// <summary>
    /// Writes <paramref name="packets"/> as Ogg pages. A page takes at most <paramref name="segmentsPerPage"/> lacing values, so a long packet continues on the next page.
    /// <paramref name="granules"/> gives the granule position of the page a packet ends on (the last packet to end on a page decides); pages where no packet ends carry -1.
    /// A header page, ending after <paramref name="headerPackets"/> packets, always starts a new page, as the Vorbis mapping requires.
    /// </summary>
    public static byte[] Pages(IReadOnlyList<byte[]> packets, IReadOnlyList<long> granules, int headerPackets = 3, int segmentsPerPage = 255, int serial = 0x1234)
    {
        // Every packet becomes lacing values (255 for each full segment, then the short rest, which may be 0); each value remembers whether it ends its packet.
        var lacing = new List<(int Value, int Packet, bool Ends, int Start)>();
        for (var p = 0; p < packets.Count; p++)
        {
            var length = packets[p].Length;
            var at = 0;
            while (true)
            {
                var take = Math.Min(255, length - at);
                lacing.Add((take, p, take < 255, at));
                at += take;
                if (take < 255)
                {
                    break;
                }
            }
        }

        var output = new List<byte>();
        var sequence = 0;
        var next = 0;
        var continued = false;
        while (next < lacing.Count)
        {
            var segments = new List<int>();
            var body = new List<byte>();
            var granule = -1L;
            while (next < lacing.Count && segments.Count < segmentsPerPage)
            {
                var (value, packet, ends, start) = lacing[next++];
                segments.Add(value);
                for (var i = 0; i < value; i++)
                {
                    body.Add(packets[packet][start + i]);
                }

                if (ends)
                {
                    granule = granules[packet];
                    if (packet == 0 || packet == headerPackets - 1)
                    {
                        break; // the last header packet closes its page
                    }
                }
            }

            var endOfStream = next == lacing.Count;
            WritePage(output, (byte)((continued ? 1 : 0) | (sequence == 0 ? 2 : 0) | (endOfStream ? 4 : 0)), granule, serial, sequence++, segments, body);
            continued = !lacing[next - 1].Ends;
        }

        return output.ToArray();
    }

    private static void WritePage(List<byte> output, byte flags, long granule, int serial, int sequence, List<int> segments, List<byte> body)
    {
        var page = new List<byte>();
        page.AddRange("OggS"u8.ToArray());
        page.Add(0);
        page.Add(flags);
        for (var i = 0; i < 8; i++)
        {
            page.Add((byte)(granule >> (8 * i)));
        }

        for (var i = 0; i < 4; i++)
        {
            page.Add((byte)(serial >> (8 * i)));
        }

        for (var i = 0; i < 4; i++)
        {
            page.Add((byte)(sequence >> (8 * i)));
        }

        page.AddRange(new byte[4]);
        page.Add((byte)segments.Count);
        foreach (var s in segments)
        {
            page.Add((byte)s);
        }

        page.AddRange(body);
        var crc = Crc(page);
        for (var i = 0; i < 4; i++)
        {
            page[22 + i] = (byte)(crc >> (8 * i));
        }

        output.AddRange(page);
    }

    /// <summary>The Ogg page checksum, computed bit by bit: CRC-32, polynomial 0x04C11DB7, initial value 0, no reflection, no final inversion.</summary>
    public static uint Crc(IReadOnlyList<byte> page)
    {
        uint crc = 0;
        foreach (var b in page)
        {
            crc ^= (uint)b << 24;
            for (var i = 0; i < 8; i++)
            {
                crc = (crc & 0x80000000) != 0 ? (crc << 1) ^ 0x04C11DB7 : crc << 1;
            }
        }

        return crc;
    }

    /// <summary>Recomputes the checksum of the page that starts at <paramref name="start"/> after a Case edited its bytes.</summary>
    public static void Reseal(byte[] file, int start)
    {
        var length = 27 + file[start + 26];
        for (var i = 0; i < file[start + 26]; i++)
        {
            length += file[start + 27 + i];
        }

        file[start + 22] = file[start + 23] = file[start + 24] = file[start + 25] = 0;
        var crc = Crc(new ArraySegment<byte>(file, start, length));
        for (var i = 0; i < 4; i++)
        {
            file[start + 22 + i] = (byte)(crc >> (8 * i));
        }
    }

    private sealed class LsbBits
    {
        private readonly List<byte> _bytes = [];
        private int _bits;

        public void Write(long value, int count)
        {
            for (var i = 0; i < count; i++)
            {
                if ((_bits & 7) == 0)
                {
                    _bytes.Add(0);
                }

                _bytes[^1] |= (byte)(((int)(value >> i) & 1) << (_bits & 7));
                _bits++;
            }
        }

        public void WriteBytes(ReadOnlySpan<byte> bytes)
        {
            foreach (var b in bytes)
            {
                Write(b, 8);
            }
        }

        public byte[] ToArray() => _bytes.ToArray();
    }
}
