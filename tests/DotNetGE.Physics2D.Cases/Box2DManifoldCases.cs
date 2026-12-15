using System;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Physics2D.Cases;

/// <summary>
/// Every Box2D v3.1.1 manifold function replayed over a recorded pose corpus (touching, deep overlap, parallel faces, rotated, rounded, degenerate, large
/// coordinates, identical poses). Point count, normal, contact points, anchors, separations and feature ids must equal Box2D's exactly: a differing
/// manifold is a porting bug, not a tolerance to widen (ADR 0020).
/// </summary>
public static class Box2DManifoldCases
{
    private delegate Manifold Collide(ShapeTables t, int ia, Xform xa, int ib, Xform xb, ref SimplexCache cache);

    [Case(Name = "box2d-manifold-circles")]
    public static void Circle_circle_manifolds() =>
        Replay("manifold-circles.txt", "circles", 240, 60, false,
            (ShapeTables t, int ia, Xform xa, int ib, Xform xb, ref SimplexCache _) => ManifoldFunctions.CollideCircles(t.Circles[ia], xa, t.Circles[ib], xb));

    [Case(Name = "box2d-manifold-capsule-circle")]
    public static void Capsule_circle_manifolds() =>
        Replay("manifold-circles.txt", "capsule-circle", 240, 60, false,
            (ShapeTables t, int ia, Xform xa, int ib, Xform xb, ref SimplexCache _) => ManifoldFunctions.CollideCapsuleAndCircle(t.Capsules[ia], xa, t.Circles[ib], xb));

    [Case(Name = "box2d-manifold-polygon-circle")]
    public static void Polygon_circle_manifolds() =>
        Replay("manifold-circles.txt", "polygon-circle", 240, 60, false,
            (ShapeTables t, int ia, Xform xa, int ib, Xform xb, ref SimplexCache _) => ManifoldFunctions.CollidePolygonAndCircle(t.Polygons[ia], xa, t.Circles[ib], xb));

    [Case(Name = "box2d-manifold-segment-circle")]
    public static void Segment_circle_manifolds() =>
        Replay("manifold-circles.txt", "segment-circle", 240, 30, false,
            (ShapeTables t, int ia, Xform xa, int ib, Xform xb, ref SimplexCache _) => ManifoldFunctions.CollideSegmentAndCircle(t.Segments[ia], xa, t.Circles[ib], xb));

    [Case(Name = "box2d-manifold-chain-segment-circle")]
    public static void Chain_segment_circle_manifolds() =>
        Replay("manifold-circles.txt", "chain-circle", 240, 30, false,
            (ShapeTables t, int ia, Xform xa, int ib, Xform xb, ref SimplexCache _) => ManifoldFunctions.CollideChainSegmentAndCircle(t.Chains[ia], xa, t.Circles[ib], xb));

    [Case(Name = "box2d-manifold-capsules")]
    public static void Capsule_capsule_manifolds() =>
        Replay("manifold-capsules.txt", "capsules", 400, 120, false,
            (ShapeTables t, int ia, Xform xa, int ib, Xform xb, ref SimplexCache _) => ManifoldFunctions.CollideCapsules(t.Capsules[ia], xa, t.Capsules[ib], xb));

    [Case(Name = "box2d-manifold-segment-capsule")]
    public static void Segment_capsule_manifolds() =>
        Replay("manifold-capsules.txt", "segment-capsule", 320, 60, false,
            (ShapeTables t, int ia, Xform xa, int ib, Xform xb, ref SimplexCache _) => ManifoldFunctions.CollideSegmentAndCapsule(t.Segments[ia], xa, t.Capsules[ib], xb));

    [Case(Name = "box2d-manifold-polygon-capsule")]
    public static void Polygon_capsule_manifolds() =>
        Replay("manifold-capsules.txt", "polygon-capsule", 400, 120, false,
            (ShapeTables t, int ia, Xform xa, int ib, Xform xb, ref SimplexCache _) => ManifoldFunctions.CollidePolygonAndCapsule(t.Polygons[ia], xa, t.Capsules[ib], xb));

    [Case(Name = "box2d-manifold-chain-segment-capsule")]
    public static void Chain_segment_capsule_manifolds() =>
        Replay("manifold-capsules.txt", "chain-capsule", 320, 30, true,
            (ShapeTables t, int ia, Xform xa, int ib, Xform xb, ref SimplexCache cache) => ManifoldFunctions.CollideChainSegmentAndCapsule(t.Chains[ia], xa, t.Capsules[ib], xb, ref cache));

    [Case(Name = "box2d-manifold-polygons")]
    public static void Polygon_polygon_manifolds() =>
        Replay("manifold-polygons.txt", "polygons", 800, 300, false,
            (ShapeTables t, int ia, Xform xa, int ib, Xform xb, ref SimplexCache _) => ManifoldFunctions.CollidePolygons(t.Polygons[ia], xa, t.Polygons[ib], xb));

    [Case(Name = "box2d-manifold-segment-polygon")]
    public static void Segment_polygon_manifolds() =>
        Replay("manifold-polygons.txt", "segment-polygon", 320, 100, false,
            (ShapeTables t, int ia, Xform xa, int ib, Xform xb, ref SimplexCache _) => ManifoldFunctions.CollideSegmentAndPolygon(t.Segments[ia], xa, t.Polygons[ib], xb));

    [Case(Name = "box2d-manifold-chain-segment-polygon")]
    public static void Chain_segment_polygon_manifolds() =>
        Replay("manifold-polygons.txt", "chain-polygon", 320, 40, true,
            (ShapeTables t, int ia, Xform xa, int ib, Xform xb, ref SimplexCache cache) => ManifoldFunctions.CollideChainSegmentAndPolygon(t.Chains[ia], xa, t.Polygons[ib], xb, ref cache));

    private static void Replay(string file, string tag, int expectedRecords, int minTouching, bool warmStart, Collide collide)
    {
        var tol = Recordings.Tolerance("box2d-exact");
        var rows = Recordings.Load(file);
        var tables = ShapeTables.From(rows);
        var seen = 0;
        var touching = 0;
        foreach (var row in rows)
        {
            if (row.Tag != tag)
            {
                continue;
            }

            var ia = row.I();
            var xa = row.X();
            var ib = row.I();
            var xb = row.X();
            row.Marker(">");
            var expected = row.Mani();

            var cache = default(SimplexCache);
            var actual = collide(tables, ia, xa, ib, xb, ref cache);
            Cmp.Mani(row, "manifold", expected, actual, tol);
            if (warmStart)
            {
                row.Marker("|");
                var expectedCache = row.Cache();
                Cmp.Cache(row, "cache", expectedCache, cache);
                row.Marker(">");
                var expectedWarm = row.Mani();
                var warm = collide(tables, ia, xa, ib, xb, ref cache);
                Cmp.Mani(row, "warm manifold", expectedWarm, warm, tol);
                row.Marker("|");
                var expectedWarmCache = row.Cache();
                Cmp.Cache(row, "warm cache", expectedWarmCache, cache);
            }

            seen++;
            if (expected.PointCount > 0)
            {
                touching++;
            }
        }

        Assert.Equal(expectedRecords, seen, "records in the recording for " + tag);
        Assert.True(touching >= minTouching, tag + ": the corpus should contain many touching pairs, found " + touching + " of " + seen);
    }
}
