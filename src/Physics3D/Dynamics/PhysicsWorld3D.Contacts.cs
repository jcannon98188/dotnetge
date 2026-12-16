using System;
using System.Collections.Generic;
using System.Numerics;
using DotNetGE.Physics;

namespace DotNetGE.Physics3D;

/// <summary>The impulses of a contact of the previous step, kept to start the next step from them.</summary>
internal sealed class CachedManifold
{
    public int Count;
    public readonly Vector3[] LocalA = new Vector3[Manifold3D.MaxPoints];
    public readonly Vector3[] LocalB = new Vector3[Manifold3D.MaxPoints];
    public readonly float[] Normal = new float[Manifold3D.MaxPoints];
    public readonly float[] Friction1 = new float[Manifold3D.MaxPoints];
    public readonly float[] Friction2 = new float[Manifold3D.MaxPoints];
}

internal sealed partial class PhysicsWorld3D
{
    /// <summary>Contact points closer than this to a point of the last step inherit its impulses: Jolt's mContactPointPreserveLambdaMaxDistSq is its square.</summary>
    private const float PreserveDistanceSq = 0.01f * 0.01f;

    private readonly List<ShapeInstance> _sorted = [];
    private readonly List<(ShapeInstance A, ShapeInstance B)> _pairs = [];
    private readonly List<ContactConstraint> _constraints = [];
    private readonly List<ContactConstraint> _constraintPool = [];
    private readonly Manifold3D _manifold = new();
    private readonly TriangleShape3D _triangle = new();
    private readonly List<int> _triangles = [];
    private Dictionary<PairKey, CachedManifold> _cache = [];
    private Dictionary<PairKey, CachedManifold> _nextCache = [];
    private readonly List<CachedManifold> _cachePool = [];
    private HashSet<(int A, int B, bool Sensor)> _touching = [];
    private HashSet<(int A, int B, bool Sensor)> _touchingNow = [];
    private readonly HashSet<(int A, int B)> _pairSet = [];
    private readonly HashSet<(int A, int B)> _processed = [];
    private readonly HashSet<(int A, int B)> _noCollide = [];
    private bool _noCollideDirty = true;
    private bool[] _done = [];
    private readonly List<(int A, int B, bool Sensor)> _ended = [];
    private readonly List<(int A, int B, bool Sensor)> _begun = [];

    public IReadOnlyList<ContactConstraint> Contacts => _constraints;

    private static bool Active(RigidBody b) => b.Type switch
    {
        BodyType.Dynamic => b.IsAwake,
        BodyType.Kinematic => b.LinearVelocity != Vector3.Zero || b.AngularVelocity != Vector3.Zero,
        _ => false,
    };

