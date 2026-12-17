using System;
using System.Collections.Generic;
using System.Text;
using DotNetGE.Ecs;

namespace DotNetGE.Systems;

/// <summary>
/// A World's schedule (ADR 0003): for each <see cref="Phase"/>, the one deterministic serial order of its Systems. The order follows the
/// explicit <c>Before</c>/<c>After</c> constraints, which may name System Sets, and breaks every tie by registration order, which is the
/// order of the sequence given to the constructor (the order of <c>GeneratedSystems.All</c> for generated Systems). Authors cannot rely on
/// the order of unconstrained Systems beyond that.
/// </summary>
public sealed class Schedule
{
    private readonly PhasePlan[] _plans;
    private readonly Dictionary<string, SubSchedule> _predictionSets = new(StringComparer.Ordinal);

    /// <summary>Resolves the constraints of <paramref name="systems"/> and fixes every Phase's order.</summary>
    /// <param name="systems">The Systems, in registration order.</param>
    /// <param name="predictionSets">
    /// The names of the System Sets that are Prediction Sets (ADR 0013). The scheduler precompiles each into a sub-schedule that keeps the
    /// main schedule's ordering restricted to the set's members, ready for <see cref="PredictionRunner"/> to re-run.
    /// </param>
    /// <exception cref="ScheduleException">Two Systems share a name, a constraint names nothing or only Systems of other Phases, constraints form a cycle, or a Prediction Set has no member.</exception>
    public Schedule(IEnumerable<SystemDescriptor> systems, IEnumerable<string>? predictionSets = null)
    {
        ArgumentNullException.ThrowIfNull(systems);
        var all = new List<SystemDescriptor>(systems);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var system in all)
        {
            if (!seen.Add(system.Name))
            {
                throw new ScheduleException(ScheduleException.DuplicateName, $"Two Systems are named '{system.Name}'; System names must be unique.");
            }
        }

        var phases = Enum.GetValues<Phase>();
        _plans = new PhasePlan[phases.Length];
        foreach (var phase in phases)
        {
            _plans[(int)phase] = Plan(all, phase);
        }

