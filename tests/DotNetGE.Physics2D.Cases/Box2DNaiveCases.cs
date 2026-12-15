using System;
using System.Collections.Generic;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Physics2D.Cases;

/// <summary>
/// Naive reference implementations checked against the port: the dynamic tree against brute force over seeded random scenes, polygon mass against
/// numeric integration, and convex hull invariants. They share no code with the port and do not depend on the recorded Box2D outputs, so they catch
/// a mistake in the recordings or the harness as well as one in the port. Each Case draws its inputs from <see cref="CaseSeed.Use"/>, so a failure
/// reproduces from the seed the runner prints.
/// </summary>
public static class Box2DNaiveCases
{
    private const int SceneCount = 5;
    private const int OperationsPerScene = 260;
    private const int CheckpointEvery = 26;

    // The smallest fraction a callback returns when the origin starts inside a box: zero would terminate the cast.
    private const double MinFraction = 1e-6;

    [Case(Name = "box2d-naive-tree-query")]
    public static void Tree_AABB_queries_return_exactly_the_brute_force_overlaps()
    {
        var rng = new SeededRandom(CaseSeed.Use());
        var queries = 0;
        var found = 0;
        for (var scene = 0; scene < SceneCount; ++scene)
        {
            var world = new Scene();
            for (var op = 1; op <= OperationsPerScene; ++op)
            {
                world.Mutate(ref rng);
                if (op % CheckpointEvery != 0)
                {
                    continue;
                }

                world.CheckBookkeeping("scene " + scene + " operation " + op);
                for (var q = 0; q < 14; ++q)
                {
                    var box = RandomQueryBox(ref rng);
                    var mask = RandomMask(ref rng);
                    var callback = new QueryCollector { Ids = new List<int>() };
                    world.Tree.Query(box, mask, ref callback);

                    var expected = new List<int>();
                    foreach (var entry in world.Entries)
                    {
                        if (MathFunctions.AabbOverlaps(entry.Box, box) && (entry.Category & mask) != 0)
                        {
                            expected.Add(entry.Id);
                        }
                    }

                    callback.Ids.Sort();
                    expected.Sort();
                    var where = "scene " + scene + " operation " + op + " query " + q;
                    Assert.Equal(expected.Count, callback.Ids.Count, where + ": number of proxies found");
                    for (var i = 0; i < expected.Count; ++i)
                    {
                        Assert.Equal(expected[i], callback.Ids[i], where + ": proxy " + i);
                    }

                    queries++;
                    found += expected.Count;
                }
            }

            world.Tree.Destroy();
        }

        Assert.True(queries >= 600, "expected many queries, ran " + queries);
        Assert.True(found > 400, "the queries should find proxies, found " + found);
    }

    [Case(Name = "box2d-naive-tree-raycast")]
    public static void Tree_ray_casts_visit_at_least_the_proxies_a_ray_hits_and_find_the_closest()
    {
        var rng = new SeededRandom(CaseSeed.Use());
        var tally = new Tally();
        for (var scene = 0; scene < SceneCount; ++scene)
        {
            var world = new Scene();
            for (var op = 1; op <= OperationsPerScene; ++op)
            {
                world.Mutate(ref rng);
                if (op % CheckpointEvery != 0)
                {
                    continue;
                }

                world.Tree.Validate();
                for (var r = 0; r < 14; ++r)
                {
                    var origin = new Vec2(Coord(ref rng, -25.0f, 25.0f), Coord(ref rng, -25.0f, 25.0f));
                    var angle = rng.NextDouble() * (2.0 * Math.PI);
                    var length = 3.0 + rng.NextDouble() * 42.0;
                    var translation = new Vec2((float)(Math.Cos(angle) * length), (float)(Math.Sin(angle) * length));
                    var maxFraction = rng.NextInt(3) == 0 ? 0.5f : 1.0f;
                    var mask = RandomMask(ref rng);
                    var input = new RayCastInput { Origin = origin, Translation = translation, MaxFraction = maxFraction };
                    var cast = new CastQuery
                    {
                        LowX = origin.X,
                        LowY = origin.Y,
                        HighX = origin.X,
                        HighY = origin.Y,
                        Dx = translation.X,
                        Dy = translation.Y,
                        MaxFraction = maxFraction,
                        Mask = mask,
                        Where = "scene " + scene + " operation " + op + " ray " + r,
                    };

                    var visit = new CastProbe { Tree = world.Tree, Ids = new List<int>(), Closest = false };
                    world.Tree.RayCast(input, mask, ref visit);
                    cast.VerifyVisits(world, visit.Ids, tally);

                    var closest = CastProbe.ForClosest(world.Tree, cast);
                    world.Tree.RayCast(input, mask, ref closest);
                    cast.VerifyClosest(world, closest.Best, tally);
                }
            }

            world.Tree.Destroy();
        }

        tally.AssertNotVacuous("ray");
    }

