using System;

namespace Stress3D;

/// <summary>
/// The frame budget the stress demo is measured against, and its target (ADR 0044). The budget is one frame at 60 Hz, 16.67 ms; the Vulkan and Direct3D 12 swapchains present at the display's
/// rate, so a frame that is held at 60 Hz measures 16.7 ms give or take jitter, and a frame that takes longer shows as an interval longer than that. The budget is therefore broken when the mean
/// frame interval of the last <see cref="FrameMeter.Window"/> frames is more than <see cref="ToleranceMs"/> over it.
/// </summary>
public static class Budget
{
    /// <summary>One frame at 60 Hz, in milliseconds.</summary>
    public const double FrameMs = 1000.0 / 60.0;

    /// <summary>How far over <see cref="FrameMs"/> the mean frame may be before the budget counts as broken, in milliseconds.</summary>
    public const double ToleranceMs = 1.0;

    /// <summary>The mean frame time above which the budget is broken, in milliseconds.</summary>
    public const double LimitMs = FrameMs + ToleranceMs;

    /// <summary>
    /// The target level: the demo is meant to hold <see cref="FrameMs"/> at this level (<see cref="TargetInstances"/> instances of which <see cref="TargetCharacters"/> are skinned, animated
    /// characters). It was set from the engine's recorded baseline before the demo was measured, and the measured result is reported against it (docs/engine/performance.md).
    /// </summary>
    public const int TargetLevel = 5;

    /// <summary>The instances at the target level.</summary>
    public static int TargetInstances => Levels.Instances(TargetLevel);

    /// <summary>The characters at the target level.</summary>
    public static int TargetCharacters => Levels.Characters(TargetLevel);
}

/// <summary>
/// The on-screen counter's frame time: the last <see cref="Window"/> frame intervals in a ring, their mean and their worst, and whether the mean has broken the <see cref="Budget"/>. It allocates
/// nothing after it is made, so it can be fed every frame of a run whose allocations are being counted.
/// </summary>
public sealed class FrameMeter
{
    /// <summary>How many frames the mean covers: half a second at 60 Hz.</summary>
    public const int Window = 30;

    private readonly double[] _ms = new double[Window];
    private int _next;

    /// <summary>How many frames the meter holds, up to <see cref="Window"/>.</summary>
    public int Count { get; private set; }

    /// <summary>The mean of the frames it holds, in milliseconds; 0 when it holds none.</summary>
    public double MeanMs { get; private set; }

    /// <summary>The longest of the frames it holds, in milliseconds; 0 when it holds none.</summary>
    public double WorstMs { get; private set; }

    /// <summary>True when the meter holds at least half a window of frames and their mean is over <see cref="Budget.LimitMs"/>. Fewer frames are not a verdict: the first frames after a change of level are not representative.</summary>
    public bool Broken => Count >= Window / 2 && MeanMs > Budget.LimitMs;

    /// <summary>Adds one frame interval, in milliseconds, forgetting the oldest once the window is full.</summary>
    public void Record(double ms)
    {
        _ms[_next] = ms;
        _next = (_next + 1) % Window;
        if (Count < Window)
        {
            Count++;
        }

        var sum = 0.0;
        var worst = 0.0;
        for (var i = 0; i < Count; i++)
        {
            sum += _ms[i];
            worst = Math.Max(worst, _ms[i]);
        }

        MeanMs = sum / Count;
        WorstMs = worst;
    }

    /// <summary>Forgets every frame.</summary>
    public void Reset()
    {
        Array.Clear(_ms);
        _next = 0;
        Count = 0;
        MeanMs = 0.0;
        WorstMs = 0.0;
    }
}
