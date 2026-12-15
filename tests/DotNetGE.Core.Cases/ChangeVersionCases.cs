using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using DotNetGE.Ecs;
using DotNetGE.Systems;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Core.Cases;

/// <summary>
/// Change Versions and the <c>Changed</c> filter (ADR 0013): the World-wide counter, the per-column chunk stamps, and a model-based check that
/// the filter never misses a write. The model is a dictionary from Entity handle to the version each of its Components was last written at; it
/// knows nothing about chunks and shares no code with the ECS.
/// </summary>
public static class ChangeVersionCases
{
    private static readonly ComponentDescriptor[] PositionOnly = [Position.Descriptor];
    private static readonly ComponentDescriptor[] VelocityOnly = [Velocity.Descriptor];
    private static readonly ComponentDescriptor[] HealthOnly = [Health.Descriptor];

    /// <summary>The Components the random sequences write, by channel number.</summary>
    private static readonly ComponentDescriptor[] s_channels = [Position.Descriptor, Health.Descriptor, Small.Descriptor];

    [Case]
    public static void Each_System_takes_the_next_Change_Version_in_serial_order_and_stamps_only_the_columns_it_writes()
    {
        var schedule = new Schedule(
        [
            Sys.Make("A.Move", Phase.Update, reads: VelocityOnly, writes: PositionOnly),
            Sys.Make("B.Heal", Phase.Update, writes: HealthOnly),
            Sys.Make("C.Look", Phase.Update, reads: PositionOnly),
        ]);
        using var world = new World();
        var entity = world.Create();
        world.Add(entity, new Position());
        world.Add(entity, new Velocity());
        world.Add(entity, new Health());
        var before = world.ChangeVersion;
        Assert.SequenceEqual(["A.Move", "B.Heal", "C.Look"], schedule.Order(Phase.Update).Select(s => s.Name));

        schedule.Run(Phase.Update, world, new SerialExecutor());

        Assert.Equal(before + 3, world.ChangeVersion);
        var chunk = ChunkWith(world, Position.Descriptor);
        Assert.Equal(before + 1, chunk.GetVersion<Position>(), "A.Move is first in the serial order");
        Assert.Equal(before + 2, chunk.GetVersion<Health>(), "B.Heal is second");
        Assert.Equal(before, chunk.GetVersion<Velocity>(), "nothing wrote Velocity, and reading does not stamp");
    }

    [Case]
    public static void A_System_that_matches_nothing_still_takes_a_version_so_versions_do_not_depend_on_the_data()
    {
        var schedule = new Schedule([Sys.Make("A.One", Phase.Update, writes: PositionOnly), Sys.Make("B.Two", Phase.Update, writes: HealthOnly)]);
        using var world = new World();

        schedule.Run(Phase.Update, world, new SerialExecutor());
        schedule.Run(Phase.Update, world, new SerialExecutor());

        Assert.Equal(4UL, world.ChangeVersion);
    }

    [Case]
    public static void Structural_changes_and_value_overwrites_each_take_a_version_and_no_op_changes_take_none()
    {
        using var world = new World();
        var entity = world.Create();
        Assert.Equal(0UL, world.ChangeVersion, "creating an empty Entity changes nothing a Query could see");

        world.Add(entity, new Position { X = 1 });
        Assert.Equal(1UL, world.ChangeVersion, "a new Component moves the Entity");
        world.Add(entity, new Health { Value = 5 });
        Assert.Equal(2UL, world.ChangeVersion);

        world.Add(entity, new Position { X = 2 });
        Assert.Equal(3UL, world.ChangeVersion, "overwriting a value takes a version");
        var chunk = ChunkWith(world, Position.Descriptor);
        Assert.Equal(3UL, chunk.GetVersion<Position>());
        Assert.Equal(2UL, chunk.GetVersion<Health>(), "only the overwritten column is stamped");

        world.Add<Frozen>(entity);
        Assert.Equal(4UL, world.ChangeVersion);
        world.Add<Frozen>(entity);
        Assert.Equal(4UL, world.ChangeVersion, "adding a Tag the Entity has does nothing");
        Assert.False(world.Remove<Marker>(entity));
        Assert.Equal(4UL, world.ChangeVersion, "removing what is not there does nothing");

        Assert.True(world.Remove<Frozen>(entity));
        Assert.Equal(5UL, world.ChangeVersion);
        world.Destroy(entity);
        Assert.Equal(6UL, world.ChangeVersion);
    }