    [Case(Name = "box2d-naive-tree-shapecast")]
    public static void Tree_shape_casts_visit_at_least_the_proxies_the_swept_shape_hits_and_find_the_closest()
    {
        var rng = new SeededRandom(CaseSeed.Use());
        var tally = new Tally();
        for (var scene = 0; scene < SceneCount; ++scene)
        {
            var world = new Scene();
            for (var op = 1; op <= OperationsPerScene; ++op)
            {
                world.Mutate(ref rng);
                if (op % CheckpointEvery != 0)
                {
                    continue;
                }

                world.Tree.Validate();
                for (var c = 0; c < 12; ++c)
                {
                    var shift = new Vec2(Coord(ref rng, -22.0f, 22.0f), Coord(ref rng, -22.0f, 22.0f));
                    var proxy = new ShapeProxy { Count = 1 + rng.NextInt(4), Radius = rng.NextInt(3) == 0 ? 0.0f : Coord(ref rng, 0.02f, 0.3f) };
                    var lowX = double.PositiveInfinity;
                    var lowY = double.PositiveInfinity;
                    var highX = double.NegativeInfinity;
                    var highY = double.NegativeInfinity;
                    for (var i = 0; i < proxy.Count; ++i)
                    {
                        var point = new Vec2(shift.X + Coord(ref rng, -0.6f, 0.6f), shift.Y + Coord(ref rng, -0.6f, 0.6f));
                        proxy.Points[i] = point;
                        lowX = Math.Min(lowX, point.X);
                        lowY = Math.Min(lowY, point.Y);
                        highX = Math.Max(highX, point.X);
                        highY = Math.Max(highY, point.Y);
                    }

                    var angle = rng.NextDouble() * (2.0 * Math.PI);
                    var length = 3.0 + rng.NextDouble() * 30.0;
                    var translation = new Vec2((float)(Math.Cos(angle) * length), (float)(Math.Sin(angle) * length));
                    var maxFraction = rng.NextInt(3) == 0 ? 0.5f : 1.0f;
                    var mask = RandomMask(ref rng);
                    var input = new ShapeCastInput { Proxy = proxy, Translation = translation, MaxFraction = maxFraction, CanEncroach = false };
                    var cast = new CastQuery
                    {
                        LowX = lowX - proxy.Radius,
                        LowY = lowY - proxy.Radius,
                        HighX = highX + proxy.Radius,
                        HighY = highY + proxy.Radius,
                        Dx = translation.X,
                        Dy = translation.Y,
                        MaxFraction = maxFraction,
                        Mask = mask,
                        Where = "scene " + scene + " operation " + op + " shape cast " + c,
                    };

                    var visit = new CastProbe { Tree = world.Tree, Ids = new List<int>(), Closest = false };
                    world.Tree.ShapeCast(input, mask, ref visit);
                    cast.VerifyVisits(world, visit.Ids, tally);

                    var closest = CastProbe.ForClosest(world.Tree, cast);
                    world.Tree.ShapeCast(input, mask, ref closest);
                    cast.VerifyClosest(world, closest.Best, tally);
                }
            }

            world.Tree.Destroy();
        }

        tally.AssertNotVacuous("shape cast");
    }

