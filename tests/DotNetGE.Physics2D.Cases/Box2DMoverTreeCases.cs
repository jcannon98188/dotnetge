using System;
using System.Collections.Generic;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Physics2D.Cases;

/// <summary>Box2D v3.1.1 character mover plane solver and the dynamic AABB tree replayed against recorded Box2D outputs (ADR 0020).</summary>
public static class Box2DMoverTreeCases
{
    [Case(Name = "box2d-solve-planes")]
    public static void Plane_solver_and_velocity_clipping_match_the_recorded_Box2D_outputs()
    {
        var tol = Recordings.Tolerance("box2d-exact");
        var solves = 0;
        var clips = 0;
        var iterationsSeen = 0;
        foreach (var row in Recordings.Load("mover.txt"))
        {
            if (row.Tag == "solve")
            {
                var target = row.V();
                var count = row.I();
                var planes = new CollisionPlane[count];
                for (var i = 0; i < count; ++i)
                {
                    planes[i] = new CollisionPlane
                    {
                        Plane = new Plane { Normal = row.V(), Offset = row.F() },
                        PushLimit = row.F(),
                        ClipVelocity = false,
                    };
                    planes[i].ClipVelocity = row.B();
                }

                row.Marker(">");
                var expectedTranslation = row.V();
                var expectedIterations = row.I();
                var result = MoverFunctions.SolvePlanes(target, planes, count);
                Cmp.V(row, "translation", expectedTranslation, result.Translation, tol);
                Cmp.I(row, "iterations", expectedIterations, result.IterationCount);
                for (var i = 0; i < count; ++i)
                {
                    Cmp.F(row, "push" + i, row.F(), planes[i].Push, tol);
                }

                solves++;
                iterationsSeen += expectedIterations;
            }
            else
            {
                Assert.Equal("clip", row.Tag, row.Where);
                var vector = row.V();
                var count = row.I();
                var planes = new CollisionPlane[count];
                for (var i = 0; i < count; ++i)
                {
                    planes[i] = new CollisionPlane
                    {
                        Plane = new Plane { Normal = row.V(), Offset = row.F() },
                        PushLimit = row.F(),
                        ClipVelocity = row.B(),
                        Push = row.F(),
                    };
                }

                row.Marker(">");
                Cmp.V(row, "clipped", row.V(), MoverFunctions.ClipVector(vector, planes, count), tol);
                clips++;
            }
        }

        Assert.True(solves >= 800, "expected solver records, found " + solves);
        Assert.True(clips >= 400, "expected clip records, found " + clips);
        Assert.True(iterationsSeen > 800, "the corpus should need iterations, total " + iterationsSeen);
    }

    [Case(Name = "box2d-tree-structure")]
    public static void Tree_operations_proxy_ids_height_area_ratio_and_bounds_match_the_recorded_Box2D_outputs()
    {
        Replay(Check.Structure);
    }

    [Case(Name = "box2d-tree-query")]
    public static void Tree_AABB_queries_visit_the_recorded_proxies_in_the_recorded_order()
    {
        Replay(Check.Query);
    }

    [Case(Name = "box2d-tree-raycast")]
    public static void Tree_ray_casts_visit_and_clip_like_the_recorded_Box2D_outputs()
    {
        Replay(Check.Ray);
    }

    [Case(Name = "box2d-tree-shapecast")]
    public static void Tree_shape_casts_visit_and_clip_like_the_recorded_Box2D_outputs()
    {
        Replay(Check.ShapeCast);
    }

    private enum Check
    {
        Structure,
        Query,
        Ray,
        ShapeCast,
    }

    private struct QueryCallback : ITreeQueryCallback
    {
        public int Mode;
        public int Param;
        public List<int> Ids;

        public bool Callback(int proxyId, ulong userData)
        {
            Ids.Add(proxyId);
            if (Mode == 1)
            {
                return Ids.Count < Param;
            }

            return true;
        }
    }

    private struct CastCallback : ITreeRayCastCallback, ITreeShapeCastCallback
    {
        public int Mode;
        public List<int> Ids;
        public List<float> Fractions;

        public float Callback(in RayCastInput input, int proxyId, ulong userData)
        {
            Ids.Add(proxyId);
            Fractions.Add(input.MaxFraction);
            return Value(Mode, input.MaxFraction, userData);
        }

        public float Callback(in ShapeCastInput input, int proxyId, ulong userData)
        {
            Ids.Add(proxyId);
            Fractions.Add(input.MaxFraction);
            return Value(Mode, input.MaxFraction, userData);
        }

        private static float Value(int mode, float maxFraction, ulong userData)
        {
            switch (mode)
            {
                case 0:
                    return maxFraction;
                case 1:
                {
                    var k = (float)((userData % 8) + 1) / 8.0f;
                    return maxFraction * k;
                }

                case 2:
                    return userData % 5 == 0 ? 0.0f : maxFraction;
                default:
                    return -1.0f;
            }
        }
    }

