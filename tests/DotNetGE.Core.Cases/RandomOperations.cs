using System;
using System.Collections.Generic;
using DotNetGE.Ecs;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Core.Cases;

/// <summary>A tiny deterministic generator (SplitMix64): the same seed gives the same numbers on every runtime, unlike <see cref="Random"/>.</summary>
internal struct SplitMix64
{
    private ulong _state;

    public SplitMix64(long seed)
    {
        _state = (ulong)seed;
    }

    public ulong NextULong()
    {
        var z = _state += 0x9E3779B97F4A7C15UL;
        z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
        z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
        return z ^ (z >> 31);
    }

    /// <summary>A number in [0, <paramref name="bound"/>).</summary>
    public int Next(int bound) => (int)(NextULong() % (ulong)bound);
}

/// <summary>The operation mix of one kind of random run.</summary>
internal sealed record Profile(string Name, int[] AllowedTypes, int MaxEntities, int Steps, int CreateWeight, int DestroyWeight, int AddWeight, int RemoveWeight, int BufferWeight);

/// <summary>
/// Drives the ECS and <see cref="ReferenceModel"/> with the same seeded random operation sequence (ADR 0020) and compares their whole
/// state. Operations: create, destroy, add, overwrite, remove, operations on stale handles, and Command Buffers holding a random
/// mix of all of those plus deferred creations. A failure names the seed, so a failing seed is a one-line rerun and can be added to
/// <see cref="RandomOperationCases.RegressionSeeds"/>.
/// </summary>
internal sealed class RandomOperations
{
    public const int TypeCount = 7;

    private readonly long _seed;
    private readonly Profile _profile;
    private readonly World _world = new();
    private readonly ReferenceModel _model = new();
    private readonly HashSet<Entity> _everIssued = [];
    private readonly List<Entity> _destroyed = [];
    private SplitMix64 _rng;
    private int _step;
    private string _operation = "start";

    private RandomOperations(long seed, Profile profile)
    {
        _seed = seed;
        _profile = profile;
        _rng = new SplitMix64(seed);
    }

    public World World => _world;

    /// <summary>Runs one seeded sequence and fails with the seed and step if the ECS ever differs from the model. The caller disposes the finished World.</summary>
    public static RandomOperations Run(long seed, Profile profile)
    {
        var run = new RandomOperations(seed, profile);
        try
        {
            for (run._step = 1; run._step <= profile.Steps; run._step++)
            {
                run.Step();
                run.CompareCheap();
                if (run._step % 40 == 0)
                {
                    run.CompareAll();
                }
            }

            run.CompareAll();
        }
        catch (CaseAssertionException e)
        {
            run._world.Dispose();
            Assert.Fail($"[{profile.Name} seed {seed}] step {run._step} ({run._operation}): {e.Message}");
        }

        return run;
    }

    private void Step()
    {
        var total = _profile.CreateWeight + _profile.DestroyWeight + _profile.AddWeight + _profile.RemoveWeight + _profile.BufferWeight;
        var roll = _rng.Next(total);
        var live = _model.Live.Count;
        if (live >= _profile.MaxEntities)
        {
            roll = _profile.CreateWeight;
        }

        if (live == 0 && roll >= _profile.CreateWeight)
        {
            roll = 0;
        }

        if ((roll -= _profile.CreateWeight) < 0)
        {
            Create();
        }
        else if ((roll -= _profile.DestroyWeight) < 0)
        {
            Destroy();
        }
        else if ((roll -= _profile.AddWeight) < 0)
        {
            AddComponent();
        }
        else if ((roll -= _profile.RemoveWeight) < 0)
        {
            RemoveComponent();
        }
        else
        {
            ApplyBuffer();
        }
    }

    private void Create()
    {
        _operation = "create";
        Issue(_world.Create());
    }

    private void Issue(Entity entity, bool checkAlive = true)
    {
        Assert.False(entity.IsNull || entity.IsDeferred, $"issued {entity}");
        Assert.True(_everIssued.Add(entity), $"{entity} was issued twice: a handle was reused");
        Assert.True(!checkAlive || _world.IsAlive(entity), $"{entity} is not alive right after creation");
        _model.Create(entity);
    }

    private Entity PickLive() => _model.Live[_rng.Next(_model.Live.Count)];

    private Entity PickStale() => _destroyed.Count == 0 ? default : _destroyed[_rng.Next(_destroyed.Count)];

