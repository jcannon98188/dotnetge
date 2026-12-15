using System;

namespace DotNetGE.Ecs;

/// <summary>What a field of a Component holds, as far as the engine's data paths (Scenes, JSON Schemas) need to know (ADR 0023).</summary>
[UnstableApi]
public enum ComponentFieldKind
{
    /// <summary>A <see cref="bool"/>.</summary>
    Bool,

    /// <summary>An <see cref="sbyte"/>, or an enum of that size.</summary>
    Int8,

    /// <summary>A <see cref="byte"/>, or an enum of that size.</summary>
    UInt8,

    /// <summary>A <see cref="short"/>, or an enum of that size.</summary>
    Int16,

    /// <summary>A <see cref="ushort"/> or a <see cref="char"/>, or an enum of that size.</summary>
    UInt16,

    /// <summary>An <see cref="int"/>, or an enum of that size.</summary>
    Int32,

    /// <summary>A <see cref="uint"/>, or an enum of that size.</summary>
    UInt32,

    /// <summary>A <see cref="long"/>, or an enum of that size.</summary>
    Int64,

    /// <summary>A <see cref="ulong"/>, or an enum of that size.</summary>
    UInt64,

    /// <summary>A <see cref="float"/>.</summary>
    Single,

    /// <summary>A <see cref="double"/>.</summary>
    Double,

    /// <summary>An <see cref="Entity"/> handle. A Scene writes the Entity it names here at spawn.</summary>
    Entity,

    /// <summary>A <c>DotNetGE.Assets.AssetRef&lt;T&gt;</c>: one 64-bit Asset Id.</summary>
    AssetRef,

    /// <summary>A <see cref="TextHandle"/>. A Scene writes a text it creates in the World's Text Store here at spawn.</summary>
    TextHandle,
}

/// <summary>
/// One settable field of a Component, found by the generator: its dotted path from the Component (nested structs are followed, so <c>Heading.Title</c>),
/// its byte offset and size inside one value, and what it holds. The offsets are measured on a real value, so they are the runtime's layout and never a guess.
/// A field the generator cannot name or classify (a private field, a fixed buffer, a pointer) is not listed and keeps its default in a Scene.
/// </summary>
[UnstableApi]
public readonly struct ComponentField : IEquatable<ComponentField>
{
    /// <summary>Describes a field. Called by generated code.</summary>
    public ComponentField(string name, int offset, int size, ComponentFieldKind kind)
    {
        ArgumentException.ThrowIfNullOrEmpty(name);
        Name = name;
        Offset = offset;
        Size = size;
        Kind = kind;
    }

    /// <summary>The dotted path of the field from the Component, as written in C# without <c>@</c> escapes.</summary>
    public string Name { get; }

    /// <summary>The byte offset of the field from the start of one Component value.</summary>
    public int Offset { get; }

    /// <summary>The size of the field in bytes.</summary>
    public int Size { get; }

    /// <summary>What the field holds.</summary>
    public ComponentFieldKind Kind { get; }

    /// <inheritdoc />
    public bool Equals(ComponentField other) => Name == other.Name && Offset == other.Offset && Size == other.Size && Kind == other.Kind;

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is ComponentField other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(Name, Offset, Size, Kind);

    /// <inheritdoc />
    public override string ToString() => $"{Name} ({Kind} at {Offset})";

    /// <summary>Equality.</summary>
    public static bool operator ==(ComponentField left, ComponentField right) => left.Equals(right);

    /// <summary>Inequality.</summary>
    public static bool operator !=(ComponentField left, ComponentField right) => !left.Equals(right);
}