    [Case(Name = "box2d-naive-polygon-mass")]
    public static void Polygon_mass_matches_numeric_integration_of_the_polygon()
    {
        var tolerance = Recordings.Tolerance("naive-integration-relative");
        var rng = new SeededRandom(CaseSeed.Use());
        var verified = 0;
        for (var attempt = 0; attempt < 400 && verified < 40; ++attempt)
        {
            var count = 3 + rng.NextInt(6);
            var offset = new Vec2(Coord(ref rng, -5.0f, 5.0f), Coord(ref rng, -5.0f, 5.0f));
            var points = new Vec2[count];
            for (var i = 0; i < count; ++i)
            {
                points[i] = new Vec2(offset.X + Coord(ref rng, -2.0f, 2.0f), offset.Y + Coord(ref rng, -2.0f, 2.0f));
            }

            var hull = HullFunctions.ComputeHull(points, count);
            if (hull.Count < 3)
            {
                continue;
            }

            var polygon = GeometryFunctions.MakePolygon(hull, 0.0f);
            var density = 0.5f + Coord(ref rng, 0.0f, 2.0f);
            var mass = GeometryFunctions.ComputePolygonMass(polygon, density);

            // Midpoint rule over 4000 horizontal strips. Inside a strip the polygon is the interval between its left and right edge crossings, and the
            // integrals over that interval are exact, so only the vertical direction is approximated.
            const int strips = 4000;
            var minY = double.PositiveInfinity;
            var maxY = double.NegativeInfinity;
            var minX = double.PositiveInfinity;
            var maxX = double.NegativeInfinity;
            for (var i = 0; i < polygon.Count; ++i)
            {
                minY = Math.Min(minY, polygon.Vertices[i].Y);
                maxY = Math.Max(maxY, polygon.Vertices[i].Y);
                minX = Math.Min(minX, polygon.Vertices[i].X);
                maxX = Math.Max(maxX, polygon.Vertices[i].X);
            }

            var step = (maxY - minY) / strips;
            double area = 0.0, moment1X = 0.0, moment1Y = 0.0, moment2 = 0.0;
            for (var j = 0; j < strips; ++j)
            {
                var y = minY + (j + 0.5) * step;
                var left = double.PositiveInfinity;
                var right = double.NegativeInfinity;
                for (var i = 0; i < polygon.Count; ++i)
                {
                    var a = polygon.Vertices[i];
                    var b = polygon.Vertices[(i + 1) % polygon.Count];
                    if ((a.Y <= y && y < b.Y) || (b.Y <= y && y < a.Y))
                    {
                        var x = a.X + (y - a.Y) * ((double)b.X - a.X) / ((double)b.Y - a.Y);
                        left = Math.Min(left, x);
                        right = Math.Max(right, x);
                    }
                }

                if (right > left)
                {
                    var width = right - left;
                    area += width * step;
                    moment1X += 0.5 * (right * right - left * left) * step;
                    moment1Y += y * width * step;
                    moment2 += ((right * right * right - left * left * left) / 3.0 + y * y * width) * step;
                }
            }

            if (area < 0.3)
            {
                continue;
            }

            var diagonal = Math.Sqrt((maxX - minX) * (maxX - minX) + (maxY - minY) * (maxY - minY));
            var where = "polygon " + verified + " (" + polygon.Count + " vertices, area " + area.ToString("R", System.Globalization.CultureInfo.InvariantCulture) + ")";
            AssertRelative(density * area, mass.Mass, tolerance, where + " mass");
            AssertRelative(density * moment2, mass.RotationalInertia, tolerance, where + " rotational inertia about the origin");
            Assert.True(Math.Abs(moment1X / area - mass.Center.X) <= tolerance * diagonal, where + " centroid x expected " + moment1X / area + " but was " + mass.Center.X);
            Assert.True(Math.Abs(moment1Y / area - mass.Center.Y) <= tolerance * diagonal, where + " centroid y expected " + moment1Y / area + " but was " + mass.Center.Y);
            verified++;
        }

        Assert.True(verified >= 30, "expected many polygons to integrate, got " + verified);
    }

