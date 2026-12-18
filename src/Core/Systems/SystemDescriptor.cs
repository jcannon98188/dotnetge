using System;
using System.Collections.Generic;
using DotNetGE.Ecs;

namespace DotNetGE.Systems;

/// <summary>
/// The body of a System as the scheduler calls it. <paramref name="commands"/> is the System's own <see cref="CommandBuffer"/> when
/// <see cref="SystemDescriptor.UsesCommands"/> is true and null otherwise.
/// </summary>
public delegate void SystemAction(World world, CommandBuffer? commands);

/// <summary>
/// The generated, reflection-free description of one System: its name, Phase, ordering constraints, declared Component access and body
/// (ADR 0003). The scheduler reads only this; it never looks inside the body. Generated code builds descriptors from attributed methods
/// (<c>GeneratedSystems.All</c>) and tests may build them by hand.
/// </summary>
public sealed class SystemDescriptor
{
    private static readonly string[] NoStrings = [];
    private static readonly ComponentDescriptor[] NoComponents = [];
    private static readonly Type[] NoTypes = [];

    /// <summary>Creates a descriptor. Called by generated code.</summary>
    /// <param name="name">The unique full name, normally <c>Namespace.Type.Method</c>.</param>
    /// <param name="phase">The Phase the System runs in.</param>
    /// <param name="run">The body.</param>
    /// <param name="reads">The Components the System reads and never writes.</param>
    /// <param name="writes">The Components the System may write. A Component is in one list only.</param>
    /// <param name="hasQuery">True when the System iterates Entities (so it depends on which Entities have which Components). Defaults to true when it reads or writes any Component.</param>
    /// <param name="isExclusive">True for an Exclusive System: whole-World access, so it runs alone.</param>
    /// <param name="usesCommands">True when the System records into a Command Buffer, which the scheduler applies at a sync point.</param>
    /// <param name="sets">The System Sets the System belongs to.</param>
    /// <param name="before">Systems and Sets this System must run before.</param>
    /// <param name="after">Systems and Sets this System must run after.</param>
    /// <param name="resourceReads">The Resources the System reads and never writes.</param>
    /// <param name="resourceWrites">The Resources the System may write.</param>
    /// <param name="eventSends">The Events the System sends.</param>
    /// <param name="eventReads">The Events the System reads.</param>
    /// <param name="serviceShared">The Services the System uses with shared access: other Systems may use them at the same time.</param>
    /// <param name="serviceExclusive">The Services the System uses with exclusive access: no other System that takes the Service runs at the same time.</param>
    public SystemDescriptor(
        string name,
        Phase phase,
        SystemAction run,
        IReadOnlyList<ComponentDescriptor>? reads = null,
        IReadOnlyList<ComponentDescriptor>? writes = null,
        bool? hasQuery = null,
        bool isExclusive = false,
        bool usesCommands = false,
        IReadOnlyList<string>? sets = null,
        IReadOnlyList<string>? before = null,
        IReadOnlyList<string>? after = null,
        IReadOnlyList<ComponentDescriptor>? resourceReads = null,
        IReadOnlyList<ComponentDescriptor>? resourceWrites = null,
        IReadOnlyList<ComponentDescriptor>? eventSends = null,
        IReadOnlyList<ComponentDescriptor>? eventReads = null,
        IReadOnlyList<Type>? serviceShared = null,
        IReadOnlyList<Type>? serviceExclusive = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(name);
        ArgumentNullException.ThrowIfNull(run);
        if (!Enum.IsDefined(phase))
        {
            throw new ArgumentOutOfRangeException(nameof(phase));
        }

        Name = name;
        Phase = phase;
        Run = run;
        ReadColumns = Copy(reads) ?? NoComponents;
        WriteColumns = Copy(writes) ?? NoComponents;
        Reads = ReadColumns;
        Writes = WriteColumns;
        foreach (var written in Writes)
        {
            foreach (var read in Reads)
            {
                if (read.StableId == written.StableId)
                {
                    throw new ArgumentException($"System {name} declares {read.Name} as both read and written; declare it as written only.", nameof(writes));
                }
            }
        }

        ResourceReads = Copy(resourceReads) ?? NoComponents;
        ResourceWrites = Copy(resourceWrites) ?? NoComponents;
        EventSends = Copy(eventSends) ?? NoComponents;
        EventReads = Copy(eventReads) ?? NoComponents;
        ServiceShared = Copy(serviceShared) ?? NoTypes;
        ServiceExclusive = Copy(serviceExclusive) ?? NoTypes;
        foreach (var written in ResourceWrites)
        {
            foreach (var read in ResourceReads)
            {
                if (read.StableId == written.StableId)
                {
                    throw new ArgumentException($"System {name} declares Resource {read.Name} as both read and written; declare it as written only.", nameof(resourceWrites));
                }
            }
        }

        foreach (var sent in EventSends)
        {
            foreach (var read in EventReads)
            {
                if (read.StableId == sent.StableId)
                {
                    throw new ArgumentException($"System {name} both sends and reads Event {read.Name}; a System does one of the two.", nameof(eventReads));
                }
            }
        }

        foreach (var exclusive in ServiceExclusive)
        {
            foreach (var shared in ServiceShared)
            {
                if (exclusive == shared)
                {
                    throw new ArgumentException($"System {name} declares Service {shared} as both shared and exclusive; declare it as exclusive only.", nameof(serviceShared));
                }
            }
        }

        HasQuery = isExclusive || (hasQuery ?? (Reads.Count + Writes.Count > 0));
        IsExclusive = isExclusive;
        UsesCommands = usesCommands;
        Sets = Copy(sets) ?? NoStrings;
        Before = Copy(before) ?? NoStrings;
        After = Copy(after) ?? NoStrings;
    }