    [Case]
    public static void A_generated_Changed_System_visits_only_the_chunks_whose_column_was_written_since_it_last_ran()
    {
        var schedule = new Schedule(GeneratedSystems.All);
        using var world = new World();
        var plain = world.Create();
        world.Add(plain, new Position { X = 3 });
        world.Add(plain, new Health { Value = -1 });
        var marked = world.Create();
        world.Add(marked, new Position { X = 4 });
        world.Add(marked, new Health { Value = -1 });
        world.Add<Marker>(marked);

        schedule.Run(Phase.Render, world, new SerialExecutor());
        Assert.Equal(3, world.Get<Health>(plain).Value, "first run: everything is new");
        Assert.Equal(4, world.Get<Health>(marked).Value);

        world.Get<Health>(plain).Value = -1;
        world.Get<Health>(marked).Value = -1;
        schedule.Run(Phase.Render, world, new SerialExecutor());
        Assert.Equal(-1, world.Get<Health>(plain).Value, "nothing wrote Position since, so no chunk is visited");
        Assert.Equal(-1, world.Get<Health>(marked).Value);

        world.Add(plain, new Position { X = 9 });
        schedule.Run(Phase.Render, world, new SerialExecutor());
        Assert.Equal(9, world.Get<Health>(plain).Value, "the written chunk is visited");
        Assert.Equal(-1, world.Get<Health>(marked).Value, "the other archetype's chunk is not");
    }

    [Case]
    public static void The_Changed_filter_matches_a_naive_model_under_random_write_sequences()
    {
        var crossedChunks = false;
        for (ulong seed = 1; seed <= 16; seed++)
        {
            crossedChunks |= RunSequence(seed, structural: false, entities: seed % 4 == 0 ? 9000 : 60);
        }

        Assert.True(crossedChunks, "no sequence had an archetype of more than one chunk, so chunk granularity was never exercised");
    }

    [Case]
    public static void The_Changed_filter_never_misses_a_write_when_Entities_are_also_created_moved_and_destroyed()
    {
        for (ulong seed = 101; seed <= 124; seed++)
        {
            RunSequence(seed, structural: true, entities: seed % 4 == 0 ? 1500 : 50);
        }
    }

    private static Chunk ChunkWith(World world, ComponentDescriptor descriptor)
    {
        for (var a = 0; a < world.ArchetypeCount; a++)
        {
            var archetype = world.GetArchetype(a);
            if (archetype.Has(descriptor) && archetype.EntityCount > 0)
            {
                return archetype.GetChunk(0);
            }
        }

        Assert.Fail("no Entity has " + descriptor.Name);
        return null!;
    }

    /// <summary>
    /// Runs random operations against a World and the model side by side. With <paramref name="structural"/> false only values are written, and the
    /// filter must answer exactly what the model does for every chunk and every threshold since the setup. With it true Entities are also created,
    /// destroyed and moved between archetypes, and the filter must report at least everything the model says was written (a swap-removed neighbour
    /// is allowed to be reported: stamps are conservative). Returns whether some archetype had more than one chunk.
    /// </summary>
    private static bool RunSequence(ulong seed, bool structural, int entities)
    {
        var random = new SeededRandom(seed * 2654435761UL);
        using var world = new World();
        var model = new Model();
        for (var n = 0; n < entities; n++)
        {
            CreateEntity(world, model, ref random);
        }

        var from = structural ? 0UL : model.Counter;
        if (!structural)
        {
            model.ForgetWrites();
        }

        var crossed = false;
        var steps = structural ? 30 : 14;
        for (var step = 0; step < steps; step++)
        {
            var pick = random.NextInt(structural ? 10 : 6);
            if (pick < 3)
            {
                RunSystems(world, model, ref random);
            }
            else if (pick < 6)
            {
                var entity = model.Live[random.NextInt(model.Live.Count)];
                var channel = random.NextInt(s_channels.Length);
                if (model.Has[entity][channel])
                {
                    Put(world, model, entity, channel, random.NextInt(1000));
                }
            }
            else if (pick == 6)
            {
                CreateEntity(world, model, ref random);
            }
            else if (pick == 7 && model.Live.Count > 20)
            {
                var entity = model.Live[random.NextInt(model.Live.Count)];
                world.Destroy(entity);
                model.Destroy(entity);
            }
            else if (pick == 8)
            {
                var entity = model.Live[random.NextInt(model.Live.Count)];
                Put(world, model, entity, random.NextInt(s_channels.Length), random.NextInt(1000));
            }
            else
            {
                var entity = model.Live[random.NextInt(model.Live.Count)];
                var channel = random.NextInt(s_channels.Length);
                var had = RemoveChannel(world, entity, channel);
                Assert.Equal(model.Has[entity][channel], had, $"[seed {seed}] Remove reported the wrong thing");
                model.Removed(entity, channel, had);
            }

            Assert.Equal(model.Counter, world.ChangeVersion, $"[seed {seed.ToString(CultureInfo.InvariantCulture)}, step {step}] the counter takes one version per change");
            Verify(world, model, from, exact: !structural, seed, step);
        }

        for (var a = 0; a < world.ArchetypeCount; a++)
        {
            crossed |= world.GetArchetype(a).ChunkCount > 1;
        }

        return crossed;
    }

