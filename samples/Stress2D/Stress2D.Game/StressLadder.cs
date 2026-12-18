using System;
using System.Collections.Generic;

namespace Stress2D;

/// <summary>What one rung of the ladder asks for, all of it standing at once: this many animated sprites, this many live Particles and this many physics bodies.</summary>
/// <param name="Sprites">Animated sprites.</param>
/// <param name="Particles">Live Particles: a whole number of <see cref="StressLadder.ParticlesPerEmitter"/>.</param>
/// <param name="Bodies">Dynamic physics bodies in the pile.</param>
public readonly record struct StressStep(int Sprites, int Particles, int Bodies)
{
    /// <summary>How many Particle Emitters the step has running.</summary>
    public int Emitters => Particles / StressLadder.ParticlesPerEmitter;
}

/// <summary>
/// The target the demo sets itself and reports against (ADR 0045): a load that stands at once, and the frame time it must fit in. It is set from the baseline of <c>docs/engine/performance.md</c>
/// (the medians of the engine's own sprite, Particle and physics scenes added together, with the rest of the frame left to the demo's own Systems), and whether it was met is a measured fact of a run on a named machine.
/// </summary>
/// <param name="Sprites">Animated sprites.</param>
/// <param name="Particles">Live Particles.</param>
/// <param name="Bodies">Physics bodies.</param>
/// <param name="BudgetMs">The frame time, in milliseconds, the load must fit in: the median of the frames of the step that carries it.</param>
public readonly record struct StressTarget(int Sprites, int Particles, int Bodies, double BudgetMs)
{
    /// <summary>True when <paramref name="step"/> carries at least this load of every kind.</summary>
    public bool IsCarriedBy(StressStep step) => step.Sprites >= Sprites && step.Particles >= Particles && step.Bodies >= Bodies;
}

/// <summary>The steps of the ladder and the target.</summary>
public static class StressLadder
{
    /// <summary>Live Particles of one Emitter: 32 blocks of 64 slots.</summary>
    public const int ParticlesPerEmitter = 2048;

    /// <summary>The most Emitters any step runs, which is the size of the Particle pool.</summary>
    public const int MaxEmitters = 32;

    /// <summary>The frame budget of 60 frames a second, in milliseconds.</summary>
    public const double SixtyHertzMs = 1000.0 / 60.0;

    /// <summary>
    /// The target: 50,000 sprites, 32,768 live Particles and 1,000 physics bodies at the 60 Hz budget. The baseline's medians for those loads on the RTX 2060 SUPER over Vulkan are 9.8 ms (50,000 sprites, a whole
    /// frame), 0.1 ms (Particles) and 1.25 ms (1,000 bodies), 11.2 ms together, which leaves about a third of the 16.7 ms for the demo's own Systems and its counter.
    /// </summary>
    public static StressTarget Target { get; } = new(50_000, 32_768, 1_000, SixtyHertzMs);

    /// <summary>
    /// The ladder a person or a report run climbs: from 2,000 sprites to 200,000, from 2,048 Particles to 65,536 and from 100 bodies to 2,000, in ten steps. The target is carried by the sixth. The first eight steps climb in
    /// every load together; the Particle pool and the arena the pile fills are full by then, so the last two go on in sprites alone, to put the frame budget's break within reach of a machine that carries the target with room to spare.
    /// </summary>
    public static IReadOnlyList<StressStep> Default { get; } =
    [
        new(2_000, 2_048, 100),
        new(5_000, 4_096, 200),
        new(10_000, 8_192, 400),
        new(20_000, 16_384, 600),
        new(35_000, 24_576, 800),
        new(50_000, 32_768, 1_000),
        new(75_000, 49_152, 1_500),
        new(100_000, 65_536, 2_000),
        new(150_000, 65_536, 2_000),
        new(200_000, 65_536, 2_000),
    ];

    /// <summary>A small ladder of three steps for the Cases and a Recording: the same Systems on a load a test can step through in a moment.</summary>
    public static IReadOnlyList<StressStep> Scripted { get; } =
    [
        new(40, 0, 6),
        new(120, 2_048, 12),
        new(300, 4_096, 24),
    ];

    /// <summary>The step whose index is <paramref name="index"/>, clamped to the ladder.</summary>
    public static StressStep At(IReadOnlyList<StressStep> steps, int index)
    {
        ArgumentNullException.ThrowIfNull(steps);
        return steps[Math.Clamp(index, 0, steps.Count - 1)];
    }
}
