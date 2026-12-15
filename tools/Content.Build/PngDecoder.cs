using System;
using System.IO;
using System.IO.Compression;

namespace DotNetGE.Content.Build;

/// <summary>
/// A PNG reader for the texture importer: every colour type and bit depth the format allows, non-interlaced, expanded to 8-bit RGBA (16-bit samples keep
/// their high byte, sub-8-bit gray scales to the full range). Only a palette's <c>tRNS</c> chunk is honoured; gamma, colour-profile and colour-key
/// transparency chunks are ignored. It reads with the framework's inflate, so it adds no dependency.
/// </summary>
public static class PngDecoder
{
    private const int MaxSide = 16384;

    /// <summary>Decodes <paramref name="png"/>.</summary>
    /// <exception cref="InvalidDataException">The bytes are not a PNG this reader supports; the message says why.</exception>
    public static RgbaImage Decode(byte[] png)
    {
        if (png is null)
        {
            throw new ArgumentNullException(nameof(png));
        }

        byte[] signature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];
        if (png.Length < 8)
        {
            throw new InvalidDataException("The file is not a PNG: it is too short to hold the PNG signature.");
        }

        for (var i = 0; i < 8; i++)
        {
            if (png[i] != signature[i])
            {
                throw new InvalidDataException("The file is not a PNG: the PNG signature is missing.");
            }
        }

        int width = 0, height = 0, bitDepth = 0, colorType = -1, interlace = 0;
        byte[]? palette = null;
        byte[]? transparency = null;
        var idat = new MemoryStream();
        var sawHeader = false;
        var position = 8;
        while (position + 8 <= png.Length)
        {
            var length = ReadBigEndian(png, position);
            var type = (char)png[position + 4] + "" + (char)png[position + 5] + (char)png[position + 6] + (char)png[position + 7];
            var dataStart = position + 8;
            if (length > png.Length - dataStart)
            {
                throw new InvalidDataException("The PNG is truncated inside a " + type + " chunk.");
            }

            var dataLength = (int)length;
            if (type == "IHDR")
            {
                if (dataLength < 13)
                {
                    throw new InvalidDataException("The PNG header chunk is too short.");
                }

                width = (int)Math.Min(ReadBigEndian(png, dataStart), int.MaxValue);
                height = (int)Math.Min(ReadBigEndian(png, dataStart + 4), int.MaxValue);
                bitDepth = png[dataStart + 8];
                colorType = png[dataStart + 9];
                interlace = png[dataStart + 12];
                sawHeader = true;
            }
            else if (type == "PLTE")
            {
                palette = Slice(png, dataStart, dataLength);
            }
            else if (type == "tRNS")
            {
                transparency = Slice(png, dataStart, dataLength);
            }
            else if (type == "IDAT")
            {
                idat.Write(png, dataStart, dataLength);
            }
            else if (type == "IEND")
            {
                break;
            }

            position = dataStart + dataLength + 4;
        }

        if (!sawHeader)
        {
            throw new InvalidDataException("The PNG has no header chunk.");
        }

        if (interlace != 0)
        {
            throw new InvalidDataException("Interlaced PNG files are not supported; save the texture without interlacing.");
        }

        if (width <= 0 || height <= 0 || width > MaxSide || height > MaxSide)
        {
            throw new InvalidDataException("The PNG is " + width + "x" + height + "; sides must be between 1 and " + MaxSide + ".");
        }

        var channels = ChannelsOf(colorType, bitDepth);
        var bitsPerPixel = channels * bitDepth;
        var stride = ((width * bitsPerPixel) + 7) / 8;
        var bytesPerPixel = Math.Max(1, bitsPerPixel / 8);
        var raw = Inflate(idat.ToArray(), height * (stride + 1));

        var rows = new byte[height][];
        var previous = new byte[stride];
        for (var y = 0; y < height; y++)
        {
            var line = new byte[stride];
            var start = y * (stride + 1);
            var filter = raw[start];
            for (var i = 0; i < stride; i++)
            {
                var value = raw[start + 1 + i];
                var left = i >= bytesPerPixel ? line[i - bytesPerPixel] : 0;
                var up = previous[i];
                var upLeft = i >= bytesPerPixel ? previous[i - bytesPerPixel] : 0;
                int predicted;
                switch (filter)
                {
                    case 0:
                        predicted = 0;
                        break;
                    case 1:
                        predicted = left;
                        break;
                    case 2:
                        predicted = up;
                        break;
                    case 3:
                        predicted = (left + up) / 2;
                        break;
                    case 4:
                        predicted = Paeth(left, up, upLeft);
                        break;
                    default:
                        throw new InvalidDataException("The PNG uses scanline filter " + filter + ", which the format does not define.");
                }

                line[i] = (byte)(value + predicted);
            }

            rows[y] = line;
            previous = line;
        }

