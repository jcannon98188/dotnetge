using System.Numerics;
using DotNetGE.Ecs;

namespace DotNetGE.Transforms;

/// <summary>
/// The Transform of an Entity relative to its parent, or to the World when it has none (ADR 0011): a position, a rotation and a scale. It is the Component
/// gameplay writes. <see cref="TransformSystems"/> resolve it into the <see cref="WorldTransform"/> every Frame. Space is right-handed with Y up and one unit is one metre.
/// </summary>
/// <remarks>
/// A default-initialized value has a zero scale, so a Scene or a spawn must set it; <see cref="Identity"/> is the usual starting point. A zero rotation is read as no
/// rotation. The type is declared by hand because Core does not run its own generator; its stable id is the generator's hash of the name.
/// </remarks>
[UnstableApi]
public struct LocalTransform : IComponent
{
    /// <summary>The translation, in metres.</summary>
    public Vector3 Position;

    /// <summary>The rotation. A zero quaternion counts as the identity rotation.</summary>
    public Quaternion Rotation;

    /// <summary>The scale on each axis.</summary>
    public Vector3 Scale;

    /// <summary>The descriptor of <see cref="LocalTransform"/>.</summary>
    public static ComponentDescriptor Descriptor { get; } = new(
        0xFA940586FF9DA469UL,
        "DotNetGE.Transforms.LocalTransform",
        40,
        false,
        null,
        [
            new ComponentField("Position.X", 0, 4, ComponentFieldKind.Single),
            new ComponentField("Position.Y", 4, 4, ComponentFieldKind.Single),
            new ComponentField("Position.Z", 8, 4, ComponentFieldKind.Single),
            new ComponentField("Rotation.X", 12, 4, ComponentFieldKind.Single),
            new ComponentField("Rotation.Y", 16, 4, ComponentFieldKind.Single),
            new ComponentField("Rotation.Z", 20, 4, ComponentFieldKind.Single),
            new ComponentField("Rotation.W", 24, 4, ComponentFieldKind.Single),
            new ComponentField("Scale.X", 28, 4, ComponentFieldKind.Single),
            new ComponentField("Scale.Y", 32, 4, ComponentFieldKind.Single),
            new ComponentField("Scale.Z", 36, 4, ComponentFieldKind.Single),
        ],
        false);

    /// <summary>No translation, no rotation, a scale of one.</summary>
    public static LocalTransform Identity => new() { Position = Vector3.Zero, Rotation = Quaternion.Identity, Scale = Vector3.One };

    /// <summary>The transform that only translates by <paramref name="position"/>.</summary>
    public static LocalTransform FromPosition(Vector3 position) => new() { Position = position, Rotation = Quaternion.Identity, Scale = Vector3.One };

    /// <summary>The matrix of this Transform: scale, then rotation, then translation, for row vectors.</summary>
    public readonly Matrix4x4 ToMatrix() => TransformMath.Compose(Position, Rotation, Scale);
}

/// <summary>
/// The resolved Transform of an Entity in the World, as a matrix (ADR 0011): its <see cref="LocalTransform"/> multiplied by its parents'. It is written only by
/// <see cref="TransformSystems"/>; Renderers and Cameras read it. Row-vector convention, so a point <c>p</c> is moved by <c>p * Matrix</c> and the translation is in the last row.
/// </summary>
[UnstableApi]
public struct WorldTransform : IComponent
{
    /// <summary>The local-to-world matrix.</summary>
    public Matrix4x4 Matrix;

    /// <summary>The descriptor of <see cref="WorldTransform"/>.</summary>
    public static ComponentDescriptor Descriptor { get; } = new(0x01A79FD0418A515EUL, "DotNetGE.Transforms.WorldTransform", 64, false);

    /// <summary>The world position, the translation of <see cref="Matrix"/>.</summary>
    public readonly Vector3 Position => Matrix.Translation;
}

/// <summary>
/// The world Transform an <see cref="Interpolated"/> Entity had at the end of the previous Fixed Update, kept as a position, a rotation and a scale so a Renderer
/// can blend it with the current <see cref="WorldTransform"/> (ADR 0011). <see cref="TransformSystems"/> add and maintain it.
/// </summary>
[UnstableApi]
public struct PreviousWorldTransform : IComponent
{
    /// <summary>The world position.</summary>
    public Vector3 Position;

    /// <summary>The world rotation.</summary>
    public Quaternion Rotation;

    /// <summary>The world scale.</summary>
    public Vector3 Scale;

    /// <summary>The descriptor of <see cref="PreviousWorldTransform"/>.</summary>
    public static ComponentDescriptor Descriptor { get; } = new(0xD9A438EE37A0492FUL, "DotNetGE.Transforms.PreviousWorldTransform", 40, false);

    /// <summary>
    /// False for a value that was never captured (the default value, with a zero scale), which is what an Entity has until its first world Transform is resolved. Interpolation
    /// draws such an Entity at its current Transform.
    /// </summary>
    public readonly bool HasValue => Scale != Vector3.Zero;
}

/// <summary>
/// The interpolation Tag (ADR 0011): an Entity with it has its previous world Transform captured at each Fixed Update, and Renderers draw it at the
/// Interpolation Alpha between that and its current one, so motion that is simulated at the fixed rate looks smooth at any display rate.
/// </summary>
[UnstableApi]
public readonly struct Interpolated : IComponent
{
    /// <summary>The descriptor of <see cref="Interpolated"/>.</summary>
    public static ComponentDescriptor Descriptor { get; } = new(0x9CD83FA6078ED3D3UL, "DotNetGE.Transforms.Interpolated", 0, true);
}
