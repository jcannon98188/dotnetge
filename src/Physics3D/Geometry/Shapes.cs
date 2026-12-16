using System;
using System.Collections.Generic;
using System.Numerics;
using System.Runtime.Intrinsics;

namespace DotNetGE.Physics3D;

/// <summary>The kinds of shape the engine knows.</summary>
internal enum ShapeKind : byte
{
    Sphere,
    Box,
    Capsule,
    ConvexHull,
    TriangleMesh,
}

/// <summary>Mass, centre of mass and the inertia tensor about the centre of mass of a shape at a density.</summary>
internal struct MassProps
{
    public float Mass;
    public Vector3 Com;
    public M3 Inertia;
}

/// <summary>A shape in its own local space. The engine reads shapes only; they are shared by every Body that uses them.</summary>
internal abstract class Shape3D
{
    public ShapeKind Kind;

    /// <summary>The bounds in shape space.</summary>
    public Aabb LocalBounds;

    /// <summary>The radius of the largest sphere around the centre of mass inside the shape.</summary>
    public float InnerRadius;

    public abstract MassProps ComputeMass(float density);

    /// <summary>The centre of mass in shape space.</summary>
    public virtual Vector3 Com => Vector3.Zero;

    /// <summary>Casts the segment <c>origin + t * direction</c>, t in 0..1, at the shape in shape space.</summary>
    public abstract bool RayCast(Vector3 origin, Vector3 direction, out float fraction, out Vector3 normal);
}

/// <summary>A convex shape the GJK and EPA routines work on: a core support function plus a rounding radius.</summary>
internal abstract class ConvexShape3D : Shape3D
{
    /// <summary>Rounding radius added to the core (sphere and capsule).</summary>
    public virtual float Radius => 0f;

    /// <summary>The point of the core farthest along <paramref name="dir"/>, in shape space.</summary>
    public abstract Vector3 SupportCore(Vector3 dir, bool simd);

    /// <summary>
    /// The point of the whole shape (core plus rounding radius) farthest along the unit direction <paramref name=dir/>. Jolt measures overlapping shapes with this support, which
    /// for a box is the sharp box rather than the box rounded by its convex radius.
    /// </summary>
    public virtual Vector3 SupportFull(Vector3 dir, bool simd) => SupportCore(dir, simd) + (dir * Radius);

    /// <summary>
    /// The face of the shape's surface that faces <paramref name="dir"/>, counter clockwise about its outward normal: 0 points for a round shape, 2 for an edge, 3 or more for a
    /// polygon. Used to build contact manifolds.
    /// </summary>
    public abstract int SupportingFace(Vector3 dir, Span<Vector3> face);

    /// <summary>True when the core is a line segment (a capsule): the segment direction is then the only edge axis and the perpendicular directions matter for overlap tests.</summary>
    public virtual bool IsSegmentCore => false;

    /// <summary>The number of distinct face normals of the core.</summary>
    public virtual int FaceAxisCount => 0;

    /// <summary>The number of distinct edge directions of the core.</summary>
    public virtual int EdgeAxisCount => 0;

    /// <summary>Writes the local face normals of the core (<see cref="FaceAxisCount"/> of them).</summary>
    public virtual void FaceAxes(Span<Vector3> axes)
    {
    }

    /// <summary>Writes the local unit edge directions of the core (<see cref="EdgeAxisCount"/> of them).</summary>
    public virtual void EdgeAxes(Span<Vector3> axes)
    {
    }
}

internal sealed class SphereShape3D : ConvexShape3D
{
    private readonly float _radius;

    public SphereShape3D(float radius)
    {
        Kind = ShapeKind.Sphere;
        _radius = radius;
        LocalBounds = new Aabb(new Vector3(-radius), new Vector3(radius));
        InnerRadius = radius;
    }

    public override float Radius => _radius;

    public override Vector3 SupportCore(Vector3 dir, bool simd) => Vector3.Zero;

    public override int SupportingFace(Vector3 dir, Span<Vector3> face) => 0;

