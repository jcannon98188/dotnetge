using System;
using System.Collections.Generic;
using System.Threading;
using DotNetGE.Ecs;

namespace DotNetGE.Systems;

/// <summary>
/// A run of consecutive Systems of one Phase between two sync points: no structural change reaches the World until the batch has finished
/// and its Command Buffers are applied in System order. Inside a batch, <see cref="DependenciesOf"/> says which earlier Systems must finish
/// before a System may start; Systems with no path between them touch no common Component, so they commute and may run at once (ADR 0003).
/// </summary>
public sealed class SystemBatch
{
    private const int NotRun = 0;
    private const int Running = 1;
    private const int Done = 2;

    private readonly SystemDescriptor[] _systems;
    private readonly int[][] _dependencies;
    private readonly CommandBuffer?[] _buffers;
    private readonly int[] _state;
    private readonly ulong[] _assigned;
    private readonly SystemContext.State[] _contexts;
    private ulong[] _lastRun = [];
    private bool _reRun;
    private TickTime _time;

    internal SystemBatch(SystemDescriptor[] systems, int[][] dependencies)
    {
        _systems = systems;
        _dependencies = dependencies;
        _buffers = new CommandBuffer?[systems.Length];
        _state = new int[systems.Length];
        _assigned = new ulong[systems.Length];
        _contexts = new SystemContext.State[systems.Length];
        for (var i = 0; i < systems.Length; i++)
        {
            _contexts[i] = new SystemContext.State();
            if (systems[i].UsesCommands)
            {
                _buffers[i] = new CommandBuffer();
            }
        }
    }

    /// <summary>The Systems of the batch in serial order. Indices in this batch are positions in this list.</summary>
    public IReadOnlyList<SystemDescriptor> Systems => _systems;

    /// <summary>The positions of the Systems that must have finished before the System at <paramref name="index"/> starts, in ascending order. Every one is earlier than <paramref name="index"/>.</summary>
    public IReadOnlyList<int> DependenciesOf(int index) => _dependencies[index];

    /// <summary>
    /// Runs the System at <paramref name="index"/> against <paramref name="world"/> with its own Command Buffer. Executors call this once per
    /// System, after its dependencies have finished; calls for Systems that do not depend on each other may be concurrent.
    /// </summary>
    /// <exception cref="InvalidOperationException">The System already ran in this pass, or a dependency has not finished.</exception>
    public void Run(World world, int index)
    {
        ArgumentNullException.ThrowIfNull(world);
        var system = _systems[index];
        if (Interlocked.CompareExchange(ref _state[index], Running, NotRun) != NotRun)
        {
            throw new InvalidOperationException($"System {system.Name} was already started in this pass.");
        }

        foreach (var dependency in _dependencies[index])
        {
            if (Volatile.Read(ref _state[dependency]) != Done)
            {
                throw new InvalidOperationException($"System {system.Name} was started before its dependency {_systems[dependency].Name} finished.");
            }
        }

        var version = _assigned[index];
        BumpWrites(world, system, version, _reRun);
        var context = _contexts[index];
        context.LastRunVersion = _lastRun[index];
        context.IsReRun = _reRun;
        context.Time = _time;
        context.SystemName = system.Name;
        var previous = SystemContext.Enter(context);
        try
        {
            system.Run(world, _buffers[index]);
        }
        finally
        {
            SystemContext.Leave(previous);
        }

        _lastRun[index] = version;
        Volatile.Write(ref _state[index], Done);
    }

    /// <summary>
    /// Starts a pass: hands every System its Change Version, consecutive and in serial order, so every executor assigns the same values (ADR 0013).
    /// A re-run of a Prediction Set passes <paramref name="reRun"/> and the replayed tick's time.
    /// </summary>
    internal void Begin(World world, bool reRun = false, TickTime time = default)
    {
        Array.Clear(_state);
        foreach (var buffer in _buffers)
        {
            buffer?.Clear();
        }

        _reRun = reRun;
        _time = time;
        _lastRun = world.LastRunSlots(this, _systems.Length);
        var first = world.ReserveVersions(_systems.Length);
        for (var i = 0; i < _assigned.Length; i++)
        {
            _assigned[i] = first + (ulong)i;
        }
    }

    /// <summary>
    /// Stamps the columns <paramref name="system"/> declares write access to in every chunk its write Query can match: the chunks whose archetype
    /// has everything it reads and writes, narrowed to Predicted Entities in a re-run. It stamps whether or not the body writes a value, and an
    /// Exclusive System, which declares the whole World, stamps every column of every chunk (ADR 0013).
    /// </summary>
    private static void BumpWrites(World world, SystemDescriptor system, ulong version, bool reRun)
    {
        if (!system.IsExclusive && system.WriteColumns.Length == 0)
        {
            return;
        }

        for (var a = 0; a < world.ArchetypeCount; a++)
        {
            var archetype = world.GetArchetype(a);
            if (system.IsExclusive)
            {
                for (var c = 0; c < archetype.ChunkCount; c++)
                {
                    archetype.GetChunk(c).BumpAll(version);
                }

                continue;
            }

            if ((reRun && !archetype.Has(Predicted.Descriptor)) || !Matches(archetype, system))
            {
                continue;
            }

            var writes = system.WriteColumns;
            for (var w = 0; w < writes.Length; w++)
            {
                var typeIndex = archetype.IndexOf(writes[w].StableId);
                for (var c = 0; c < archetype.ChunkCount; c++)
                {
                    archetype.GetChunk(c).Bump(typeIndex, version);
                }
            }
        }
    }