    [Case(Name = "box2d-naive-hull-properties")]
    public static void Convex_hulls_are_convex_counter_clockwise_subsets_that_contain_every_input_point()
    {
        var containment = Recordings.Tolerance("hull-containment-m");
        var rng = new SeededRandom(CaseSeed.Use());
        var points = new Vec2[16];
        var nonEmpty = 0;
        var rejected = 0;
        var welded = 0;
        var degenerate = 0;
        for (var iteration = 0; iteration < 600; ++iteration)
        {
            var kind = iteration % 4;
            var count = 3 + rng.NextInt(6);
            switch (kind)
            {
                case 0:
                    for (var i = 0; i < count; ++i)
                    {
                        points[i] = new Vec2(Coord(ref rng, -3.0f, 3.0f), Coord(ref rng, -3.0f, 3.0f));
                    }

                    break;

                case 1:
                {
                    // Clusters of points closer together than the welding distance, around bases that are far apart.
                    var bases = 3 + rng.NextInt(2);
                    var start = rng.NextDouble() * Math.PI;
                    for (var i = 0; i < count; ++i)
                    {
                        var b = i < bases ? i : rng.NextInt(bases);
                        var angle = start + b * (2.0 * Math.PI / bases);
                        var jitter = i < bases ? 0.0f : 1.0f;
                        points[i] = new Vec2(
                            (float)(2.0 * Math.Cos(angle)) + jitter * Coord(ref rng, -0.008f, 0.008f),
                            (float)(2.0 * Math.Sin(angle)) + jitter * Coord(ref rng, -0.008f, 0.008f));
                    }

                    break;
                }

                case 2:
                {
                    // Nearly collinear points along a line plus one point well off it.
                    var angle = rng.NextDouble() * Math.PI;
                    var dir = new Vec2((float)Math.Cos(angle), (float)Math.Sin(angle));
                    var perp = new Vec2(-dir.Y, dir.X);
                    for (var i = 0; i < count - 1; ++i)
                    {
                        var along = Coord(ref rng, -3.0f, 3.0f);
                        var across = Coord(ref rng, -0.008f, 0.008f);
                        points[i] = new Vec2(dir.X * along + perp.X * across, dir.Y * along + perp.Y * across);
                    }

                    var off = Coord(ref rng, 1.0f, 3.0f) * (rng.NextInt(2) == 0 ? 1.0f : -1.0f);
                    points[count - 1] = new Vec2(perp.X * off, perp.Y * off);
                    break;
                }

                default:
                    // A count the hull routine rejects: fewer than three or more than eight points.
                    count = rng.NextInt(2) == 0 ? rng.NextInt(3) : 9 + rng.NextInt(8);
                    for (var i = 0; i < count; ++i)
                    {
                        points[i] = new Vec2(Coord(ref rng, -3.0f, 3.0f), Coord(ref rng, -3.0f, 3.0f));
                    }

                    break;
            }

            var hull = HullFunctions.ComputeHull(points, count);
            var where = "hull " + iteration + " (kind " + kind + ", " + count + " points)";
            if (kind == 3)
            {
                Assert.Equal(0, hull.Count, where + " must be rejected");
                rejected++;
                continue;
            }

            if (hull.Count == 0)
            {
                // Only an input that is a line to within the collinear tolerance, or that has fewer than three points further than the welding distance
                // (4 linear slops) from each other, may fail: a few random points can land that way.
                Assert.True(kind != 1, where + " produced no hull");
                Assert.True(
                    MaxDistanceFromFarthestPairLine(points, count) <= containment || DistinctCount(points, count) < 3,
                    where + " produced no hull but the points are neither collinear nor welded together");
                degenerate++;
                continue;
            }

            Assert.True(hull.Count >= 3 && hull.Count <= count, where + " produced " + hull.Count + " points");
            nonEmpty++;
            if (hull.Count < count)
            {
                welded++;
            }

            Assert.True(HullFunctions.ValidateHull(hull), where + " ValidateHull");

            // Every hull point is one of the input points, unchanged.
            for (var i = 0; i < hull.Count; ++i)
            {
                var found = false;
                for (var j = 0; j < count; ++j)
                {
                    if (hull.Points[i].X == points[j].X && hull.Points[i].Y == points[j].Y)
                    {
                        found = true;
                        break;
                    }
                }

                Assert.True(found, where + " hull point " + i + " is not an input point");
            }

            for (var i = 0; i < hull.Count; ++i)
            {
                var a = hull.Points[i];
                var b = hull.Points[(i + 1) % hull.Count];
                var c = hull.Points[(i + 2) % hull.Count];

                // Strictly convex and counter-clockwise: every turn is to the left.
                var turn = ((double)b.X - a.X) * ((double)c.Y - b.Y) - ((double)b.Y - a.Y) * ((double)c.X - b.X);
                Assert.True(turn > 0.0, where + " turn at point " + i + " is " + turn);

                // Every input point is on the inside of every edge, to within what welding and collinear removal may drop.
                var ex = (double)b.X - a.X;
                var ey = (double)b.Y - a.Y;
                var edgeLength = Math.Sqrt(ex * ex + ey * ey);
                for (var j = 0; j < count; ++j)
                {
                    var inside = (ex * ((double)points[j].Y - a.Y) - ey * ((double)points[j].X - a.X)) / edgeLength;
                    Assert.True(inside >= -containment, where + " input point " + j + " is " + (-inside) + " outside edge " + i);
                }
            }
        }

        Assert.True(nonEmpty >= 400 && rejected >= 100 && degenerate <= 10, "expected many hulls and many rejections, got " + nonEmpty + ", " + rejected + " and " + degenerate + " degenerate");
        Assert.True(welded > 20, "the corpus should exercise welding and collinear removal, " + welded + " hulls dropped points");
    }