    public override MassProps ComputeMass(float density)
    {
        var m = (4f / 3f) * Jm.Pi * _radius * _radius * _radius * density;
        var i = 0.4f * m * _radius * _radius;
        return new MassProps { Mass = m, Inertia = new M3(new Vector3(i, 0, 0), new Vector3(0, i, 0), new Vector3(0, 0, i)) };
    }

    public override bool RayCast(Vector3 origin, Vector3 direction, out float fraction, out Vector3 normal)
    {
        var a = Jm.Dot(direction, direction);
        var b = 2f * Jm.Dot(origin, direction);
        var c = Jm.Dot(origin, origin) - (_radius * _radius);
        normal = Vector3.UnitY;
        fraction = 0f;
        if (c <= 0f)
        {
            normal = Jm.Normalize(origin);
            return true;
        }

        var disc = (b * b) - (4f * a * c);
        if (a == 0f || disc < 0f)
        {
            return false;
        }

        var t = (-b - MathF.Sqrt(disc)) / (2f * a);
        if (t < 0f || t > 1f)
        {
            return false;
        }

        fraction = t;
        normal = Jm.Normalize(origin + (direction * t));
        return true;
    }
}

internal sealed class BoxShape3D : ConvexShape3D
{
    /// <summary>Jolt's default convex radius: collision treats a box as its core, shrunk by this much, rounded back out by the same radius.</summary>
    public const float DefaultConvexRadius = 0.05f;

    public readonly Vector3 Half;
    private readonly float _radius;
    private readonly Vector3 _core;

    public BoxShape3D(Vector3 half)
    {
        Kind = ShapeKind.Box;
        Half = half;
        LocalBounds = new Aabb(-half, half);
        InnerRadius = MathF.Min(half.X, MathF.Min(half.Y, half.Z));
        _radius = MathF.Min(DefaultConvexRadius, InnerRadius);
        _core = half - new Vector3(_radius);
    }

    public override float Radius => _radius;

    public override Vector3 SupportCore(Vector3 dir, bool simd) => new(
        dir.X < 0f ? -_core.X : _core.X,
        dir.Y < 0f ? -_core.Y : _core.Y,
        dir.Z < 0f ? -_core.Z : _core.Z);

    public override Vector3 SupportFull(Vector3 dir, bool simd) => new(
        dir.X < 0f ? -Half.X : Half.X,
        dir.Y < 0f ? -Half.Y : Half.Y,
        dir.Z < 0f ? -Half.Z : Half.Z);

    public override int FaceAxisCount => 3;

    public override int EdgeAxisCount => 3;

    public override void FaceAxes(Span<Vector3> axes)
    {
        axes[0] = Vector3.UnitX;
        axes[1] = Vector3.UnitY;
        axes[2] = Vector3.UnitZ;
    }

    public override void EdgeAxes(Span<Vector3> axes) => FaceAxes(axes);

    public override int SupportingFace(Vector3 dir, Span<Vector3> face)
    {
        var ax = MathF.Abs(dir.X);
        var ay = MathF.Abs(dir.Y);
        var az = MathF.Abs(dir.Z);
        var axis = ax >= ay && ax >= az ? 0 : (ay >= az ? 1 : 2);
        var s = axis == 0 ? dir.X : (axis == 1 ? dir.Y : dir.Z);
        var negative = s < 0f;
        var u = (axis + 1) % 3;
        var v = (axis + 2) % 3;
        var hu = Component(Half, u);
        var hv = Component(Half, v);
        var hn = Component(Half, axis) * (negative ? -1f : 1f);
        Span<(float, float)> order = stackalloc (float, float)[4];
        if (!negative)
        {
            order[0] = (-hu, -hv);
            order[1] = (hu, -hv);
            order[2] = (hu, hv);
            order[3] = (-hu, hv);
        }
        else
        {
            order[0] = (-hu, -hv);
            order[1] = (-hu, hv);
            order[2] = (hu, hv);
            order[3] = (hu, -hv);
        }

        for (var i = 0; i < 4; i++)
        {
            var p = default(Vector3);
            Set(ref p, axis, hn);
            Set(ref p, u, order[i].Item1);
            Set(ref p, v, order[i].Item2);
            face[i] = p;
        }

        return 4;
    }

