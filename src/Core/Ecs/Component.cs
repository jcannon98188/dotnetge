using System;

namespace DotNetGE.Ecs;

/// <summary>
/// Marks a <c>partial struct</c> as a Component (ADR 0002). The source generator in <c>DotNetGE.Core.Generators</c> adds the
/// <see cref="IComponent"/> implementation and the <see cref="ComponentDescriptor"/>. A Component must be unmanaged; a struct with
/// no instance fields is a Tag.
/// </summary>
[AttributeUsage(AttributeTargets.Struct, AllowMultiple = false, Inherited = false)]
public sealed class ComponentAttribute : Attribute
{
}

/// <summary>Implemented by generated code for every <see cref="ComponentAttribute"/> struct; not meant to be implemented by hand.</summary>
public interface IComponent
{
    /// <summary>The generated descriptor of this Component type. It is one shared instance per type.</summary>
    static abstract ComponentDescriptor Descriptor { get; }
}

/// <summary>
/// The generated, reflection-free description of one Component type: a name, a stable 64-bit identity and its size. The World,
/// Snapshots and Reload read descriptors instead of reflecting over types (ADRs 0002, 0004, 0018).
/// </summary>
public sealed class ComponentDescriptor
{
    /// <summary>Creates a descriptor. Called by generated code.</summary>
    public ComponentDescriptor(ulong stableId, string name, int size, bool isTag)
    {
        ArgumentException.ThrowIfNullOrEmpty(name);
        ArgumentOutOfRangeException.ThrowIfNegative(size);
        if (isTag != (size == 0))
        {
            throw new ArgumentException("A Tag has size 0 and every other Component has a size above 0.", nameof(isTag));
        }

        StableId = stableId;
        Name = name;
        Size = size;
        IsTag = isTag;
    }

    /// <summary>A 64-bit FNV-1a hash of <see cref="Name"/> computed at build time. It does not change between builds, platforms or runs, so Snapshots and replicated data can name a Component type by it.</summary>
    public ulong StableId { get; }

    /// <summary>The full C# name of the type without <c>global::</c>, for example <c>Game.Position</c>.</summary>
    public string Name { get; }

    /// <summary>The size in bytes of one value; 0 for a Tag.</summary>
    public int Size { get; }

    /// <summary>True for a Component with no data, used only to mark Entities. A Tag is part of an Entity's archetype but has no column.</summary>
    public bool IsTag { get; }

    /// <inheritdoc />
    public override string ToString() => Name;
}
