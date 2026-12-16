using System;
using System.Collections.Generic;
using System.Numerics;

namespace DotNetGE.Physics3D;

/// <summary>
/// Builds the convex hull of a point cloud (the bake step of a hull asset, ADR 0019): an incremental hull that always adds the point farthest outside the current hull, then merges
/// coplanar triangles into polygon faces and drops the points that are not corners. Deterministic: ties go to the lower index.
/// </summary>
internal static class HullBuilder
{
    private sealed class Tri
    {
        public int A;
        public int B;
        public int C;
        public Vector3 N;
        public float D;
        public bool Dead;
    }

    public static HullData Build(ReadOnlySpan<Vector3> input)
    {
        if (input.Length < 4)
        {
            throw new ArgumentException("A convex hull needs at least 4 points.", nameof(input));
        }

        var pts = input.ToArray();
        var scale = 0f;
        foreach (var p in pts)
        {
            scale = MathF.Max(scale, MathF.Max(MathF.Abs(p.X), MathF.Max(MathF.Abs(p.Y), MathF.Abs(p.Z))));
        }

        var eps = MathF.Max(scale, 1e-3f) * 1e-5f;
        var tris = new List<Tri>();
        SeedTetrahedron(pts, eps, tris);

        var used = new bool[pts.Length];
        foreach (var t in tris)
        {
            used[t.A] = used[t.B] = used[t.C] = true;
        }

        while (true)
        {
            var best = -1;
            var bestDist = eps;
            for (var i = 0; i < pts.Length; i++)
            {
                if (used[i])
                {
                    continue;
                }

                var worst = 0f;
                foreach (var t in tris)
                {
                    if (!t.Dead)
                    {
                        var d = Jm.Dot(t.N, pts[i]) - t.D;
                        if (d > worst)
                        {
                            worst = d;
                        }
                    }
                }

                if (worst > bestDist)
                {
                    bestDist = worst;
                    best = i;
                }
            }

            if (best < 0)
            {
                break;
            }

            AddPoint(pts, best, eps, tris);
            used[best] = true;
        }

        tris.RemoveAll(static t => t.Dead);
        return Merge(pts, tris);
    }

    private static void SeedTetrahedron(Vector3[] pts, float eps, List<Tri> tris)
    {
        int i0 = 0;
        int i1 = 0;
        for (var i = 1; i < pts.Length; i++)
        {
            if (pts[i].X < pts[i0].X)
            {
                i0 = i;
            }

            if (pts[i].X > pts[i1].X)
            {
                i1 = i;
            }
        }

        if (i0 == i1)
        {
            i1 = (i0 + 1) % pts.Length;
        }

        var i2 = -1;
        var best = -1f;
        var axis = pts[i1] - pts[i0];
        for (var i = 0; i < pts.Length; i++)
        {
            var d = Jm.LengthSq(Jm.Cross(axis, pts[i] - pts[i0]));
            if (d > best)
            {
                best = d;
                i2 = i;
            }
        }

        var normal = Jm.Cross(pts[i1] - pts[i0], pts[i2] - pts[i0]);
        var i3 = -1;
        best = -1f;
        for (var i = 0; i < pts.Length; i++)
        {
            var d = MathF.Abs(Jm.Dot(normal, pts[i] - pts[i0]));
            if (d > best)
            {
                best = d;
                i3 = i;
            }
        }

        var volume = Jm.Dot(normal, pts[i3] - pts[i0]);
        if (!(MathF.Abs(volume) > eps * eps * 4f) || i2 < 0 || i3 < 0)
        {
            throw new ArgumentException("The points do not span a volume, so they have no convex hull.", nameof(pts));
        }

        if (volume > 0f)
        {
            (i1, i2) = (i2, i1);
        }

        // Faces face away from the opposite vertex.
        tris.Add(Make(pts, i0, i1, i2));
        tris.Add(Make(pts, i0, i3, i1));
        tris.Add(Make(pts, i1, i3, i2));
        tris.Add(Make(pts, i2, i3, i0));
        var centroid = (pts[i0] + pts[i1] + pts[i2] + pts[i3]) * 0.25f;
        foreach (var t in tris)
        {
            if (Jm.Dot(t.N, centroid) - t.D > 0f)
            {
                (t.B, t.C) = (t.C, t.B);
                t.N = -t.N;
                t.D = -t.D;
            }
        }
    }

    private static Tri Make(Vector3[] pts, int a, int b, int c)
    {
        var n = Jm.Normalize(Jm.Cross(pts[b] - pts[a], pts[c] - pts[a]));
        return new Tri { A = a, B = b, C = c, N = n, D = Jm.Dot(n, pts[a]) };
    }