    /// <summary>How many points are at least 4 linear slops from every earlier point.</summary>
    private static int DistinctCount(Vec2[] points, int count)
    {
        var weld = 4.0 * Constants.LinearSlop;
        var distinct = 0;
        for (var i = 0; i < count; ++i)
        {
            var unique = true;
            for (var j = 0; j < i; ++j)
            {
                var dx = (double)points[i].X - points[j].X;
                var dy = (double)points[i].Y - points[j].Y;
                if (Math.Sqrt(dx * dx + dy * dy) < weld)
                {
                    unique = false;
                    break;
                }
            }

            if (unique)
            {
                distinct++;
            }
        }

        return distinct;
    }

    private static double MaxDistanceFromFarthestPairLine(Vec2[] points, int count)
    {
        var best = -1.0;
        var ax = 0.0;
        var ay = 0.0;
        var bx = 0.0;
        var by = 0.0;
        for (var i = 0; i < count; ++i)
        {
            for (var j = i + 1; j < count; ++j)
            {
                var dx = (double)points[j].X - points[i].X;
                var dy = (double)points[j].Y - points[i].Y;
                var d2 = dx * dx + dy * dy;
                if (d2 > best)
                {
                    best = d2;
                    ax = points[i].X;
                    ay = points[i].Y;
                    bx = points[j].X;
                    by = points[j].Y;
                }
            }
        }

        var length = Math.Sqrt(best);
        var farthest = 0.0;
        for (var i = 0; i < count; ++i)
        {
            var distance = Math.Abs((bx - ax) * (points[i].Y - ay) - (by - ay) * (points[i].X - ax)) / length;
            farthest = Math.Max(farthest, distance);
        }

        return farthest;
    }

    private static void AssertRelative(double expected, double actual, double tolerance, string what)
    {
        Assert.True(Math.Abs(expected - actual) <= tolerance * Math.Abs(expected), what + " expected " + expected + " but was " + actual + " (relative tolerance " + tolerance + ")");
    }

    private static float Coord(ref SeededRandom rng, float low, float high) => low + (float)rng.NextDouble() * (high - low);

    private static Aabb RandomBox(ref SeededRandom rng)
    {
        var cx = Coord(ref rng, -20.0f, 20.0f);
        var cy = Coord(ref rng, -20.0f, 20.0f);
        var hx = Coord(ref rng, 0.1f, 1.5f);
        var hy = Coord(ref rng, 0.1f, 1.5f);
        return new Aabb(new Vec2(cx - hx, cy - hy), new Vec2(cx + hx, cy + hy));
    }

