using System;
using System.Collections.Generic;
using System.Globalization;
using DotNetGE.Ecs;
using DotNetGE.Systems;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Core.Cases;

internal enum SystemKind
{
    /// <summary>Visits every Entity that has all the Components it reads and writes.</summary>
    Query,

    /// <summary>Has no Query: only queues Entity creation through its Command Buffer.</summary>
    Spawner,

    /// <summary>Takes the whole World.</summary>
    Exclusive,
}

/// <summary>
/// What a random System really does. <see cref="Reads"/> and <see cref="Writes"/> are channel numbers (0 Position, 1 Health, 2 Small) the closure
/// touches; the access the descriptor declares is chosen separately, so a Case can under-declare on purpose.
/// </summary>
internal sealed record SystemSpec(
    string Name,
    Phase Phase,
    int Id,
    SystemKind Kind,
    IReadOnlyList<int> Reads,
    IReadOnlyList<int> Writes,
    bool UsesCommands,
    bool WithoutMarker,
    IReadOnlyList<string> After,
    int ChangedChannel = -1);

/// <summary>
/// Builds random Systems and scenario Worlds for the Equivalence Harness. The Systems do arithmetic that does not commute (each written value
/// is <c>value * 31 + fold of what was read</c>, truncated to the field), queue structural changes by the data they see, and so give a different
/// World if two Systems that touch a common Component run in the other order.
/// </summary>
internal static class RandomSystems
{
    private static readonly ComponentDescriptor[] s_channels = [Position.Descriptor, Health.Descriptor, Small.Descriptor];

    public static SystemDescriptor Describe(SystemSpec spec) => Describe(spec, spec.Reads, spec.Writes);

    /// <summary>Builds the descriptor of <paramref name="spec"/> declaring <paramref name="declaredReads"/> and <paramref name="declaredWrites"/>, which may differ from what the closure touches.</summary>
    public static SystemDescriptor Describe(SystemSpec spec, IReadOnlyList<int> declaredReads, IReadOnlyList<int> declaredWrites)
    {
        var reads = new List<ComponentDescriptor>();
        foreach (var channel in declaredReads)
        {
            reads.Add(s_channels[channel]);
        }

        var writes = new List<ComponentDescriptor>();
        foreach (var channel in declaredWrites)
        {
            writes.Add(s_channels[channel]);
        }

        return new SystemDescriptor(
            spec.Name,
            spec.Phase,
            (world, commands) => Run(spec, world, commands),
            reads,
            writes,
            hasQuery: spec.Kind != SystemKind.Spawner,
            isExclusive: spec.Kind == SystemKind.Exclusive,
            usesCommands: spec.UsesCommands,
            after: [.. spec.After]);
    }

    /// <summary>A random set of Systems over two Phases, each constrained after some earlier System of its Phase with a small chance.</summary>
    public static List<SystemSpec> RandomSpecs(ref SeededRandom random, int minSystems, int maxSystems)
    {
        var specs = new List<SystemSpec>();
        var count = minSystems + random.NextInt(maxSystems - minSystems + 1);
        for (var s = 0; s < count; s++)
        {
            var phase = random.NextInt(2) == 0 ? Phase.FixedUpdate : Phase.Update;
            var pick = random.NextInt(14);
            var kind = pick == 0 ? SystemKind.Exclusive : pick == 1 ? SystemKind.Spawner : SystemKind.Query;
            var reads = new List<int>();
            var writes = new List<int>();
            if (kind == SystemKind.Query)
            {
                for (var channel = 0; channel < s_channels.Length; channel++)
                {
                    var how = random.NextInt(3);
                    if (how == 1)
                    {
                        reads.Add(channel);
                    }
                    else if (how == 2)
                    {
                        writes.Add(channel);
                    }
                }

                if (reads.Count + writes.Count == 0)
                {
                    writes.Add(random.NextInt(s_channels.Length));
                }
            }

            var after = new List<string>();
            foreach (var earlier in specs)
            {
                if (earlier.Phase == phase && random.NextInt(6) == 0)
                {
                    after.Add(earlier.Name);
                }
            }

            specs.Add(new SystemSpec(
                "S" + s.ToString("00", CultureInfo.InvariantCulture),
                phase,
                s + 1,
                kind,
                reads,
                writes,
                UsesCommands: kind == SystemKind.Spawner || (kind == SystemKind.Query && random.NextInt(4) == 0),
                WithoutMarker: kind == SystemKind.Query && random.NextInt(5) == 0,
                after));
        }

        return specs;
    }