    private void FindContacts(float dt)
    {
        _constraints.Clear();
        _touchingNow.Clear();
        _pairs.Clear();
        _pairSet.Clear();
        _processed.Clear();
        if (_noCollideDirty)
        {
            _noCollide.Clear();
            foreach (var j in _joints)
            {
                if (!j.CollideConnected)
                {
                    _noCollide.Add(j.BodyA.Id < j.BodyB.Id ? (j.BodyA.Id, j.BodyB.Id) : (j.BodyB.Id, j.BodyA.Id));
                }
            }

            _noCollideDirty = false;
        }

        // Broad phase: a sweep along X over the shape bounds.
        _sorted.Clear();
        _sorted.AddRange(_shapes);
        _sorted.Sort(static (x, y) =>
        {
            var c = x.Bounds.Min.X.CompareTo(y.Bounds.Min.X);
            return c != 0 ? c : x.Id.CompareTo(y.Id);
        });
        for (var i = 0; i < _sorted.Count; i++)
        {
            var a = _sorted[i];
            for (var j = i + 1; j < _sorted.Count; j++)
            {
                var b = _sorted[j];
                if (b.Bounds.Min.X > a.Bounds.Max.X)
                {
                    break;
                }

                if (!a.Bounds.Overlaps(b.Bounds) || !Eligible(a, b))
                {
                    continue;
                }

                _pairs.Add(a.Id < b.Id ? (a, b) : (b, a));
            }
        }

        _pairs.Sort(static (x, y) =>
        {
            var c = x.A.Id.CompareTo(y.A.Id);
            return c != 0 ? c : x.B.Id.CompareTo(y.B.Id);
        });
        foreach (var p in _pairs)
        {
            _pairSet.Add((p.A.Id, p.B.Id));
        }

        // Narrow phase. A sleeping body that a moving one touches wakes up, and its own contacts then count too.
        if (_done.Length < _pairs.Count)
        {
            _done = new bool[_pairs.Count * 2];
        }

        var done = _done;
        Array.Clear(done, 0, _pairs.Count);
        bool again;
        do
        {
            again = false;
            for (var i = 0; i < _pairs.Count; i++)
            {
                if (done[i])
                {
                    continue;
                }

                var (a, b) = _pairs[i];
                if (!Active(a.Body) && !Active(b.Body))
                {
                    continue;
                }

                done[i] = true;
                _processed.Add((a.Id, b.Id));
                if (Collide(a, b))
                {
                    again = true;
                }
            }
        }
        while (again);

        // Constraints in a fixed order: by the shape pair, then the triangle.
        _constraints.Sort(static (x, y) =>
        {
            var c = x.Key.A.CompareTo(y.Key.A);
            if (c != 0)
            {
                return c;
            }

            c = x.Key.B.CompareTo(y.Key.B);
            return c != 0 ? c : x.Key.Sub.CompareTo(y.Key.Sub);
        });
    }

    private bool Eligible(ShapeInstance a, ShapeInstance b)
    {
        if (a.Body == b.Body)
        {
            return false;
        }

        if (_noCollide.Count > 0 && _noCollide.Contains(a.Body.Id < b.Body.Id ? (a.Body.Id, b.Body.Id) : (b.Body.Id, a.Body.Id)))
        {
            return false;
        }

        if (!a.Filter.ShouldCollide(b.Filter))
        {
            return false;
        }

        if (a.Sensor && b.Sensor)
        {
            return false;
        }

        if (a.Sensor || b.Sensor)
        {
            // A sensor sees anything that is not another sensor; it needs one of the two to move.
            return true;
        }

        // Non-dynamic bodies never collide with each other.
        return a.Body.IsDynamic || b.Body.IsDynamic;
    }

    /// <summary>Tests one shape pair and adds its contact. Returns true when it woke a sleeping body.</summary>
    private bool Collide(ShapeInstance first, ShapeInstance second)
    {
        var a = first;
        var b = second;
        if (!a.Body.IsDynamic && b.Body.IsDynamic)
        {
            (a, b) = (b, a);
        }

        if (a.Shape is MeshShape3D)
        {
            (a, b) = (b, a);
        }

        if (a.Sensor || b.Sensor)
        {
            return CollideSensor(a, b);
        }

        var xa = a.WorldTransform();
        var xb = b.WorldTransform();
        var woke = false;
        if (a.Shape is ConvexShape3D ca && b.Shape is ConvexShape3D cb)
        {
            if (Narrowphase.Collide(ca, xa, cb, xb, Settings.SpeculativeContactDistance, true, _manifold, Simd))
            {
                woke = AddConstraint(a, b, new PairKey(a.Id, b.Id, 0), _manifold);
            }
        }
        else if (a.Shape is ConvexShape3D convex && b.Shape is MeshShape3D mesh)
        {
            woke = CollideMesh(a, convex, xa, b, mesh, xb);
        }

        return woke;
    }

