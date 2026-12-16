using System;
using System.Collections.Generic;
using System.Numerics;

namespace DotNetGE.Audio;

/// <summary>
/// The managed Vorbis I decoder (ADR 0025: our own decoders, with native libraries as test oracles only). It reads an Ogg Vorbis file with one or two channels, the
/// shape every encoder produces for game audio, and produces the 16-bit PCM an <see cref="AudioClip"/> holds. The decoder follows the Vorbis I specification: floor type 1
/// (the only floor encoders emit), residue types 0, 1 and 2, square-polar channel coupling and the power-sine window. It needs no native library, so it runs the same on
/// every platform. The last page's granule position trims the final frames, as it does for every Vorbis decoder, and every Ogg page is checked against its checksum.
/// </summary>
[UnstableApi]
public static class VorbisDecoder
{
    /// <summary>Decodes a whole Ogg Vorbis file into an Audio Clip. A last page that is cut off is dropped.</summary>
    /// <exception cref="AudioDecodeException">The file is not an Ogg Vorbis file this decoder can read, or a page or packet is damaged: the message says why.</exception>
    public static AudioClip Decode(ReadOnlySpan<byte> ogg)
    {
        var pages = new OggPacketReader();
        var packets = new List<byte[]>();
        var decoder = new VorbisPacketDecoder();
        var headers = 0;
        var offset = 0;
        var samples = Array.Empty<short>();
        var written = 0;
        var lastGranule = -1L;
        while (offset < ogg.Length)
        {
            packets.Clear();
            if (!pages.TryReadPage(ogg[offset..], packets, out var page))
            {
                break;
            }

            offset += page.Length;
            foreach (var packet in packets)
            {
                if (headers < 3)
                {
                    decoder.ReadHeader(headers++, packet);
                    continue;
                }

                decoder.DecodePacket(packet);
                var pcm = decoder.Pcm;
                if (written + pcm.Length > samples.Length)
                {
                    Array.Resize(ref samples, Math.Max(samples.Length * 2, Math.Max(written + pcm.Length, 16384)));
                }

                pcm.CopyTo(samples.AsSpan(written));
                written += pcm.Length;
            }

            if (headers == 3 && page.Granule >= 0)
            {
                lastGranule = page.Granule;
            }

            if (page.IsEndOfStream)
            {
                break;
            }
        }

        if (headers < 3)
        {
            throw new AudioDecodeException(headers == 0 ? "Not an Ogg Vorbis file." : "The Ogg Vorbis file ends before its three header packets do.");
        }

        var channels = decoder.Channels;
        var frames = written / channels;
        if (lastGranule >= 0 && lastGranule < frames)
        {
            frames = (int)lastGranule;
        }

        if (frames == 0)
        {
            throw new AudioDecodeException("The Ogg Vorbis file holds no audio.");
        }

        Array.Resize(ref samples, frames * channels);
        return new AudioClip(samples, channels, decoder.SampleRate);
    }
}

/// <summary>A reader of the bits of one Vorbis packet: least significant bit first, and zeros past the end (the packet then counts as ended).</summary>
internal sealed class VorbisBits
{
    private readonly byte[] _data;
    private int _position;

    public VorbisBits(byte[] data) => _data = data;

    /// <summary>True once a read went past the end of the packet.</summary>
    public bool EndOfPacket { get; private set; }

    public uint Read(int count)
    {
        uint value = 0;
        var got = 0;
        while (got < count)
        {
            var index = _position >> 3;
            if (index >= _data.Length)
            {
                EndOfPacket = true;
                _position += count - got;
                return value;
            }

            var bit = _position & 7;
            var take = Math.Min(8 - bit, count - got);
            value |= (uint)((_data[index] >> bit) & ((1 << take) - 1)) << got;
            got += take;
            _position += take;
        }

        return value;
    }

    public bool ReadFlag() => Read(1) != 0;
}

/// <summary>One Vorbis codebook: a Huffman code for entry numbers, and optionally the vector each entry stands for (specification section 3).</summary>
internal sealed class VorbisCodebook
{
    private int[] _tree = [];

    public int Dimensions { get; private set; }

    public int Entries { get; private set; }

    /// <summary>The vectors of the entries, <see cref="Dimensions"/> floats each, or null when the codebook has no vector lookup.</summary>
    public float[]? Vectors { get; private set; }