        if (predictionSets is not null)
        {
            foreach (var name in predictionSets)
            {
                if (!_predictionSets.ContainsKey(name))
                {
                    _predictionSets.Add(name, CompileSubSchedule(name));
                }
            }
        }
    }

    /// <summary>The names of the Prediction Sets, in the order they were given.</summary>
    public IReadOnlyCollection<string> PredictionSets => _predictionSets.Keys;

    /// <summary>
    /// The Components every System of Prediction Set <paramref name="set"/> may write: what a Client must rewind for the set (ADR 0013), without
    /// Tags, in stable-id order.
    /// </summary>
    /// <exception cref="ArgumentException">There is no such Prediction Set.</exception>
    public IReadOnlyList<ComponentDescriptor> PredictionColumns(string set) => Find(set).Columns;

    /// <summary>Creates the Rewind Ring for Prediction Set <paramref name="set"/>: it holds exactly the columns the set writes.</summary>
    /// <exception cref="ArgumentException">There is no such Prediction Set.</exception>
    [UnstableApi]
    public RewindRing CreateRewindRing(string set, int depth = RewindRing.DefaultDepth) => new(Find(set).Columns, depth);

    /// <summary>The batches of Prediction Set <paramref name="set"/>, Phase by Phase. They hold no sync points and are not the batches of the main schedule.</summary>
    internal IReadOnlyList<SystemBatch> PredictionBatches(string set) => Find(set).Batches;

    private static bool InSet(SystemDescriptor system, string set)
    {
        foreach (var name in system.Sets)
        {
            if (name == set)
            {
                return true;
            }
        }

        return false;
    }

    private SubSchedule Find(string set)
    {
        ArgumentNullException.ThrowIfNull(set);
        return _predictionSets.TryGetValue(set, out var found)
            ? found
            : throw new ArgumentException($"'{set}' is not a Prediction Set of this Schedule.", nameof(set));
    }

    /// <summary>
    /// Builds the sub-schedule of a set: for each Phase, the main order restricted to the set's members as one batch whose dependencies come
    /// from the same constraints and access conflicts, with no sync points between members.
    /// </summary>
    private SubSchedule CompileSubSchedule(string set)
    {
        var batches = new List<SystemBatch>();
        var columns = new SortedDictionary<ulong, ComponentDescriptor>();
        var found = false;
        foreach (var plan in _plans)
        {
            var order = new List<SystemDescriptor>();
            var orderIndex = new List<int>();
            for (var at = 0; at < plan.Order.Length; at++)
            {
                var system = plan.Order[at];
                if (!InSet(system, set))
                {
                    continue;
                }

                if (system.ResourceWrites.Count > 0)
                {
                    // A re-run discards what it sends but would keep what it wrote to a Resource, and a Resource is not in the Rewind Ring (ADR 0013).
                    throw new ScheduleException(ScheduleException.PredictionWritesResource, $"System {system.Name} is in Prediction Set '{set}' and writes Resource {system.ResourceWrites[0].Name}; a re-run cannot rewind a Resource, so a Prediction Set System may only read Resources.");
                }

                found = true;
                order.Add(system);
                orderIndex.Add(plan.OrderIndex[at]);
                foreach (var written in system.Writes)
                {
                    if (!written.IsTag)
                    {
                        columns[written.StableId] = written;
                    }
                }
            }

            if (order.Count > 0)
            {
                batches.Add(MakeBatch([.. order], [.. orderIndex], plan.MustPrecede, 0, order.Count));
            }
        }

        if (!found)
        {
            throw new ScheduleException(ScheduleException.UnknownTarget, $"'{set}' is marked as a Prediction Set but no System is in a System Set of that name.");
        }

        return new SubSchedule([.. batches], [.. columns.Values]);
    }

    /// <summary>The Systems of <paramref name="phase"/> in the order a serial run executes them.</summary>
    public IReadOnlyList<SystemDescriptor> Order(Phase phase) => _plans[(int)phase].Order;

    /// <summary>
    /// The batches of <paramref name="phase"/> in the order they run. The scheduler inserts a sync point before a System that iterates
    /// Entities (or is exclusive) when an earlier System recorded a Command Buffer that has not been applied yet, and one at the end of the Phase.
    /// </summary>
    public IReadOnlyList<SystemBatch> Batches(Phase phase) => _plans[(int)phase].Batches;

    /// <summary>
    /// Runs every System of <paramref name="phase"/> against <paramref name="world"/>: batch by batch with <paramref name="executor"/>
    /// (default <see cref="SystemExecutors.Default"/>), applying each batch's Command Buffers in System order when it finishes. The result is the
    /// serial result whichever executor runs it. A Schedule runs one Phase at a time and is not re-entrant.
    /// </summary>
    public void Run(Phase phase, World world, ISystemExecutor? executor = null)
    {
        ArgumentNullException.ThrowIfNull(world);
        executor ??= SystemExecutors.Default;
        foreach (var batch in _plans[(int)phase].Batches)
        {
            batch.Begin(world);
            executor.Execute(batch, world);
            batch.Finish(world);
        }
    }

    private static PhasePlan Plan(List<SystemDescriptor> all, Phase phase)
    {
        var members = new List<SystemDescriptor>();
        foreach (var system in all)
        {
            if (system.Phase == phase)
            {
                members.Add(system);
            }
        }

        var count = members.Count;
        var mustPrecede = new bool[count, count];
        for (var i = 0; i < count; i++)
        {
            foreach (var target in members[i].Before)
            {
                foreach (var j in Resolve(all, members, i, target))
                {
                    mustPrecede[i, j] = true;
                }
            }

            foreach (var target in members[i].After)
            {
                foreach (var j in Resolve(all, members, i, target))
                {
                    mustPrecede[j, i] = true;
                }
            }
        }

        var placed = new bool[count];
        var order = new SystemDescriptor[count];
        var orderIndex = new int[count];
        for (var next = 0; next < count; next++)
        {
            var pick = -1;
            for (var candidate = 0; candidate < count && pick < 0; candidate++)
            {
                if (placed[candidate])
                {
                    continue;
                }

                var ready = true;
                for (var other = 0; other < count && ready; other++)
                {
                    ready = placed[other] || !mustPrecede[other, candidate];
                }

                if (ready)
                {
                    pick = candidate;
                }
            }

            if (pick < 0)
            {
                throw new ScheduleException(ScheduleException.OrderingCycle, CycleMessage(phase, members, placed));
            }

            placed[pick] = true;
            order[next] = members[pick];
            orderIndex[next] = pick;
        }

        return new PhasePlan(order, MakeBatches(order, orderIndex, mustPrecede), orderIndex, mustPrecede);
    }

    /// <summary>
    /// Cuts the serial order into batches at sync points and, inside each, lists for every System the earlier Systems it depends on: the ones it
    /// conflicts with by declared access and the ones an explicit constraint puts before it.
    /// </summary>
    private static SystemBatch[] MakeBatches(SystemDescriptor[] order, int[] orderIndex, bool[,] mustPrecede)
    {
        var batches = new List<SystemBatch>();
        var start = 0;
        var pendingCommands = false;
        for (var at = 0; at <= order.Length; at++)
        {
            if (at == order.Length || (pendingCommands && order[at].HasQuery))
            {
                if (at > start)
                {
                    batches.Add(MakeBatch(order, orderIndex, mustPrecede, start, at));
                }

                start = at;
                pendingCommands = false;
            }

            if (at < order.Length && order[at].UsesCommands)
            {
                pendingCommands = true;
            }
        }

        return [.. batches];
    }

    private static SystemBatch MakeBatch(SystemDescriptor[] order, int[] orderIndex, bool[,] mustPrecede, int start, int end)
    {
        var systems = new SystemDescriptor[end - start];
        var dependencies = new int[systems.Length][];
        for (var later = 0; later < systems.Length; later++)
        {
            systems[later] = order[start + later];
            var list = new List<int>();
            for (var earlier = 0; earlier < later; earlier++)
            {
                if (mustPrecede[orderIndex[start + earlier], orderIndex[start + later]] || systems[earlier].ConflictsWith(systems[later]))
                {
                    list.Add(earlier);
                }
            }

            dependencies[later] = [.. list];
        }

        return new SystemBatch(systems, dependencies);
    }

    /// <summary>The indices (into <paramref name="members"/>) of the same-Phase Systems a constraint of <paramref name="owner"/> refers to, other than the owner itself.</summary>
    private static List<int> Resolve(List<SystemDescriptor> all, List<SystemDescriptor> members, int owner, string target)
    {
        var system = members[owner];
        var anywhere = false;
        var matched = new List<int>();
        foreach (var candidate in all)
        {
            if (!Matches(candidate, target))
            {
                continue;
            }

            anywhere = true;
            if (candidate.Phase == system.Phase && !ReferenceEquals(candidate, system))
            {
                matched.Add(members.IndexOf(candidate));
            }
        }

        if (!anywhere)
        {
            throw new ScheduleException(ScheduleException.UnknownTarget, $"System {system.Name} is ordered against '{target}', which is neither a System nor a System Set.");
        }

        if (matched.Count == 0 && !Matches(system, target))
        {
            throw new ScheduleException(ScheduleException.OtherPhase, $"System {system.Name} (Phase {system.Phase}) is ordered against '{target}', which only exists in other Phases; ordering applies within one Phase.");
        }

        return matched;
    }

    private static bool Matches(SystemDescriptor candidate, string target)
    {
        if (candidate.Name.Length >= target.Length && candidate.Name.EndsWith(target, StringComparison.Ordinal)
            && (candidate.Name.Length == target.Length || candidate.Name[candidate.Name.Length - target.Length - 1] == '.'))
        {
            return true;
        }

        foreach (var set in candidate.Sets)
        {
            if (set == target)
            {
                return true;
            }
        }

        return false;
    }

    private static string CycleMessage(Phase phase, List<SystemDescriptor> members, bool[] placed)
    {
        var text = new StringBuilder();
        text.Append("The ordering constraints of Phase ").Append(phase).Append(" form a cycle among, or block, these Systems: ");
        var first = true;
        for (var i = 0; i < members.Count; i++)
        {
            if (!placed[i])
            {
                text.Append(first ? string.Empty : ", ").Append(members[i].Name);
                first = false;
            }
        }

        return text.ToString();
    }

    private sealed class PhasePlan
    {
        public PhasePlan(SystemDescriptor[] order, SystemBatch[] batches, int[] orderIndex, bool[,] mustPrecede)
        {
            Order = order;
            Batches = batches;
            OrderIndex = orderIndex;
            MustPrecede = mustPrecede;
        }

        public SystemDescriptor[] Order { get; }

        public SystemBatch[] Batches { get; }

        /// <summary>For each position in <see cref="Order"/>, the System's index among the Phase's members in registration order.</summary>
        public int[] OrderIndex { get; }

        /// <summary>Which member (by registration index) must precede which.</summary>
        public bool[,] MustPrecede { get; }
    }

    private sealed class SubSchedule
    {
        public SubSchedule(SystemBatch[] batches, ComponentDescriptor[] columns)
        {
            Batches = batches;
            Columns = columns;
        }

        public SystemBatch[] Batches { get; }

        public ComponentDescriptor[] Columns { get; }
    }
}

/// <summary>Thrown by <see cref="Schedule"/> when the Systems it is given cannot be ordered. <see cref="Code"/> is the same id the build-time diagnostic uses.</summary>
public sealed class ScheduleException : InvalidOperationException
{
    /// <summary>A constraint names no System and no System Set (the generator reports it as a warning, since the target may live in another assembly).</summary>
    public const string UnknownTarget = "DNGECO016";

    /// <summary>The ordering constraints form a cycle.</summary>
    public const string OrderingCycle = "DNGECO017";

    /// <summary>A constraint names only Systems of other Phases.</summary>
    public const string OtherPhase = "DNGECO018";

    /// <summary>Two Systems share a name.</summary>
    public const string DuplicateName = "DNGECO019";

    /// <summary>A System of a Prediction Set writes a Resource, which a re-run cannot rewind (ADR 0013).</summary>
    public const string PredictionWritesResource = "DNGECO025";

    /// <summary>Creates the exception.</summary>
    public ScheduleException(string code, string message)
        : base($"{code}: {message}")
    {
        Code = code;
    }

    /// <summary>The diagnostic id, for example <c>DNGECO017</c>.</summary>
    public string Code { get; }
}
