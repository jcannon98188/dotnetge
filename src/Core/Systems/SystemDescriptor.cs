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
        IReadOnlyList<string>? after = null)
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
        Reads = Copy(reads) ?? NoComponents;
        Writes = Copy(writes) ?? NoComponents;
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

    /// <summary>The Components the System may write.</summary>
    public IReadOnlyList<ComponentDescriptor> Writes { get; }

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

        return Overlaps(Writes, other.Writes) || Overlaps(Writes, other.Reads) || Overlaps(Reads, other.Writes);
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
