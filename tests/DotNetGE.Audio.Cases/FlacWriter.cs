using System;
using System.Collections.Generic;

namespace DotNetGE.Audio.Cases;

/// <summary>How the test encoder stores one channel of a frame.</summary>
internal enum FlacKind
{
    Constant,
    Verbatim,
    Fixed,
    Lpc,
}

/// <summary>The choices for one channel of a frame: the subframe kind, the predictor order, whether the residual uses an escaped (raw) partition, and how many low bits are wasted.</summary>
internal readonly record struct FlacChannel(FlacKind Kind, int Order = 0, bool Escape = false, int WastedBits = 0);

/// <summary>
/// A deliberately naive FLAC encoder for the Cases (ADR 0020: naive test-only reference models): it writes the subframe kinds and channel assignments a real encoder picks
/// per frame, one choice at a time, so each decoder path is exercised with an input whose expected output is the source itself. Its CRCs are the plain bitwise ones, not the tables the decoder uses.
/// </summary>
internal sealed class FlacWriter
{
    private readonly List<byte> _bytes = [];

    public FlacWriter(int channels, int rate, int bitsPerSample, long totalFrames = 0)
    {
        Channels = channels;
        Rate = rate;
        Bits = bitsPerSample;
        _bytes.AddRange("fLaC"u8.ToArray());
        var info = new BitSink();
        info.Write(0x80, 8); // the last metadata block, STREAMINFO
        info.Write(34, 24);
        info.Write(16, 16);
        info.Write(65535, 16);
        info.Write(0, 24);
        info.Write(0, 24);
        info.Write(rate, 20);
        info.Write(channels - 1, 3);
        info.Write(bitsPerSample - 1, 5);
        info.Write(totalFrames, 36);
        for (var i = 0; i < 16; i++)
        {
            info.Write(0, 8);
        }

        _bytes.AddRange(info.ToArray());
    }

    public int Channels { get; }

    public int Rate { get; }

    public int Bits { get; }

    public int FrameCount { get; private set; }

    public byte[] ToArray() => _bytes.ToArray();

    /// <summary>Appends a frame. <paramref name="assignment"/> is the 4-bit channel assignment (independent, left/side, side/right or mid/side).</summary>
    public void Frame(int[][] channels, int assignment, FlacChannel[] choices, bool variableBlockSize = false, long number = 0, bool explicitSize = false)
    {
        var block = channels[0].Length;
        var w = new BitSink();
        w.Write(0x3FFE, 14);
        w.Write(0, 1);
        w.Write(variableBlockSize ? 1 : 0, 1);
        var sizeCode = explicitSize ? (block <= 256 ? 6 : 7) : block switch { 192 => 1, 576 => 2, 1152 => 3, 2304 => 4, 4608 => 5, 256 => 8, 512 => 9, 1024 => 10, 2048 => 11, 4096 => 12, 8192 => 13, 16384 => 14, 32768 => 15, _ => block <= 256 ? 6 : 7 };
        w.Write(sizeCode, 4);
        w.Write(0, 4); // the sample rate comes from STREAMINFO
        w.Write(assignment, 4);
        w.Write(0, 3); // the sample size comes from STREAMINFO
        w.Write(0, 1);
        w.WriteUtf8(variableBlockSize ? number : FrameCount);
        if (sizeCode == 6)
        {
            w.Write(block - 1, 8);
        }
        else if (sizeCode == 7)
        {
            w.Write(block - 1, 16);
        }

        w.Write(Crc8(w.ToArray()), 8);
        for (var c = 0; c < channels.Length; c++)
        {
            var side = (assignment == 8 && c == 1) || (assignment == 9 && c == 0) || (assignment == 10 && c == 1);
            Subframe(w, channels[c], Bits + (side ? 1 : 0), choices[c]);
        }

        w.AlignToByte();
        var crc = Crc16(w.ToArray());
        w.Write(crc, 16);
        _bytes.AddRange(w.ToArray());
        FrameCount++;
    }

    /// <summary>Splits stereo channels into the pair a channel assignment stores.</summary>
    public static int[][] Decorrelate(int[] left, int[] right, int assignment)
    {
        var a = new int[left.Length];
        var b = new int[left.Length];
        for (var i = 0; i < left.Length; i++)
        {
            switch (assignment)
            {
                case 8:
                    a[i] = left[i];
                    b[i] = left[i] - right[i];
                    break;
                case 9:
                    a[i] = left[i] - right[i];
                    b[i] = right[i];
                    break;
                default:
                    a[i] = (left[i] + right[i]) >> 1;
                    b[i] = left[i] - right[i];
                    break;
            }
        }

        return [a, b];
    }

