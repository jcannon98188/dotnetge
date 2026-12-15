using System;

namespace DotNetGE.Ecs;

/// <summary>
/// The value a Component holds to refer to one text value in its World's <see cref="TextStore"/> (ADR 0018). It is an unmanaged 64-bit value,
/// so a Component that holds one stays plain bytes: a 32-bit slot index in the low half and a 32-bit generation in the high half. It belongs
/// to one World, is never sent over the network, and <c>default</c> means no text. Text values are immutable, so changing a text creates a new
/// value and writes the new handle into the Component.
/// </summary>
public readonly struct TextHandle : IEquatable<TextHandle>
{
    private readonly ulong _value;

    /// <summary>Wraps a raw handle value, for generated code and tests. A value that no store issued is simply not valid.</summary>
    public TextHandle(ulong value)
    {
        _value = value;
    }

    internal TextHandle(uint index, uint generation)
    {
        _value = ((ulong)generation << 32) | index;
    }

    /// <summary>The 64-bit value as stored in a Component: the generation in the high 32 bits and the slot index in the low 32 bits.</summary>
    public ulong Value => _value;

    /// <summary>The slot of the value in its store.</summary>
    public uint Index => (uint)_value;

    /// <summary>How many times the slot was freed before this handle was issued, plus one. Generation 0 is never issued, so <c>default</c> is no text.</summary>
    public uint Generation => (uint)(_value >> 32);

    /// <summary>True for <c>default</c>, which refers to no text.</summary>
    public bool IsNone => _value == 0;

    /// <inheritdoc />
    public bool Equals(TextHandle other) => _value == other._value;

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is TextHandle other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode() => _value.GetHashCode();

    /// <inheritdoc />
    public override string ToString() => IsNone ? "TextHandle(none)" : $"TextHandle({Index}v{Generation})";

    /// <summary>True when both refer to the same slot and generation.</summary>
    public static bool operator ==(TextHandle left, TextHandle right) => left._value == right._value;

    /// <summary>True when the handles differ.</summary>
    public static bool operator !=(TextHandle left, TextHandle right) => left._value != right._value;
}

/// <summary>Thrown when a <see cref="TextHandle"/> is read that is no longer valid in its <see cref="TextStore"/>: it is <c>default</c>, its value was freed by a sweep, or it came from another World.</summary>
public sealed class StaleTextHandleException : InvalidOperationException
{
    /// <summary>Creates the exception.</summary>
    public StaleTextHandleException(TextHandle handle)
        : base($"{handle} does not refer to a live text: it is none, was freed by a sweep because no Component referenced it, or belongs to another World.")
    {
        Handle = handle;
    }

    /// <summary>The handle that was read.</summary>
    public TextHandle Handle { get; }
}
