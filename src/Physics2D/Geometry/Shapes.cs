// Derived from Box2D v3.1.1 (https://github.com/erincatto/box2d), Copyright (c) 2023 Erin Catto, MIT licence (see Box2D-LICENSE.txt).
// Port of the shape and cast types of include/box2d/collision.h.

using System.Runtime.CompilerServices;

namespace DotNetGE.Physics2D;

/// <summary>Up to B2_MAX_POLYGON_VERTICES (8) points stored inline, so shapes and proxies stay blittable value types with no heap arrays.</summary>
[InlineArray(Constants.MaxPolygonVertices)]
internal struct Vec2Array8
{
    private Vec2 _element0;
}

/// <summary>Two manifold points stored inline.</summary>
[InlineArray(2)]
internal struct ManifoldPointArray2
{
    private ManifoldPoint _element0;
}

/// <summary>Low level ray cast input data (b2RayCastInput).</summary>
internal struct RayCastInput
{
    public Vec2 Origin;
    public Vec2 Translation;
    public float MaxFraction;
}

/// <summary>A distance proxy used by GJK (b2ShapeProxy): a point cloud of 1 to 8 points and an external radius.</summary>
internal struct ShapeProxy
{
    public Vec2Array8 Points;
    public int Count;
    public float Radius;
}

/// <summary>Low level shape cast input in generic form (b2ShapeCastInput).</summary>
internal struct ShapeCastInput
{
    public ShapeProxy Proxy;
    public Vec2 Translation;
    public float MaxFraction;
    public bool CanEncroach;
}

/// <summary>Ray cast or shape cast output (b2CastOutput). A zero fraction and normal means initial overlap.</summary>
internal struct CastOutput
{
    public Vec2 Normal;
    public Vec2 Point;
    public float Fraction;
    public int Iterations;
    public bool Hit;
}

/// <summary>Mass data computed for a shape (b2MassData).</summary>
internal struct MassData
{
    public float Mass;
    public Vec2 Center;
    public float RotationalInertia;
}

/// <summary>A solid circle (b2Circle).</summary>
internal struct Circle
{
    public Vec2 Center;
    public float Radius;
}

/// <summary>A solid capsule (b2Capsule): two semicircles joined by a rectangle.</summary>
internal struct Capsule
{
    public Vec2 Center1;
    public Vec2 Center2;
    public float Radius;
}

/// <summary>A solid convex polygon (b2Polygon), interior to the left of each edge, at most 8 vertices.</summary>
internal struct Polygon
{
    public Vec2Array8 Vertices;
    public Vec2Array8 Normals;
    public Vec2 Centroid;
    public float Radius;
    public int Count;
}

/// <summary>A line segment with two-sided collision (b2Segment).</summary>
internal struct Segment
{
    public Vec2 Point1;
    public Vec2 Point2;
}

/// <summary>A line segment with one-sided collision (b2ChainSegment). Only collides on the right side.</summary>
internal struct ChainSegment
{
    public Vec2 Ghost1;
    public Segment Segment;
    public Vec2 Ghost2;
    public int ChainId;
}

/// <summary>A convex hull (b2Hull), used to create convex polygons.</summary>
internal struct Hull
{
    public Vec2Array8 Points;
    public int Count;
}

/// <summary>A collision plane between the mover and a convex shape (b2PlaneResult).</summary>
internal struct PlaneResult
{
    public Plane Plane;
    public Vec2 Point;
    public bool Hit;
}

/// <summary>A collision plane that can be fed to SolvePlanes (b2CollisionPlane).</summary>
internal struct CollisionPlane
{
    public Plane Plane;
    public float PushLimit;
    public float Push;
    public bool ClipVelocity;
}

/// <summary>Result returned by SolvePlanes (b2PlaneSolverResult).</summary>
internal struct PlaneSolverResult
{
    public Vec2 Translation;
    public int IterationCount;
}