    /// <summary>Every threshold in <paramref name="from"/> to <paramref name="to"/> when there are few; otherwise a stride through them and always the last twenty.</summary>
    private static List<ulong> Thresholds(ulong from, ulong to)
    {
        var all = new List<ulong>();
        var stride = to - from > 400 ? 13UL : 1UL;
        for (var since = from; since <= to; since += stride)
        {
            all.Add(since);
        }

        for (var since = to > 20 ? to - 20 : 0; since <= to; since++)
        {
            if (since >= from)
            {
                all.Add(since);
            }
        }

        return all;
    }

    private static void Verify(World world, Model model, ulong from, bool exact, ulong seed, int step)
    {
        var thresholds = Thresholds(from, model.Counter);
        for (var a = 0; a < world.ArchetypeCount; a++)
        {
            var archetype = world.GetArchetype(a);
            for (var c = 0; c < archetype.ChunkCount; c++)
            {
                var chunk = archetype.GetChunk(c);
                if (chunk.Count == 0)
                {
                    continue;
                }

                for (var channel = 0; channel < s_channels.Length; channel++)
                {
                    var descriptor = s_channels[channel];
                    if (!archetype.Has(descriptor))
                    {
                        continue;
                    }

                    Assert.True(chunk.GetVersion(descriptor) <= world.ChangeVersion, "a stamp is never ahead of the counter");
                    ulong newest = 0;
                    var entities = chunk.Entities;
                    for (var i = 0; i < chunk.Count; i++)
                    {
                        newest = System.Math.Max(newest, model.Written[entities[i]][channel]);
                    }

                    foreach (var since in thresholds)
                    {
                        var expected = newest > since;
                        var actual = chunk.Changed(descriptor, since);
                        if (exact ? expected != actual : expected && !actual)
                        {
                            Assert.Fail($"[seed {seed.ToString(CultureInfo.InvariantCulture)}, step {step}] {descriptor.Name} in chunk {c} of archetype {a}, since {since}: the model says {(expected ? "written" : "untouched")} but the filter says {(actual ? "changed" : "unchanged")}");
                        }
                    }
                }
            }
        }
    }

