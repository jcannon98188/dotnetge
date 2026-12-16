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

/// <summary>
/// Marks a <see cref="ComponentAttribute"/> struct as replicated (ADR 0005): an Entity that has it is sent to Clients. A Scene spawned on a Server gives
/// every spawned Entity with a replicated Component a Network Id at the spawn's safe point (ADR 0023); a Client never spawns such a Scene.
/// </summary>
[UnstableApi]
[AttributeUsage(AttributeTargets.Struct, AllowMultiple = false, Inherited = false)]
public sealed class ReplicatedAttribute : Attribute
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
        : this(stableId, name, size, isTag, null)
    {
    }

    /// <summary>Creates a descriptor of a Component that holds <see cref="TextHandle"/> fields, at the byte offsets <paramref name="textHandleOffsets"/> from the start of one value. Called by generated code.</summary>
    public ComponentDescriptor(ulong stableId, string name, int size, bool isTag, int[]? textHandleOffsets)
        : this(stableId, name, size, isTag, textHandleOffsets, null, false)
    {
    }

    /// <summary>
    /// Creates a descriptor that also lists the settable <paramref name="fields"/> of the Component (what Scenes and JSON Schemas read) and whether it is
    /// <paramref name="isReplicated"/> (a Scene spawned on a Server gives Entities with one a Network Id). Called by generated code.
    /// </summary>
    [UnstableApi]
    public ComponentDescriptor(ulong stableId, string name, int size, bool isTag, int[]? textHandleOffsets, ComponentField[]? fields, bool isReplicated)
    {
        foreach (var field in fields ?? [])
        {
            if (field.Offset < 0 || field.Size < 0 || field.Offset + field.Size > size)
            {
                throw new ArgumentOutOfRangeException(nameof(fields), $"The field {field.Name} does not fit in a Component of {size} bytes.");
            }
        }

        foreach (var offset in textHandleOffsets ?? [])
        {
            if (offset < 0 || offset > size - sizeof(ulong))
            {
                throw new ArgumentOutOfRangeException(nameof(textHandleOffsets), $"A TextHandle at offset {offset} does not fit in a Component of {size} bytes.");
            }
        }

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
        _textHandleOffsets = textHandleOffsets is { Length: > 0 } ? (int[])textHandleOffsets.Clone() : [];
        _fields = fields is { Length: > 0 } ? (ComponentField[])fields.Clone() : [];
        IsReplicated = isReplicated;
        LayoutHash = ComputeLayoutHash(size, _fields);
    }

    private readonly int[] _textHandleOffsets;
    private readonly ComponentField[] _fields;

    /// <summary>The settable fields of the Component in declaration order, nested structs followed (ADR 0023). Empty for a Tag and for a hand-written descriptor.</summary>
    [UnstableApi]
    public ReadOnlySpan<ComponentField> Fields => _fields;

    /// <summary>True when the Component is marked <see cref="ReplicatedAttribute"/>.</summary>
    [UnstableApi]
    public bool IsReplicated { get; }

    /// <summary>
    /// A 64-bit FNV-1a hash of the size and of every field's path, offset, size and kind. A baked Scene records it for every Component it uses, so a spawn can tell
    /// that the running layout is the one the Scene was baked against (ADR 0023).
    /// </summary>
    [UnstableApi]
    public ulong LayoutHash { get; }

    /// <summary>The field called <paramref name="path"/> (for example <c>Heading.Title</c>), or false when the Component has no such settable field.</summary>
    [UnstableApi]
    public bool TryGetField(string path, out ComponentField field)
    {
        foreach (var candidate in _fields)
        {
            if (string.Equals(candidate.Name, path, StringComparison.Ordinal))
            {
                field = candidate;
                return true;
            }
        }

        field = default;
        return false;
    }

    private static ulong ComputeLayoutHash(int size, ComponentField[] fields)
    {
        var hash = 14695981039346656037UL;
        hash = Mix(hash, (ulong)size);
        foreach (var field in fields)
        {
            foreach (var c in field.Name)
            {
                hash = Mix(hash, c);
            }

            hash = Mix(hash, (ulong)field.Offset);
            hash = Mix(hash, (ulong)field.Size);
            hash = Mix(hash, (ulong)field.Kind);
        }

        return hash;
    }

    private static ulong Mix(ulong hash, ulong value)
    {
        for (var i = 0; i < 8; i++)
        {
            hash = (hash ^ ((value >> (8 * i)) & 0xFF)) * 1099511628211UL;
        }

        return hash;
    }

    /// <summary>The byte offsets, from the start of one value, of every <see cref="TextHandle"/> in the Component, nested structs included. The sweep, the Snapshot, Replication and Entity cloning read them (ADR 0018). Empty for a Component with no text.</summary>
    public ReadOnlySpan<int> TextHandleOffsets => _textHandleOffsets;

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