    /// <summary>A World of <paramref name="entities"/> Entities with random Components and values, the same World for the same seed.</summary>
    public static World MakeWorld(ulong seed, int entities)
    {
        var random = new SeededRandom(seed);
        var world = new World();
        for (var n = 0; n < entities; n++)
        {
            var entity = world.Create();
            if (random.NextInt(10) < 7)
            {
                world.Add(entity, new Position { X = random.NextInt(1000), Y = random.NextInt(1000) });
            }

            if (random.NextInt(10) < 7)
            {
                world.Add(entity, new Health { Value = random.NextInt(100) });
            }

            if (random.NextInt(10) < 4)
            {
                world.Add(entity, new Small { Value = (byte)random.NextInt(256) });
            }

            if (random.NextInt(10) < 2)
            {
                world.Add<Marker>(entity);
            }
        }

        return world;
    }

    /// <summary>A Scenario of random Systems over a random World, running <paramref name="ticks"/> ticks of FixedUpdate then Update.</summary>
    public static Scenario RandomScenario(ulong seed, int entities, int minSystems = 3, int maxSystems = 9, int ticks = 4)
    {
        var random = new SeededRandom(seed * 7919UL + 13UL);
        var specs = RandomSpecs(ref random, minSystems, maxSystems);
        var schedule = new Schedule(specs.ConvertAll(Describe));
        return new Scenario("seed " + seed.ToString(CultureInfo.InvariantCulture), () => MakeWorld(seed, entities), schedule, EveryTick(ticks));
    }

    /// <summary>
    /// Like <see cref="RandomScenario"/> with the same Systems, except that about half of the Query Systems visit only the chunks of one of
    /// their Components that were written since they last ran (the <c>Changed</c> filter, ADR 0013), so the result depends on the Change Versions.
    /// With <paramref name="filtered"/> false the filters are left off and the scenario is the plain one.
    /// </summary>
    public static Scenario RandomChangeScenario(ulong seed, int entities, bool filtered = true, int ticks = 5)
    {
        var random = new SeededRandom(seed * 7919UL + 13UL);
        var specs = RandomSpecs(ref random, 4, 9);
        if (filtered)
        {
            var pick = new SeededRandom((seed * 104729UL) + 7UL);
            for (var i = 0; i < specs.Count; i++)
            {
                var spec = specs[i];
                if (spec.Kind != SystemKind.Query || pick.NextInt(2) == 0)
                {
                    continue;
                }

                var touched = new List<int>(spec.Reads);
                touched.AddRange(spec.Writes);
                specs[i] = spec with { ChangedChannel = touched[pick.NextInt(touched.Count)] };
            }
        }

        var schedule = new Schedule(specs.ConvertAll(Describe));
        return new Scenario("change seed " + seed.ToString(CultureInfo.InvariantCulture), () => MakeWorld(seed, entities), schedule, EveryTick(ticks));
    }

    public static Phase[][] EveryTick(int ticks)
    {
        var result = new Phase[ticks][];
        for (var t = 0; t < ticks; t++)
        {
            result[t] = [Phase.FixedUpdate, Phase.Update];
        }

        return result;
    }

    private static void Run(SystemSpec spec, World world, CommandBuffer? commands)
    {
        switch (spec.Kind)
        {
            case SystemKind.Spawner:
                var spawned = commands!.Create();
                commands.Add(spawned, new Health { Value = spec.Id * 7 });
                commands.Add(spawned, new Position { X = spec.Id, Y = -spec.Id });
                break;
            case SystemKind.Exclusive:
                RunExclusive(spec, world);
                break;
            default:
                RunQuery(spec, world, commands);
                break;
        }
    }