    /// <summary>The unique full name.</summary>
    public string Name { get; }

    /// <summary>The Phase the System runs in.</summary>
    public Phase Phase { get; }

    /// <summary>The body.</summary>
    public SystemAction Run { get; }

    /// <summary>The Components the System reads and never writes.</summary>
    public IReadOnlyList<ComponentDescriptor> Reads { get; }

    /// <summary><see cref="Reads"/> as the array it is, so the scheduler walks it with an index and no enumerator on its per-frame path.</summary>
    internal ComponentDescriptor[] ReadColumns { get; }

    /// <summary><see cref="Writes"/> as the array it is, so the scheduler walks it with an index and no enumerator on its per-frame path.</summary>
    internal ComponentDescriptor[] WriteColumns { get; }

    /// <summary>The Components the System may write.</summary>
    public IReadOnlyList<ComponentDescriptor> Writes { get; }

    /// <summary>The Resources the System reads and never writes.</summary>
    public IReadOnlyList<ComponentDescriptor> ResourceReads { get; }

    /// <summary>The Resources the System may write.</summary>
    public IReadOnlyList<ComponentDescriptor> ResourceWrites { get; }

    /// <summary>The Events the System sends.</summary>
    public IReadOnlyList<ComponentDescriptor> EventSends { get; }

    /// <summary>The Events the System reads.</summary>
    public IReadOnlyList<ComponentDescriptor> EventReads { get; }

    /// <summary>The Services the System uses with shared (<c>in</c>) access.</summary>
    public IReadOnlyList<Type> ServiceShared { get; }

    /// <summary>The Services the System uses with exclusive (<c>ref</c>) access.</summary>
    public IReadOnlyList<Type> ServiceExclusive { get; }

    /// <summary>True when the System iterates Entities, so a structural change made earlier in the Phase must be applied before it runs.</summary>
    public bool HasQuery { get; }

    /// <summary>True for an Exclusive System: it declares whole-World access, conflicts with every other System and runs alone.</summary>
    public bool IsExclusive { get; }

    /// <summary>True when the System records structural changes into its own Command Buffer.</summary>
    public bool UsesCommands { get; }

    /// <summary>The System Sets the System belongs to.</summary>
    public IReadOnlyList<string> Sets { get; }

    /// <summary>Systems and Sets this System must run before.</summary>
    public IReadOnlyList<string> Before { get; }

    /// <summary>Systems and Sets this System must run after.</summary>
    public IReadOnlyList<string> After { get; }

    /// <summary>
    /// True when running this System and <paramref name="other"/> at once could make the result depend on their interleaving: either is
    /// exclusive, or one writes a Component the other reads or writes. Two Systems that do not conflict commute, so the parallel executor
    /// may run them together.
    /// </summary>
    public bool ConflictsWith(SystemDescriptor other)
    {
        ArgumentNullException.ThrowIfNull(other);
        if (IsExclusive || other.IsExclusive)
        {
            return true;
        }

        // Resources conflict like Components. Events conflict when one side sends: two senders would interleave their appends, and a sender and a reader
        // would change what the reader sees, so the scheduler orders both as a serial run does; readers alone commute. A Service used exclusively conflicts
        // with every other System that uses it at all; Services used with shared access commute.
        return Overlaps(Writes, other.Writes) || Overlaps(Writes, other.Reads) || Overlaps(Reads, other.Writes)
            || Overlaps(ResourceWrites, other.ResourceWrites) || Overlaps(ResourceWrites, other.ResourceReads) || Overlaps(ResourceReads, other.ResourceWrites)
            || Overlaps(EventSends, other.EventSends) || Overlaps(EventSends, other.EventReads) || Overlaps(EventReads, other.EventSends)
            || Overlaps(ServiceExclusive, other.ServiceExclusive) || Overlaps(ServiceExclusive, other.ServiceShared) || Overlaps(ServiceShared, other.ServiceExclusive);
    }

    private static bool Overlaps(IReadOnlyList<Type> a, IReadOnlyList<Type> b)
    {
        foreach (var x in a)
        {
            foreach (var y in b)
            {
                if (x == y)
                {
                    return true;
                }
            }
        }

        return false;
    }

    /// <inheritdoc />
    public override string ToString() => Name;

    private static bool Overlaps(IReadOnlyList<ComponentDescriptor> a, IReadOnlyList<ComponentDescriptor> b)
    {
        foreach (var x in a)
        {
            foreach (var y in b)
            {
                if (x.StableId == y.StableId)
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static T[]? Copy<T>(IReadOnlyList<T>? source)
    {
        if (source is null || source.Count == 0)
        {
            return null;
        }

        var copy = new T[source.Count];
        for (var i = 0; i < copy.Length; i++)
        {
            copy[i] = source[i];
        }

        return copy;
    }
}
