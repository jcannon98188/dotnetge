using System;

namespace DotNetGE.Content.Cases;

/// <summary>
/// A reference decoder for the block formats the baker writes, written straight from the D3D11 functional specification (BC4/BC5 and BC6H/BC7 chapters) and
/// sharing no code with the encoder, so a decode that matches the source image is evidence the bytes are valid BC data and not merely self-consistent.
/// It decodes only the modes the baker emits: BC7 mode 6 and BC6H mode 11.
/// </summary>
internal static class BcDecoder
{
    private static readonly int[] Weights4 = [0, 4, 9, 13, 17, 21, 26, 30, 34, 38, 43, 47, 51, 55, 60, 64];

    /// <summary>Decodes BC4 blocks into one byte per pixel.</summary>
    public static byte[] DecodeBc4(byte[] data, int width, int height) => DecodeBc4Channels(data, width, height, 8, 0, 1);

    /// <summary>Decodes BC5 blocks into two bytes (red, green) per pixel.</summary>
    public static byte[] DecodeBc5(byte[] data, int width, int height)
    {
        var output = new byte[width * height * 2];
        var red = DecodeBc4Channels(data, width, height, 16, 0, 1);
        var green = DecodeBc4Channels(data, width, height, 16, 8, 1);
        for (var i = 0; i < width * height; i++)
        {
            output[(i * 2) + 0] = red[i];
            output[(i * 2) + 1] = green[i];
        }

        return output;
    }

    private static byte[] DecodeBc4Channels(byte[] data, int width, int height, int blockBytes, int offset, int stride)
    {
        var blocksX = (width + 3) / 4;
        var blocksY = (height + 3) / 4;
        if (data.Length != blocksX * blocksY * blockBytes)
        {
            throw new ArgumentException("BC data has the wrong length: " + data.Length);
        }

        var output = new byte[width * height * stride];
        var palette = new int[8];
        for (var by = 0; by < blocksY; by++)
        {
            for (var bx = 0; bx < blocksX; bx++)
            {
                var start = ((by * blocksX) + bx) * blockBytes + offset;
                int e0 = data[start], e1 = data[start + 1];
                palette[0] = e0;
                palette[1] = e1;
                if (e0 > e1)
                {
                    for (var k = 1; k <= 6; k++)
                    {
                        palette[1 + k] = (((7 - k) * e0) + (k * e1)) / 7;
                    }
                }
                else
                {
                    for (var k = 1; k <= 4; k++)
                    {
                        palette[1 + k] = (((5 - k) * e0) + (k * e1)) / 5;
                    }

                    palette[6] = 0;
                    palette[7] = 255;
                }

                ulong bits = 0;
                for (var i = 0; i < 6; i++)
                {
                    bits |= (ulong)data[start + 2 + i] << (8 * i);
                }

                for (var p = 0; p < 16; p++)
                {
                    var x = (bx * 4) + (p % 4);
                    var y = (by * 4) + (p / 4);
                    if (x < width && y < height)
                    {
                        output[((y * width) + x) * stride] = (byte)palette[(int)((bits >> (3 * p)) & 7)];
                    }
                }
            }
        }

        return output;
    }