    private static void Subframe(BitSink w, int[] samples, int bits, FlacChannel choice)
    {
        var wasted = choice.WastedBits;
        var x = new int[samples.Length];
        for (var i = 0; i < x.Length; i++)
        {
            x[i] = samples[i] >> wasted;
        }

        var width = bits - wasted;
        var type = choice.Kind switch { FlacKind.Constant => 0, FlacKind.Verbatim => 1, FlacKind.Fixed => 8 + choice.Order, _ => 32 + choice.Order - 1 };
        w.Write(0, 1);
        w.Write(type, 6);
        if (wasted > 0)
        {
            w.Write(1, 1);
            w.Write(0, wasted - 1);
            w.Write(1, 1);
        }
        else
        {
            w.Write(0, 1);
        }

        switch (choice.Kind)
        {
            case FlacKind.Constant:
                w.Write(x[0], width);
                break;
            case FlacKind.Verbatim:
                foreach (var s in x)
                {
                    w.Write(s, width);
                }

                break;
            case FlacKind.Fixed:
                for (var i = 0; i < choice.Order; i++)
                {
                    w.Write(x[i], width);
                }

                Residual(w, Residuals(x, choice.Order, FixedCoefficients(choice.Order), 0), choice.Escape);
                break;
            default:
                // Coefficients of a two-tap predictor 2*x[-1] - x[-2] (or one tap for order 1, zero-padded above), stored with precision 5 and shift 0.
                var coefficients = new int[choice.Order];
                coefficients[0] = 2;
                if (choice.Order > 1)
                {
                    coefficients[1] = -1;
                }

                for (var i = 0; i < choice.Order; i++)
                {
                    w.Write(x[i], width);
                }

                w.Write(4, 4);
                w.Write(0, 5);
                foreach (var c in coefficients)
                {
                    w.Write(c, 5);
                }

                Residual(w, Residuals(x, choice.Order, coefficients, 0), choice.Escape);
                break;
        }
    }

    private static int[] FixedCoefficients(int order) => order switch { 0 => [], 1 => [1], 2 => [2, -1], 3 => [3, -3, 1], _ => [4, -6, 4, -1] };

    private static int[] Residuals(int[] x, int order, int[] coefficients, int shift)
    {
        var result = new int[x.Length - order];
        for (var i = order; i < x.Length; i++)
        {
            long prediction = 0;
            for (var j = 0; j < order; j++)
            {
                prediction += (long)coefficients[j] * x[i - 1 - j];
            }

            result[i - order] = x[i] - (int)(prediction >> shift);
        }

        return result;
    }

    private static void Residual(BitSink w, int[] residual, bool escape)
    {
        w.Write(0, 2); // 4-bit Rice parameters
        w.Write(0, 4); // one partition
        if (escape)
        {
            var bits = 1;
            foreach (var r in residual)
            {
                while (bits < 31 && (r < -(1 << (bits - 1)) || r >= 1 << (bits - 1)))
                {
                    bits++;
                }
            }

            w.Write(15, 4);
            w.Write(bits, 5);
            foreach (var r in residual)
            {
                w.Write(r, bits);
            }

            return;
        }

        var k = 0;
        long total = 0;
        foreach (var r in residual)
        {
            total += Math.Abs((long)r);
        }

        while (k < 14 && (1L << (k + 1)) * Math.Max(1, residual.Length) < total)
        {
            k++;
        }

        w.Write(k, 4);
        foreach (var r in residual)
        {
            var folded = r >= 0 ? (uint)r << 1 : (((uint)-r) << 1) - 1;
            for (var q = folded >> k; q > 0; q--)
            {
                w.Write(0, 1);
            }

            w.Write(1, 1);
            w.Write(folded & ((1u << k) - 1), k);
        }
    }

    public static byte Crc8(byte[] data)
    {
        var crc = 0;
        foreach (var b in data)
        {
            crc ^= b;
            for (var i = 0; i < 8; i++)
            {
                crc = (crc & 0x80) != 0 ? ((crc << 1) ^ 0x07) & 0xFF : (crc << 1) & 0xFF;
            }
        }

        return (byte)crc;
    }

    public static int Crc16(byte[] data)
    {
        var crc = 0;
        foreach (var b in data)
        {
            crc ^= b << 8;
            for (var i = 0; i < 8; i++)
            {
                crc = (crc & 0x8000) != 0 ? ((crc << 1) ^ 0x8005) & 0xFFFF : (crc << 1) & 0xFFFF;
            }
        }

        return crc;
    }

    private sealed class BitSink
    {
        private readonly List<byte> _bytes = [];
        private int _bitCount;

        public void Write(long value, int count)
        {
            for (var i = count - 1; i >= 0; i--)
            {
                var bit = (int)((value >> i) & 1);
                if ((_bitCount & 7) == 0)
                {
                    _bytes.Add(0);
                }

                _bytes[^1] |= (byte)(bit << (7 - (_bitCount & 7)));
                _bitCount++;
            }
        }

        public void WriteUtf8(long value)
        {
            if (value < 0x80)
            {
                Write(value, 8);
                return;
            }

            var extra = value < 0x800 ? 1 : value < 0x10000 ? 2 : value < 0x200000 ? 3 : value < 0x4000000 ? 4 : value < 0x80000000L ? 5 : 6;
            Write((0xFF00 >> (extra + 1)) & 0xFF | (int)(value >> (6 * extra)), 8);
            for (var i = extra - 1; i >= 0; i--)
            {
                Write(0x80 | ((value >> (6 * i)) & 0x3F), 8);
            }
        }

        public void AlignToByte() => _bitCount = (_bitCount + 7) & ~7;

        public byte[] ToArray() => _bytes.ToArray();
    }
}
