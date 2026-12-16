using System;

namespace DotNetGE.Content.Build;

public static partial class BcEncoder
{
    /// <summary>The 4-bit index interpolation weights both BC7 and BC6H define, out of 64.</summary>
    private static readonly int[] Weights4 = [0, 4, 9, 13, 17, 21, 26, 30, 34, 38, 43, 47, 51, 55, 60, 64];

    private const double AlphaPBitWeight = 8.0;

    /// <summary>
    /// Encodes an RGBA8 image as BC7. Every block is written in mode 6, one subset with 7-bit endpoints per channel, a p-bit per endpoint and 4-bit indices:
    /// the mode that suits the smooth gradients and flat fills most textures are made of, and the only one that can hold an alpha ramp. The multi-subset and
    /// partitioned modes are not searched, so hard two-colour edges inside a block cost some quality; the named tolerance in the README covers that.
    /// </summary>
    public static byte[] EncodeBc7(byte[] rgba, int width, int height)
    {
        CheckImage(rgba, width, height, 4);
        var blocksX = (width + 3) / 4;
        var blocksY = (height + 3) / 4;
        var output = new byte[blocksX * blocksY * 16];
        var block = new int[64];
        for (var by = 0; by < blocksY; by++)
        {
            for (var bx = 0; bx < blocksX; bx++)
            {
                for (var p = 0; p < 16; p++)
                {
                    var x = Math.Min((bx * 4) + (p & 3), width - 1);
                    var y = Math.Min((by * 4) + (p >> 2), height - 1);
                    for (var c = 0; c < 4; c++)
                    {
                        block[(p * 4) + c] = rgba[(((y * width) + x) * 4) + c];
                    }
                }

                EncodeBc7Block(block, output, ((by * blocksX) + bx) * 16);
            }
        }

        return output;
    }

    private static void EncodeBc7Block(int[] pixels, byte[] output, int offset)
    {
        var values = new double[64];
        for (var i = 0; i < 64; i++)
        {
            values[i] = pixels[i];
        }

        var low = new double[4];
        var high = new double[4];
        InitialEndpoints(values, 4, low, high);

        var bestError = long.MaxValue;
        var best = new Bc7Candidate();
        var candidate = new Bc7Candidate();
        for (var iteration = 0; iteration < 5; iteration++)
        {
            QuantizeBc7(low, candidate.Low, out candidate.LowP);
            QuantizeBc7(high, candidate.High, out candidate.HighP);
            candidate.Error = AssignBc7(pixels, candidate);
            if (candidate.Error < bestError)
            {
                bestError = candidate.Error;
                candidate.CopyTo(best);
            }

            if (bestError == 0 || !RefineEndpoints(values, 4, candidate.Indices, low, high, 255.0))
            {
                break;
            }
        }

        WriteBc7(best, output, offset);
    }

    private sealed class Bc7Candidate
    {
        public readonly int[] Low = new int[4];
        public readonly int[] High = new int[4];
        public readonly int[] Indices = new int[16];
        public int LowP;
        public int HighP;
        public long Error;

        public void CopyTo(Bc7Candidate other)
        {
            Array.Copy(Low, other.Low, 4);
            Array.Copy(High, other.High, 4);
            Array.Copy(Indices, other.Indices, 16);
            other.LowP = LowP;
            other.HighP = HighP;
            other.Error = Error;
        }
    }

    /// <summary>
    /// The endpoints to start from: the pixels with the smallest and largest projection onto the block's principal axis (found by a fixed number of power
    /// iterations on the covariance, so the result never depends on the host).
    /// </summary>
    private static void InitialEndpoints(double[] values, int channels, double[] low, double[] high)
    {
        var mean = new double[channels];
        var minimum = new double[channels];
        var maximum = new double[channels];
        for (var c = 0; c < channels; c++)
        {
            minimum[c] = double.MaxValue;
            maximum[c] = double.MinValue;
        }

        for (var p = 0; p < 16; p++)
        {
            for (var c = 0; c < channels; c++)
            {
                var v = values[(p * channels) + c];
                mean[c] += v / 16.0;
                minimum[c] = Math.Min(minimum[c], v);
                maximum[c] = Math.Max(maximum[c], v);
            }
        }

        var covariance = new double[channels * channels];
        for (var p = 0; p < 16; p++)
        {
            for (var a = 0; a < channels; a++)
            {
                for (var b = 0; b < channels; b++)
                {
                    covariance[(a * channels) + b] += (values[(p * channels) + a] - mean[a]) * (values[(p * channels) + b] - mean[b]);
                }
            }
        }

        var axis = new double[channels];
        var next = new double[channels];
        for (var c = 0; c < channels; c++)
        {
            axis[c] = maximum[c] - minimum[c];
        }

        for (var step = 0; step < 6; step++)
        {
            double norm = 0;
            for (var a = 0; a < channels; a++)
            {
                double sum = 0;
                for (var b = 0; b < channels; b++)
                {
                    sum += covariance[(a * channels) + b] * axis[b];
                }

                next[a] = sum;
                norm += sum * sum;
            }

            if (norm <= 0)
            {
                break;
            }

            norm = Math.Sqrt(norm);
            for (var c = 0; c < channels; c++)
            {
                axis[c] = next[c] / norm;
            }
        }

        double minProjection = double.MaxValue, maxProjection = double.MinValue;
        int minPixel = 0, maxPixel = 0;
        for (var p = 0; p < 16; p++)
        {
            double projection = 0;
            for (var c = 0; c < channels; c++)
            {
                projection += (values[(p * channels) + c] - mean[c]) * axis[c];
            }

            if (projection < minProjection)
            {
                minProjection = projection;
                minPixel = p;
            }

            if (projection > maxProjection)
            {
                maxProjection = projection;
                maxPixel = p;
            }
        }

        for (var c = 0; c < channels; c++)
        {
            low[c] = values[(minPixel * channels) + c];
            high[c] = values[(maxPixel * channels) + c];
        }
    }

