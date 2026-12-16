using System;
using System.Collections.Generic;
using System.Numerics;

namespace DotNetGE.Physics3D;

/// <summary>
/// The convex hulls and triangle meshes a <see cref="Collider3D"/> refers to by handle (ADR 0019). Hulls and meshes are baked assets that the asset pipeline will deliver
/// by Asset Reference; until it does, a game registers the baked geometry here at start-up, in the same order on every machine so the handles agree (a handle is stored in
/// the Collider Component and travels in Snapshots). Registered geometry is immutable and shared by every Collider that names it.
/// </summary>
public static class CollisionAssets3D
{
    private static readonly object Gate = new();
    private static readonly List<Shape3D> Shapes = [];

    /// <summary>Bakes the convex hull of <paramref name="points"/> and returns its handle.</summary>
    /// <exception cref="ArgumentException">There are fewer than four points or they do not span a volume.</exception>
    public static int RegisterHull(ReadOnlySpan<Vector3> points)
    {
        var shape = new HullShape3D(HullData.Build(points));
        lock (Gate)
        {
            Shapes.Add(shape);
            return Shapes.Count;
        }
    }

    /// <summary>Registers a triangle mesh (three indices per triangle, counter clockwise seen from the front) and returns its handle.</summary>
    /// <exception cref="ArgumentException">There are no triangles, the index count is not a multiple of three, or an index is out of range.</exception>
    public static int RegisterMesh(ReadOnlySpan<Vector3> vertices, ReadOnlySpan<int> indices)
    {
        if (indices.Length == 0 || indices.Length % 3 != 0)
        {
            throw new ArgumentException("A mesh needs a multiple of three indices, and at least three.", nameof(indices));
        }

        foreach (var i in indices)
        {
            if ((uint)i >= (uint)vertices.Length)
            {
                throw new ArgumentException($"The mesh index {i} is outside the {vertices.Length} vertices.", nameof(indices));
            }
        }

        var shape = new MeshShape3D(vertices.ToArray(), indices.ToArray());
        lock (Gate)
        {
            Shapes.Add(shape);
            return Shapes.Count;
        }
    }

    internal static Shape3D? Find(int handle)
    {
        lock (Gate)
        {
            return handle >= 1 && handle <= Shapes.Count ? Shapes[handle - 1] : null;
        }
    }
}