    private static float Component(Vector3 v, int i) => i == 0 ? v.X : (i == 1 ? v.Y : v.Z);

    private static void Set(ref Vector3 v, int i, float x)
    {
        if (i == 0)
        {
            v.X = x;
        }
        else if (i == 1)
        {
            v.Y = x;
        }
        else
        {
            v.Z = x;
        }
    }

    public override MassProps ComputeMass(float density)
    {
        var e = Half * 2f;
        var m = e.X * e.Y * e.Z * density;
        var k = m / 12f;
        return new MassProps
        {
            Mass = m,
            Inertia = new M3(new Vector3(k * ((e.Y * e.Y) + (e.Z * e.Z)), 0, 0), new Vector3(0, k * ((e.X * e.X) + (e.Z * e.Z)), 0), new Vector3(0, 0, k * ((e.X * e.X) + (e.Y * e.Y)))),
        };
    }

    public override bool RayCast(Vector3 origin, Vector3 direction, out float fraction, out Vector3 normal)
    {
        var tMin = 0f;
        var tMax = 1f;
        normal = Vector3.Zero;
        var inside = true;
        for (var i = 0; i < 3; i++)
        {
            var o = Component(origin, i);
            var d = Component(direction, i);
            var h = Component(Half, i);
            if (o < -h || o > h)
            {
                inside = false;
            }

            if (d == 0f)
            {
                if (o < -h || o > h)
                {
                    fraction = 0f;
                    return false;
                }

                continue;
            }

            var t1 = (-h - o) / d;
            var t2 = (h - o) / d;
            var sign = -1f;
            if (t1 > t2)
            {
                (t1, t2) = (t2, t1);
                sign = 1f;
            }

            if (t1 > tMin)
            {
                tMin = t1;
                normal = default;
                Set(ref normal, i, sign);
            }

            if (t2 < tMax)
            {
                tMax = t2;
            }

            if (tMin > tMax)
            {
                fraction = 0f;
                return false;
            }
        }

        fraction = tMin;
        if (inside)
        {
            normal = Vector3.UnitY;
            fraction = 0f;
        }

        return true;
    }
}

/// <summary>A capsule along the Y axis: a segment of half length <c>HalfHeight</c> rounded by <c>Radius</c>.</summary>
internal sealed class CapsuleShape3D : ConvexShape3D
{
    private const float ProjectionSlop = 0.02f;
    private readonly float _half;
    private readonly float _radius;

    public CapsuleShape3D(float halfHeight, float radius)
    {
        Kind = ShapeKind.Capsule;
        _half = halfHeight;
        _radius = radius;
        LocalBounds = new Aabb(new Vector3(-radius, -halfHeight - radius, -radius), new Vector3(radius, halfHeight + radius, radius));
        InnerRadius = radius;
    }

    public float HalfHeight => _half;

    public override float Radius => _radius;

    public override bool IsSegmentCore => true;

    public override int EdgeAxisCount => 1;

    public override void EdgeAxes(Span<Vector3> axes) => axes[0] = Vector3.UnitY;

    public override Vector3 SupportCore(Vector3 dir, bool simd) => new(0f, dir.Y < 0f ? -_half : _half, 0f);

    public override int SupportingFace(Vector3 dir, Span<Vector3> face)
    {
        var len = Jm.Length(dir);
        if (len == 0f || MathF.Abs(dir.Y) / len * _radius >= ProjectionSlop)
        {
            return 0;
        }

        var h = new Vector3(dir.X, 0f, dir.Z);
        var hl = Jm.Length(h);
        if (hl == 0f)
        {
            return 0;
        }

        h *= _radius / hl;
        // Counter clockwise about the outward direction h: the edge runs along Y; the order is by the sign of (h x Y)
        face[0] = new Vector3(h.X, -_half, h.Z);
        face[1] = new Vector3(h.X, _half, h.Z);
        return 2;
    }

