using System;

namespace DotNetGE.Content.Build;

public static partial class BcEncoder
{
    private const int HalfMaxFinite = 0x7BFF;

    /// <summary>
    /// Encodes an unsigned half-float RGB image as BC6H, three IEEE half values (as raw bits) per pixel. Negative values and NaN become 0 and infinity
    /// becomes the largest finite half, because the unsigned format holds neither. Every block is written in mode 11, one region with 10-bit endpoints and
    /// 4-bit indices, which spans the whole half range; the delta and two-region modes are not searched, so precision between 0 and 1 is the format's
    /// coarsest (about 1/64 per endpoint step) and the named tolerance in the README reflects that.
    /// </summary>
    public static byte[] EncodeBc6H(ushort[] rgbHalves, int width, int height)
    {
        CheckImage(rgbHalves, width, height, 3);
        var blocksX = (width + 3) / 4;
        var blocksY = (height + 3) / 4;
        var output = new byte[blocksX * blocksY * 16];
        var block = new int[48];
        for (var by = 0; by < blocksY; by++)
        {
            for (var bx = 0; bx < blocksX; bx++)
            {
                for (var p = 0; p < 16; p++)
                {
                    var x = Math.Min((bx * 4) + (p & 3), width - 1);
                    var y = Math.Min((by * 4) + (p >> 2), height - 1);
                    for (var c = 0; c < 3; c++)
                    {
                        block[(p * 3) + c] = ClampHalf(rgbHalves[(((y * width) + x) * 3) + c]);
                    }
                }

                EncodeBc6HBlock(block, output, ((by * blocksX) + bx) * 16);
            }
        }

        return output;
    }

    private static int ClampHalf(ushort bits)
    {
        if ((bits & 0x8000) != 0 || bits > 0x7C00)
        {
            return 0;
        }

        return Math.Min((int)bits, HalfMaxFinite);
    }

    private sealed class Bc6HCandidate
    {
        public readonly int[] Low = new int[3];
        public readonly int[] High = new int[3];
        public readonly int[] Indices = new int[16];
        public long Error;

        public void CopyTo(Bc6HCandidate other)
        {
            Array.Copy(Low, other.Low, 3);
            Array.Copy(High, other.High, 3);
            Array.Copy(Indices, other.Indices, 16);
            other.Error = Error;
        }
    }

    private static void EncodeBc6HBlock(int[] pixels, byte[] output, int offset)
    {
        var values = new double[48];
        for (var i = 0; i < 48; i++)
        {
            values[i] = pixels[i];
        }

        var low = new double[3];
        var high = new double[3];
        InitialEndpoints(values, 3, low, high);

        var bestError = long.MaxValue;
        var best = new Bc6HCandidate();
        var candidate = new Bc6HCandidate();
        for (var iteration = 0; iteration < 5; iteration++)
        {
            for (var c = 0; c < 3; c++)
            {
                candidate.Low[c] = QuantizeBc6H(low[c]);
                candidate.High[c] = QuantizeBc6H(high[c]);
            }

            candidate.Error = AssignBc6H(pixels, candidate);
            if (candidate.Error < bestError)
            {
                bestError = candidate.Error;
                candidate.CopyTo(best);
            }

            if (bestError == 0 || !RefineEndpoints(values, 3, candidate.Indices, low, high, HalfMaxFinite))
            {
                break;
            }
        }

        var swap = best.Indices[0] >= 8;
        var writer = new BitWriter(output, offset);
        writer.Write(3, 5);
        for (var c = 0; c < 3; c++)
        {
            writer.Write(swap ? best.High[c] : best.Low[c], 10);
        }

        for (var c = 0; c < 3; c++)
        {
            writer.Write(swap ? best.Low[c] : best.High[c], 10);
        }

        for (var p = 0; p < 16; p++)
        {
            writer.Write(swap ? 15 - best.Indices[p] : best.Indices[p], p == 0 ? 3 : 4);
        }
    }

    /// <summary>What the decoder makes of a 10-bit unsigned endpoint before interpolation: the 16-bit value its unquantize step produces.</summary>
    private static int UnquantizeBc6H(int q)
    {
        if (q == 0)
        {
            return 0;
        }

        return q == 1023 ? 0xFFFF : ((q << 15) + 0x4000) >> 9;
    }

    /// <summary>The 10-bit endpoint whose decoded half value (the unquantized value scaled by 31/64) is nearest to <paramref name="target"/>.</summary>
    private static int QuantizeBc6H(double target)
    {
        var guess = (int)Math.Floor((target / 31.0) + 0.5);
        var best = 0;
        var bestDistance = double.MaxValue;
        for (var q = Math.Max(0, guess - 1); q <= Math.Min(1023, guess + 1); q++)
        {
            var distance = Math.Abs(((UnquantizeBc6H(q) * 31) >> 6) - target);
            if (distance < bestDistance)
            {
                bestDistance = distance;
                best = q;
            }
        }

        return best;
    }

    private static long AssignBc6H(int[] pixels, Bc6HCandidate candidate)
    {
        var palette = new int[16 * 3];
        for (var c = 0; c < 3; c++)
        {
            var e0 = UnquantizeBc6H(candidate.Low[c]);
            var e1 = UnquantizeBc6H(candidate.High[c]);
            for (var k = 0; k < 16; k++)
            {
                var interpolated = ((e0 * (64 - Weights4[k])) + (e1 * Weights4[k]) + 32) >> 6;
                palette[(k * 3) + c] = (interpolated * 31) >> 6;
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
                for (var c = 0; c < 3; c++)
                {
                    long difference = pixels[(p * 3) + c] - palette[(k * 3) + c];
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
}