    private static Aabb RandomQueryBox(ref SeededRandom rng)
    {
        var cx = Coord(ref rng, -22.0f, 22.0f);
        var cy = Coord(ref rng, -22.0f, 22.0f);
        var hx = Coord(ref rng, 0.05f, 9.0f);
        var hy = Coord(ref rng, 0.05f, 9.0f);
        return new Aabb(new Vec2(cx - hx, cy - hy), new Vec2(cx + hx, cy + hy));
    }

    private static ulong RandomCategory(ref SeededRandom rng)
    {
        var bits = 1UL << rng.NextInt(8);
        if (rng.NextInt(2) == 0)
        {
            bits |= 1UL << rng.NextInt(8);
        }

        return bits;
    }

    private static ulong RandomMask(ref SeededRandom rng)
    {
        if (rng.NextInt(4) == 0)
        {
            return ulong.MaxValue;
        }

        return RandomCategory(ref rng) | RandomCategory(ref rng);
    }

    private sealed class Entry
    {
        public int Id;
        public Aabb Box;
        public ulong Category;
        public ulong UserData;
    }

    /// <summary>A tree plus a plain list of what it should contain.</summary>
    private sealed class Scene
    {
        private ulong _nextUserData = 1;

        public DynamicTree Tree { get; } = DynamicTree.Create();

        public List<Entry> Entries { get; } = new();

        public void Mutate(ref SeededRandom rng)
        {
            var roll = rng.NextInt(100);
            if (roll < 40 || Entries.Count < 8)
            {
                var box = RandomBox(ref rng);
                var category = RandomCategory(ref rng);
                var userData = _nextUserData++;
                var id = Tree.CreateProxy(box, category, userData);
                Entries.Add(new Entry { Id = id, Box = box, Category = category, UserData = userData });
            }
            else if (roll < 60)
            {
                var entry = Entries[rng.NextInt(Entries.Count)];
                entry.Box = RandomBox(ref rng);
                Tree.MoveProxy(entry.Id, entry.Box);
            }
            else if (roll < 75)
            {
                // Enlarge only grows a box, which is what its callers guarantee.
                var entry = Entries[rng.NextInt(Entries.Count)];
                var box = entry.Box;
                box.LowerBound = new Vec2(box.LowerBound.X - Coord(ref rng, 0.05f, 1.0f), box.LowerBound.Y - Coord(ref rng, 0.0f, 1.0f));
                box.UpperBound = new Vec2(box.UpperBound.X + Coord(ref rng, 0.0f, 1.0f), box.UpperBound.Y + Coord(ref rng, 0.05f, 1.0f));
                entry.Box = box;
                Tree.EnlargeProxy(entry.Id, box);
            }
            else if (roll < 85)
            {
                var index = rng.NextInt(Entries.Count);
                Tree.DestroyProxy(Entries[index].Id);
                Entries.RemoveAt(index);
            }
            else if (roll < 95)
            {
                var entry = Entries[rng.NextInt(Entries.Count)];
                entry.Category = RandomCategory(ref rng);
                Tree.SetCategoryBits(entry.Id, entry.Category);
            }
            else
            {
                Tree.Rebuild(rng.NextInt(2) == 0);
            }
        }

        public void CheckBookkeeping(string where)
        {
            Tree.Validate();
            Assert.Equal(Entries.Count, Tree.ProxyCount, where + ": proxy count");
            foreach (var entry in Entries)
            {
                var box = Tree.GetAabb(entry.Id);
                Assert.True(
                    box.LowerBound.X == entry.Box.LowerBound.X && box.LowerBound.Y == entry.Box.LowerBound.Y &&
                    box.UpperBound.X == entry.Box.UpperBound.X && box.UpperBound.Y == entry.Box.UpperBound.Y,
                    where + ": the box of proxy " + entry.Id + " changed");
                Assert.Equal(entry.Category, Tree.GetCategoryBits(entry.Id), where + ": category of proxy " + entry.Id);
                Assert.Equal(entry.UserData, Tree.GetUserData(entry.Id), where + ": user data of proxy " + entry.Id);
            }
        }
    }