        return new RgbaImage(width, height, Expand(rows, width, height, colorType, bitDepth, palette, transparency));
    }

    private static int ChannelsOf(int colorType, int bitDepth)
    {
        int channels;
        bool depthOk;
        switch (colorType)
        {
            case 0:
                channels = 1;
                depthOk = bitDepth == 1 || bitDepth == 2 || bitDepth == 4 || bitDepth == 8 || bitDepth == 16;
                break;
            case 2:
                channels = 3;
                depthOk = bitDepth == 8 || bitDepth == 16;
                break;
            case 3:
                channels = 1;
                depthOk = bitDepth == 1 || bitDepth == 2 || bitDepth == 4 || bitDepth == 8;
                break;
            case 4:
                channels = 2;
                depthOk = bitDepth == 8 || bitDepth == 16;
                break;
            case 6:
                channels = 4;
                depthOk = bitDepth == 8 || bitDepth == 16;
                break;
            default:
                throw new InvalidDataException("The PNG has colour type " + colorType + ", which the format does not define.");
        }

        if (!depthOk)
        {
            throw new InvalidDataException("The PNG has bit depth " + bitDepth + ", which colour type " + colorType + " does not allow.");
        }

        return channels;
    }

    private static byte[] Inflate(byte[] zlib, int expected)
    {
        if (zlib.Length < 2 || (zlib[0] & 0x0F) != 8)
        {
            throw new InvalidDataException("The PNG image data is not a zlib stream.");
        }

        var output = new byte[expected];
        try
        {
            using var input = new MemoryStream(zlib, 2, zlib.Length - 2);
            using var inflate = new DeflateStream(input, CompressionMode.Decompress);
            var filled = 0;
            while (filled < expected)
            {
                var read = inflate.Read(output, filled, expected - filled);
                if (read <= 0)
                {
                    throw new InvalidDataException("The PNG image data is shorter than its header says.");
                }

                filled += read;
            }
        }
        catch (InvalidDataException)
        {
            throw;
        }
        catch (Exception exception) when (exception is IOException || exception is NotSupportedException)
        {
            throw new InvalidDataException("The PNG image data cannot be inflated: " + exception.Message);
        }

        return output;
    }

    private static byte[] Expand(byte[][] rows, int width, int height, int colorType, int bitDepth, byte[]? palette, byte[]? transparency)
    {
        var pixels = new byte[width * height * 4];
        var channels = ChannelsOf(colorType, bitDepth);
        var maximum = (1 << Math.Min(bitDepth, 8)) - 1;
        for (var y = 0; y < height; y++)
        {
            var row = rows[y];
            for (var x = 0; x < width; x++)
            {
                var o = ((y * width) + x) * 4;
                var first = x * channels;
                switch (colorType)
                {
                    case 0:
                        var gray = Scale(Sample(row, first, bitDepth), bitDepth, maximum);
                        pixels[o] = pixels[o + 1] = pixels[o + 2] = gray;
                        pixels[o + 3] = 255;
                        break;
                    case 2:
                        pixels[o] = Scale(Sample(row, first, bitDepth), bitDepth, maximum);
                        pixels[o + 1] = Scale(Sample(row, first + 1, bitDepth), bitDepth, maximum);
                        pixels[o + 2] = Scale(Sample(row, first + 2, bitDepth), bitDepth, maximum);
                        pixels[o + 3] = 255;
                        break;
                    case 3:
                        var index = Sample(row, first, bitDepth);
                        if (palette is null || (index * 3) + 2 >= palette.Length)
                        {
                            throw new InvalidDataException("The PNG uses palette entry " + index + ", which its palette does not hold.");
                        }

                        pixels[o] = palette[index * 3];
                        pixels[o + 1] = palette[(index * 3) + 1];
                        pixels[o + 2] = palette[(index * 3) + 2];
                        pixels[o + 3] = transparency is not null && index < transparency.Length ? transparency[index] : (byte)255;
                        break;
                    case 4:
                        var g = Scale(Sample(row, first, bitDepth), bitDepth, maximum);
                        pixels[o] = pixels[o + 1] = pixels[o + 2] = g;
                        pixels[o + 3] = Scale(Sample(row, first + 1, bitDepth), bitDepth, maximum);
                        break;
                    default:
                        for (var c = 0; c < 4; c++)
                        {
                            pixels[o + c] = Scale(Sample(row, first + c, bitDepth), bitDepth, maximum);
                        }

                        break;
                }
            }
        }

        return pixels;
    }

    /// <summary>The sample at <paramref name="index"/> (counted in samples across the row): the raw value for sub-byte and 8-bit depths, the high byte for 16.</summary>
    private static int Sample(byte[] row, int index, int bitDepth)
    {
        if (bitDepth == 8)
        {
            return row[index];
        }

        if (bitDepth == 16)
        {
            return row[index * 2];
        }

        var bit = index * bitDepth;
        return (row[bit >> 3] >> (8 - bitDepth - (bit & 7))) & ((1 << bitDepth) - 1);
    }

    private static byte Scale(int sample, int bitDepth, int maximum) => bitDepth >= 8 ? (byte)sample : (byte)((sample * 255) / maximum);

    private static int Paeth(int a, int b, int c)
    {
        var p = a + b - c;
        var pa = Math.Abs(p - a);
        var pb = Math.Abs(p - b);
        var pc = Math.Abs(p - c);
        return pa <= pb && pa <= pc ? a : pb <= pc ? b : c;
    }

    private static uint ReadBigEndian(byte[] data, int offset) =>
        ((uint)data[offset] << 24) | ((uint)data[offset + 1] << 16) | ((uint)data[offset + 2] << 8) | data[offset + 3];

    private static byte[] Slice(byte[] data, int start, int length)
    {
        var slice = new byte[length];
        Array.Copy(data, start, slice, 0, length);
        return slice;
    }
}
