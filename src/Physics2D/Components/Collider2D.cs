using System;
using System.Numerics;
using System.Runtime.CompilerServices;
using DotNetGE.Ecs;
using DotNetGE.Physics;

namespace DotNetGE.Physics2D;

/// <summary>The kinds of primitive shape a <see cref="Collider2D"/> holds inline (ADR 0019).</summary>
public enum ColliderShape2D : byte
{
    /// <summary>A disc: centre <c>Points[0]</c> and <c>Radius</c>.</summary>
    Circle = 0,

    /// <summary>A capsule: segment <c>Points[0]</c> to <c>Points[1]</c> and <c>Radius</c>.</summary>
    Capsule = 1,

    /// <summary>A convex polygon: the convex hull of <c>Points[0..Count]</c>, rounded by <c>Radius</c>. Count is 3 to 8.</summary>
    Polygon = 2,

    /// <summary>A line segment <c>Points[0]</c> to <c>Points[1]</c>. It has no area: use it on static or kinematic Bodies.</summary>
    Segment = 3,

    /// <summary>One link of a chain: <c>Points[0]</c> and <c>Points[3]</c> are the neighbouring (ghost) vertices, <c>Points[1]</c> to <c>Points[2]</c> the one-sided segment. Build chains with <see cref="Collider2D.Chain"/>.</summary>
    ChainSegment = 4,
}

/// <summary>Switches of a <see cref="Collider2D"/>.</summary>
[Flags]
public enum ColliderFlags : ushort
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

/// <summary>Eight 2D points, inline, so a <see cref="Collider2D"/> stays a plain unmanaged value.</summary>
[InlineArray(8)]
public struct Points2D8
{
    private Vector2 _element0;
}

/// <summary>
/// Gives a Body a shape, filtering and material (ADR 0019). An Entity with a <see cref="Body2D"/> and a Collider2D is one Body with one Collider;
/// <see cref="Body"/> on a Collider of another Entity attaches it to that Body instead, which makes compound shapes. All shape coordinates are
/// in the Body's local space. Colliders are never replicated and never part of the Scene.
/// </summary>
[Component]
public partial struct Collider2D
{
    /// <summary>The Entity whose Body this Collider is part of; the null Entity means the Entity that carries this Component.</summary>
    public Entity Body;

    /// <summary>The kind of shape.</summary>
    public ColliderShape2D Shape;

    /// <summary>The switches.</summary>
    public ColliderFlags Flags;

    /// <summary>The vertex count of a polygon.</summary>
    public int Count;

    /// <summary>The corner radius of a polygon, the radius of a circle or a capsule.</summary>
    public float Radius;

    /// <summary>The shape's points; see <see cref="ColliderShape2D"/> for what each kind reads.</summary>
    public Points2D8 Points;

    /// <summary>Mass per unit area. A Collider on a Body with no density anywhere gives the Body default mass properties.</summary>
    public float Density;

    /// <summary>Friction and bounce.</summary>
    public PhysicsMaterial Material;

    /// <summary>Which Colliders this one may touch.</summary>
    public CollisionFilter Filter;

    /// <summary>A circle at <paramref name="center"/>.</summary>
    public static Collider2D Circle(Vector2 center, float radius, float density = 1f)
    {
        var c = Make(ColliderShape2D.Circle, density);
        c.Points[0] = center;
        c.Radius = radius;
        return c;
    }

    /// <summary>A capsule whose axis runs from <paramref name="p1"/> to <paramref name="p2"/>.</summary>
    public static Collider2D Capsule(Vector2 p1, Vector2 p2, float radius, float density = 1f)
    {
        var c = Make(ColliderShape2D.Capsule, density);
        c.Points[0] = p1;
        c.Points[1] = p2;
        c.Radius = radius;
        return c;
    }

    /// <summary>A box of the given half extents centred on the Body origin.</summary>
    public static Collider2D Box(float halfWidth, float halfHeight, float density = 1f) => Box(halfWidth, halfHeight, Vector2.Zero, 0f, density);