    public static VorbisCodebook Read(VorbisBits bits)
    {
        if (bits.Read(24) != 0x564342)
        {
            throw new AudioDecodeException("A Vorbis codebook does not start with its sync pattern.");
        }

        var book = new VorbisCodebook { Dimensions = (int)bits.Read(16), Entries = (int)bits.Read(24) };
        if (book.Dimensions == 0 || book.Entries == 0 || book.Entries > 1 << 20)
        {
            throw new AudioDecodeException("A Vorbis codebook has an unsupported size.");
        }

        var lengths = new int[book.Entries]; // 0 marks an unused entry
        if (bits.ReadFlag())
        {
            var entry = 0;
            var length = (int)bits.Read(5) + 1;
            while (entry < book.Entries)
            {
                var count = (int)bits.Read(Ilog(book.Entries - entry));
                if (entry + count > book.Entries || length > 32)
                {
                    throw new AudioDecodeException("A Vorbis codebook's ordered code lengths overrun its entries.");
                }

                Array.Fill(lengths, length, entry, count);
                entry += count;
                length++;
            }
        }
        else
        {
            var sparse = bits.ReadFlag();
            for (var i = 0; i < lengths.Length; i++)
            {
                if (!sparse || bits.ReadFlag())
                {
                    lengths[i] = (int)bits.Read(5) + 1;
                }
            }
        }

        book.BuildCode(lengths);
        var lookupType = (int)bits.Read(4);
        if (lookupType == 0)
        {
            return book;
        }

        if (lookupType > 2)
        {
            throw new AudioDecodeException("A Vorbis codebook has an unknown vector lookup type.");
        }

        var minimum = Float32Unpack(bits.Read(32));
        var delta = Float32Unpack(bits.Read(32));
        var valueBits = (int)bits.Read(4) + 1;
        var sequence = bits.ReadFlag();
        var lookupValues = lookupType == 1 ? Lookup1Values(book.Entries, book.Dimensions) : (long)book.Entries * book.Dimensions;
        if (lookupValues > 1 << 22 || (long)book.Entries * book.Dimensions > 1 << 24)
        {
            throw new AudioDecodeException("A Vorbis codebook's vector table is too large.");
        }

        var multiplicands = new float[lookupValues];
        for (var i = 0; i < multiplicands.Length; i++)
        {
            multiplicands[i] = bits.Read(valueBits);
        }

        var vectors = new float[book.Entries * book.Dimensions];
        for (var entry = 0; entry < book.Entries; entry++)
        {
            var last = 0f;
            var divisor = 1L;
            for (var k = 0; k < book.Dimensions; k++)
            {
                long index;
                if (lookupType == 1)
                {
                    index = entry / divisor % lookupValues;
                    divisor *= lookupValues;
                }
                else
                {
                    index = ((long)entry * book.Dimensions) + k;
                }

                var value = (multiplicands[index] * delta) + minimum + last;
                vectors[(entry * book.Dimensions) + k] = value;
                if (sequence)
                {
                    last = value;
                }
            }
        }

        book.Vectors = vectors;
        return book;
    }

    /// <summary>Reads one entry number, or -1 when the packet ends or the bits are not a codeword.</summary>
    public int DecodeEntry(VorbisBits bits)
    {
        var node = 0;
        while (true)
        {
            var bit = (int)bits.Read(1);
            if (bits.EndOfPacket)
            {
                return -1;
            }

            var next = _tree[(node * 2) + bit];
            if (next < 0)
            {
                return -next - 1;
            }

            if (next == 0)
            {
                return -1;
            }

            node = next;
        }
    }

    private static int Ilog(int value) => 32 - BitOperations.LeadingZeroCount((uint)value);

    private static float Float32Unpack(uint x)
    {
        double mantissa = x & 0x1FFFFF;
        if ((x & 0x80000000) != 0)
        {
            mantissa = -mantissa;
        }

        return (float)(mantissa * Math.Pow(2, (int)((x & 0x7FE00000) >> 21) - 788));
    }

    private static long Lookup1Values(int entries, int dimensions)
    {
        long r = 1;
        while (true)
        {
            long power = 1;
            for (var i = 0; i < dimensions && power <= entries; i++)
            {
                power *= r + 1;
            }

            if (power > entries)
            {
                return r;
            }

            r++;
        }
    }

    // Assigns the codewords the way the specification does (the lowest unused codeword of each length, entry by entry) and builds the decoding tree: each node holds
    // two children, 0 for none, a positive node number, or -(entry + 1) for a leaf.
    private void BuildCode(int[] lengths)
    {
        var tree = new List<int> { 0, 0 };
        var available = new uint[33];
        var first = true;
        for (var entry = 0; entry < lengths.Length; entry++)
        {
            var length = lengths[entry];
            if (length == 0)
            {
                continue;
            }

            uint code;
            if (first)
            {
                first = false;
                code = 0;
                for (var i = 1; i <= length; i++)
                {
                    available[i] = 1u << (32 - i);
                }
            }
            else
            {
                var z = length;
                while (z > 0 && available[z] == 0)
                {
                    z--;
                }

                if (z == 0)
                {
                    throw new AudioDecodeException("A Vorbis codebook's code lengths over-fill the code space.");
                }

                code = available[z];
                available[z] = 0;
                for (var y = length; y > z; y--)
                {
                    available[y] = code + (1u << (32 - y));
                }
            }

            var node = 0;
            for (var depth = 0; depth < length; depth++)
            {
                var slot = (node * 2) + (int)((code >> (31 - depth)) & 1);
                if (depth == length - 1)
                {
                    if (tree[slot] != 0)
                    {
                        throw new AudioDecodeException("A Vorbis codebook's codewords collide.");
                    }

                    tree[slot] = -(entry + 1);
                    break;
                }

                var child = tree[slot];
                if (child < 0)
                {
                    throw new AudioDecodeException("A Vorbis codebook's codewords collide.");
                }

                if (child == 0)
                {
                    child = tree.Count / 2;
                    tree.Add(0);
                    tree.Add(0);
                    tree[slot] = child;
                }

                node = child;
            }
        }

        _tree = tree.ToArray();
    }
}

/// <summary>Floor type 1: a piecewise-linear curve over the spectrum, coded as a few points (specification section 7).</summary>
internal sealed class VorbisFloor1
{
    private static readonly int[] Ranges = [256, 128, 86, 64];

    private int[] _partitionClass = [];
    private int[] _classDimensions = [];
    private int[] _classSubclasses = [];
    private int[] _classMasterbook = [];
    private int[][] _subclassBooks = [];
    private int _multiplier;
    private int _rangeBits;
    private int[] _x = [];
    private int[] _order = [];
    private int[] _low = [];
    private int[] _high = [];

    private int[] _y = [];
    private int[] _final = [];
    private bool[] _step2 = [];