    private struct QueryCollector : ITreeQueryCallback
    {
        public List<int> Ids;

        public bool Callback(int proxyId, ulong userData)
        {
            Ids.Add(proxyId);
            return true;
        }
    }

    /// <summary>
    /// Records the proxies a cast visits without clipping, or in <see cref="Closest"/> mode clips the cast to the exact entry fraction of every
    /// proxy it really hits, which leaves the nearest hit in <see cref="Best"/>.
    /// </summary>
    private struct CastProbe : ITreeRayCastCallback, ITreeShapeCastCallback
    {
        public DynamicTree Tree;
        public List<int> Ids;
        public bool Closest;
        public CastQuery Query;
        public double Best;

        public static CastProbe ForClosest(DynamicTree tree, CastQuery query) =>
            new() { Tree = tree, Ids = new List<int>(), Closest = true, Query = query, Best = double.PositiveInfinity };

        public float Callback(in RayCastInput input, int proxyId, ulong userData) => Visit(proxyId, input.MaxFraction);

        public float Callback(in ShapeCastInput input, int proxyId, ulong userData) => Visit(proxyId, input.MaxFraction);

        private float Visit(int proxyId, float maxFraction)
        {
            Ids.Add(proxyId);
            if (!Closest)
            {
                return maxFraction;
            }

            var box = Tree.GetAabb(proxyId);
            if (Query.Entry(box, 0.0, maxFraction, out var entry))
            {
                var value = Math.Max(entry, MinFraction);
                Best = Math.Min(Best, value);
                return (float)value;
            }

            return maxFraction;
        }
    }

    /// <summary>
    /// A ray (a degenerate origin box) or a shape cast (the box of the proxy plus its radius) swept along a translation. All arithmetic is in double
    /// and the tree's own float arithmetic must agree with it up to <see cref="Margin"/>.
    /// </summary>
    private sealed class CastQuery
    {
        // The slack that separates what must certainly be visited from what may be visited, absorbing binary32 rounding in the tree.
        private const double Margin = 1e-3;

        public double LowX;
        public double LowY;
        public double HighX;
        public double HighY;
        public double Dx;
        public double Dy;
        public float MaxFraction;
        public ulong Mask;
        public string Where = string.Empty;

        private double CenterX => 0.5 * (LowX + HighX);

        private double CenterY => 0.5 * (LowY + HighY);

        private double ExtentX => 0.5 * (HighX - LowX);

        private double ExtentY => 0.5 * (HighY - LowY);

        /// <summary>The fraction at which the center of the origin box enters the leaf grown by the origin extents, shrunk by <paramref name="shrink"/>.</summary>
        public bool Entry(Aabb leaf, double shrink, double maxFraction, out double entry)
        {
            var tMin = 0.0;
            var tMax = maxFraction;
            if (Slab(CenterX, Dx, leaf.LowerBound.X - ExtentX + shrink, leaf.UpperBound.X + ExtentX - shrink, ref tMin, ref tMax) &&
                Slab(CenterY, Dy, leaf.LowerBound.Y - ExtentY + shrink, leaf.UpperBound.Y + ExtentY - shrink, ref tMin, ref tMax))
            {
                entry = tMin;
                return true;
            }

            entry = 0.0;
            return false;
        }

        /// <summary>The test the tree applies to a leaf (box overlap with the swept origin box, then the separating axis test of the cast line), with the leaf grown by the margin.</summary>
        private bool MayVisit(Aabb leaf)
        {
            var lowX = leaf.LowerBound.X - Margin;
            var lowY = leaf.LowerBound.Y - Margin;
            var highX = leaf.UpperBound.X + Margin;
            var highY = leaf.UpperBound.Y + Margin;
            var tx = MaxFraction * Dx;
            var ty = MaxFraction * Dy;
            var sweptLowX = Math.Min(LowX, LowX + tx);
            var sweptLowY = Math.Min(LowY, LowY + ty);
            var sweptHighX = Math.Max(HighX, HighX + tx);
            var sweptHighY = Math.Max(HighY, HighY + ty);
            if (lowX > sweptHighX || lowY > sweptHighY || sweptLowX > highX || sweptLowY > highY)
            {
                return false;
            }

            var length = Math.Sqrt(Dx * Dx + Dy * Dy);
            var vx = -Dy / length;
            var vy = Dx / length;
            var term1 = Math.Abs(vx * (CenterX - 0.5 * (lowX + highX)) + vy * (CenterY - 0.5 * (lowY + highY)));
            var term2 = Math.Abs(vx) * (0.5 * (highX - lowX) + ExtentX) + Math.Abs(vy) * (0.5 * (highY - lowY) + ExtentY);
            return term1 <= term2;
        }

