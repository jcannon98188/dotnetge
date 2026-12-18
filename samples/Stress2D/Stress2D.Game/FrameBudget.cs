using System;
using System.Collections.Generic;
using System.Globalization;

namespace Stress2D;

/// <summary>What the frames of one step of the ladder came to.</summary>
/// <param name="Step">The index of the step.</param>
/// <param name="Frames">How many frames were counted (the step's settling frames and the run's warm-up are not).</param>
/// <param name="MedianMs">The median frame time in milliseconds.</param>
/// <param name="P95Ms">The 95th percentile frame time in milliseconds.</param>
/// <param name="Held">True when the median fits the budget.</param>
public readonly record struct StepResult(int Step, int Frames, double MedianMs, double P95Ms, bool Held);

/// <summary>Whether the target was carried and met.</summary>
/// <param name="Reached">True when a step that carries the target was run and counted.</param>
/// <param name="Met">True when that step held the budget.</param>
/// <param name="Step">The index of the step that carries the target, or -1 when there is none.</param>
/// <param name="MedianMs">The median frame time of that step, or 0 when it was not reached.</param>
public readonly record struct TargetOutcome(bool Reached, bool Met, int Step, double MedianMs);

/// <summary>
/// The frame time of the demo against its budget (ADR 0045), by step of the ladder. A Launcher measures each frame (the time of one pass of its loop) and hands it here with the step it was in; the meter keeps
/// the frames of a step once the step has settled (spawning a few thousand sprites is not a steady frame), calls a step held when the median of its frames fits the budget, and says at which step the budget first broke.
/// It keeps no clock of its own, so a Case can feed it times and get exact answers, and observing allocates nothing.
/// </summary>
public sealed class FrameBudget
{
    private const double Smoothing = 0.1;

    private readonly double[][] _samples;
    private readonly int[] _counts;
    private readonly StepResult[] _results;
    private readonly bool[] _finished;
    private readonly int _warmupFrames;
    private int _current = -1;
    private int _seen;

    /// <summary>Makes a meter for a ladder of <paramref name="steps"/> steps.</summary>
    /// <param name="steps">How many steps the ladder has.</param>
    /// <param name="budgetMs">The frame time a step must fit in, in milliseconds.</param>
    /// <param name="tolerance">How far over the budget the median may be and still hold, as a fraction: a window that presents on the display's refresh reads the refresh period however light the load.</param>
    /// <param name="warmupFrames">Frames at the start of the run that are not counted (the pipelines and the first shader compilations).</param>
    /// <param name="capacityPerStep">Frames kept for each step; more are not counted.</param>
    public FrameBudget(int steps, double budgetMs, double tolerance = 0.0, int warmupFrames = 30, int capacityPerStep = 16_384)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(steps, 1);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(budgetMs, 0.0);
        ArgumentOutOfRangeException.ThrowIfNegative(tolerance);
        BudgetMs = budgetMs;
        Tolerance = tolerance;
        _warmupFrames = warmupFrames;
        _samples = new double[steps][];
        for (var i = 0; i < steps; i++)
        {
            _samples[i] = new double[capacityPerStep];
        }