    public static VorbisFloor1 Read(VorbisBits bits, int codebooks)
    {
        var floor = new VorbisFloor1();
        var partitions = (int)bits.Read(5);
        floor._partitionClass = new int[partitions];
        var maximumClass = -1;
        for (var i = 0; i < partitions; i++)
        {
            floor._partitionClass[i] = (int)bits.Read(4);
            maximumClass = Math.Max(maximumClass, floor._partitionClass[i]);
        }

        var classes = maximumClass + 1;
        floor._classDimensions = new int[classes];
        floor._classSubclasses = new int[classes];
        floor._classMasterbook = new int[classes];
        floor._subclassBooks = new int[classes][];
        for (var i = 0; i < classes; i++)
        {
            floor._classDimensions[i] = (int)bits.Read(3) + 1;
            floor._classSubclasses[i] = (int)bits.Read(2);
            if (floor._classSubclasses[i] != 0)
            {
                floor._classMasterbook[i] = (int)bits.Read(8);
                if (floor._classMasterbook[i] >= codebooks)
                {
                    throw new AudioDecodeException("A Vorbis floor names a codebook that does not exist.");
                }
            }

            floor._subclassBooks[i] = new int[1 << floor._classSubclasses[i]];
            for (var j = 0; j < floor._subclassBooks[i].Length; j++)
            {
                floor._subclassBooks[i][j] = (int)bits.Read(8) - 1;
                if (floor._subclassBooks[i][j] >= codebooks)
                {
                    throw new AudioDecodeException("A Vorbis floor names a codebook that does not exist.");
                }
            }
        }

        floor._multiplier = (int)bits.Read(2) + 1;
        floor._rangeBits = (int)bits.Read(4);
        var x = new List<int> { 0, 1 << floor._rangeBits };
        foreach (var cls in floor._partitionClass)
        {
            for (var j = 0; j < floor._classDimensions[cls]; j++)
            {
                x.Add((int)bits.Read(floor._rangeBits));
            }
        }

        floor._x = x.ToArray();
        var values = floor._x.Length;
        floor._order = new int[values];
        for (var i = 0; i < values; i++)
        {
            floor._order[i] = i;
        }

        Array.Sort(floor._order, (a, b) => floor._x[a].CompareTo(floor._x[b]));
        for (var i = 1; i < values; i++)
        {
            if (floor._x[floor._order[i]] == floor._x[floor._order[i - 1]])
            {
                throw new AudioDecodeException("A Vorbis floor lists the same point twice.");
            }
        }

        floor._low = new int[values];
        floor._high = new int[values];
        for (var i = 2; i < values; i++)
        {
            int low = 0, high = 1;
            for (var j = 0; j < i; j++)
            {
                if (floor._x[j] < floor._x[i] && floor._x[j] > floor._x[low])
                {
                    low = j;
                }

                if (floor._x[j] > floor._x[i] && floor._x[j] < floor._x[high])
                {
                    high = j;
                }
            }

            floor._low[i] = low;
            floor._high[i] = high;
        }

        floor._y = new int[values];
        floor._final = new int[values];
        floor._step2 = new bool[values];
        return floor;
    }

    /// <summary>Reads this floor's points from a packet and renders the curve into <paramref name="curve"/> (length n/2, as amplitudes). Returns false when the channel has no floor in this packet.</summary>
    public bool Decode(VorbisBits bits, VorbisCodebook[] books, float[] curve, int half)
    {
        if (!bits.ReadFlag())
        {
            return false;
        }

        var range = Ranges[_multiplier - 1];
        var rangeBits = 32 - BitOperations.LeadingZeroCount((uint)(range - 1));
        _y[0] = (int)bits.Read(rangeBits);
        _y[1] = (int)bits.Read(rangeBits);
        var offset = 2;
        foreach (var cls in _partitionClass)
        {
            var dimensions = _classDimensions[cls];
            var subclassBits = _classSubclasses[cls];
            var mask = (1 << subclassBits) - 1;
            var selector = 0;
            if (subclassBits > 0)
            {
                selector = books[_classMasterbook[cls]].DecodeEntry(bits);
                if (selector < 0)
                {
                    return false;
                }
            }

            for (var j = 0; j < dimensions; j++)
            {
                var book = _subclassBooks[cls][selector & mask];
                selector >>= subclassBits;
                if (book >= 0)
                {
                    var entry = books[book].DecodeEntry(bits);
                    if (entry < 0)
                    {
                        return false;
                    }

                    _y[offset + j] = entry;
                }
                else
                {
                    _y[offset + j] = 0;
                }
            }

            offset += dimensions;
        }

        if (bits.EndOfPacket)
        {
            return false;
        }

        // Step 1: the amplitude values, each predicted from its two neighbours already known.
        _step2[0] = _step2[1] = true;
        _final[0] = _y[0];
        _final[1] = _y[1];
        for (var i = 2; i < _x.Length; i++)
        {
            var low = _low[i];
            var high = _high[i];
            var predicted = RenderPoint(_x[low], _final[low], _x[high], _final[high], _x[i]);
            var value = _y[i];
            var highRoom = range - predicted;
            var lowRoom = predicted;
            var room = (highRoom < lowRoom ? highRoom : lowRoom) * 2;
            if (value != 0)
            {
                _step2[low] = _step2[high] = _step2[i] = true;
                if (value >= room)
                {
                    _final[i] = highRoom > lowRoom ? value - lowRoom + predicted : predicted - value + highRoom - 1;
                }
                else
                {
                    _final[i] = (value & 1) != 0 ? predicted - ((value + 1) / 2) : predicted + (value / 2);
                }
            }
            else
            {
                _step2[i] = false;
                _final[i] = predicted;
            }
        }

        // Step 2: draw the lines between the points that are in use, in order of position.
        var table = VorbisTables.InverseDb;
        var scratch = _scratch.Length >= half ? _scratch : _scratch = new int[half];
        var lx = 0;
        var hx = 0;
        var ly = _final[_order[0]] * _multiplier;
        var hy = ly;
        for (var j = 1; j < _order.Length; j++)
        {
            var i = _order[j];
            if (!_step2[i])
            {
                continue;
            }

            hy = _final[i] * _multiplier;
            hx = _x[i];
            RenderLine(lx, ly, hx, hy, scratch, half);
            lx = hx;
            ly = hy;
        }

        if (hx < half)
        {
            RenderLine(hx, hy, half, hy, scratch, half);
        }

        for (var i = 0; i < half; i++)
        {
            curve[i] = table[Math.Clamp(scratch[i], 0, 255)];
        }

        return true;
    }

