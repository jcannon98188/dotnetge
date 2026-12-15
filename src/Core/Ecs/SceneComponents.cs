namespace DotNetGE.Ecs;

/// <summary>
/// The parent link of an Entity (ADR 0023): the Entity this one hangs under. A Scene writes it for every Entity with a parent and for the root of a
/// nested Scene, and destroying the root of a Scene Instance destroys every Entity that descends from it through these links. It is declared by hand
/// because Core does not run its own generator; its stable id is the generator's hash of the name.
/// </summary>
[UnstableApi]
public struct ParentLink : IComponent
{
    /// <summary>The parent Entity.</summary>
    public Entity Value;

    /// <summary>The descriptor of <see cref="ParentLink"/>.</summary>
    public static ComponentDescriptor Descriptor { get; } = new(
        0xC53EE98A77F812DEUL,
        "DotNetGE.Ecs.ParentLink",
        8,
        false,
        null,
        [new ComponentField("Value", 0, 8, ComponentFieldKind.Entity)],
        false);
}

/// <summary>
/// The Tag on the root Entity of a Scene Instance (ADR 0023, glossary: Scene Instance). Destroying an Entity that has it destroys the whole instance: every
/// Entity descended from it through <see cref="ParentLink"/>. A nested Scene's root has it too, so destroying a nested root destroys only that part.
/// </summary>
[UnstableApi]
public readonly struct SceneRoot : IComponent
{
    /// <summary>The descriptor of <see cref="SceneRoot"/>.</summary>
    public static ComponentDescriptor Descriptor { get; } = new(0x3330A209FBF40D3AUL, "DotNetGE.Ecs.SceneRoot", 0, true);
}