    private static void RunExclusive(SystemSpec spec, World world)
    {
        var total = world.EntityCount;
        for (var a = 0; a < world.ArchetypeCount; a++)
        {
            var archetype = world.GetArchetype(a);
            if (!archetype.Has(Health.Descriptor))
            {
                continue;
            }

            for (var c = 0; c < archetype.ChunkCount; c++)
            {
                var chunk = archetype.GetChunk(c);
                var healths = chunk.GetColumn<Health>();
                for (var i = 0; i < chunk.Count; i++)
                {
                    healths[i].Value = unchecked(healths[i].Value + total + spec.Id);
                }
            }
        }
    }

    private static void RunQuery(SystemSpec spec, World world, CommandBuffer? commands)
    {
        var archetypeCount = world.ArchetypeCount;
        for (var a = 0; a < archetypeCount; a++)
        {
            var archetype = world.GetArchetype(a);
            if (!Matches(archetype, spec))
            {
                continue;
            }

            var chunkCount = archetype.ChunkCount;
            for (var c = 0; c < chunkCount; c++)
            {
                var chunk = archetype.GetChunk(c);
                if (spec.ChangedChannel >= 0 && !chunk.Changed(s_channels[spec.ChangedChannel], SystemContext.LastRunVersion))
                {
                    continue;
                }

                var positions = archetype.Has(Position.Descriptor) ? chunk.GetColumn<Position>() : default;
                var healths = archetype.Has(Health.Descriptor) ? chunk.GetColumn<Health>() : default;
                var smalls = archetype.Has(Small.Descriptor) ? chunk.GetColumn<Small>() : default;
                var entities = chunk.Entities;
                var count = chunk.Count;
                for (var i = 0; i < count; i++)
                {
                    long fold = spec.Id;
                    foreach (var channel in spec.Reads)
                    {
                        fold = unchecked((fold * 17) + Get(channel, positions, healths, smalls, i));
                    }

                    foreach (var channel in spec.Writes)
                    {
                        var current = Get(channel, positions, healths, smalls, i);
                        Set(channel, positions, healths, smalls, i, unchecked((current * 31) + fold));
                    }

                    if (commands is not null)
                    {
                        Queue(commands, archetype, entities[i], fold);
                    }
                }
            }
        }
    }

    private static bool Matches(Archetype archetype, SystemSpec spec)
    {
        foreach (var channel in spec.Reads)
        {
            if (!archetype.Has(s_channels[channel]))
            {
                return false;
            }
        }

        foreach (var channel in spec.Writes)
        {
            if (!archetype.Has(s_channels[channel]))
            {
                return false;
            }
        }

        return !(spec.WithoutMarker && archetype.Has(Marker.Descriptor));
    }

    /// <summary>Queues a structural change chosen by the data the System saw: destroy, tag, grow a Component, or create an Entity.</summary>
    private static void Queue(CommandBuffer commands, Archetype archetype, Entity entity, long fold)
    {
        switch (unchecked((ulong)fold) % 16)
        {
            case 0:
                commands.Destroy(entity);
                break;
            case 1:
                if (!archetype.Has(Marker.Descriptor))
                {
                    commands.Add<Marker>(entity);
                }

                break;
            case 2:
                if (!archetype.Has(Small.Descriptor))
                {
                    commands.Add(entity, new Small { Value = unchecked((byte)fold) });
                }

                break;
            case 3:
                var created = commands.Create();
                commands.Add(created, new Health { Value = unchecked((int)fold) });
                break;
            default:
                break;
        }
    }

    private static long Get(int channel, Span<Position> positions, Span<Health> healths, Span<Small> smalls, int row) => channel switch
    {
        0 => positions[row].X + (7L * positions[row].Y),
        1 => healths[row].Value,
        _ => smalls[row].Value,
    };

    private static void Set(int channel, Span<Position> positions, Span<Health> healths, Span<Small> smalls, int row, long value)
    {
        unchecked
        {
            switch (channel)
            {
                case 0:
                    positions[row].X = (int)value;
                    positions[row].Y = (int)(value >> 16);
                    break;
                case 1:
                    healths[row].Value = (int)value;
                    break;
                default:
                    smalls[row].Value = (byte)value;
                    break;
            }
        }
    }
}
