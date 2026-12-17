using System;
using System.Collections.Generic;
using System.Text;
using DotNetGE.Ecs;
using DotNetGE.Hosting;
using DotNetGE.Systems;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Core.Cases;

/// <summary>
/// The Equivalence Harness (ADR 0003, ADR 0020): runs one scenario under a reference executor (serial) and under candidate executors and
/// compares the resulting Worlds byte for byte, chunk by chunk. A scenario is a start World, a <see cref="Schedule"/> and the Phases to run each tick.
/// </summary>
internal sealed class Scenario
{
    public Scenario(string name, Func<World> createWorld, Schedule schedule, Phase[][] ticks)
    {
        Name = name;
        CreateWorld = createWorld;
        Schedule = schedule;
        Ticks = ticks;
    }

    public string Name { get; }

    public Func<World> CreateWorld { get; }

    public Schedule Schedule { get; }

    /// <summary>For each tick, the Phases to run in order.</summary>
    public Phase[][] Ticks { get; }

    /// <summary>Runs after every tick, as the Game would at a Frame boundary (for example the Text Store sweep). It must depend on the World alone.</summary>
    public Action<World>? AfterTick { get; init; }

    /// <summary>Makes the Services each run's World reaches, when the Systems take any. Each run gets new ones, so a run starts from the same state as the one before.</summary>
    public Func<Services>? CreateServices { get; init; }

    /// <summary>Runs the scenario to its end under <paramref name="executor"/> and returns the final World; the caller disposes it.</summary>
    public World Run(ISystemExecutor executor)
    {
        var world = CreateWorld();
        world.Services = CreateServices?.Invoke();
        try
        {
            RunTicks(world, executor, 0, Ticks.Length);
            return world;
        }
        catch
        {
            world.Dispose();
            throw;
        }
    }

    /// <summary>
    /// Runs the first <paramref name="restoreAfterTick"/> ticks, takes a Snapshot, throws the World away, restores a new World from the Snapshot (after
    /// <paramref name="damage"/>, which only the harness's own self-check uses) and runs the remaining ticks on it. The caller disposes the result.
    /// </summary>
    public World RunWithRestore(ISystemExecutor executor, int restoreAfterTick, Action<World>? damage = null)
    {
        var world = CreateWorld();
        world.Services = CreateServices?.Invoke();
        try
        {
            RunTicks(world, executor, 0, restoreAfterTick);
            var snapshot = Snapshot.FromBytes(world.TakeSnapshot().Bytes);
            var services = world.Services;
            world.Dispose();
            world = World.Restore(snapshot, GeneratedComponents.All);
            world.Services = services;
            damage?.Invoke(world);
            RunTicks(world, executor, restoreAfterTick, Ticks.Length);
            return world;
        }
        catch
        {
            world.Dispose();
            throw;
        }
    }

    private void RunTicks(World world, ISystemExecutor executor, int from, int to)
    {
        for (var t = from; t < to; t++)
        {
            foreach (var phase in Ticks[t])
            {
                Schedule.Run(phase, world, executor);
            }

            AfterTick?.Invoke(world);
        }
    }
}

internal static class EquivalenceHarness
{
    /// <summary>
    /// Runs <paramref name="scenario"/> under the serial executor and under <paramref name="candidate"/>. Returns null when the Worlds have
    /// identical bytes, otherwise a description of the first difference.
    /// </summary>
    public static string? Check(Scenario scenario, ISystemExecutor candidate)
    {
        using var expected = scenario.Run(new SerialExecutor());
        using var actual = scenario.Run(candidate);
        return Compare(expected, actual);
    }

    /// <summary>
    /// Runs <paramref name="scenario"/> uninterrupted under the serial executor, and again under <paramref name="candidate"/> with a Snapshot restore after
    /// <paramref name="restoreAfterTick"/> ticks. Null means the restored run continued identically. Change Versions are not compared: a restored World
    /// starts with fresh versions (a Snapshot holds no stamps, so a reloaded module sees every chunk as changed), which is not a difference in what it computes.
    /// </summary>
    public static string? CheckRestore(Scenario scenario, ISystemExecutor candidate, int restoreAfterTick)
    {
        using var expected = scenario.Run(new SerialExecutor());
        using var actual = scenario.RunWithRestore(candidate, restoreAfterTick);
        return Compare(expected, actual, versions: false);
    }