    private static void RunSystems(World world, Model model, ref SeededRandom random)
    {
        var count = 1 + random.NextInt(3);
        var descriptors = new List<SystemDescriptor>();
        var specs = new Dictionary<string, (List<int> Reads, List<int> Writes, bool Exclusive)>();
        for (var s = 0; s < count; s++)
        {
            var exclusive = random.NextInt(10) == 0;
            var reads = new List<int>();
            var writes = new List<int>();
            if (!exclusive)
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

            var name = "S" + s.ToString(CultureInfo.InvariantCulture);
            specs.Add(name, (reads, writes, exclusive));
            descriptors.Add(Sys.Make(name, Phase.Update, reads: reads.ConvertAll(ch => s_channels[ch]), writes: writes.ConvertAll(ch => s_channels[ch]), exclusive: exclusive));
        }

        var schedule = new Schedule(descriptors);
        schedule.Run(Phase.Update, world, random.NextInt(2) == 0 ? new SerialExecutor() : SystemExecutors.Default);

        foreach (var system in schedule.Order(Phase.Update))
        {
            var (reads, writes, exclusive) = specs[system.Name];
            var version = ++model.Counter;
            foreach (var entity in model.Live)
            {
                var has = model.Has[entity];
                if (exclusive)
                {
                    for (var channel = 0; channel < s_channels.Length; channel++)
                    {
                        if (has[channel])
                        {
                            model.Written[entity][channel] = version;
                        }
                    }

                    continue;
                }

                var matches = true;
                foreach (var channel in reads)
                {
                    matches &= has[channel];
                }

                foreach (var channel in writes)
                {
                    matches &= has[channel];
                }

                if (matches)
                {
                    foreach (var channel in writes)
                    {
                        model.Written[entity][channel] = version;
                    }
                }
            }
        }
    }

    private static void CreateEntity(World world, Model model, ref SeededRandom random)
    {
        var entity = world.Create();
        model.Create(entity);
        for (var channel = 0; channel < s_channels.Length; channel++)
        {
            if (random.NextInt(10) < 6)
            {
                Put(world, model, entity, channel, random.NextInt(1000));
            }
        }

        if (random.NextInt(10) < 2)
        {
            world.Add<Marker>(entity);
            model.AddedTag(entity);
        }
    }

    /// <summary>Adds the Component of <paramref name="channel"/> to the Entity, or overwrites it, and tells the model what that costs.</summary>
    private static void Put(World world, Model model, Entity entity, int channel, int value)
    {
        switch (channel)
        {
            case 0:
                world.Add(entity, new Position { X = value, Y = value + 1 });
                break;
            case 1:
                world.Add(entity, new Health { Value = value });
                break;
            default:
                world.Add(entity, new Small { Value = (byte)value });
                break;
        }

        model.Put(entity, channel);
    }

    private static bool RemoveChannel(World world, Entity entity, int channel) => channel switch
    {
        0 => world.Remove<Position>(entity),
        1 => world.Remove<Health>(entity),
        _ => world.Remove<Small>(entity),
    };

    /// <summary>The naive model: what each live Entity has and the version each of its Components was last written at.</summary>
    private sealed class Model
    {
        public ulong Counter;
        public readonly Dictionary<Entity, bool[]> Has = [];
        public readonly Dictionary<Entity, ulong[]> Written = [];
        public readonly List<Entity> Live = [];
        private readonly HashSet<Entity> _marked = [];

        public void Create(Entity entity)
        {
            Has[entity] = new bool[s_channels.Length];
            Written[entity] = new ulong[s_channels.Length];
            Live.Add(entity);
        }

        public void Destroy(Entity entity)
        {
            Counter++;
            Has.Remove(entity);
            Written.Remove(entity);
            _marked.Remove(entity);
            Live.Remove(entity);
        }

        /// <summary>Adding a new Component moves the Entity, so every Component it ends up with counts as written; overwriting stamps one.</summary>
        public void Put(Entity entity, int channel)
        {
            var version = ++Counter;
            if (Has[entity][channel])
            {
                Written[entity][channel] = version;
                return;
            }

            Has[entity][channel] = true;
            Everything(entity, version);
        }

        public void Removed(Entity entity, int channel, bool had)
        {
            if (!had)
            {
                return;
            }

            Has[entity][channel] = false;
            Written[entity][channel] = 0;
            Everything(entity, ++Counter);
        }

        public void AddedTag(Entity entity)
        {
            if (_marked.Add(entity))
            {
                Everything(entity, ++Counter);
            }
        }

        /// <summary>Forgets every write so far: the setup is not part of what the sequence is checked against.</summary>
        public void ForgetWrites()
        {
            foreach (var written in Written.Values)
            {
                System.Array.Clear(written);
            }
        }

        private void Everything(Entity entity, ulong version)
        {
            for (var channel = 0; channel < s_channels.Length; channel++)
            {
                if (Has[entity][channel])
                {
                    Written[entity][channel] = version;
                }
            }
        }
    }
}