    public override MassProps ComputeMass(float density)
    {
        var r = _radius;
        var cylinderMass = Jm.Pi * r * r * (2f * _half) * density;
        var hemiMass = (2f / 3f) * Jm.Pi * r * r * r * density;
        var iAxis = (0.5f * cylinderMass * r * r) + (2f * 0.4f * hemiMass * r * r);
        var l = 2f * _half;
        var iPerp = (cylinderMass * ((3f * r * r) + (l * l)) / 12f)
            + (2f * ((0.4f * hemiMass * r * r) - (hemiMass * (3f * r / 8f) * (3f * r / 8f)) + (hemiMass * (_half + (3f * r / 8f)) * (_half + (3f * r / 8f)))));
        return new MassProps { Mass = cylinderMass + (2f * hemiMass), Inertia = new M3(new Vector3(iPerp, 0, 0), new Vector3(0, iAxis, 0), new Vector3(0, 0, iPerp)) };
    }

    public override bool RayCast(Vector3 origin, Vector3 direction, out float fraction, out Vector3 normal)
    {
        var best = float.MaxValue;
        var bestNormal = Vector3.UnitY;
        // The cylinder
        var a = (direction.X * direction.X) + (direction.Z * direction.Z);
        var c0 = (origin.X * origin.X) + (origin.Z * origin.Z) - (_radius * _radius);
        if (c0 <= 0f && MathF.Abs(origin.Y) <= _half)
        {
            fraction = 0f;
            normal = Vector3.UnitY;
            return true;
        }

        if (a > 0f)
        {
            var b = 2f * ((origin.X * direction.X) + (origin.Z * direction.Z));
            var disc = (b * b) - (4f * a * c0);
            if (disc >= 0f)
            {
                var t = (-b - MathF.Sqrt(disc)) / (2f * a);
                if (t >= 0f && t <= 1f)
                {
                    var y = origin.Y + (direction.Y * t);
                    if (MathF.Abs(y) <= _half && t < best)
                    {
                        best = t;
                        bestNormal = Jm.Normalize(new Vector3(origin.X + (direction.X * t), 0f, origin.Z + (direction.Z * t)));
                    }
                }
            }
        }

        // The two end caps
        for (var s = -1; s <= 1; s += 2)
        {
            var centre = new Vector3(0f, s * _half, 0f);
            var sphere = new SphereShape3D(_radius);
            if (sphere.RayCast(origin - centre, direction, out var t, out var n) && t < best)
            {
                var y = (origin.Y + (direction.Y * t)) * s;
                if (y >= _half - 1e-6f || t == 0f)
                {
                    best = t;
                    bestNormal = n;
                }
            }
        }

        fraction = best;
        normal = bestNormal;
        return best <= 1f;
    }
}

/// <summary>One polygon face of a hull: outward unit normal, plane offset and the counter clockwise vertex indices.</summary>
internal struct HullFace
{
    public Vector3 Normal;
    public float Offset;
    public int[] Indices;
}

/// <summary>The baked form of a convex hull: vertices and polygon faces, with the vertices also laid out as structure of arrays for the SIMD support search.</summary>
internal sealed class HullData
{
    public Vector3[] Vertices = [];
    public HullFace[] Faces = [];
    public float[] Xs = [];
    public float[] Ys = [];
    public float[] Zs = [];

    /// <summary>Builds the hull of <paramref name="points"/>; fails when they do not span a volume.</summary>
    public static HullData Build(ReadOnlySpan<Vector3> points)
    {
        var data = HullBuilder.Build(points);
        var n = data.Vertices.Length;
        var padded = (n + 3) & ~3;
        data.Xs = new float[padded];
        data.Ys = new float[padded];
        data.Zs = new float[padded];
        for (var i = 0; i < padded; i++)
        {
            var v = data.Vertices[i < n ? i : n - 1];
            data.Xs[i] = v.X;
            data.Ys[i] = v.Y;
            data.Zs[i] = v.Z;
        }

        return data;
    }
}

internal sealed class HullShape3D : ConvexShape3D
{
    private readonly HullData _data;
    private readonly Vector3 _com;
    private readonly MassProps _unit;