    /// <summary>Decodes BC7 blocks, all of which must be mode 6, into RGBA8.</summary>
    public static byte[] DecodeBc7(byte[] data, int width, int height)
    {
        var blocksX = (width + 3) / 4;
        var blocksY = (height + 3) / 4;
        if (data.Length != blocksX * blocksY * 16)
        {
            throw new ArgumentException("BC7 data has the wrong length: " + data.Length);
        }

        var output = new byte[width * height * 4];
        for (var by = 0; by < blocksY; by++)
        {
            for (var bx = 0; bx < blocksX; bx++)
            {
                var reader = new BitReader(data, ((by * blocksX) + bx) * 16);
                var mode = 0;
                while (reader.Read(1) == 0)
                {
                    mode++;
                }

                if (mode != 6)
                {
                    throw new InvalidOperationException("The reference decoder reads BC7 mode 6 only; the block is mode " + mode);
                }

                var endpoints = new int[8];
                for (var channel = 0; channel < 4; channel++)
                {
                    endpoints[channel] = reader.Read(7);
                    endpoints[4 + channel] = reader.Read(7);
                }

                var p0 = reader.Read(1);
                var p1 = reader.Read(1);
                var low = new int[4];
                var high = new int[4];
                for (var channel = 0; channel < 4; channel++)
                {
                    low[channel] = (endpoints[channel] << 1) | p0;
                    high[channel] = (endpoints[4 + channel] << 1) | p1;
                }

                for (var p = 0; p < 16; p++)
                {
                    var index = reader.Read(p == 0 ? 3 : 4);
                    var x = (bx * 4) + (p % 4);
                    var y = (by * 4) + (p / 4);
                    if (x >= width || y >= height)
                    {
                        continue;
                    }

                    for (var channel = 0; channel < 4; channel++)
                    {
                        output[((((y * width) + x) * 4) + channel)] = (byte)(((low[channel] * (64 - Weights4[index])) + (high[channel] * Weights4[index]) + 32) >> 6);
                    }
                }
            }
        }

        return output;
    }

    /// <summary>Decodes BC6H (unsigned) blocks, all of which must be mode 11, into three floats per pixel.</summary>
    public static float[] DecodeBc6H(byte[] data, int width, int height)
    {
        var blocksX = (width + 3) / 4;
        var blocksY = (height + 3) / 4;
        if (data.Length != blocksX * blocksY * 16)
        {
            throw new ArgumentException("BC6H data has the wrong length: " + data.Length);
        }

        var output = new float[width * height * 3];
        for (var by = 0; by < blocksY; by++)
        {
            for (var bx = 0; bx < blocksX; bx++)
            {
                var reader = new BitReader(data, ((by * blocksX) + bx) * 16);
                var mode = reader.Read(5);
                if (mode != 3)
                {
                    throw new InvalidOperationException("The reference decoder reads BC6H mode 11 (field 00011) only; the field is " + mode);
                }

                var w = new int[3];
                var x1 = new int[3];
                for (var c = 0; c < 3; c++)
                {
                    w[c] = Unquantize(reader.Read(10), 10);
                }

                for (var c = 0; c < 3; c++)
                {
                    x1[c] = Unquantize(reader.Read(10), 10);
                }

                for (var p = 0; p < 16; p++)
                {
                    var index = reader.Read(p == 0 ? 3 : 4);
                    var x = (bx * 4) + (p % 4);
                    var y = (by * 4) + (p / 4);
                    if (x >= width || y >= height)
                    {
                        continue;
                    }

                    for (var c = 0; c < 3; c++)
                    {
                        var interpolated = ((w[c] * (64 - Weights4[index])) + (x1[c] * Weights4[index]) + 32) >> 6;
                        output[(((y * width) + x) * 3) + c] = HalfToSingle((interpolated * 31) >> 6);
                    }
                }
            }
        }

        return output;
    }

    private static int Unquantize(int value, int bits)
    {
        if (value == 0)
        {
            return 0;
        }

        return value == (1 << bits) - 1 ? 0xFFFF : ((value << 15) + 0x4000) >> (bits - 1);
    }

    /// <summary>Converts IEEE half bits to a single, handling the denormals the unsigned decode can produce.</summary>
    public static float HalfToSingle(int half)
    {
        var exponent = (half >> 10) & 0x1F;
        var mantissa = half & 0x3FF;
        if (exponent == 0)
        {
            return mantissa * (float)Math.Pow(2, -24);
        }

        return (1f + (mantissa / 1024f)) * (float)Math.Pow(2, exponent - 15);
    }

    private struct BitReader
    {
        private readonly byte[] _data;
        private readonly int _start;
        private int _position;

        public BitReader(byte[] data, int start)
        {
            _data = data;
            _start = start;
            _position = 0;
        }

        public int Read(int count)
        {
            var value = 0;
            for (var i = 0; i < count; i++)
            {
                var bit = (_data[_start + (_position >> 3)] >> (_position & 7)) & 1;
                value |= bit << i;
                _position++;
            }

            return value;
        }
    }
}
