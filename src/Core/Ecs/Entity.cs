using System;

namespace DotNetGE.Ecs;

/// <summary>
/// A handle to an Entity: one 64-bit value, a 32-bit slot index in the low half and a 32-bit generation in the high half.
/// A handle belongs to one <see cref="World"/>. When the Entity is destroyed its slot's generation moves on, so the handle
/// goes stale and is detected (<see cref="World.IsAlive"/>, <see cref="StaleEntityException"/>) instead of aliasing whichever
/// Entity reuses the slot. <c>default</c> is the null Entity and is never alive.
/// </summary>
public readonly struct Entity : IEquatable<Entity>
{
    /// <summary>Creates a handle from its raw 64-bit value.</summary>
    public Entity(ulong value)
    {
        Value = value;
    }

    internal Entity(uint index, uint generation)
    {
        Value = ((ulong)generation << 32) | index;
    }

    /// <summary>The raw 64-bit value: generation in the high 32 bits, slot index in the low 32 bits.</summary>
    public ulong Value { get; }

    /// <summary>The slot index. Slot 0 is never used, so a valid handle has a non-zero index.</summary>
    public uint Index => (uint)Value;

    /// <summary>The slot's generation when the Entity was created. Live Entities have generation 1 or more.</summary>
    public uint Generation => (uint)(Value >> 32);

    /// <summary>True for <c>default</c>, the handle that refers to no Entity.</summary>
    public bool IsNull => Value == 0;

    /// <summary>
    /// True for the placeholder a <see cref="CommandBuffer"/> returns for an Entity it will create when applied. Placeholders have
    /// generation 0, which no live Entity has, and are only meaningful to the buffer that issued them.
    /// </summary>
    public bool IsDeferred => Generation == 0 && Index != 0;

    internal static Entity Deferred(int ordinal) => new((uint)ordinal + 1, 0);

    internal int DeferredOrdinal => (int)Index - 1;

    /// <inheritdoc />
    public bool Equals(Entity other) => Value == other.Value;

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is Entity other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode() => Value.GetHashCode();

    /// <inheritdoc />
    public override string ToString() => IsNull ? "Entity(null)" : IsDeferred ? $"Entity(deferred #{DeferredOrdinal})" : $"Entity({Index}v{Generation})";

    /// <summary>Handle equality.</summary>
    public static bool operator ==(Entity left, Entity right) => left.Value == right.Value;

    /// <summary>Handle inequality.</summary>
    public static bool operator !=(Entity left, Entity right) => left.Value != right.Value;
}

/// <summary>Thrown when a stale, null, deferred or foreign <see cref="Entity"/> handle is used where a live Entity is required.</summary>
public sealed class StaleEntityException : InvalidOperationException
{
    /// <summary>Creates the exception for <paramref name="entity"/>.</summary>
    public StaleEntityException(Entity entity)
        : base($"{entity} is not a live Entity of this World: it was destroyed, never created here, or is not a handle yet.")
    {
        Entity = entity;
    }

    /// <summary>The rejected handle.</summary>
    public Entity Entity { get; }
}