    private static bool Matches(Archetype archetype, SystemDescriptor system)
    {
        var reads = system.ReadColumns;
        for (var r = 0; r < reads.Length; r++)
        {
            if (!archetype.Has(reads[r]))
            {
                return false;
            }
        }

        var writes = system.WriteColumns;
        for (var w = 0; w < writes.Length; w++)
        {
            if (!archetype.Has(writes[w]))
            {
                return false;
            }
        }

        return true;
    }

    internal void Finish(World world, bool discardCommands = false)
    {
        for (var i = 0; i < _systems.Length; i++)
        {
            if (Volatile.Read(ref _state[i]) != Done)
            {
                throw new InvalidOperationException($"The executor finished the batch without running System {_systems[i].Name}.");
            }
        }

        for (var i = 0; i < _systems.Length; i++)
        {
            if (_buffers[i] is { } buffer)
            {
                if (!discardCommands)
                {
                    world.Apply(buffer);
                }

                buffer.Clear();
            }
        }
    }
}

/// <summary>Runs the Systems of one <see cref="SystemBatch"/>. Every executor must produce the result of <see cref="SerialExecutor"/>.</summary>
public interface ISystemExecutor
{
    /// <summary>Calls <see cref="SystemBatch.Run"/> exactly once for every System of <paramref name="batch"/>, each after its dependencies finished.</summary>
    void Execute(SystemBatch batch, World world);
}

/// <summary>Runs a batch one System after another in serial order. The executor of the browser (Mono WASM has no usable threads) and the reference every other executor must match.</summary>
public sealed class SerialExecutor : ISystemExecutor
{
    /// <inheritdoc />
    public void Execute(SystemBatch batch, World world)
    {
        ArgumentNullException.ThrowIfNull(batch);
        for (var i = 0; i < batch.Systems.Count; i++)
        {
            batch.Run(world, i);
        }
    }
}

/// <summary>
/// Runs a batch on several threads: Systems are grouped by dependency depth and each group runs at once, so a System starts only after
/// everything it depends on has finished. Not available on the browser; <see cref="SystemExecutors.Default"/> falls back to <see cref="SerialExecutor"/> there.
/// </summary>
public sealed class ParallelExecutor : ISystemExecutor
{
    private readonly int _workerCount;

    /// <summary>Creates an executor that uses up to <paramref name="workerCount"/> threads (default: one per processor).</summary>
    /// <exception cref="PlatformNotSupportedException">The platform has no usable threads (<see cref="IsSupported"/> is false).</exception>
    public ParallelExecutor(int workerCount = 0)
    {
        if (!IsSupported)
        {
            throw new PlatformNotSupportedException("This platform has no usable threads; use SerialExecutor.");
        }

        _workerCount = workerCount > 0 ? workerCount : Environment.ProcessorCount;
    }

    /// <summary>True on platforms with threads (everything but the browser and WASI).</summary>
    public static bool IsSupported => !OperatingSystem.IsBrowser() && !OperatingSystem.IsWasi();

    /// <inheritdoc />
    public void Execute(SystemBatch batch, World world)
    {
        ArgumentNullException.ThrowIfNull(batch);
        var count = batch.Systems.Count;
        var depth = new int[count];
        var deepest = 0;
        for (var i = 0; i < count; i++)
        {
            foreach (var dependency in batch.DependenciesOf(i))
            {
                depth[i] = Math.Max(depth[i], depth[dependency] + 1);
            }

            deepest = Math.Max(deepest, depth[i]);
        }

        var options = new System.Threading.Tasks.ParallelOptions { MaxDegreeOfParallelism = _workerCount };
        for (var level = 0; level <= deepest; level++)
        {
            var members = new List<int>();
            for (var i = 0; i < count; i++)
            {
                if (depth[i] == level)
                {
                    members.Add(i);
                }
            }

            if (members.Count == 1 || _workerCount == 1)
            {
                foreach (var member in members)
                {
                    batch.Run(world, member);
                }
            }
            else
            {
                System.Threading.Tasks.Parallel.For(0, members.Count, options, k => batch.Run(world, members[k]));
            }
        }
    }
}

/// <summary>The executors the engine picks from.</summary>
public static class SystemExecutors
{
    /// <summary>The parallel executor where threads exist and the serial one on the browser (ADR 0003).</summary>
    public static ISystemExecutor Default { get; } = ParallelExecutor.IsSupported ? new ParallelExecutor() : new SerialExecutor();
}