    private bool CollideSensor(ShapeInstance a, ShapeInstance b)
    {
        var xa = a.WorldTransform();
        var xb = b.WorldTransform();
        var hit = false;
        if (a.Shape is ConvexShape3D ca && b.Shape is ConvexShape3D cb)
        {
            hit = Narrowphase.Collide(ca, xa, cb, xb, 0f, false, _manifold, Simd) && _manifold.Depth >= 0f;
        }
        else if (a.Shape is ConvexShape3D c1 && b.Shape is MeshShape3D m1)
        {
            hit = OverlapsMesh(c1, xa, a.Bounds, m1, xb);
        }
        else if (a.Shape is MeshShape3D m2 && b.Shape is ConvexShape3D c2)
        {
            hit = OverlapsMesh(c2, xb, b.Bounds, m2, xa);
        }

        if (hit)
        {
            _touchingNow.Add((Math.Min(a.Id, b.Id), Math.Max(a.Id, b.Id), true));
        }

        return false;
    }

    private bool OverlapsMesh(ConvexShape3D convex, in Xf xc, in Aabb bounds, MeshShape3D mesh, in Xf xm)
    {
        QueryMesh(mesh, xm, bounds);
        foreach (var t in _triangles)
        {
            LoadTriangle(mesh, t);
            if (Narrowphase.Collide(convex, xc, _triangle, xm, 0f, false, _manifold, Simd) && _manifold.Depth >= 0f)
            {
                return true;
            }
        }

        return false;
    }

    private void QueryMesh(MeshShape3D mesh, in Xf xm, in Aabb worldBounds)
    {
        var inv = new Xf(-Jm.RotateInverse(xm.Q, xm.P), Jm.Conjugate(xm.Q));
        var local = worldBounds.Transformed(inv.P, inv.Q);
        _triangles.Clear();
        mesh.Query(local, _triangles, Simd);
        _triangles.Sort();
    }

    private void LoadTriangle(MeshShape3D mesh, int t) =>
        _triangle.Set(mesh.Vertices[mesh.Indices[3 * t]], mesh.Vertices[mesh.Indices[(3 * t) + 1]], mesh.Vertices[mesh.Indices[(3 * t) + 2]]);

    private bool CollideMesh(ShapeInstance a, ConvexShape3D convex, in Xf xa, ShapeInstance b, MeshShape3D mesh, in Xf xb)
    {
        QueryMesh(mesh, xb, a.Bounds);
        var woke = false;
        var triangles = _triangles.ToArray();
        foreach (var t in triangles)
        {
            LoadTriangle(mesh, t);
            if (!Narrowphase.Collide(convex, xa, _triangle, xb, Settings.SpeculativeContactDistance, true, _manifold, Simd))
            {
                continue;
            }

            if (!FixInternalEdge(mesh, t, xb, xa, convex))
            {
                continue;
            }

            woke |= AddConstraint(a, b, new PairKey(a.Id, b.Id, t), _manifold);
        }

        return woke;
    }

    /// <summary>
    /// A contact on an edge that is flat against the next triangle would push the body sideways (a "ghost" bump); Jolt ignores the contact normal there and uses the face
    /// normal. Returns false when the contact is not usable.
    /// </summary>
    private bool FixInternalEdge(MeshShape3D mesh, int t, in Xf xm, in Xf xc, ConvexShape3D convex)
    {
        var onTriangle = xm.ApplyInverse(_manifold.PointsB[0]);
        var a = _triangle.A;
        var b = _triangle.B;
        var c = _triangle.C;
        var face = mesh.TriangleNormal(t);
        var scale = MathF.Max(Jm.Length(b - a), MathF.Max(Jm.Length(c - b), Jm.Length(a - c)));
        var tolerance = 1e-3f * MathF.Max(scale, 1e-3f);
        for (var e = 0; e < 3; e++)
        {
            if (mesh.ActiveEdges[(3 * t) + e])
            {
                continue;
            }

            var p = e == 0 ? a : (e == 1 ? b : c);
            var q = e == 0 ? b : (e == 1 ? c : a);
            if (DistanceToSegment(onTriangle, p, q) > tolerance)
            {
                continue;
            }

            // The shape touches an inactive edge: only the face counts. It must be on the front of the triangle.
            var worldFace = xm.Rotate(face);
            var side = Jm.Dot(worldFace, (xc.P) - _manifold.PointsB[0]);
            if (side < 0f)
            {
                worldFace = -worldFace;
            }

            var normal = -worldFace;
            if (Jm.Dot(normal, _manifold.Normal) > 0.9999f)
            {
                return true;
            }

            // Re-measure along the face normal: the deepest point of the shape in that direction against the plane of the triangle, as if the edge were not there.
            var deepest = xc.Apply(convex.SupportFull(xc.RotateInverse(normal), Simd));
            var depth = Jm.Dot(deepest - _manifold.PointsB[0], normal);
            if (depth < -Settings.SpeculativeContactDistance)
            {
                return false;
            }

            _manifold.Normal = normal;
            _manifold.Depth = depth;
            _manifold.Count = 1;
            _manifold.PointsA[0] = deepest;
            _manifold.PointsB[0] = deepest - (normal * depth);
            return true;
        }

        return true;
    }

