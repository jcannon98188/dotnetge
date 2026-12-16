using System.Numerics;
using DotNetGE.Ecs;

namespace DotNetGE.Graphics;

/// <summary>
/// A directional light, like the sun: parallel rays that travel along the Entity's own -Z axis (the way a <see cref="Camera"/> looks), from infinitely far away. It is a Component on an Entity that
/// also has a <see cref="DotNetGE.Transforms.WorldTransform"/>; the position does not matter. The 3D Renderer lights with at most one directional light that casts shadows, and the first one
/// (by Entity) that does is the one it shadows with. A default value gives no light: make one with <see cref="Create"/>.
/// </summary>
[Component]
[UnstableApi]
public partial struct DirectionalLight
{
    /// <summary>The linear colour of the light.</summary>
    public Vector3 Color;

    /// <summary>A multiplier of <see cref="Color"/>: the irradiance of a surface that faces the light head-on, in the units of the surface's albedo (1 lights a white diffuse surface to white).</summary>
    public float Intensity;

    /// <summary>True when the light casts shadows (and the meshes in the scene do not opt out).</summary>
    public bool CastsShadows;

    /// <summary>A white light of intensity 1 that casts shadows.</summary>
    public static DirectionalLight Create() => new() { Color = Vector3.One, Intensity = 1f, CastsShadows = true };
}

/// <summary>
/// A point light: it shines in every direction from the Entity's position (a Component on an Entity that also has a <see cref="DotNetGE.Transforms.WorldTransform"/>) and falls off with the square
/// of the distance, smoothly to nothing at <see cref="Range"/>. A point light casts no shadow. The 3D Renderer uses the first eight (by Entity) that reach the scene.
/// </summary>
[Component]
[UnstableApi]
public partial struct PointLight
{
    /// <summary>The linear colour of the light.</summary>
    public Vector3 Color;

    /// <summary>A multiplier of <see cref="Color"/>: the irradiance at a distance of 1 metre, facing the light.</summary>
    public float Intensity;

    /// <summary>The distance in metres at which the light has faded to nothing.</summary>
    public float Range;

    /// <summary>A white light of intensity 1 that reaches <paramref name="range"/> metres.</summary>
    public static PointLight Create(float range) => new() { Color = Vector3.One, Intensity = 1f, Range = range };
}

/// <summary>
/// Light that comes from everywhere equally: a Component on any Entity (its Transform does not matter). The 3D Renderer adds up the ambient lights of the World and lights the diffuse part of every
/// surface with the sum, unshadowed and from every direction.
/// </summary>
[Component]
[UnstableApi]
public partial struct AmbientLight
{
    /// <summary>The linear colour of the light.</summary>
    public Vector3 Color;

    /// <summary>A multiplier of <see cref="Color"/>.</summary>
    public float Intensity;

    /// <summary>A white light of the given intensity.</summary>
    public static AmbientLight Create(float intensity) => new() { Color = Vector3.One, Intensity = intensity };
}
