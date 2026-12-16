using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Particles.Cases;

/// <summary>Reads the named tolerances from the assembly's embedded <c>tolerances.json</c>, so the values are the same on every host (CoreCLR, NativeAOT, Mono WASM).</summary>
public static class Tolerances
{
    /// <summary>The value of the tolerance called <paramref name="name"/>.</summary>
    public static double Of(string name)
    {
        using var stream = typeof(Tolerances).Assembly.GetManifestResourceStream("tolerances.json")
            ?? throw new InvalidOperationException("Missing embedded resource tolerances.json");
        using var reader = new StreamReader(stream);
        using var doc = JsonDocument.Parse(reader.ReadToEnd());
        return doc.RootElement.GetProperty("tolerances").GetProperty(name).GetProperty("value").GetDouble();
    }
}

/// <summary>
/// Time in the Cases moves in units of 1/64 second, which a double holds exactly, so a Case can say which Frame a spawn or a completion falls in and be right to the unit. A reference model counts in whole
/// units and whole spawns, never in floating point.
/// </summary>
internal static class Units
{
    public const int PerSecond = 64;

    public static double Seconds(long units) => units / (double)PerSecond;

    public static float SecondsF(long units) => units / (float)PerSecond;
}

/// <summary>Random inputs: the helpers a Case uses on top of its seeded stream.</summary>
internal static class Draw
{
    /// <summary>A value in [low, high).</summary>
    public static double Between(ref SeededRandom random, double low, double high) => low + random.NextDouble() * (high - low);

    public static float BetweenF(ref SeededRandom random, double low, double high) => (float)Between(ref random, low, high);

    public static bool Chance(ref SeededRandom random, double probability) => random.NextDouble() < probability;
}

/// <summary>
/// A naive reference model of when an Emitter spawns and when it completes (ADR 0020, oracle kind "naive test-only reference model"), written from the definition in whole units of 1/64 second with integer
/// arithmetic only. It lists every spawn as an event and counts the ones at or before an instant; it shares no code with the engine, whose version is a closed form over the same quantities.
/// </summary>
internal sealed class PlaybackModel
{
    public PlaybackModel(int durationUnits, bool looping, int ratePerSecond, IReadOnlyList<(int Unit, int Count)> bursts, int lifetimeMaxUnits)
    {
        DurationUnits = durationUnits;
        Looping = looping;
        RatePerSecond = ratePerSecond;
        Bursts = bursts;
        LifetimeMaxUnits = lifetimeMaxUnits;
    }

    public int DurationUnits { get; }

    public bool Looping { get; }

    public int RatePerSecond { get; }

    public IReadOnlyList<(int Unit, int Count)> Bursts { get; }

    public int LifetimeMaxUnits { get; }

    /// <summary>The number of Particles that have spawned at or before <paramref name="unit"/> units: every rate spawn <c>k / rate</c> inside a cycle and every burst inside a cycle, over every cycle that has begun.</summary>
    public long SpawnedBy(long unit)
    {
        long total = 0;
        for (long cycle = 0; ; cycle++)
        {
            var start = cycle * DurationUnits;
            if (start > unit || (cycle > 0 && !Looping))
            {
                break;
            }

            // Spawn k of a cycle is at k / rate seconds, k * 64 / rate units, and belongs to the cycle while k * 64 / rate < duration: k * 64 < duration * rate.
            for (long k = 0; RatePerSecond > 0 && k * Units.PerSecond < (long)DurationUnits * RatePerSecond; k++)
            {
                // start + k * 64 / rate <= unit  <=>  (start - unit) * rate + k * 64 <= 0.
                if (((start - unit) * RatePerSecond) + (k * Units.PerSecond) <= 0)
                {
                    total++;
                }
            }

            foreach (var (burstUnit, count) in Bursts)
            {
                if (burstUnit < DurationUnits && start + burstUnit <= unit)
                {
                    total += count;
                }
            }
        }

        return total;
    }

    /// <summary>The first instant, in units, at which the Emitter is complete when it was never stopped: its duration and the longest lifetime. A looping Emitter never completes: -1.</summary>
    public long CompletionUnit() => Looping ? -1 : DurationUnits + LifetimeMaxUnits;
}