    private int[] _scratch = [];

    private static int RenderPoint(int x0, int y0, int x1, int y1, int x)
    {
        var dy = y1 - y0;
        var adx = x1 - x0;
        var error = Math.Abs(dy) * (x - x0);
        var offset = error / adx;
        return dy < 0 ? y0 - offset : y0 + offset;
    }

    private static void RenderLine(int x0, int y0, int x1, int y1, int[] floor, int limit)
    {
        var dy = y1 - y0;
        var adx = x1 - x0;
        var ady = Math.Abs(dy);
        var baseStep = dy / adx;
        var sy = dy < 0 ? baseStep - 1 : baseStep + 1;
        ady -= Math.Abs(baseStep) * adx;
        var y = y0;
        var error = 0;
        if (x0 < limit)
        {
            floor[x0] = y;
        }

        for (var x = x0 + 1; x < x1; x++)
        {
            error += ady;
            if (error >= adx)
            {
                error -= adx;
                y += sy;
            }
            else
            {
                y += baseStep;
            }

            if (x < limit)
            {
                floor[x] = y;
            }
        }
    }
}

/// <summary>A residue: the part of the spectrum that the floor does not capture, coded in classified partitions over up to eight passes (specification section 8).</summary>
internal sealed class VorbisResidue
{
    public int Type { get; private set; }

    public int Begin { get; private set; }

    public int End { get; private set; }

    public int PartitionSize { get; private set; }

    public int Classifications { get; private set; }

    public int ClassBook { get; private set; }

    /// <summary>The codebook of each classification for each of the eight passes, or -1.</summary>
    public int[][] Books { get; private set; } = [];

    public static VorbisResidue Read(VorbisBits bits, int type, VorbisCodebook[] books)
    {
        var residue = new VorbisResidue
        {
            Type = type,
            Begin = (int)bits.Read(24),
            End = (int)bits.Read(24),
            PartitionSize = (int)bits.Read(24) + 1,
            Classifications = (int)bits.Read(6) + 1,
            ClassBook = (int)bits.Read(8),
        };
        if (residue.ClassBook >= books.Length)
        {
            throw new AudioDecodeException("A Vorbis residue names a codebook that does not exist.");
        }

        var cascade = new int[residue.Classifications];
        for (var i = 0; i < cascade.Length; i++)
        {
            var low = (int)bits.Read(3);
            var high = bits.ReadFlag() ? (int)bits.Read(5) : 0;
            cascade[i] = (high * 8) + low;
        }

        residue.Books = new int[residue.Classifications][];
        for (var i = 0; i < cascade.Length; i++)
        {
            residue.Books[i] = new int[8];
            for (var pass = 0; pass < 8; pass++)
            {
                if ((cascade[i] & (1 << pass)) != 0)
                {
                    var book = (int)bits.Read(8);
                    if (book >= books.Length || books[book].Vectors is null)
                    {
                        throw new AudioDecodeException("A Vorbis residue names a codebook that has no vectors.");
                    }

                    residue.Books[i][pass] = book;
                }
                else
                {
                    residue.Books[i][pass] = -1;
                }
            }
        }

        return residue;
    }
}

internal readonly record struct VorbisCoupling(int Magnitude, int Angle);

/// <summary>A mapping: which floor and residue each channel uses, and which channel pairs are coupled (specification section 4.2.4).</summary>
internal sealed class VorbisMapping
{
    public VorbisCoupling[] Couplings { get; set; } = [];

    /// <summary>The submap of each channel.</summary>
    public int[] Mux { get; set; } = [];

    public int[] SubmapFloor { get; set; } = [];

    public int[] SubmapResidue { get; set; } = [];
}

internal readonly record struct VorbisMode(bool LongBlock, int Mapping);

/// <summary>
/// A fast inverse MDCT for one block size (specification section 1.3.2: the transform is a DCT-IV followed by a rearrangement; the DCT-IV runs through a complex FFT
/// of half its size).
/// </summary>
internal sealed class VorbisTransform
{
    private readonly int _n; // the number of coefficients, half the block size
    private readonly float[] _preCos;
    private readonly float[] _preSin;
    private readonly float[] _postCos;
    private readonly float[] _postSin;
    private readonly float[] _fftCos;
    private readonly float[] _fftSin;
    private readonly int[] _reverse;
    private readonly float[] _re;
    private readonly float[] _im;
    private readonly float[] _dct;