    private static float DistanceToSegment(Vector3 p, Vector3 a, Vector3 b)
    {
        var ab = b - a;
        var len2 = Jm.Dot(ab, ab);
        var t = len2 > 0f ? Jm.Clamp(Jm.Dot(p - a, ab) / len2, 0f, 1f) : 0f;
        return Jm.Length(p - (a + (ab * t)));
    }

    private bool AddConstraint(ShapeInstance a, ShapeInstance b, PairKey key, Manifold3D m)
    {
        if (m.Count == 0)
        {
            return false;
        }

        var bodyA = a.Body;
        var bodyB = b.Body;
        var woke = false;
        if (Active(bodyA) && bodyB.Type == BodyType.Dynamic && !bodyB.IsAwake)
        {
            Wake(bodyB);
            woke = true;
        }
        else if (Active(bodyB) && bodyA.Type == BodyType.Dynamic && !bodyA.IsAwake)
        {
            Wake(bodyA);
            woke = true;
        }

        var c = Rent();
        c.A = a;
        c.B = b;
        c.BodyA = bodyA;
        c.BodyB = bodyB;
        c.Key = key;
        c.Normal = m.Normal;
        c.Friction = MathF.Sqrt(a.Friction * b.Friction);
        c.Restitution = MathF.Max(a.Restitution, b.Restitution);
        c.Count = m.Count;
        _cache.TryGetValue(key, out var old);
        var used = 0;
        for (var i = 0; i < m.Count; i++)
        {
            ref var p = ref c.Points[i];
            p.LocalA = Jm.RotateInverse(bodyA.Rotation, m.PointsA[i] - bodyA.Position);
            p.LocalB = Jm.RotateInverse(bodyB.Rotation, m.PointsB[i] - bodyB.Position);
            p.Normal = default;
            p.Friction1 = default;
            p.Friction2 = default;
            if (old == null)
            {
                continue;
            }

            for (var k = 0; k < old.Count; k++)
            {
                if ((used & (1 << k)) != 0)
                {
                    continue;
                }

                if (Jm.LengthSq(old.LocalA[k] - p.LocalA) < PreserveDistanceSq && Jm.LengthSq(old.LocalB[k] - p.LocalB) < PreserveDistanceSq)
                {
                    p.Normal.TotalLambda = old.Normal[k];
                    p.Friction1.TotalLambda = old.Friction1[k];
                    p.Friction2.TotalLambda = old.Friction2[k];
                    used |= 1 << k;
                    break;
                }
            }
        }

        _constraints.Add(c);
        _touchingNow.Add((Math.Min(a.Id, b.Id), Math.Max(a.Id, b.Id), false));
        return woke;
    }

    private ContactConstraint Rent()
    {
        var index = _constraints.Count;
        while (_constraintPool.Count <= index)
        {
            _constraintPool.Add(new ContactConstraint());
        }

        return _constraintPool[index];
    }