    /// <summary>
    /// Compares two Worlds: Entity count, archetypes and their Component sets, every byte of every chunk, and then their whole Snapshots, which add the Entity
    /// slots (generations, free list) and the Text Store slot for slot. With <paramref name="versions"/> (the default) it also compares the World's Change Version
    /// counter and every per-column Change Version stamp of every chunk, so a candidate executor that tracked changes differently from the serial one is caught
    /// even when the bytes agree (ADR 0013). Null means identical.
    /// </summary>
    public static string? Compare(World expected, World actual, bool versions = true)
    {
        if (versions && expected.ChangeVersion != actual.ChangeVersion)
        {
            return $"Change Version counter {expected.ChangeVersion} against {actual.ChangeVersion}";
        }

        if (expected.EntityCount != actual.EntityCount)
        {
            return $"Entity count {expected.EntityCount} against {actual.EntityCount}";
        }

        if (expected.ArchetypeCount != actual.ArchetypeCount)
        {
            return $"archetype count {expected.ArchetypeCount} against {actual.ArchetypeCount}";
        }

        for (var a = 0; a < expected.ArchetypeCount; a++)
        {
            var x = expected.GetArchetype(a);
            var y = actual.GetArchetype(a);
            if (!Names(x).Equals(Names(y), StringComparison.Ordinal))
            {
                return $"archetype {a} has Components [{Names(x)}] against [{Names(y)}]";
            }

            if (x.EntityCount != y.EntityCount || x.ChunkCount != y.ChunkCount)
            {
                return $"archetype {a} [{Names(x)}] holds {x.EntityCount} Entities in {x.ChunkCount} chunks against {y.EntityCount} in {y.ChunkCount}";
            }

            for (var c = 0; c < x.ChunkCount; c++)
            {
                if (versions)
                {
                    foreach (var type in x.Types)
                    {
                        if (type.IsTag)
                        {
                            continue; // a Tag has no column and so no stamp
                        }

                        var leftVersion = x.GetChunk(c).GetVersion(type);
                        var rightVersion = y.GetChunk(c).GetVersion(type);
                        if (leftVersion != rightVersion)
                        {
                            return $"archetype {a} [{Names(x)}] chunk {c} has {type.Name} stamped at version {leftVersion} against {rightVersion}";
                        }
                    }
                }

                var left = x.GetChunk(c).Memory;
                var right = y.GetChunk(c).Memory;
                var at = left.CommonPrefixLength(right);
                if (at != left.Length)
                {
                    return $"archetype {a} [{Names(x)}] chunk {c} differs at byte {at}: {left[at]} against {right[at]}";
                }
            }
        }

        var expectedBytes = expected.TakeSnapshot().Bytes;
        var actualBytes = actual.TakeSnapshot().Bytes;
        var first = expectedBytes.CommonPrefixLength(actualBytes);
        return first == expectedBytes.Length && expectedBytes.Length == actualBytes.Length ? null : $"the Snapshots differ at byte {first} of {expectedBytes.Length} against {actualBytes.Length} (Entity slots or Text Store)";
    }

    private static string Names(Archetype archetype)
    {
        var text = new StringBuilder();
        foreach (var type in archetype.Types)
        {
            text.Append(text.Length == 0 ? string.Empty : ",").Append(type.Name);
        }

        return text.ToString();
    }
}

/// <summary>
/// A test-only executor that runs every batch in a different valid order each time, chosen by a seed: it always starts a System whose
/// dependencies are done, picking at random among those ready (or always the last ready, <paramref name="latestFirst"/>). It needs no threads, so it
/// checks "an order the dependencies allow gives the serial result" on every host, including Mono WASM. If two Systems conflict but the
/// declared access misses it, some seed runs them in the other order and the Worlds differ.
/// </summary>
internal sealed class ShuffledExecutor : ISystemExecutor
{
    private SeededRandom _random;
    private readonly bool _latestFirst;

    public ShuffledExecutor(ulong seed, bool latestFirst = false)
    {
        _random = new SeededRandom(seed);
        _latestFirst = latestFirst;
    }

    public void Execute(SystemBatch batch, World world)
    {
        var count = batch.Systems.Count;
        var done = new bool[count];
        var ready = new List<int>();
        for (var step = 0; step < count; step++)
        {
            ready.Clear();
            for (var i = 0; i < count; i++)
            {
                if (done[i])
                {
                    continue;
                }

                var isReady = true;
                foreach (var dependency in batch.DependenciesOf(i))
                {
                    isReady &= done[dependency];
                }

                if (isReady)
                {
                    ready.Add(i);
                }
            }

            var pick = _latestFirst ? ready[ready.Count - 1] : ready[_random.NextInt(ready.Count)];
            batch.Run(world, pick);
            done[pick] = true;
        }
    }
}