    private static void Replay(Check check)
    {
        var tol = Recordings.Tolerance("box2d-exact");
        DynamicTree? tree = null;
        var queries = 0;
        var rays = 0;
        var shapeCasts = 0;
        var states = 0;
        var creates = 0;
        var visitedLeaves = 0;
        foreach (var row in Recordings.Load("tree.txt"))
        {
            switch (row.Tag)
            {
                case "scene":
                    tree?.Destroy();
                    tree = DynamicTree.Create();
                    break;

                case "create":
                {
                    var box = row.Box();
                    var category = row.U();
                    var userData = row.U();
                    row.Marker(">");
                    var id = tree!.CreateProxy(box, category, userData);
                    Cmp.I(row, "proxy id", row.I(), id);
                    creates++;
                    break;
                }

                case "move":
                {
                    var id = row.I();
                    tree!.MoveProxy(id, row.Box());
                    break;
                }

                case "enlarge":
                {
                    var id = row.I();
                    tree!.EnlargeProxy(id, row.Box());
                    break;
                }

                case "destroy":
                    tree!.DestroyProxy(row.I());
                    break;

                case "setcat":
                {
                    var id = row.I();
                    tree!.SetCategoryBits(id, row.U());
                    break;
                }

                case "rebuild":
                {
                    var full = row.B();
                    row.Marker(">");
                    var leaves = tree!.Rebuild(full);
                    Cmp.I(row, "rebuilt leaves", row.I(), leaves);
                    break;
                }

                case "state":
                {
                    var height = row.I();
                    var areaRatio = row.F();
                    var bounds = row.Box();
                    var proxyCount = row.I();
                    if (check == Check.Structure)
                    {
                        Cmp.I(row, "height", height, tree!.GetHeight());
                        Cmp.F(row, "area ratio", areaRatio, tree.GetAreaRatio(), tol);
                        Cmp.I(row, "proxy count", proxyCount, tree.ProxyCount);
                        if (proxyCount > 0)
                        {
                            Cmp.Box(row, "root bounds", bounds, tree.GetRootBounds(), tol);
                        }

                        tree.Validate();
                        states++;
                    }

                    break;
                }

                case "query":
                {
                    var box = row.Box();
                    var mask = row.U();
                    var mode = row.I();
                    var param = row.I();
                    row.Marker(">");
                    if (check != Check.Query)
                    {
                        break;
                    }

                    var callback = new QueryCallback { Mode = mode, Param = param, Ids = new List<int>() };
                    var stats = tree!.Query(box, mask, ref callback);
                    CompareVisits(row, stats, callback.Ids);
                    queries++;
                    visitedLeaves += stats.LeafVisits;
                    break;
                }

                case "ray":
                {
                    var input = new RayCastInput { Origin = row.V(), Translation = row.V(), MaxFraction = row.F() };
                    var mask = row.U();
                    var mode = row.I();
                    row.Marker(">");
                    if (check != Check.Ray)
                    {
                        break;
                    }

                    var callback = new CastCallback { Mode = mode, Ids = new List<int>(), Fractions = new List<float>() };
                    var stats = tree!.RayCast(input, mask, ref callback);
                    CompareCastVisits(row, stats, callback, tol);
                    rays++;
                    visitedLeaves += stats.LeafVisits;
                    break;
                }

                case "shapecast":
                {
                    var input = new ShapeCastInput { Proxy = row.Proxy(), Translation = row.V(), MaxFraction = row.F(), CanEncroach = row.B() };
                    var mask = row.U();
                    var mode = row.I();
                    row.Marker(">");
                    if (check != Check.ShapeCast)
                    {
                        break;
                    }

                    var callback = new CastCallback { Mode = mode, Ids = new List<int>(), Fractions = new List<float>() };
                    var stats = tree!.ShapeCast(input, mask, ref callback);
                    CompareCastVisits(row, stats, callback, tol);
                    shapeCasts++;
                    visitedLeaves += stats.LeafVisits;
                    break;
                }

                default:
                    Assert.Fail("Unknown tree record " + row.Where);
                    break;
            }
        }

        tree?.Destroy();
        Assert.True(creates >= 700, "expected many created proxies, found " + creates);
        switch (check)
        {
            case Check.Structure:
                Assert.True(states >= 30, "expected state records, found " + states);
                break;
            case Check.Query:
                Assert.True(queries >= 150 && visitedLeaves > 500, "expected queries visiting leaves, found " + queries + " queries, " + visitedLeaves + " leaves");
                break;
            case Check.Ray:
                Assert.True(rays >= 150 && visitedLeaves > 200, "expected ray casts visiting leaves, found " + rays + " rays, " + visitedLeaves + " leaves");
                break;
            default:
                Assert.True(shapeCasts >= 150 && visitedLeaves > 200, "expected shape casts visiting leaves, found " + shapeCasts + " casts, " + visitedLeaves + " leaves");
                break;
        }
    }

    private static void CompareVisits(Row row, TreeStats stats, List<int> ids)
    {
        var nodeVisits = row.I();
        var leafVisits = row.I();
        var count = row.I();
        Cmp.I(row, "node visits", nodeVisits, stats.NodeVisits);
        Cmp.I(row, "leaf visits", leafVisits, stats.LeafVisits);
        Cmp.I(row, "callback count", count, ids.Count);
        for (var i = 0; i < count && i < ids.Count; ++i)
        {
            Cmp.I(row, "visited proxy " + i, row.I(), ids[i]);
        }
    }

    private static void CompareCastVisits(Row row, TreeStats stats, CastCallback callback, float tol)
    {
        var nodeVisits = row.I();
        var leafVisits = row.I();
        var count = row.I();
        Cmp.I(row, "node visits", nodeVisits, stats.NodeVisits);
        Cmp.I(row, "leaf visits", leafVisits, stats.LeafVisits);
        Cmp.I(row, "callback count", count, callback.Ids.Count);
        for (var i = 0; i < count && i < callback.Ids.Count; ++i)
        {
            Cmp.I(row, "visited proxy " + i, row.I(), callback.Ids[i]);
            Cmp.F(row, "clipped max fraction " + i, row.F(), callback.Fractions[i], tol);
        }
    }
}
