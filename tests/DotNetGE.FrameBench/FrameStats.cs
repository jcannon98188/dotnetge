using System;

namespace DotNetGE.FrameBench;

/// <summary>
/// The summary of a list of frame times, in milliseconds. The median of an even count is the mean of the two middle values; a percentile is the <b>nearest rank</b>: the p-th percentile of n sorted values is
/// the value at rank <c>ceil(p / 100 * n)</c> (counting from 1), so p99 of 100 frames is the second slowest and p99 of 50 is the slowest. Nearest rank never invents a time no frame had.
/// </summary>
public readonly record struct FrameStats(int Count, double MedianMs, double P95Ms, double P99Ms, double MaxMs, double MinMs, double MeanMs)
{
    /// <summary>Summarises <paramref name="frameMilliseconds"/>, which is not changed. Fails on an empty list.</summary>
    public static FrameStats Of(ReadOnlySpan<double> frameMilliseconds)
    {
        if (frameMilliseconds.IsEmpty)
        {
            throw new ArgumentException("There are no frames to summarise.", nameof(frameMilliseconds));
        }

        var sorted = frameMilliseconds.ToArray();
        Array.Sort(sorted);
        var sum = 0.0;
        foreach (var value in sorted)
        {
            sum += value;
        }

        return new FrameStats(sorted.Length, Median(sorted), Percentile(sorted, 95), Percentile(sorted, 99), sorted[^1], sorted[0], sum / sorted.Length);
    }

    /// <summary>The median of values already sorted ascending.</summary>
    public static double Median(ReadOnlySpan<double> sorted)
    {
        var middle = sorted.Length / 2;
        return sorted.Length % 2 == 1 ? sorted[middle] : (sorted[middle - 1] + sorted[middle]) / 2;
    }

    /// <summary>The nearest-rank percentile of values already sorted ascending (see the type remarks).</summary>
    public static double Percentile(ReadOnlySpan<double> sorted, double percent)
    {
        var rank = (int)Math.Ceiling(percent / 100 * sorted.Length);
        return sorted[Math.Clamp(rank, 1, sorted.Length) - 1];
    }
}

/// <summary>
/// How much one number moves between repeats of the same run: the spread of its per-repeat values as a percentage of their median, <c>(max - min) / median * 100</c>. A later change in a frame time smaller
/// than the spread seen here cannot be told from jitter; one larger than a few times it is real.
/// </summary>
public static class Spread
{
    /// <summary>The spread of <paramref name="values"/> as a percentage of their median. Zero for a single value; zero when the median is zero.</summary>
    public static double Percent(ReadOnlySpan<double> values)
    {
        if (values.IsEmpty)
        {
            throw new ArgumentException("There are no values to take a spread of.", nameof(values));
        }

        var sorted = values.ToArray();
        Array.Sort(sorted);
        var median = FrameStats.Median(sorted);
        return median == 0 ? 0 : (sorted[^1] - sorted[0]) / median * 100;
    }
}