    private static void AddPoint(Vector3[] pts, int p, float eps, List<Tri> tris)
    {
        var visible = new List<Tri>();
        foreach (var t in tris)
        {
            if (!t.Dead && Jm.Dot(t.N, pts[p]) - t.D > eps * 0.5f)
            {
                visible.Add(t);
            }
        }

        var edges = new HashSet<(int, int)>();
        foreach (var t in visible)
        {
            edges.Add((t.A, t.B));
            edges.Add((t.B, t.C));
            edges.Add((t.C, t.A));
        }

        foreach (var t in visible)
        {
            t.Dead = true;
        }

        var horizon = new List<(int, int)>();
        foreach (var e in edges)
        {
            if (!edges.Contains((e.Item2, e.Item1)))
            {
                horizon.Add(e);
            }
        }

        horizon.Sort(static (x, y) => x.Item1 != y.Item1 ? x.Item1.CompareTo(y.Item1) : x.Item2.CompareTo(y.Item2));
        foreach (var e in horizon)
        {
            tris.Add(Make(pts, e.Item1, e.Item2, p));
        }
    }

    private static HullData Merge(Vector3[] pts, List<Tri> tris)
    {
        var group = new int[tris.Count];
        Array.Fill(group, -1);
        var groups = 0;
        for (var i = 0; i < tris.Count; i++)
        {
            if (group[i] >= 0)
            {
                continue;
            }

            group[i] = groups;
            var stack = new Stack<int>();
            stack.Push(i);
            while (stack.Count > 0)
            {
                var a = stack.Pop();
                for (var j = 0; j < tris.Count; j++)
                {
                    if (group[j] < 0 && Jm.Dot(tris[a].N, tris[j].N) > 0.99999f && MathF.Abs(tris[a].D - tris[j].D) < 1e-4f && Shares(tris[a], tris[j]))
                    {
                        group[j] = groups;
                        stack.Push(j);
                    }
                }
            }

            groups++;
        }

        var remap = new Dictionary<int, int>();
        var vertices = new List<Vector3>();
        var faces = new List<HullFace>();
        for (var g = 0; g < groups; g++)
        {
            var next = new Dictionary<int, int>();
            var edges = new HashSet<(int, int)>();
            var normal = Vector3.Zero;
            var offset = 0f;
            var count = 0;
            for (var i = 0; i < tris.Count; i++)
            {
                if (group[i] != g)
                {
                    continue;
                }

                var t = tris[i];
                normal += t.N;
                offset += t.D;
                count++;
                edges.Add((t.A, t.B));
                edges.Add((t.B, t.C));
                edges.Add((t.C, t.A));
            }

            foreach (var e in edges)
            {
                if (!edges.Contains((e.Item2, e.Item1)))
                {
                    next[e.Item1] = e.Item2;
                }
            }

            var start = int.MaxValue;
            foreach (var k in next.Keys)
            {
                start = Math.Min(start, k);
            }

            var loop = new List<int>();
            var v = start;
            do
            {
                loop.Add(v);
                v = next[v];
            }
            while (v != start && loop.Count <= pts.Length);

            // Drop vertices that lie on a straight edge of the polygon.
            for (var k = 0; k < loop.Count && loop.Count > 3;)
            {
                var a = pts[loop[(k + loop.Count - 1) % loop.Count]];
                var b = pts[loop[k]];
                var c = pts[loop[(k + 1) % loop.Count]];
                if (Jm.LengthSq(Jm.Cross(b - a, c - a)) < 1e-10f * MathF.Max(1f, Jm.LengthSq(c - a)))
                {
                    loop.RemoveAt(k);
                }
                else
                {
                    k++;
                }
            }

            var indices = new int[loop.Count];
            for (var k = 0; k < loop.Count; k++)
            {
                if (!remap.TryGetValue(loop[k], out var mapped))
                {
                    mapped = vertices.Count;
                    remap[loop[k]] = mapped;
                    vertices.Add(pts[loop[k]]);
                }

                indices[k] = mapped;
            }

            var n = Jm.Normalize(normal);
            faces.Add(new HullFace { Normal = n, Offset = offset / count, Indices = indices });
        }

        return new HullData { Vertices = [.. vertices], Faces = [.. faces] };
    }

    private static bool Shares(Tri a, Tri b)
    {
        Span<int> av = [a.A, a.B, a.C];
        var common = 0;
        foreach (var x in av)
        {
            if (x == b.A || x == b.B || x == b.C)
            {
                common++;
            }
        }

        return common >= 2;
    }
}
