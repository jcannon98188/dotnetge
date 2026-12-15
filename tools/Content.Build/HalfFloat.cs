using System;

namespace DotNetGE.Content.Build;

/// <summary>Half-float conversion for the baker (netstandard2.0 has no <c>Half</c>).</summary>
internal static class HalfFloat
{
    /// <summary>The IEEE half bits of a finite, non-negative single, rounded to nearest even. Larger than the half range gives the largest finite half.</summary>
    public static ushort FromSingle(float value)
    {
        if (!(value > 0f))
        {
            return 0;
        }

        var bits = BitConverter.ToInt32(BitConverter.GetBytes(value), 0);
        var exponent = ((bits >> 23) & 0xFF) - 127;
        var mantissa = (bits & 0x7FFFFF) | 0x800000;
        if (exponent > 15)
        {
            return 0x7BFF;
        }

        if (exponent < -24)
        {
            return 0;
        }

        // A normal half keeps 10 mantissa bits (shift 13); a denormal one keeps fewer as the exponent falls below -14.
        var shift = exponent >= -14 ? 13 : 13 + (-14 - exponent);
        var kept = mantissa >> shift;
        var remainder = mantissa & ((1 << shift) - 1);
        var halfway = 1 << (shift - 1);
        if (remainder > halfway || (remainder == halfway && (kept & 1) != 0))
        {
            kept++;
        }

        // For a normal value kept holds the implicit leading one in bit 10, so adding (exponent + 14) << 10 yields the biased exponent and mantissa
        // together, and a carry out of the mantissa rolls into the exponent as it should. For a denormal, kept is the mantissa itself.
        var result = exponent >= -14 ? kept + ((exponent + 14) << 10) : kept;
        return (ushort)Math.Min(result, 0x7BFF);
    }
}