    private int PickType() => _profile.AllowedTypes[_rng.Next(_profile.AllowedTypes.Length)];

    private long PickValue(int type) => ComponentOps.All[type].Normalize((long)(_rng.NextULong() >> 1));

    private void Destroy()
    {
        if (_rng.Next(8) == 0)
        {
            var stale = PickStale();
            _operation = $"destroy stale {stale}";
            Assert.Throws<StaleEntityException>(() => _world.Destroy(stale));
            return;
        }

        var entity = PickLive();
        _operation = $"destroy {entity}";
        _world.Destroy(entity);
        _model.Destroy(entity);
        _destroyed.Add(entity);
        Assert.False(_world.IsAlive(entity), $"{entity} is still alive after Destroy");
    }

    private void AddComponent()
    {
        var type = PickType();
        var ops = ComponentOps.All[type];
        var value = PickValue(type);
        if (_rng.Next(10) == 0)
        {
            var stale = PickStale();
            _operation = $"add {ops.Descriptor.Name} to stale {stale}";
            Assert.Throws<StaleEntityException>(() => ops.Add(_world, stale, value));
            return;
        }

        var entity = PickLive();
        _operation = $"add {ops.Descriptor.Name}={value} to {entity}";
        ops.Add(_world, entity, value);
        _model.Set(entity, type, value);
    }

    private void RemoveComponent()
    {
        var type = PickType();
        var ops = ComponentOps.All[type];
        if (_rng.Next(10) == 0)
        {
            var stale = PickStale();
            _operation = $"remove {ops.Descriptor.Name} from stale {stale}";
            Assert.Throws<StaleEntityException>(() => ops.Remove(_world, stale));
            return;
        }

        var entity = PickLive();
        _operation = $"remove {ops.Descriptor.Name} from {entity}";
        var had = ops.Remove(_world, entity);
        Assert.Equal(_model.Remove(entity, type), had, "Remove's result");
    }

    private void ApplyBuffer()
    {
        var buffer = new CommandBuffer();
        var commands = new List<Command>();
        var deferred = new List<Entity>();
        var count = 1 + _rng.Next(10);
        for (var i = 0; i < count; i++)
        {
            var kind = _rng.Next(10);
            if (kind < 2 && _model.Count + deferred.Count < _profile.MaxEntities)
            {
                var handle = buffer.Create();
                deferred.Add(handle);
                commands.Add(new Command('c', handle, 0, 0));
                continue;
            }

            var target = PickBufferTarget(deferred);
            if (kind < 3)
            {
                buffer.Destroy(target);
                commands.Add(new Command('d', target, 0, 0));
            }
            else if (kind < 8)
            {
                var type = PickType();
                var value = PickValue(type);
                ComponentOps.All[type].Add(buffer, target, value);
                commands.Add(new Command('a', target, type, value));
            }
            else
            {
                var type = PickType();
                ComponentOps.All[type].Remove(buffer, target);
                commands.Add(new Command('r', target, type, 0));
            }
        }

        _operation = $"buffer of {buffer.Count} commands";
        var result = _world.Apply(buffer);

        var applied = 0;
        var skipped = 0;
        foreach (var command in commands)
        {
            var target = command.Target.IsDeferred ? buffer.Resolve(command.Target) : command.Target;
            if (command.Kind == 'c')
            {
                Issue(target, checkAlive: false);
                applied++;
            }
            else if (!_model.IsAlive(target))
            {
                skipped++;
            }
            else
            {
                applied++;
                switch (command.Kind)
                {
                    case 'd':
                        _model.Destroy(target);
                        _destroyed.Add(target);
                        break;
                    case 'a':
                        _model.Set(target, command.Type, command.Value);
                        break;
                    default:
                        _model.Remove(target, command.Type);
                        break;
                }
            }
        }

        Assert.Equal(applied, result.Applied, "buffer Applied count");
        Assert.Equal(skipped, result.Skipped, "buffer Skipped count");
    }

    /// <summary>A live Entity, a stale handle, the null Entity or an Entity this buffer creates.</summary>
    private Entity PickBufferTarget(List<Entity> deferred)
    {
        var roll = _rng.Next(20);
        if (roll < 11 && _model.Live.Count > 0)
        {
            return PickLive();
        }

        if (roll < 15 && deferred.Count > 0)
        {
            return deferred[_rng.Next(deferred.Count)];
        }

        if (roll < 19 && _destroyed.Count > 0)
        {
            return PickStale();
        }

        return _model.Live.Count > 0 ? PickLive() : default;
    }

