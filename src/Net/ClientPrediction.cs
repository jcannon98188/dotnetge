using System;
using System.Collections.Generic;
using DotNetGE.Ecs;
using DotNetGE.Systems;

namespace DotNetGE.Net;

/// <summary>The value of one input Component on one Predicted Entity at one tick, as it was sent to the Server.</summary>
internal readonly record struct InputEntry(uint NetId, int Index, byte[] Bytes);

/// <summary>
/// The prediction half of a Client (ADR 0005, ADR 0013). Every tick it records the input Components of the Predicted Entities and runs the Prediction Set on them; when a state arrives it rewinds the
/// Rewind Ring to the first tick the Server has not applied yet, takes the Server's values for the Predicted Entities and re-runs the set over the stored inputs up to the present tick.
/// The Client's own Schedule holds the Prediction Set only; the Game never runs those Systems itself.
/// </summary>
internal sealed unsafe class ClientPrediction
{
    private readonly ReplicationSchema _schema;
    private readonly PredictionOptions _options;
    private readonly string _set;
    private readonly Schedule _schedule;
    private readonly RewindRing _ring;
    private readonly SortedDictionary<long, InputEntry[]> _history = [];
    private PredictionRunner? _runner;
    private World? _runnerWorld;

    public ClientPrediction(ReplicationSchema schema, PredictionOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        _schema = schema;
        _options = options;
        if (options.Systems is null || string.IsNullOrEmpty(options.Set))
        {
            throw new ArgumentException("Prediction needs the game's Systems and the name of the Prediction Set.", nameof(options));
        }

        ArgumentOutOfRangeException.ThrowIfLessThan(options.RewindDepth, 1);
        _set = options.Set;
        _schedule = new Schedule(options.Systems, [_set]);
        _ring = _schedule.CreateRewindRing(_set, options.RewindDepth);
    }

    /// <summary>How many state messages were reconciled by rewinding and re-running the set.</summary>
    public int Reconciliations { get; private set; }

    /// <summary>How many ticks were re-run in all.</summary>
    public long ReplayedTicks { get; private set; }

    /// <summary>How many state messages were taken without a re-run because the tick they acknowledge is no longer in the ring.</summary>
    public int Snaps { get; private set; }

    /// <summary>Records this tick's inputs, then runs the Prediction Set for it. Returns the inputs so the Client can send them to the Server.</summary>
    public InputEntry[] Step(World world, long tick, TimeSpan fixedStep)
    {
        var entries = Collect(world);
        _history[tick] = entries;
        Runner(world, fixedStep).Run(_set, tick, tick, _ring);
        var oldest = tick - _options.RewindDepth;
        while (_history.Count > 0)
        {
            var first = First();
            if (first >= oldest)
            {
                break;
            }

            _history.Remove(first);
        }

        return entries;
    }

    /// <summary>
    /// Brings the Predicted Entities in line with a state the Server sent, which includes every input of ours up to <paramref name="inputTick"/> (0 when none), and re-runs the ticks after it up to <paramref name="now"/>.
    /// The Server's values are taken for every replicated Component of every Predicted Entity, even one whose value did not change between two states, because the Client's own value differs from the Server's.
    /// </summary>
    public void Reconcile(World world, StateSync sync, StateSnapshot state, long inputTick, long now, TimeSpan fixedStep)
    {
        var from = inputTick > 0 ? inputTick + 1 : FirstWithInput();
        var owed = from > 0 && from <= now;
        var replay = owed && _ring.Contains(from);        if (!replay)
        {
            sync.Assert(world, state);
            if (owed)
            {
                Snaps++;
            }

            Forget(inputTick);
            return;
        }

        var live = Collect(world);
        _ring.TryRestore(world, from);
        sync.Assert(world, state);
        var runner = Runner(world, fixedStep);
        for (var tick = from; tick <= now; tick++)
        {
            if (_history.TryGetValue(tick, out var inputs))
            {
                Write(world, sync, inputs);
            }

            runner.Run(_set, tick, tick, _ring);
        }

        // The game set the input for the ticks to come before the Frame began; the replay must not leave an older one in its place.
        Write(world, sync, live);
        Reconciliations++;
        ReplayedTicks += now - from + 1;
        Forget(inputTick);
    }

    /// <summary>Forgets everything that belonged to a Connection that is gone.</summary>
    public void Reset()
    {
        _history.Clear();
        _ring.Clear();
    }

    private long First()
    {
        foreach (var key in _history.Keys)
        {
            return key;
        }

        return 0;
    }

    // Before the Server has applied any input of ours, the first tick worth re-running is the first one that had an input: earlier ticks ran before any Entity was Predicted, so there is nothing of theirs to rewind.
    private long FirstWithInput()
    {
        foreach (var pair in _history)
        {
            if (pair.Value.Length > 0)
            {
                return pair.Key;
            }
        }

        return 0;
    }

    // The Server has these inputs; they are never replayed again.
    private void Forget(long inputTick)
    {
        while (_history.Count > 0 && First() <= inputTick)
        {
            _history.Remove(First());
        }
    }

    private PredictionRunner Runner(World world, TimeSpan fixedStep)
    {
        if (_runner is null || !ReferenceEquals(_runnerWorld, world))
        {
            _runner = new PredictionRunner(_schedule, world, fixedStep, _options.Executor);
            _runnerWorld = world;
        }

        return _runner;
    }

    private InputEntry[] Collect(World world)
    {
        var inputs = _schema.Inputs;
        var entries = new List<InputEntry>();
        if (inputs.Length == 0)
        {
            return [];
        }

        for (var a = 0; a < world.ArchetypeCount; a++)
        {
            var archetype = world.GetArchetype(a);
            if (archetype.EntityCount == 0 || !archetype.Has(Predicted.Descriptor) || !archetype.Has(NetworkId.Descriptor))
            {
                continue;
            }

            for (var i = 0; i < inputs.Length; i++)
            {
                if (!archetype.Has(inputs[i]))
                {
                    continue;
                }

                for (var c = 0; c < archetype.ChunkCount; c++)
                {
                    var chunk = archetype.GetChunk(c);
                    for (var row = 0; row < chunk.Count; row++)
                    {
                        var entity = chunk.Entities[row];
                        var netId = world.Get<NetworkId>(entity).Value;
                        var value = world.TryGetRaw(entity, inputs[i]);
                        if (netId != 0 && value is not null)
                        {
                            entries.Add(new InputEntry(netId, i, new ReadOnlySpan<byte>(value, inputs[i].Size).ToArray()));
                        }
                    }
                }
            }
        }

        return [.. entries];
    }

    private void Write(World world, StateSync sync, InputEntry[] entries)
    {
        foreach (var entry in entries)
        {
            if (sync.ByNetId.TryGetValue(entry.NetId, out var entity) && world.IsAlive(entity))
            {
                fixed (byte* value = entry.Bytes)
                {
                    world.AddRaw(entity, _schema.Inputs[entry.Index], value);
                }
            }
        }
    }
}