    public HullShape3D(HullData data)
    {
        Kind = ShapeKind.ConvexHull;
        _data = data;
        var bounds = Aabb.Empty;
        foreach (var v in data.Vertices)
        {
            bounds.Encapsulate(v);
        }

        LocalBounds = bounds;
        _unit = HullMass.Compute(data, 1f);
        _com = _unit.Com;
        var inner = float.MaxValue;
        foreach (var f in data.Faces)
        {
            var d = f.Offset - Jm.Dot(f.Normal, _com);
            if (d < inner)
            {
                inner = d;
            }
        }

        InnerRadius = inner;
    }

    public HullData Data => _data;

    public override Vector3 Com => _com;

    public override int FaceAxisCount => _data.Faces.Length;

    public override int EdgeAxisCount => EdgeDirections().Length;

    public override void FaceAxes(Span<Vector3> axes)
    {
        for (var i = 0; i < _data.Faces.Length; i++)
        {
            axes[i] = _data.Faces[i].Normal;
        }
    }

    public override void EdgeAxes(Span<Vector3> axes)
    {
        var edges = EdgeDirections();
        for (var i = 0; i < edges.Length; i++)
        {
            axes[i] = edges[i];
        }
    }

    private Vector3[]? _edges;

    private Vector3[] EdgeDirections()
    {
        if (_edges != null)
        {
            return _edges;
        }

        var list = new List<Vector3>();
        foreach (var f in _data.Faces)
        {
            for (var k = 0; k < f.Indices.Length; k++)
            {
                var i = f.Indices[k];
                var j = f.Indices[(k + 1) % f.Indices.Length];
                if (i < j)
                {
                    list.Add(Jm.Normalize(_data.Vertices[j] - _data.Vertices[i]));
                }
            }
        }

        _edges = [.. list];
        return _edges;
    }

    public override Vector3 SupportCore(Vector3 dir, bool simd)
    {
        var xs = _data.Xs;
        var ys = _data.Ys;
        var zs = _data.Zs;
        var n = _data.Vertices.Length;
        var best = 0;
        var bestDot = (xs[0] * dir.X) + (ys[0] * dir.Y) + (zs[0] * dir.Z);
        if (simd && Vector128.IsHardwareAccelerated && n >= 8)
        {
            var dx = Vector128.Create(dir.X);
            var dy = Vector128.Create(dir.Y);
            var dz = Vector128.Create(dir.Z);
            for (var i = 0; i < xs.Length; i += 4)
            {
                var d = (Vector128.Create(xs[i], xs[i + 1], xs[i + 2], xs[i + 3]) * dx) + (Vector128.Create(ys[i], ys[i + 1], ys[i + 2], ys[i + 3]) * dy) + (Vector128.Create(zs[i], zs[i + 1], zs[i + 2], zs[i + 3]) * dz);
                // Lanes are examined in index order and only a strictly larger value wins, the same tie rule as the scalar loop.
                for (var lane = 0; lane < 4; lane++)
                {
                    var idx = i + lane;
                    if (idx < n && d.GetElement(lane) > bestDot)
                    {
                        bestDot = d.GetElement(lane);
                        best = idx;
                    }
                }
            }
        }
        else
        {
            for (var i = 1; i < n; i++)
            {
                var d = (xs[i] * dir.X) + (ys[i] * dir.Y) + (zs[i] * dir.Z);
                if (d > bestDot)
                {
                    bestDot = d;
                    best = i;
                }
            }
        }

        return _data.Vertices[best];
    }

    public override int SupportingFace(Vector3 dir, Span<Vector3> face)
    {
        var bestFace = -1;
        var bestDot = -float.MaxValue;
        for (var i = 0; i < _data.Faces.Length; i++)
        {
            var d = Jm.Dot(_data.Faces[i].Normal, dir);
            if (d > bestDot)
            {
                bestDot = d;
                bestFace = i;
            }
        }

        var idx = _data.Faces[bestFace].Indices;
        var count = Math.Min(idx.Length, face.Length);
        for (var i = 0; i < count; i++)
        {
            face[i] = _data.Vertices[idx[i]];
        }

        return count;
    }

    public override MassProps ComputeMass(float density)
    {
        var m = _unit;
        return new MassProps { Mass = m.Mass * density, Com = m.Com, Inertia = m.Inertia.Scaled(density) };
    }