    /// <summary>A box of the given half extents, centred on <paramref name="center"/> and rotated by <paramref name="angle"/> radians.</summary>
    public static Collider2D Box(float halfWidth, float halfHeight, Vector2 center, float angle, float density = 1f)
    {
        var c = Make(ColliderShape2D.Polygon, density);
        var cos = MathF.Cos(angle);
        var sin = MathF.Sin(angle);
        Span<Vector2> corners = [new(-halfWidth, -halfHeight), new(halfWidth, -halfHeight), new(halfWidth, halfHeight), new(-halfWidth, halfHeight)];
        for (var i = 0; i < 4; i++)
        {
            c.Points[i] = new Vector2((cos * corners[i].X) - (sin * corners[i].Y) + center.X, (sin * corners[i].X) + (cos * corners[i].Y) + center.Y);
        }

        c.Count = 4;
        return c;
    }

    /// <summary>The convex hull of up to eight points, rounded by <paramref name="radius"/>.</summary>
    /// <exception cref="ArgumentOutOfRangeException">There are fewer than 3 or more than 8 points.</exception>
    public static Collider2D Polygon(ReadOnlySpan<Vector2> points, float radius = 0f, float density = 1f)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(points.Length, 3);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(points.Length, 8);
        var c = Make(ColliderShape2D.Polygon, density);
        for (var i = 0; i < points.Length; i++)
        {
            c.Points[i] = points[i];
        }

        c.Count = points.Length;
        c.Radius = radius;
        return c;
    }

    /// <summary>A line segment, for static or kinematic Bodies.</summary>
    public static Collider2D Segment(Vector2 p1, Vector2 p2)
    {
        var c = Make(ColliderShape2D.Segment, 0f);
        c.Points[0] = p1;
        c.Points[1] = p2;
        return c;
    }

    /// <summary>
    /// The links of a chain through <paramref name="points"/>, for static or kinematic Bodies: one <see cref="ColliderShape2D.ChainSegment"/> per edge,
    /// each knowing its neighbours so that bodies slide over the joins without catching. A loop joins the last point to the first; an open chain needs at least 4 points
    /// and ignores contacts at its two end points that face away from the chain.
    /// </summary>
    /// <param name="points">The chain's vertices in order. The chain is one-sided: it collides on the right of its direction of travel.</param>
    /// <param name="loop">True to close the chain.</param>
    /// <param name="links">Receives one Collider per link; its length must be <c>loop ? points.Length : points.Length - 3</c>.</param>
    /// <exception cref="ArgumentException">There are too few points, or <paramref name="links"/> has the wrong length.</exception>
    public static void Chain(ReadOnlySpan<Vector2> points, bool loop, Span<Collider2D> links)
    {
        var n = points.Length;
        var expected = loop ? n : n - 3;
        if (n < (loop ? 3 : 4) || links.Length != expected)
        {
            throw new ArgumentException($"A chain of {n} points ({(loop ? "loop" : "open")}) has {expected} links.", nameof(links));
        }

        for (var i = 0; i < expected; i++)
        {
            var c = Make(ColliderShape2D.ChainSegment, 0f);
            if (loop)
            {
                c.Points[0] = points[(i + n - 1) % n];
                c.Points[1] = points[i];
                c.Points[2] = points[(i + 1) % n];
                c.Points[3] = points[(i + 2) % n];
            }
            else
            {
                c.Points[0] = points[i];
                c.Points[1] = points[i + 1];
                c.Points[2] = points[i + 2];
                c.Points[3] = points[i + 3];
            }

            links[i] = c;
        }
    }

    private static Collider2D Make(ColliderShape2D shape, float density) => new()
    {
        Shape = shape,
        Density = density,
        Material = PhysicsMaterial.Default,
        Filter = CollisionFilter.Default,
    };
}