    /// <summary>
    /// Re-fits the endpoints by least squares to the indices just chosen: the endpoints that make the interpolated palette closest to the pixels assigned to
    /// each entry. Returns false when the indices give no usable fit (every pixel at one weight).
    /// </summary>
    private static bool RefineEndpoints(double[] values, int channels, int[] indices, double[] low, double[] high, double limit)
    {
        double aa = 0, bb = 0, ab = 0;
        for (var p = 0; p < 16; p++)
        {
            var b = Weights4[indices[p]] / 64.0;
            var a = 1.0 - b;
            aa += a * a;
            bb += b * b;
            ab += a * b;
        }

        var determinant = (aa * bb) - (ab * ab);
        if (determinant < 1e-6)
        {
            return false;
        }

        for (var c = 0; c < channels; c++)
        {
            double ap = 0, bp = 0;
            for (var p = 0; p < 16; p++)
            {
                var b = Weights4[indices[p]] / 64.0;
                var a = 1.0 - b;
                var v = values[(p * channels) + c];
                ap += a * v;
                bp += b * v;
            }

            low[c] = Math.Min(limit, Math.Max(0.0, ((bb * ap) - (ab * bp)) / determinant));
            high[c] = Math.Min(limit, Math.Max(0.0, ((aa * bp) - (ab * ap)) / determinant));
        }

        return true;
    }

    /// <summary>Quantizes an endpoint to 7 bits per channel plus the one p-bit its channels share, choosing the p-bit that loses least.</summary>
    private static void QuantizeBc7(double[] endpoint, int[] quantized, out int pBit)
    {
        var bestError = double.MaxValue;
        pBit = 0;
        var trial = new int[4];
        for (var p = 0; p < 2; p++)
        {
            double error = 0;
            for (var c = 0; c < 4; c++)
            {
                var q = (int)Math.Floor(((endpoint[c] - p) / 2.0) + 0.5);
                q = Math.Min(127, Math.Max(0, q));
                trial[c] = q;
                var difference = ((q * 2) + p) - endpoint[c];

                // Alpha counts for more: an opaque texture must stay opaque, and 255 needs the p-bit set.
                error += difference * difference * (c == 3 ? AlphaPBitWeight : 1.0);
            }

            if (error < bestError)
            {
                bestError = error;
                pBit = p;
                Array.Copy(trial, quantized, 4);
            }
        }
    }

    /// <summary>Gives every pixel the palette entry nearest to it (the lowest index on a tie) and returns the total squared error.</summary>
    private static long AssignBc7(int[] pixels, Bc7Candidate candidate)
    {
        var palette = new int[16 * 4];
        for (var c = 0; c < 4; c++)
        {
            var e0 = (candidate.Low[c] << 1) | candidate.LowP;
            var e1 = (candidate.High[c] << 1) | candidate.HighP;
            for (var k = 0; k < 16; k++)
            {
                palette[(k * 4) + c] = ((e0 * (64 - Weights4[k])) + (e1 * Weights4[k]) + 32) >> 6;
            }
        }

        long total = 0;
        for (var p = 0; p < 16; p++)
        {
            var bestDistance = long.MaxValue;
            var bestIndex = 0;
            for (var k = 0; k < 16; k++)
            {
                long distance = 0;
                for (var c = 0; c < 4; c++)
                {
                    long difference = pixels[(p * 4) + c] - palette[(k * 4) + c];
                    distance += difference * difference;
                }

                if (distance < bestDistance)
                {
                    bestDistance = distance;
                    bestIndex = k;
                }
            }

            candidate.Indices[p] = bestIndex;
            total += bestDistance;
        }

        return total;
    }

    private static void WriteBc7(Bc7Candidate block, byte[] output, int offset)
    {
        // The first pixel's index is stored with its top bit implied clear. When it is 8 or more, swapping the endpoints and mirroring every index
        // (the weight table is symmetric, so the palette is the same) moves it below 8.
        var swap = block.Indices[0] >= 8;
        var writer = new BitWriter(output, offset);
        writer.Write(1 << 6, 7);
        for (var c = 0; c < 4; c++)
        {
            writer.Write(swap ? block.High[c] : block.Low[c], 7);
            writer.Write(swap ? block.Low[c] : block.High[c], 7);
        }

        writer.Write(swap ? block.HighP : block.LowP, 1);
        writer.Write(swap ? block.LowP : block.HighP, 1);
        for (var p = 0; p < 16; p++)
        {
            var index = swap ? 15 - block.Indices[p] : block.Indices[p];
            writer.Write(index, p == 0 ? 3 : 4);
        }
    }

    /// <summary>Writes values least-significant bit first into a block, as every BC format packs its fields.</summary>
    private struct BitWriter
    {
        private readonly byte[] _data;
        private readonly int _start;
        private int _position;

        public BitWriter(byte[] data, int start)
        {
            _data = data;
            _start = start;
            _position = 0;
        }

        public void Write(int value, int count)
        {
            for (var i = 0; i < count; i++)
            {
                if (((value >> i) & 1) != 0)
                {
                    _data[_start + (_position >> 3)] |= (byte)(1 << (_position & 7));
                }

                _position++;
            }
        }
    }
}
