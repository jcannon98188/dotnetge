using System;
using System.IO;
using System.IO.Compression;

namespace DotNetGE.Content.Cases;

/// <summary>
/// Writes small PNG files for the texture Cases. It uses every one of the five scanline filters in turn (row n uses filter n mod 5) so the decoder's
/// unfiltering is exercised on all of them, and it writes the file's bytes the way the specification lays them out, sharing nothing with the decoder.
/// </summary>
internal static class PngWriter
{
    public const int Gray = 0;
    public const int Rgb = 2;
    public const int Palette = 3;
    public const int GrayAlpha = 4;
    public const int Rgba = 6;

    /// <summary>Writes an RGBA8 image.</summary>
    public static byte[] FromRgba(byte[] rgba, int width, int height) => Write(width, height, Rgba, 8, Rows(rgba, width, height, 4));

    /// <summary>Writes an RGBA8 image as an RGB8 PNG (alpha dropped).</summary>
    public static byte[] FromRgbDroppingAlpha(byte[] rgba, int width, int height)
    {
        var rows = new byte[height][];
        for (var y = 0; y < height; y++)
        {
            rows[y] = new byte[width * 3];
            for (var x = 0; x < width; x++)
            {
                for (var c = 0; c < 3; c++)
                {
                    rows[y][(x * 3) + c] = rgba[(((y * width) + x) * 4) + c];
                }
            }
        }

        return Write(width, height, Rgb, 8, rows);
    }

    /// <summary>Writes scanlines (unfiltered, already packed for the colour type and bit depth) as a PNG.</summary>
    public static byte[] Write(int width, int height, int colorType, int bitDepth, byte[][] rows, byte[]? palette = null, byte[]? transparency = null, int interlace = 0)
    {
        var channels = colorType switch { Gray => 1, Rgb => 3, Palette => 1, GrayAlpha => 2, _ => 4 };
        var bitsPerPixel = bitDepth * channels;
        var bytesPerPixel = Math.Max(1, bitsPerPixel / 8);

        var raw = new MemoryStream();
        var previous = new byte[rows[0].Length];
        for (var y = 0; y < height; y++)
        {
            var filter = y % 5;
            raw.WriteByte((byte)filter);
            var line = rows[y];
            for (var i = 0; i < line.Length; i++)
            {
                var left = i >= bytesPerPixel ? line[i - bytesPerPixel] : 0;
                var up = previous[i];
                var upLeft = i >= bytesPerPixel ? previous[i - bytesPerPixel] : 0;
                var predicted = filter switch
                {
                    0 => 0,
                    1 => left,
                    2 => up,
                    3 => (left + up) / 2,
                    _ => Paeth(left, up, upLeft),
                };
                raw.WriteByte((byte)(line[i] - predicted));
            }

            previous = line;
        }

        var compressed = new MemoryStream();
        compressed.WriteByte(0x78);
        compressed.WriteByte(0x9C);
        using (var deflate = new DeflateStream(compressed, CompressionLevel.Optimal, leaveOpen: true))
        {
            deflate.Write(raw.GetBuffer(), 0, (int)raw.Length);
        }

        var adler = Adler32(raw.GetBuffer(), (int)raw.Length);
        compressed.WriteByte((byte)(adler >> 24));
        compressed.WriteByte((byte)(adler >> 16));
        compressed.WriteByte((byte)(adler >> 8));
        compressed.WriteByte((byte)adler);

        var png = new MemoryStream();
        png.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A], 0, 8);
        var header = new byte[13];
        WriteBigEndian(header, 0, (uint)width);
        WriteBigEndian(header, 4, (uint)height);
        header[8] = (byte)bitDepth;
        header[9] = (byte)colorType;
        header[12] = (byte)interlace;
        Chunk(png, "IHDR", header);
        if (palette is not null)
        {
            Chunk(png, "PLTE", palette);
        }

        if (transparency is not null)
        {
            Chunk(png, "tRNS", transparency);
        }

        Chunk(png, "IDAT", compressed.ToArray());
        Chunk(png, "IEND", []);
        return png.ToArray();
    }

    private static byte[][] Rows(byte[] pixels, int width, int height, int stride)
    {
        var rows = new byte[height][];
        for (var y = 0; y < height; y++)
        {
            rows[y] = new byte[width * stride];
            Array.Copy(pixels, y * width * stride, rows[y], 0, width * stride);
        }

        return rows;
    }

    private static int Paeth(int a, int b, int c)
    {
        var p = a + b - c;
        var pa = Math.Abs(p - a);
        var pb = Math.Abs(p - b);
        var pc = Math.Abs(p - c);
        return pa <= pb && pa <= pc ? a : pb <= pc ? b : c;
    }

    private static void Chunk(MemoryStream stream, string type, byte[] data)
    {
        var length = new byte[4];
        WriteBigEndian(length, 0, (uint)data.Length);
        stream.Write(length, 0, 4);
        var body = new byte[4 + data.Length];
        for (var i = 0; i < 4; i++)
        {
            body[i] = (byte)type[i];
        }

        Array.Copy(data, 0, body, 4, data.Length);
        stream.Write(body, 0, body.Length);
        var crc = new byte[4];
        WriteBigEndian(crc, 0, Crc32(body));
        stream.Write(crc, 0, 4);
    }

    private static void WriteBigEndian(byte[] buffer, int offset, uint value)
    {
        buffer[offset] = (byte)(value >> 24);
        buffer[offset + 1] = (byte)(value >> 16);
        buffer[offset + 2] = (byte)(value >> 8);
        buffer[offset + 3] = (byte)value;
    }

    private static uint Crc32(byte[] data)
    {
        var crc = 0xFFFFFFFFu;
        foreach (var b in data)
        {
            crc ^= b;
            for (var k = 0; k < 8; k++)
            {
                crc = (crc & 1) != 0 ? (crc >> 1) ^ 0xEDB88320u : crc >> 1;
            }
        }

        return ~crc;
    }

    private static uint Adler32(byte[] data, int length)
    {
        uint a = 1, b = 0;
        for (var i = 0; i < length; i++)
        {
            a = (a + data[i]) % 65521;
            b = (b + a) % 65521;
        }

        return (b << 16) | a;
    }
}