    public override bool RayCast(Vector3 origin, Vector3 direction, out float fraction, out Vector3 normal)
    {
        var tMin = 0f;
        var tMax = 1f;
        normal = Vector3.Zero;
        var inside = true;
        foreach (var f in _data.Faces)
        {
            var dist = Jm.Dot(f.Normal, origin) - f.Offset;
            var denom = Jm.Dot(f.Normal, direction);
            if (dist > 0f)
            {
                inside = false;
            }

            if (denom == 0f)
            {
                if (dist > 0f)
                {
                    fraction = 0f;
                    return false;
                }

                continue;
            }

            var t = -dist / denom;
            if (denom < 0f)
            {
                if (t > tMin)
                {
                    tMin = t;
                    normal = f.Normal;
                }
            }
            else if (t < tMax)
            {
                tMax = t;
            }

            if (tMin > tMax)
            {
                fraction = 0f;
                return false;
            }
        }

        fraction = inside ? 0f : tMin;
        if (inside)
        {
            normal = Vector3.UnitY;
        }

        return true;
    }
}

/// <summary>Volume, centre of mass and inertia of a hull by summing tetrahedra from the vertex centroid.</summary>
internal static class HullMass
{
    public static MassProps Compute(HullData hull, float density)
    {
        var centroid = Vector3.Zero;
        foreach (var v in hull.Vertices)
        {
            centroid += v;
        }

        centroid /= hull.Vertices.Length;
        var volume = 0f;
        var com = Vector3.Zero;
        // Covariance integral of a tetrahedron with a vertex at the origin (relative to the centroid), summed, then moved to the centre of mass.
        var cov = M3.Zero;
        foreach (var f in hull.Faces)
        {
            for (var k = 1; k + 1 < f.Indices.Length; k++)
            {
                var a = hull.Vertices[f.Indices[0]] - centroid;
                var b = hull.Vertices[f.Indices[k]] - centroid;
                var c = hull.Vertices[f.Indices[k + 1]] - centroid;
                var vol = Jm.Dot(a, Jm.Cross(b, c)) / 6f;
                volume += vol;
                com += (a + b + c) * (vol * 0.25f);
                // The integral of x x^T over a tetrahedron is (vol/20) * (sum_i v_i v_i^T + (sum v)(sum v)^T); the fourth vertex is the origin.
                var s = a + b + c;
                cov += (Outer(a, a) + Outer(b, b) + Outer(c, c) + Outer(s, s)).Scaled(vol / 20f);
            }
        }

        com /= volume;
        cov = (cov + cov.Transposed()).Scaled(0.5f);
        // Covariance C about the centroid -> about the centre of mass: C - V * com * com^T
        cov -= Outer(com, com).Scaled(volume);
        var trace = cov.C0.X + cov.C1.Y + cov.C2.Z;
        var inertia = M3.Identity.Scaled(trace) - cov;
        return new MassProps { Mass = volume * density, Com = com + centroid, Inertia = inertia.Scaled(density) };
    }

    private static M3 Outer(Vector3 a, Vector3 b) => new(a * b.X, a * b.Y, a * b.Z);
}

/// <summary>A static triangle mesh: concave, never part of a dynamic Body.</summary>
internal sealed class MeshShape3D : Shape3D
{
    public readonly Vector3[] Vertices;
    public readonly int[] Indices;
    public readonly int TriangleCount;
    private readonly float[] _minX;
    private readonly float[] _minY;
    private readonly float[] _minZ;
    private readonly float[] _maxX;
    private readonly float[] _maxY;
    private readonly float[] _maxZ;

    /// <summary>Per triangle edge (3 per triangle): true when the edge is an outline or a crease, false when it is flat against its neighbour.</summary>
    public readonly bool[] ActiveEdges;