    public VorbisTransform(int blockSize)
    {
        _n = blockSize / 2;
        var h = _n / 2;
        _preCos = new float[h];
        _preSin = new float[h];
        _postCos = new float[h];
        _postSin = new float[h];
        for (var k = 0; k < h; k++)
        {
            var pre = -Math.PI * (k + 0.25) / _n;
            _preCos[k] = (float)Math.Cos(pre);
            _preSin[k] = (float)Math.Sin(pre);
            var post = -Math.PI * k / _n;
            _postCos[k] = (float)Math.Cos(post);
            _postSin[k] = (float)Math.Sin(post);
        }

        _fftCos = new float[h / 2];
        _fftSin = new float[h / 2];
        for (var k = 0; k < h / 2; k++)
        {
            var angle = -2 * Math.PI * k / h;
            _fftCos[k] = (float)Math.Cos(angle);
            _fftSin[k] = (float)Math.Sin(angle);
        }

        _reverse = new int[h];
        var bits = BitOperations.Log2((uint)h);
        for (var i = 0; i < h; i++)
        {
            _reverse[i] = (int)(ReverseBits((uint)i) >> (32 - bits));
        }

        _re = new float[h];
        _im = new float[h];
        _dct = new float[_n];
    }

    private static uint ReverseBits(uint v)
    {
        v = ((v >> 1) & 0x55555555) | ((v & 0x55555555) << 1);
        v = ((v >> 2) & 0x33333333) | ((v & 0x33333333) << 2);
        v = ((v >> 4) & 0x0F0F0F0F) | ((v & 0x0F0F0F0F) << 4);
        v = ((v >> 8) & 0x00FF00FF) | ((v & 0x00FF00FF) << 8);
        return (v >> 16) | (v << 16);
    }

    /// <summary>Transforms the <c>n/2</c> spectrum values into <paramref name="output"/>, <c>n</c> unwindowed samples.</summary>
    public void Inverse(float[] spectrum, float[] output)
    {
        var n = _n;
        var h = n / 2;
        for (var k = 0; k < h; k++)
        {
            var a = spectrum[2 * k];
            var b = spectrum[n - 1 - (2 * k)];
            var index = _reverse[k];
            _re[index] = (a * _preCos[k]) - (b * _preSin[k]);
            _im[index] = (a * _preSin[k]) + (b * _preCos[k]);
        }

        for (var size = 2; size <= h; size <<= 1)
        {
            var half = size / 2;
            var step = h / size;
            for (var start = 0; start < h; start += size)
            {
                for (var j = 0; j < half; j++)
                {
                    var wr = _fftCos[j * step];
                    var wi = _fftSin[j * step];
                    var p = start + j;
                    var q = p + half;
                    var tr = (_re[q] * wr) - (_im[q] * wi);
                    var ti = (_re[q] * wi) + (_im[q] * wr);
                    _re[q] = _re[p] - tr;
                    _im[q] = _im[p] - ti;
                    _re[p] += tr;
                    _im[p] += ti;
                }
            }
        }

        for (var k = 0; k < h; k++)
        {
            var ur = (_re[k] * _postCos[k]) - (_im[k] * _postSin[k]);
            var ui = (_re[k] * _postSin[k]) + (_im[k] * _postCos[k]);
            _dct[2 * k] = ur;
            _dct[n - 1 - (2 * k)] = -ui;
        }

        var quarter = n / 2;
        for (var i = 0; i < quarter; i++)
        {
            output[i] = _dct[i + quarter];
        }

        for (var i = quarter; i < 3 * quarter; i++)
        {
            output[i] = -_dct[(2 * n) - 1 - (i + quarter)];
        }

        for (var i = 3 * quarter; i < 2 * n; i++)
        {
            output[i] = -_dct[i + quarter - (2 * n)];
        }
    }
}

/// <summary>
/// The packet-at-a-time Vorbis decoder under <see cref="VorbisDecoder"/> and the streaming loader: it reads the three header packets, then turns each audio packet into the
/// frames its window overlap completes. It keeps the overlap of the last packet, so packets must arrive in order.
/// </summary>
internal sealed class VorbisPacketDecoder
{
    private int _shortBlock;
    private int _longBlock;
    private VorbisCodebook[] _books = [];
    private VorbisFloor1[] _floors = [];
    private VorbisResidue[] _residues = [];
    private VorbisMapping[] _mappings = [];
    private VorbisMode[] _modes = [];
    private int _modeBits;

    private VorbisTransform? _shortTransform;
    private VorbisTransform? _longTransform;
    private float[] _shortSlope = [];
    private float[] _longSlope = [];
    private float[][] _spectrum = [];
    private float[][] _curve = [];
    private bool[] _silent = [];
    private float[] _y = [];
    private float[][] _tail = [];
    private int _previousBlock;
    private float[] _vectorScratch = [];
    private short[] _pcm = [];
    private int _pcmLength;

    public int Channels { get; private set; }

    public int SampleRate { get; private set; }

    /// <summary>The most frames one packet can complete: half the long block.</summary>
    public int MaxFrames => _longBlock / 2;

    /// <summary>The interleaved 16-bit samples the last <see cref="DecodePacket"/> completed; empty after the first packet, which only starts the overlap.</summary>
    public ReadOnlySpan<short> Pcm => _pcm.AsSpan(0, _pcmLength);

    /// <summary>Reads header packet number <paramref name="index"/> (0 identification, 1 comment, 2 setup).</summary>
    public void ReadHeader(int index, byte[] packet)
    {
        var bits = new VorbisBits(packet);
        var type = bits.Read(8);
        if (type != (uint)(index * 2) + 1 || bits.Read(8) != 'v' || bits.Read(8) != 'o' || bits.Read(8) != 'r' || bits.Read(8) != 'b' || bits.Read(8) != 'i' || bits.Read(8) != 's')
        {
            throw new AudioDecodeException(index == 0 ? "The Ogg stream is not a Vorbis stream." : "A Vorbis header packet is out of order or damaged.");
        }

        switch (index)
        {
            case 0:
                ReadIdentification(bits);
                break;
            case 2:
                ReadSetup(bits);
                break;
        }
    }

