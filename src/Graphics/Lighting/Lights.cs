using System.Numerics;
using DotNetGE.Ecs;

namespace DotNetGE.Graphics;

/// <summary>The shape of a <see cref="Light2D"/>.</summary>
[UnstableApi]
public enum LightKind : byte
{
    /// <summary>Shines the same way in every direction.</summary>
    Point = 0,

    /// <summary>Shines in a cone around the Entity's local +X axis.</summary>
    Spot = 1,
}

/// <summary>
/// A Light2D is a Component on an Entity that also has a <see cref="DotNetGE.Transforms.WorldTransform"/>: it lights the sprites and tiles around the Entity's position in the XY plane (ADR 0010).
/// Its light fades smoothly from full strength at the Entity to nothing at <see cref="Radius"/>, and a spot light also fades between its inner and its outer angle. Nothing is lit unless the World
/// has at least one Light2D or <see cref="AmbientLight2D"/>; a lit frame is dark except where light reaches.
/// </summary>
[Component]
[UnstableApi]
public partial struct Light2D
{
    /// <summary>Point or spot.</summary>
    public LightKind Kind;

    /// <summary>The colour as linear red, green and blue.</summary>
    public Vector3 Color;

    /// <summary>The colour is multiplied by this.</summary>
    public float Intensity;

    /// <summary>The distance in world units at which the light has faded to nothing.</summary>
    public float Radius;

    /// <summary>For a spot light, the half-angle in radians of the cone that is lit at full strength.</summary>
    public float InnerAngle;

    /// <summary>For a spot light, the half-angle in radians of the cone beyond which there is no light.</summary>
    public float OuterAngle;

    /// <summary>Whether <see cref="ShadowCaster2D"/>s and the occluders of tilemaps block this light.</summary>
    public bool CastsShadows;

    /// <summary>A white point light of the given radius that casts shadows.</summary>
    public static Light2D Point(float radius) => new()
    {
        Kind = LightKind.Point,
        Color = Vector3.One,
        Intensity = 1,
        Radius = radius,
        CastsShadows = true,
    };

    /// <summary>A white spot light of the given radius and half-angles (in radians) that casts shadows, pointing along the Entity's local +X axis.</summary>
    public static Light2D Spot(float radius, float innerAngle, float outerAngle) => new()
    {
        Kind = LightKind.Spot,
        Color = Vector3.One,
        Intensity = 1,
        Radius = radius,
        InnerAngle = innerAngle,
        OuterAngle = outerAngle,
        CastsShadows = true,
    };
}

/// <summary>
/// A ShadowCaster2D is a Component on an Entity that also has a <see cref="DotNetGE.Transforms.WorldTransform"/>: a rectangle centred on the Entity, turned and scaled by it, that blocks the
/// <see cref="Light2D"/>s that cast shadows (ADR 0010). It does not shade its own inside. Shapes other than a rectangle are drawn as occluders in a Tiled map.
/// </summary>
[Component]
[UnstableApi]
public partial struct ShadowCaster2D
{
    /// <summary>Half the width and half the height in world units, before the Entity's scale.</summary>
    public Vector2 HalfSize;

    /// <summary>A rectangle of the given width and height.</summary>
    public static ShadowCaster2D Box(float width, float height) => new() { HalfSize = new Vector2(width / 2f, height / 2f) };
}

/// <summary>An AmbientLight2D is a Component on any Entity: the colour every sprite and tile is lit with before any light is added (ADR 0010). The ambient lights of a World add up.</summary>
[Component]
[UnstableApi]
public partial struct AmbientLight2D
{
    /// <summary>The colour as linear red, green and blue; white leaves what is not reached by a light as it is, black makes it dark.</summary>
    public Vector3 Color;
}