    public MeshShape3D(Vector3[] vertices, int[] indices)
    {
        Kind = ShapeKind.TriangleMesh;
        Vertices = vertices;
        Indices = indices;
        TriangleCount = indices.Length / 3;
        var padded = (TriangleCount + 3) & ~3;
        _minX = new float[padded];
        _minY = new float[padded];
        _minZ = new float[padded];
        _maxX = new float[padded];
        _maxY = new float[padded];
        _maxZ = new float[padded];
        var bounds = Aabb.Empty;
        for (var t = 0; t < padded; t++)
        {
            if (t >= TriangleCount)
            {
                _minX[t] = _minY[t] = _minZ[t] = float.MaxValue;
                _maxX[t] = _maxY[t] = _maxZ[t] = -float.MaxValue;
                continue;
            }

            var b = Aabb.Empty;
            for (var k = 0; k < 3; k++)
            {
                b.Encapsulate(vertices[indices[(3 * t) + k]]);
            }

            _minX[t] = b.Min.X;
            _minY[t] = b.Min.Y;
            _minZ[t] = b.Min.Z;
            _maxX[t] = b.Max.X;
            _maxY[t] = b.Max.Y;
            _maxZ[t] = b.Max.Z;
            bounds.Encapsulate(b.Min);
            bounds.Encapsulate(b.Max);
        }

        LocalBounds = bounds;
        InnerRadius = 0f;
        ActiveEdges = new bool[TriangleCount * 3];
        BuildEdges();
    }

    public override MassProps ComputeMass(float density) => default;

    public Vector3 TriangleNormal(int t)
    {
        var a = Vertices[Indices[3 * t]];
        var b = Vertices[Indices[(3 * t) + 1]];
        var c = Vertices[Indices[(3 * t) + 2]];
        return Jm.Normalize(Jm.Cross(b - a, c - a));
    }

    private void BuildEdges()
    {
        var map = new Dictionary<(int, int), int>();
        for (var t = 0; t < TriangleCount; t++)
        {
            for (var k = 0; k < 3; k++)
            {
                map[(Indices[(3 * t) + k], Indices[(3 * t) + ((k + 1) % 3)])] = (3 * t) + k;
            }
        }

        for (var t = 0; t < TriangleCount; t++)
        {
            var n = TriangleNormal(t);
            for (var k = 0; k < 3; k++)
            {
                var u = Indices[(3 * t) + k];
                var v = Indices[(3 * t) + ((k + 1) % 3)];
                if (!map.TryGetValue((v, u), out var other))
                {
                    ActiveEdges[(3 * t) + k] = true;
                    continue;
                }

                var n2 = TriangleNormal(other / 3);
                var cos = Jm.Dot(n, n2);
                // Flat when the neighbour is within 5 degrees; a fold that bends away (a ridge) or towards (a valley) is active either way.
                ActiveEdges[(3 * t) + k] = cos < 0.9961947f;
            }
        }
    }

    /// <summary>Appends the indices of the triangles whose bounds overlap <paramref name="box"/>, in index order; the SIMD path tests four triangles per step.</summary>
    public void Query(in Aabb box, List<int> result, bool simd)
    {
        var n = TriangleCount;
        if (simd && Vector128.IsHardwareAccelerated)
        {
            var bminX = Vector128.Create(box.Min.X);
            var bminY = Vector128.Create(box.Min.Y);
            var bminZ = Vector128.Create(box.Min.Z);
            var bmaxX = Vector128.Create(box.Max.X);
            var bmaxY = Vector128.Create(box.Max.Y);
            var bmaxZ = Vector128.Create(box.Max.Z);
            for (var i = 0; i < _minX.Length; i += 4)
            {
                var m = Vector128.LessThanOrEqual(Vector128.Create(_minX[i], _minX[i + 1], _minX[i + 2], _minX[i + 3]), bmaxX)
                    & Vector128.GreaterThanOrEqual(Vector128.Create(_maxX[i], _maxX[i + 1], _maxX[i + 2], _maxX[i + 3]), bminX)
                    & Vector128.LessThanOrEqual(Vector128.Create(_minY[i], _minY[i + 1], _minY[i + 2], _minY[i + 3]), bmaxY)
                    & Vector128.GreaterThanOrEqual(Vector128.Create(_maxY[i], _maxY[i + 1], _maxY[i + 2], _maxY[i + 3]), bminY)
                    & Vector128.LessThanOrEqual(Vector128.Create(_minZ[i], _minZ[i + 1], _minZ[i + 2], _minZ[i + 3]), bmaxZ)
                    & Vector128.GreaterThanOrEqual(Vector128.Create(_maxZ[i], _maxZ[i + 1], _maxZ[i + 2], _maxZ[i + 3]), bminZ);
                if (m == Vector128<float>.Zero)
                {
                    continue;
                }

                for (var lane = 0; lane < 4; lane++)
                {
                    if (m.GetElement(lane) != 0f && i + lane < n)
                    {
                        result.Add(i + lane);
                    }
                }
            }

            return;
        }

        for (var t = 0; t < n; t++)
        {
            if (_minX[t] <= box.Max.X && _maxX[t] >= box.Min.X && _minY[t] <= box.Max.Y && _maxY[t] >= box.Min.Y && _minZ[t] <= box.Max.Z && _maxZ[t] >= box.Min.Z)
            {
                result.Add(t);
            }
        }
    }