    private void ReadIdentification(VorbisBits bits)
    {
        if (bits.Read(32) != 0)
        {
            throw new AudioDecodeException("The Vorbis stream has an unsupported version.");
        }

        Channels = (int)bits.Read(8);
        SampleRate = (int)bits.Read(32);
        bits.Read(32);
        bits.Read(32);
        bits.Read(32);
        var blocks = bits.Read(8);
        _shortBlock = 1 << (int)(blocks & 15);
        _longBlock = 1 << (int)(blocks >> 4);
        var framing = bits.ReadFlag();
        if (bits.EndOfPacket || !framing)
        {
            throw new AudioDecodeException("The Vorbis identification header is damaged.");
        }

        if (Channels is < 1 or > 2)
        {
            throw new AudioDecodeException($"The Vorbis stream has {Channels} channels; an Audio Clip is mono or stereo, so bake a downmix.");
        }

        if (SampleRate <= 0 || _shortBlock < 64 || _longBlock > 8192 || _shortBlock > _longBlock)
        {
            throw new AudioDecodeException("The Vorbis identification header holds an unsupported sample rate or block size.");
        }

        _shortTransform = new VorbisTransform(_shortBlock);
        _longTransform = _longBlock == _shortBlock ? _shortTransform : new VorbisTransform(_longBlock);
        _shortSlope = Slope(_shortBlock / 2);
        _longSlope = _longBlock == _shortBlock ? _shortSlope : Slope(_longBlock / 2);
        _spectrum = new float[Channels][];
        _curve = new float[Channels][];
        _tail = new float[Channels][];
        for (var c = 0; c < Channels; c++)
        {
            _spectrum[c] = new float[_longBlock / 2];
            _curve[c] = new float[_longBlock / 2];
            _tail[c] = new float[_longBlock / 2];
        }

        _silent = new bool[Channels];
        _y = new float[_longBlock];
        _vectorScratch = new float[_longBlock / 2 * Channels];
        _pcm = new short[(_longBlock / 2) * Channels];
    }

    private static float[] Slope(int length)
    {
        var slope = new float[length];
        for (var i = 0; i < length; i++)
        {
            var s = Math.Sin((i + 0.5) / length * Math.PI / 2);
            slope[i] = (float)Math.Sin(Math.PI / 2 * s * s);
        }

        return slope;
    }

    private void ReadSetup(VorbisBits bits)
    {
        _books = new VorbisCodebook[(int)bits.Read(8) + 1];
        for (var i = 0; i < _books.Length; i++)
        {
            _books[i] = VorbisCodebook.Read(bits);
        }

        var times = (int)bits.Read(6) + 1;
        for (var i = 0; i < times; i++)
        {
            if (bits.Read(16) != 0)
            {
                throw new AudioDecodeException("A Vorbis time-domain transform is not the identity.");
            }
        }

        _floors = new VorbisFloor1[(int)bits.Read(6) + 1];
        for (var i = 0; i < _floors.Length; i++)
        {
            var type = bits.Read(16);
            if (type != 1)
            {
                throw new AudioDecodeException(type == 0 ? "The Vorbis stream uses floor type 0, which this decoder does not read (encoders emit floor type 1)." : "A Vorbis floor has an unknown type.");
            }

            _floors[i] = VorbisFloor1.Read(bits, _books.Length);
        }

        _residues = new VorbisResidue[(int)bits.Read(6) + 1];
        for (var i = 0; i < _residues.Length; i++)
        {
            var type = (int)bits.Read(16);
            if (type > 2)
            {
                throw new AudioDecodeException("A Vorbis residue has an unknown type.");
            }

            _residues[i] = VorbisResidue.Read(bits, type, _books);
        }

        _mappings = new VorbisMapping[(int)bits.Read(6) + 1];
        for (var i = 0; i < _mappings.Length; i++)
        {
            _mappings[i] = ReadMapping(bits);
        }

        _modes = new VorbisMode[(int)bits.Read(6) + 1];
        for (var i = 0; i < _modes.Length; i++)
        {
            var longBlock = bits.ReadFlag();
            if (bits.Read(16) != 0 || bits.Read(16) != 0)
            {
                throw new AudioDecodeException("A Vorbis mode has an unknown window or transform type.");
            }

            var mapping = (int)bits.Read(8);
            if (mapping >= _mappings.Length)
            {
                throw new AudioDecodeException("A Vorbis mode names a mapping that does not exist.");
            }

            _modes[i] = new VorbisMode(longBlock, mapping);
        }

        if (!bits.ReadFlag() || bits.EndOfPacket)
        {
            throw new AudioDecodeException("The Vorbis setup header is damaged.");
        }

        _modeBits = 32 - BitOperations.LeadingZeroCount((uint)(_modes.Length - 1));
    }