        _counts = new int[steps];
        _results = new StepResult[steps];
        _finished = new bool[steps];
    }

    /// <summary>The frame time a step must fit in, in milliseconds.</summary>
    public double BudgetMs { get; }

    /// <summary>The fraction over the budget a median may be and still hold.</summary>
    public double Tolerance { get; }

    /// <summary>How many steps the meter was made for.</summary>
    public int Steps => _samples.Length;

    /// <summary>A running average of the frame time over the last ten frames or so, in milliseconds: what the counter shows.</summary>
    public double SmoothedMs { get; private set; }

    /// <summary>The last frame observed, in milliseconds.</summary>
    public double LastMs { get; private set; }

    /// <summary>True when the running average is over the budget (and its tolerance).</summary>
    public bool Over => SmoothedMs > BudgetMs * (1.0 + Tolerance);

    /// <summary>The first step whose frames did not fit the budget, or -1 while every step that has finished held it.</summary>
    public int BrokeAtStep
    {
        get
        {
            for (var i = 0; i < _results.Length; i++)
            {
                if (_finished[i] && _results[i].Frames > 0 && !_results[i].Held)
                {
                    return i;
                }
            }

            return -1;
        }
    }

    /// <summary>Notes one frame. A step the demo has moved on from is judged at that moment.</summary>
    /// <param name="step">The step the frame was in.</param>
    /// <param name="settled">False for the frames in which the step is still putting its Entities into the World.</param>
    /// <param name="frameMs">The frame's time in milliseconds.</param>
    public void Observe(int step, bool settled, double frameMs)
    {
        if ((uint)step >= (uint)_samples.Length)
        {
            return;
        }

        if (step != _current)
        {
            Finish(_current);
            _current = step;
        }

        LastMs = frameMs;
        _seen++;
        if (_seen <= _warmupFrames)
        {
            SmoothedMs = frameMs;
            return;
        }

        SmoothedMs += (frameMs - SmoothedMs) * Smoothing;
        if (!settled || _counts[step] >= _samples[step].Length)
        {
            return;
        }

        _samples[step][_counts[step]++] = frameMs;
    }

    /// <summary>Judges the step the run ended in. A run that stops calls it once.</summary>
    public void Finish() => Finish(_current);

    /// <summary>What the frames of a step came to; a step that has not been judged has no frames.</summary>
    public StepResult Result(int step)
    {
        if ((uint)step >= (uint)_results.Length)
        {
            throw new ArgumentOutOfRangeException(nameof(step));
        }

        if (step == _current && !_finished[step])
        {
            Finish(step);
        }

        return _results[step];
    }

    /// <summary>Whether the target was carried and met, over the steps of the ladder that have been judged.</summary>
    public TargetOutcome Evaluate(StressTarget target, IReadOnlyList<StressStep> steps)
    {
        ArgumentNullException.ThrowIfNull(steps);
        for (var i = 0; i < steps.Count && i < _results.Length; i++)
        {
            if (!target.IsCarriedBy(steps[i]))
            {
                continue;
            }

            var result = Result(i);
            return result.Frames == 0 ? new TargetOutcome(false, false, i, 0.0) : new TargetOutcome(true, result.MedianMs <= target.BudgetMs * (1.0 + Tolerance), i, result.MedianMs);
        }

        return new TargetOutcome(false, false, -1, 0.0);
    }

    /// <summary>The lines a Launcher prints at the end of a run: one for each step that was run, where the budget first broke, and the target's outcome. They carry no machine and no load; the Launcher adds those.</summary>
    public IReadOnlyList<string> Report(StressTarget target, IReadOnlyList<StressStep> steps)
    {
        ArgumentNullException.ThrowIfNull(steps);
        var lines = new List<string>();
        for (var i = 0; i < steps.Count && i < _results.Length; i++)
        {
            var result = Result(i);
            if (result.Frames == 0)
            {
                continue;
            }

            var step = steps[i];
            lines.Add(string.Create(CultureInfo.InvariantCulture, $"stress-2d: step {i + 1} of {steps.Count}: {step.Sprites} sprites, {step.Particles} particles, {step.Bodies} bodies: median {result.MedianMs:F2} ms, p95 {result.P95Ms:F2} ms over {result.Frames} frames: {(result.Held ? "held" : "over budget")}"));
        }

        var broke = BrokeAtStep;
        lines.Add(broke < 0
            ? string.Create(CultureInfo.InvariantCulture, $"stress-2d: the {BudgetMs:F1} ms budget held at every step that was run")
            : string.Create(CultureInfo.InvariantCulture, $"stress-2d: the {BudgetMs:F1} ms budget broke at step {broke + 1} ({steps[broke].Sprites} sprites, {steps[broke].Particles} particles, {steps[broke].Bodies} bodies)"));
        var outcome = Evaluate(target, steps);
        lines.Add(!outcome.Reached
            ? string.Create(CultureInfo.InvariantCulture, $"stress-2d: target {target.Sprites} sprites, {target.Particles} particles, {target.Bodies} bodies at {target.BudgetMs:F1} ms: not reached (the run ended before the step that carries it)")
            : string.Create(CultureInfo.InvariantCulture, $"stress-2d: target {target.Sprites} sprites, {target.Particles} particles, {target.Bodies} bodies at {target.BudgetMs:F1} ms: {(outcome.Met ? "MET" : "NOT MET")} (median {outcome.MedianMs:F2} ms at step {outcome.Step + 1})"));
        return lines;
    }

    private void Finish(int step)
    {
        if ((uint)step >= (uint)_samples.Length || _finished[step])
        {
            return;
        }

        _finished[step] = true;
        var count = _counts[step];
        if (count == 0)
        {
            _results[step] = new StepResult(step, 0, 0.0, 0.0, true);
            return;
        }

        var samples = _samples[step];
        Array.Sort(samples, 0, count);
        var median = samples[count / 2];
        var p95 = samples[Math.Min(count - 1, (int)(count * 0.95))];
        _results[step] = new StepResult(step, count, median, p95, median <= BudgetMs * (1.0 + Tolerance));
    }
}
