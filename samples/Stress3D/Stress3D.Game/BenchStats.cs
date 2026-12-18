using System;

namespace Stress3D;

/// <summary>
/// What a Launcher's bench measured at one level (ADR 0044): the frame intervals it held the level for, reduced to the numbers it prints, and the allocation of those frames.
/// </summary>
/// <param name="Level">The level.</param>
/// <param name="Instances">The mesh instances at the level.</param>
/// <param name="Characters">The characters at the level.</param>
/// <param name="Draws">The draw calls the Renderer made in the last measured frame, the shadow pass included.</param>
/// <param name="Frames">How many frames were measured.</param>
/// <param name="MeanMs">The mean frame interval, in milliseconds.</param>
/// <param name="MedianMs">The median frame interval.</param>
/// <param name="P95Ms">The 95th percentile frame interval, by nearest rank.</param>
/// <param name="MaxMs">The longest frame interval.</param>
/// <param name="AllocatedMedianBytes">The median of the bytes the frames allocated on the thread that ran them.</param>
/// <param name="AllocatedMaxBytes">The most any one frame allocated.</param>
public readonly record struct LevelResult(
    int Level,
    int Instances,
    int Characters,
    int Draws,
    int Frames,
    double MeanMs,
    double MedianMs,
    double P95Ms,
    double MaxMs,
    long AllocatedMedianBytes,
    long AllocatedMaxBytes)
{
    /// <summary>True when frames were measured and their mean is within <see cref="Budget.LimitMs"/>: the level held the budget.</summary>
    public bool HeldBudget => Frames > 0 && MeanMs <= Budget.LimitMs;
}

/// <summary>The arithmetic of the bench report: from the frames of a level to its numbers, and from the levels to the verdict on the <see cref="Budget.TargetLevel"/>.</summary>
public static class BenchStats
{
    /// <summary>Reduces the frames of one level to a <see cref="LevelResult"/>.</summary>
    /// <param name="level">The level that was held.</param>
    /// <param name="draws">The draw calls of the last frame.</param>
    /// <param name="frameMs">The interval of each measured frame, in milliseconds.</param>
    /// <param name="allocated">The bytes each of those frames allocated.</param>
    public static LevelResult Summarize(int level, int draws, ReadOnlySpan<double> frameMs, ReadOnlySpan<long> allocated)
    {
        var instances = Levels.Instances(level);
        var characters = Levels.Characters(level);
        var allocatedMedian = 0L;
        var allocatedMax = 0L;
        if (allocated.Length > 0)
        {
            var sortedBytes = allocated.ToArray();
            Array.Sort(sortedBytes);
            allocatedMedian = sortedBytes[(sortedBytes.Length - 1) / 2];
            allocatedMax = sortedBytes[^1];
        }

        if (frameMs.Length == 0)
        {
            return new LevelResult(level, instances, characters, draws, 0, 0, 0, 0, 0, allocatedMedian, allocatedMax);
        }

        var sorted = frameMs.ToArray();
        Array.Sort(sorted);
        var sum = 0.0;
        foreach (var ms in sorted)
        {
            sum += ms;
        }

        var count = sorted.Length;
        var median = count % 2 == 1 ? sorted[count / 2] : (sorted[(count / 2) - 1] + sorted[count / 2]) / 2.0;
        var rank = (int)Math.Ceiling(0.95 * count);
        return new LevelResult(level, instances, characters, draws, count, sum / count, median, sorted[Math.Max(rank, 1) - 1], sorted[^1], allocatedMedian, allocatedMax);
    }

    /// <summary>The first level, in the order given, whose frames did not hold the budget; -1 when every level measured held it.</summary>
    public static int FirstBroken(ReadOnlySpan<LevelResult> results)
    {
        foreach (var result in results)
        {
            if (result.Frames > 0 && !result.HeldBudget)
            {
                return result.Level;
            }
        }

        return -1;
    }

    /// <summary>True when the run measured <see cref="Budget.TargetLevel"/> and that level held the budget. A run that did not get to the target level has not shown it.</summary>
    public static bool TargetMet(ReadOnlySpan<LevelResult> results)
    {
        foreach (var result in results)
        {
            if (result.Level == Budget.TargetLevel)
            {
                return result.HeldBudget;
            }
        }

        return false;
    }
}
