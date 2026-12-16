using DotNetGE.Ecs;

namespace DotNetGE.Physics;

/// <summary>What a <see cref="ContactEvent"/> reports (ADR 0019).</summary>
public enum ContactEventKind : byte
{
    /// <summary>Two solid Colliders began touching.</summary>
    BeginContact = 0,

    /// <summary>Two solid Colliders stopped touching.</summary>
    EndContact = 1,

    /// <summary>A Collider began overlapping a Sensor.</summary>
    SensorEnter = 2,

    /// <summary>A Collider stopped overlapping a Sensor.</summary>
    SensorExit = 3,
}

/// <summary>
/// What the physics step reports about two Colliders, for Bodies that asked to be told. <see cref="ColliderA"/> and <see cref="ColliderB"/> are the
/// Entities that carry the Colliders; for a Sensor event <see cref="ColliderA"/> is the Sensor and <see cref="ColliderB"/> the visitor. The order of a step's
/// events is deterministic: the same Scene content and inputs report them in the same order.
/// </summary>
public readonly struct ContactEvent
{
    /// <summary>Creates an event.</summary>
    public ContactEvent(ContactEventKind kind, Entity colliderA, Entity colliderB)
    {
        Kind = kind;
        ColliderA = colliderA;
        ColliderB = colliderB;
    }

    /// <summary>What happened.</summary>
    public ContactEventKind Kind { get; }

    /// <summary>The first Collider's Entity (the Sensor, for a Sensor event).</summary>
    public Entity ColliderA { get; }

    /// <summary>The second Collider's Entity.</summary>
    public Entity ColliderB { get; }
}