    public override bool RayCast(Vector3 origin, Vector3 direction, out float fraction, out Vector3 normal)
    {
        fraction = float.MaxValue;
        normal = Vector3.UnitY;
        var found = false;
        for (var t = 0; t < TriangleCount; t++)
        {
            var a = Vertices[Indices[3 * t]];
            var b = Vertices[Indices[(3 * t) + 1]];
            var c = Vertices[Indices[(3 * t) + 2]];
            var e1 = b - a;
            var e2 = c - a;
            var p = Jm.Cross(direction, e2);
            var det = Jm.Dot(e1, p);
            if (MathF.Abs(det) < 1e-12f)
            {
                continue;
            }

            var inv = 1f / det;
            var s = origin - a;
            var u = Jm.Dot(s, p) * inv;
            if (u < 0f || u > 1f)
            {
                continue;
            }

            var q = Jm.Cross(s, e1);
            var v = Jm.Dot(direction, q) * inv;
            if (v < 0f || u + v > 1f)
            {
                continue;
            }

            var tt = Jm.Dot(e2, q) * inv;
            if (tt >= 0f && tt <= 1f && tt < fraction)
            {
                fraction = tt;
                var n = Jm.Normalize(Jm.Cross(e1, e2));
                normal = Jm.Dot(n, direction) > 0f ? -n : n;
                found = true;
            }
        }

        return found;
    }
}

/// <summary>A single triangle as a convex shape, used for one narrow phase pair against a mesh triangle.</summary>
internal sealed class TriangleShape3D : ConvexShape3D
{
    public Vector3 A;
    public Vector3 B;
    public Vector3 C;

    public TriangleShape3D()
    {
        Kind = ShapeKind.ConvexHull;
    }

    public void Set(Vector3 a, Vector3 b, Vector3 c)
    {
        A = a;
        B = b;
        C = c;
    }

    public Vector3 Normal => Jm.Normalize(Jm.Cross(B - A, C - A));

    public override int FaceAxisCount => 1;

    public override int EdgeAxisCount => 3;

    public override void FaceAxes(Span<Vector3> axes) => axes[0] = Normal;

    public override void EdgeAxes(Span<Vector3> axes)
    {
        axes[0] = Jm.Normalize(B - A);
        axes[1] = Jm.Normalize(C - B);
        axes[2] = Jm.Normalize(A - C);
    }

    public override Vector3 SupportCore(Vector3 dir, bool simd)
    {
        var da = Jm.Dot(A, dir);
        var db = Jm.Dot(B, dir);
        var dc = Jm.Dot(C, dir);
        return da >= db && da >= dc ? A : (db >= dc ? B : C);
    }

    public override int SupportingFace(Vector3 dir, Span<Vector3> face)
    {
        if (Jm.Dot(Normal, dir) >= 0f)
        {
            face[0] = A;
            face[1] = B;
            face[2] = C;
        }
        else
        {
            face[0] = A;
            face[1] = C;
            face[2] = B;
        }

        return 3;
    }

    public override MassProps ComputeMass(float density) => default;

    public override bool RayCast(Vector3 origin, Vector3 direction, out float fraction, out Vector3 normal)
    {
        fraction = 0f;
        normal = Normal;
        return false;
    }
}