    private VorbisMapping ReadMapping(VorbisBits bits)
    {
        if (bits.Read(16) != 0)
        {
            throw new AudioDecodeException("A Vorbis mapping has an unknown type.");
        }

        var submaps = bits.ReadFlag() ? (int)bits.Read(4) + 1 : 1;
        var couplings = Array.Empty<VorbisCoupling>();
        if (bits.ReadFlag())
        {
            couplings = new VorbisCoupling[(int)bits.Read(8) + 1];
            var channelBits = 32 - BitOperations.LeadingZeroCount((uint)(Channels - 1));
            for (var i = 0; i < couplings.Length; i++)
            {
                var magnitude = (int)bits.Read(channelBits);
                var angle = (int)bits.Read(channelBits);
                if (magnitude == angle || magnitude >= Channels || angle >= Channels)
                {
                    throw new AudioDecodeException("A Vorbis mapping couples channels that do not exist.");
                }

                couplings[i] = new VorbisCoupling(magnitude, angle);
            }
        }

        if (bits.Read(2) != 0)
        {
            throw new AudioDecodeException("A Vorbis mapping has reserved bits set.");
        }

        var mux = new int[Channels];
        if (submaps > 1)
        {
            for (var c = 0; c < Channels; c++)
            {
                mux[c] = (int)bits.Read(4);
                if (mux[c] >= submaps)
                {
                    throw new AudioDecodeException("A Vorbis mapping assigns a channel to a submap that does not exist.");
                }
            }
        }

        var floors = new int[submaps];
        var residues = new int[submaps];
        for (var s = 0; s < submaps; s++)
        {
            bits.Read(8);
            floors[s] = (int)bits.Read(8);
            residues[s] = (int)bits.Read(8);
            if (floors[s] >= _floors.Length || residues[s] >= _residues.Length)
            {
                throw new AudioDecodeException("A Vorbis mapping names a floor or residue that does not exist.");
            }
        }

        return new VorbisMapping { Couplings = couplings, Mux = mux, SubmapFloor = floors, SubmapResidue = residues };
    }

    /// <summary>Forgets the overlap, so the next packet starts a stream again.</summary>
    public void ResetOverlap() => _previousBlock = 0;

    /// <summary>Copies what carries from one packet to the next: the size of the previous block and the second half of its windowed output, per channel. A stream saves this at a page boundary to resume there.</summary>
    public (int PreviousBlock, float[][] Tails) SaveOverlap()
    {
        var tails = new float[Channels][];
        for (var c = 0; c < Channels; c++)
        {
            tails[c] = _tail[c].AsSpan(0, _previousBlock / 2).ToArray();
        }

        return (_previousBlock, tails);
    }

    /// <summary>Goes back to the overlap <see cref="SaveOverlap"/> copied.</summary>
    public void RestoreOverlap(int previousBlock, float[][] tails)
    {
        _previousBlock = previousBlock;
        for (var c = 0; c < Channels; c++)
        {
            tails[c].CopyTo(_tail[c], 0);
        }
    }

    /// <summary>Decodes one audio packet; <see cref="Pcm"/> then holds the frames it completed.</summary>
    public void DecodePacket(byte[] packet)
    {
        _pcmLength = 0;
        var bits = new VorbisBits(packet);
        if (bits.ReadFlag())
        {
            throw new AudioDecodeException("A Vorbis packet that should hold audio is a header packet.");
        }

        var modeNumber = (int)bits.Read(_modeBits);
        if (modeNumber >= _modes.Length)
        {
            throw new AudioDecodeException("A Vorbis packet names a mode that does not exist.");
        }

        var mode = _modes[modeNumber];
        var n = mode.LongBlock ? _longBlock : _shortBlock;
        var half = n / 2;
        var previousLong = false;
        var nextLong = false;
        if (mode.LongBlock)
        {
            previousLong = bits.ReadFlag();
            nextLong = bits.ReadFlag();
        }

        var mapping = _mappings[mode.Mapping];
        for (var c = 0; c < Channels; c++)
        {
            var floor = _floors[mapping.SubmapFloor[mapping.Mux[c]]];
            _silent[c] = !floor.Decode(bits, _books, _curve[c], half);
            Array.Clear(_spectrum[c], 0, half);
        }

        foreach (var coupling in mapping.Couplings)
        {
            if (!_silent[coupling.Magnitude] || !_silent[coupling.Angle])
            {
                _silent[coupling.Magnitude] = false;
                _silent[coupling.Angle] = false;
            }
        }

        for (var submap = 0; submap < mapping.SubmapResidue.Length; submap++)
        {
            DecodeResidue(bits, _residues[mapping.SubmapResidue[submap]], mapping, submap, half);
        }

        for (var i = mapping.Couplings.Length - 1; i >= 0; i--)
        {
            var magnitude = _spectrum[mapping.Couplings[i].Magnitude];
            var angle = _spectrum[mapping.Couplings[i].Angle];
            for (var k = 0; k < half; k++)
            {
                var m = magnitude[k];
                var a = angle[k];
                if (m > 0)
                {
                    if (a > 0)
                    {
                        angle[k] = m - a;
                    }
                    else
                    {
                        angle[k] = m;
                        magnitude[k] = m + a;
                    }
                }
                else if (a > 0)
                {
                    angle[k] = m + a;
                }
                else
                {
                    angle[k] = m;
                    magnitude[k] = m - a;
                }
            }
        }

        var transform = mode.LongBlock ? _longTransform! : _shortTransform!;
        var previous = _previousBlock;
        var produced = previous == 0 ? 0 : (previous / 4) + (n / 4);
        for (var c = 0; c < Channels; c++)
        {
            if (_silent[c])
            {
                Array.Clear(_y, 0, n);
            }
            else
            {
                var spectrum = _spectrum[c];
                var curve = _curve[c];
                for (var k = 0; k < half; k++)
                {
                    spectrum[k] *= curve[k];
                }

                transform.Inverse(spectrum, _y);
                ApplyWindow(n, mode.LongBlock, previousLong, nextLong);
            }

            if (produced > 0)
            {
                var tail = _tail[c];
                var shift = (n / 4) - (previous / 4);
                for (var j = 0; j < produced; j++)
                {
                    var sum = 0f;
                    if (j < previous / 2)
                    {
                        sum += tail[j];
                    }

                    var at = shift + j;
                    if (at >= 0)
                    {
                        sum += _y[at];
                    }

                    _pcm[(j * Channels) + c] = ToPcm16(sum);
                }
            }

            Array.Copy(_y, half, _tail[c], 0, half);
        }

        _previousBlock = n;
        _pcmLength = produced * Channels;
    }

