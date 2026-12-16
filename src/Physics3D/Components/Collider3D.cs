using System;
using System.Numerics;
using DotNetGE.Ecs;
using DotNetGE.Physics;

namespace DotNetGE.Physics3D;

/// <summary>The kinds of shape a <see cref="Collider3D"/> holds (ADR 0019).</summary>
public enum ColliderShape3D : byte
{
    /// <summary>A ball: <c>Radius</c>.</summary>
    Sphere = 0,

    /// <summary>A box: <c>HalfExtents</c>.</summary>
    Box = 1,

    /// <summary>A capsule along the local Y axis: the segment of half length <c>HalfHeight</c> rounded by <c>Radius</c>.</summary>
    Capsule = 2,

    /// <summary>A convex hull baked into <see cref="CollisionAssets3D"/>: <c>Asset</c>.</summary>
    ConvexHull = 3,

    /// <summary>A triangle mesh baked into <see cref="CollisionAssets3D"/>: <c>Asset</c>. It has no volume: use it on static or kinematic Bodies.</summary>
    Mesh = 4,
}

/// <summary>Switches of a <see cref="Collider3D"/>.</summary>
[Flags]
public enum ColliderFlags3D : ushort
{
    /// <summary>A solid Collider with no events.</summary>
    None = 0,

    /// <summary>A Sensor: it reports overlaps and has no physical response (ADR 0019).</summary>
    Sensor = 1,

    /// <summary>Begin and end contact Events are reported for this Collider when its Body asks for them.</summary>
    ContactEvents = 2,

    /// <summary>Sensor Events are reported for this Collider (as a Sensor, or as a visitor of one).</summary>
    SensorEvents = 4,
}

/// <summary>
/// Gives a Body a shape, filtering and material (ADR 0019). An Entity with a <see cref="Body3D"/> and a Collider3D is one Body with one Collider;
/// <see cref="Body"/> on a Collider of another Entity attaches it to that Body instead, which makes compound shapes. All shape coordinates are in the Body's local space.
/// Colliders are never replicated and never part of the Scene.
/// </summary>
[Component]
public partial struct Collider3D
{
    /// <summary>The Entity whose Body this Collider is part of; the null Entity means the Entity that carries this Component.</summary>
    public Entity Body;

    /// <summary>The kind of shape.</summary>
    public ColliderShape3D Shape;

    /// <summary>The switches.</summary>
    public ColliderFlags3D Flags;

    /// <summary>The radius of a sphere or a capsule.</summary>
    public float Radius;

    /// <summary>The half extents of a box.</summary>
    public Vector3 HalfExtents;

    /// <summary>Half the length of the straight part of a capsule.</summary>
    public float HalfHeight;

    /// <summary>The handle of the hull or mesh in <see cref="CollisionAssets3D"/>.</summary>
    public int Asset;

    /// <summary>Where the shape sits in the Body's space.</summary>
    public Vector3 LocalPosition;

    /// <summary>How the shape is turned in the Body's space; a rotation of zero length is the identity.</summary>
    public Quaternion LocalRotation;

    /// <summary>Mass per unit volume. A Collider with no density adds no mass.</summary>
    public float Density;

    /// <summary>Friction and bounce.</summary>
    public PhysicsMaterial Material;

    /// <summary>Which Colliders this one may touch.</summary>
    public CollisionFilter Filter;

    /// <summary>A ball at <paramref name="center"/>.</summary>
    public static Collider3D Sphere(float radius, Vector3 center = default, float density = 1000f)
    {
        var c = Make(ColliderShape3D.Sphere, density);
        c.Radius = radius;
        c.LocalPosition = center;
        return c;
    }

    /// <summary>A box of the given half extents, centred on <paramref name="center"/> and turned by <paramref name="rotation"/> (identity when omitted).</summary>
    public static Collider3D Box(Vector3 halfExtents, Vector3 center = default, float density = 1000f, Quaternion rotation = default)
    {
        var c = Make(ColliderShape3D.Box, density);
        c.HalfExtents = halfExtents;
        c.LocalPosition = center;
        c.LocalRotation = rotation == default ? Quaternion.Identity : rotation;
        return c;
    }

    /// <summary>A capsule standing along the local Y axis, centred on <paramref name="center"/>: a segment of half length <paramref name="halfHeight"/> rounded by <paramref name="radius"/>.</summary>
    public static Collider3D Capsule(float halfHeight, float radius, Vector3 center = default, float density = 1000f)
    {
        var c = Make(ColliderShape3D.Capsule, density);
        c.HalfHeight = halfHeight;
        c.Radius = radius;
        c.LocalPosition = center;
        return c;
    }

    /// <summary>A convex hull registered with <see cref="CollisionAssets3D.RegisterHull"/>.</summary>
    public static Collider3D ConvexHull(int asset, float density = 1000f)
    {
        var c = Make(ColliderShape3D.ConvexHull, density);
        c.Asset = asset;
        return c;
    }

    /// <summary>A triangle mesh registered with <see cref="CollisionAssets3D.RegisterMesh"/>, for static or kinematic Bodies.</summary>
    public static Collider3D Mesh(int asset)
    {
        var c = Make(ColliderShape3D.Mesh, 0f);
        c.Asset = asset;
        return c;
    }

    private static Collider3D Make(ColliderShape3D shape, float density) => new()
    {
        Shape = shape,
        Density = density,
        LocalRotation = Quaternion.Identity,
        Material = PhysicsMaterial.Default,
        Filter = CollisionFilter.Default,
    };
}