        /// <summary>Every leaf the cast certainly hits must have been visited, and no leaf the tree could not have reached may have been.</summary>
        public void VerifyVisits(Scene world, List<int> visited, Tally tally)
        {
            var visitedSet = new HashSet<int>(visited);
            Assert.Equal(visited.Count, visitedSet.Count, Where + ": a proxy was visited twice");
            var byId = new Dictionary<int, Entry>();
            foreach (var entry in world.Entries)
            {
                byId[entry.Id] = entry;
            }

            foreach (var id in visited)
            {
                Assert.True(byId.TryGetValue(id, out var visitedEntry), Where + ": visited proxy " + id + " that does not exist");
                Assert.True((visitedEntry!.Category & Mask) != 0, Where + ": visited proxy " + id + " that the mask excludes");
                Assert.True(MayVisit(visitedEntry.Box), Where + ": visited proxy " + id + " far from the cast");
            }

            foreach (var entry in world.Entries)
            {
                if ((entry.Category & Mask) != 0 && Entry(entry.Box, Margin, MaxFraction, out _))
                {
                    Assert.True(visitedSet.Contains(entry.Id), Where + ": proxy " + entry.Id + " is hit by the cast but was not visited");
                    tally.CertainHits++;
                }
            }

            tally.Visited += visited.Count;
        }

        /// <summary>The nearest hit found by clipping the cast must be the nearest hit among all proxies.</summary>
        public void VerifyClosest(Scene world, double best, Tally tally)
        {
            var fractionTolerance = Recordings.Tolerance("naive-fraction");
            var truest = double.PositiveInfinity;
            var certain = double.PositiveInfinity;
            foreach (var entry in world.Entries)
            {
                if ((entry.Category & Mask) == 0)
                {
                    continue;
                }

                if (Entry(entry.Box, 0.0, MaxFraction, out var t))
                {
                    truest = Math.Min(truest, Math.Max(t, MinFraction));
                }

                if (Entry(entry.Box, Margin, MaxFraction, out var s))
                {
                    certain = Math.Min(certain, Math.Max(s, MinFraction));
                }
            }

            Assert.True(best >= truest - fractionTolerance, Where + ": the nearest hit " + best + " is nearer than any proxy can be (" + truest + ")");
            if (!double.IsPositiveInfinity(certain))
            {
                Assert.True(best <= certain + fractionTolerance, Where + ": the nearest hit " + best + " is farther than a proxy that is certainly hit (" + certain + ")");
                tally.ClosestFound++;
            }
        }

        private static bool Slab(double origin, double direction, double low, double high, ref double tMin, ref double tMax)
        {
            if (direction == 0.0)
            {
                return origin >= low && origin <= high;
            }

            var t1 = (low - origin) / direction;
            var t2 = (high - origin) / direction;
            if (t1 > t2)
            {
                (t1, t2) = (t2, t1);
            }

            tMin = Math.Max(tMin, t1);
            tMax = Math.Min(tMax, t2);
            return tMin <= tMax;
        }
    }

    private sealed class Tally
    {
        public int CertainHits;
        public int Visited;
        public int ClosestFound;

        public void AssertNotVacuous(string what)
        {
            Assert.True(CertainHits > 150, "the " + what + " scenes should have many certain hits, found " + CertainHits);
            Assert.True(Visited >= CertainHits, "the " + what + " casts visited fewer proxies (" + Visited + ") than they certainly hit (" + CertainHits + ")");
            Assert.True(ClosestFound > 100, "the " + what + " scenes should have many closest hits, found " + ClosestFound);
        }
    }
}