    private static short ToPcm16(float value)
    {
        var scaled = Math.Round(value * 32768f);
        return scaled >= 32767 ? (short)32767 : scaled <= -32768 ? (short)-32768 : (short)scaled;
    }

    private void ApplyWindow(int n, bool longBlock, bool previousLong, bool nextLong)
    {
        var half = n / 2;
        var leftLength = longBlock && !previousLong ? _shortBlock / 2 : half;
        var leftStart = longBlock && !previousLong ? (n / 4) - (_shortBlock / 4) : 0;
        var rightLength = longBlock && !nextLong ? _shortBlock / 2 : half;
        var rightStart = longBlock && !nextLong ? (n * 3 / 4) - (_shortBlock / 4) : half;
        var leftSlope = leftLength == _shortBlock / 2 ? _shortSlope : _longSlope;
        var rightSlope = rightLength == _shortBlock / 2 ? _shortSlope : _longSlope;
        var y = _y;
        for (var i = 0; i < leftStart; i++)
        {
            y[i] = 0;
        }

        for (var i = 0; i < leftLength; i++)
        {
            y[leftStart + i] *= leftSlope[i];
        }

        for (var i = 0; i < rightLength; i++)
        {
            y[rightStart + i] *= rightSlope[rightLength - 1 - i];
        }

        for (var i = rightStart + rightLength; i < n; i++)
        {
            y[i] = 0;
        }
    }

    private void DecodeResidue(VorbisBits bits, VorbisResidue residue, VorbisMapping mapping, int submap, int half)
    {
        var members = new List<int>();
        for (var c = 0; c < Channels; c++)
        {
            if (mapping.Mux[c] == submap)
            {
                members.Add(c);
            }
        }

        if (members.TrueForAll(c => _silent[c]))
        {
            return;
        }

        float[][] vectors;
        bool[] skip;
        int size;
        if (residue.Type == 2)
        {
            vectors = [_vectorScratch];
            skip = [false];
            size = half * members.Count;
            Array.Clear(_vectorScratch, 0, size);
        }
        else
        {
            vectors = new float[members.Count][];
            skip = new bool[members.Count];
            for (var i = 0; i < members.Count; i++)
            {
                vectors[i] = _spectrum[members[i]];
                skip[i] = _silent[members[i]];
            }

            size = half;
        }

        DecodePartitions(bits, residue, vectors, skip, size);
        if (residue.Type == 2)
        {
            for (var i = 0; i < members.Count; i++)
            {
                var target = _spectrum[members[i]];
                for (var k = 0; k < half; k++)
                {
                    target[k] = _vectorScratch[(k * members.Count) + i];
                }
            }
        }
    }

    private void DecodePartitions(VorbisBits bits, VorbisResidue residue, float[][] vectors, bool[] skip, int size)
    {
        var begin = Math.Min(residue.Begin, size);
        var end = Math.Min(residue.End, size);
        if (end <= begin)
        {
            return;
        }

        var partitionSize = residue.PartitionSize;
        var partitions = (end - begin) / partitionSize;
        var classBook = _books[residue.ClassBook];
        var wordLength = classBook.Dimensions;
        var classes = new int[vectors.Length][];
        for (var j = 0; j < classes.Length; j++)
        {
            classes[j] = new int[partitions + wordLength];
        }

        for (var pass = 0; pass < 8; pass++)
        {
            var partition = 0;
            while (partition < partitions)
            {
                if (pass == 0)
                {
                    for (var j = 0; j < vectors.Length; j++)
                    {
                        if (skip[j])
                        {
                            continue;
                        }

                        var word = classBook.DecodeEntry(bits);
                        if (word < 0)
                        {
                            return;
                        }

                        for (var i = wordLength - 1; i >= 0; i--)
                        {
                            classes[j][partition + i] = word % residue.Classifications;
                            word /= residue.Classifications;
                        }
                    }
                }

                for (var i = 0; i < wordLength && partition < partitions; i++, partition++)
                {
                    for (var j = 0; j < vectors.Length; j++)
                    {
                        if (skip[j])
                        {
                            continue;
                        }

                        var bookIndex = residue.Books[classes[j][partition]][pass];
                        if (bookIndex < 0)
                        {
                            continue;
                        }

                        if (!DecodePartition(bits, _books[bookIndex], vectors[j], begin + (partition * partitionSize), partitionSize, residue.Type))
                        {
                            return;
                        }
                    }
                }
            }
        }
    }

    private static bool DecodePartition(VorbisBits bits, VorbisCodebook book, float[] target, int offset, int length, int type)
    {
        var dimensions = book.Dimensions;
        var vectors = book.Vectors!;
        if (type == 0)
        {
            var step = length / dimensions;
            for (var i = 0; i < step; i++)
            {
                var entry = book.DecodeEntry(bits);
                if (entry < 0)
                {
                    return false;
                }

                for (var k = 0; k < dimensions; k++)
                {
                    target[offset + i + (k * step)] += vectors[(entry * dimensions) + k];
                }
            }

            return true;
        }

        for (var i = 0; i < length; i += dimensions)
        {
            var entry = book.DecodeEntry(bits);
            if (entry < 0)
            {
                return false;
            }

            for (var k = 0; k < dimensions && i + k < length; k++)
            {
                target[offset + i + k] += vectors[(entry * dimensions) + k];
            }
        }

        return true;
    }
}