    private void StoreContacts()
    {
        foreach (var c in _nextCache.Values)
        {
            _cachePool.Add(c);
        }

        _nextCache.Clear();
        foreach (var c in _constraints)
        {
            CachedManifold m;
            if (_cachePool.Count > 0)
            {
                m = _cachePool[^1];
                _cachePool.RemoveAt(_cachePool.Count - 1);
            }
            else
            {
                m = new CachedManifold();
            }

            m.Count = c.Count;
            for (var i = 0; i < c.Count; i++)
            {
                m.LocalA[i] = c.Points[i].LocalA;
                m.LocalB[i] = c.Points[i].LocalB;
                m.Normal[i] = c.Points[i].Normal.TotalLambda;
                m.Friction1[i] = c.Points[i].Friction1.TotalLambda;
                m.Friction2[i] = c.Points[i].Friction2.TotalLambda;
            }

            _nextCache[c.Key] = m;
        }

        // Contacts of pairs that were not looked at (both bodies at rest) are kept: they are still touching.
        foreach (var kv in _cache)
        {
            if (!_nextCache.ContainsKey(kv.Key) && !_processed.Contains(Norm(kv.Key.A, kv.Key.B)) && _pairSet.Contains(Norm(kv.Key.A, kv.Key.B)))
            {
                _nextCache[kv.Key] = kv.Value;
            }
        }

        (_cache, _nextCache) = (_nextCache, _cache);

        // Events, in the order of the shape pair.
        var ended = _ended;
        ended.Clear();
        foreach (var key in _touching)
        {
            if (!_touchingNow.Contains(key) && !(_pairSet.Contains((key.A, key.B)) && !_processed.Contains((key.A, key.B))))
            {
                ended.Add(key);
            }
        }

        var begun = _begun;
        begun.Clear();
        foreach (var key in _touchingNow)
        {
            if (!_touching.Contains(key))
            {
                begun.Add(key);
            }
        }

        begun.Sort(CompareKey);
        ended.Sort(CompareKey);
        foreach (var key in begun)
        {
            Events.Add(new WorldEvent(key.Sensor ? ContactEventKind.SensorEnter : ContactEventKind.BeginContact, _shapes[key.A], _shapes[key.B]));
        }

        foreach (var key in ended)
        {
            Events.Add(new WorldEvent(key.Sensor ? ContactEventKind.SensorExit : ContactEventKind.EndContact, _shapes[key.A], _shapes[key.B]));
        }

        foreach (var key in _touching)
        {
            if (!_touchingNow.Contains(key) && _pairSet.Contains((key.A, key.B)) && !_processed.Contains((key.A, key.B)))
            {
                _touchingNow.Add(key);
            }
        }

        (_touching, _touchingNow) = (_touchingNow, _touching);
    }

    /// <summary>Rewrites the shape ordinals in the contact cache and the touching set after shapes were removed (<paramref name="map"/> gives the new ordinal, or -1).</summary>
    private void RenumberContacts(int[] map)
    {
        var cache = new Dictionary<PairKey, CachedManifold>();
        foreach (var kv in _cache)
        {
            if (kv.Key.A < map.Length && kv.Key.B < map.Length && map[kv.Key.A] >= 0 && map[kv.Key.B] >= 0)
            {
                cache[new PairKey(map[kv.Key.A], map[kv.Key.B], kv.Key.Sub)] = kv.Value;
            }
        }

        _cache = cache;
        _nextCache.Clear();
        var touching = new HashSet<(int A, int B, bool Sensor)>();
        foreach (var key in _touching)
        {
            if (key.A < map.Length && key.B < map.Length && map[key.A] >= 0 && map[key.B] >= 0)
            {
                touching.Add((map[key.A], map[key.B], key.Sensor));
            }
        }

        _touching = touching;
    }

    private static (int, int) Norm(int a, int b) => a < b ? (a, b) : (b, a);

    private static int CompareKey((int A, int B, bool Sensor) x, (int A, int B, bool Sensor) y)
    {
        var c = x.A.CompareTo(y.A);
        if (c != 0)
        {
            return c;
        }

        c = x.B.CompareTo(y.B);
        return c != 0 ? c : x.Sensor.CompareTo(y.Sensor);
    }
}