    private void CompareCheap()
    {
        Assert.Equal(_model.Count, _world.EntityCount, "EntityCount");
        if (_destroyed.Count > 0)
        {
            var stale = _destroyed[_rng.Next(_destroyed.Count)];
            Assert.False(_world.IsAlive(stale), $"destroyed {stale} is alive again");
        }

        if (_model.Live.Count > 0)
        {
            CompareEntity(_model.Live[_rng.Next(_model.Live.Count)]);
        }
    }

    private void CompareEntity(Entity entity)
    {
        Assert.True(_world.IsAlive(entity), $"{entity} should be alive");
        for (var type = 0; type < TypeCount; type++)
        {
            var ops = ComponentOps.All[type];
            var expectedHas = _model.Has(entity, type);
            Assert.Equal(expectedHas, ops.Has(_world, entity), $"{entity} has {ops.Descriptor.Name}");
            if (expectedHas && !ops.IsTag)
            {
                Assert.Equal(_model.Value(entity, type), ops.Read(_world, entity), $"{entity} {ops.Descriptor.Name} value");
            }
        }
    }

    /// <summary>The full comparison: every model Entity matches; every stored row belongs to exactly one live Entity; every destroyed handle is stale.</summary>
    public void CompareAll()
    {
        CompareWorld(_world, _model, _destroyed);
        for (var a = 0; a < _world.ArchetypeCount; a++)
        {
            MaxChunks = Math.Max(MaxChunks, _world.GetArchetype(a).ChunkCount);
        }
    }

    /// <summary>The most chunks any one archetype held at any full comparison, to show a profile really exercises chunk spill.</summary>
    public int MaxChunks { get; private set; }

    internal static void CompareWorld(World world, ReferenceModel model, List<Entity> destroyed)
    {
        Assert.Equal(model.Count, world.EntityCount, "EntityCount");
        foreach (var entity in model.Live)
        {
            Assert.True(world.IsAlive(entity), $"{entity} should be alive");
            for (var type = 0; type < TypeCount; type++)
            {
                var ops = ComponentOps.All[type];
                var expectedHas = model.Has(entity, type);
                Assert.Equal(expectedHas, ops.Has(world, entity), $"{entity} has {ops.Descriptor.Name}");
                if (expectedHas && !ops.IsTag)
                {
                    Assert.Equal(model.Value(entity, type), ops.Read(world, entity), $"{entity} {ops.Descriptor.Name} value");
                }
            }
        }

        var seen = new HashSet<Entity>();
        for (var a = 0; a < world.ArchetypeCount; a++)
        {
            var archetype = world.GetArchetype(a);
            var stored = 0;
            for (var c = 0; c < archetype.ChunkCount; c++)
            {
                var chunk = archetype.GetChunk(c);
                Assert.True(c == archetype.ChunkCount - 1 ? chunk.Count > 0 && chunk.Count <= chunk.Capacity : chunk.Count == chunk.Capacity, $"archetype {a} chunk {c} is not dense (count {chunk.Count} of {chunk.Capacity})");
                foreach (var entity in chunk.Entities)
                {
                    Assert.True(seen.Add(entity), $"{entity} is stored twice");
                    Assert.True(model.IsAlive(entity), $"{entity} is stored but not alive in the model");
                    for (var type = 0; type < TypeCount; type++)
                    {
                        Assert.Equal(model.Has(entity, type), archetype.Has(ComponentOps.All[type].Descriptor), $"{entity} sits in archetype {a}, which differs from its Components");
                    }

                    stored++;
                }
            }

            Assert.Equal(stored, archetype.EntityCount, $"archetype {a} EntityCount");
        }

        Assert.Equal(model.Count, seen.Count, "stored rows");
        foreach (var stale in destroyed)
        {
            Assert.False(world.IsAlive(stale), $"destroyed {stale} is alive again");
        }
    }

    internal IReadOnlyCollection<Entity> EverIssued => _everIssued;

    internal ReferenceModel Model => _model;

    internal List<Entity> Destroyed => _destroyed;

    private readonly record struct Command(char Kind, Entity Target, int Type, long Value);
}
