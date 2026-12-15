using System;
using System.Collections.Generic;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Physics2D.Cases;

/// <summary>Box2D v3.1.1 shape geometry (mass, bounds, point tests, ray and shape casts, polygon construction, mover planes) replayed against recorded Box2D outputs (ADR 0020).</summary>
public static class Box2DGeometryCases
{
    private static List<Row> Rows => Recordings.Load("geometry.txt");

    private static ShapeTables Tables => ShapeTables.From(Rows);

    [Case(Name = "box2d-geometry-mass")]
    public static void Mass_data_matches_the_recorded_Box2D_outputs()
    {
        var tol = Recordings.Tolerance("box2d-exact");
        var tables = Tables;
        var seen = 0;
        foreach (var row in Rows)
        {
            if (!row.Tag.StartsWith("mass-", StringComparison.Ordinal))
            {
                continue;
            }

            var id = row.I();
            var density = row.F();
            row.Marker(">");
            var expectedMass = row.F();
            var expectedCenter = row.V();
            var expectedInertia = row.F();
            MassData actual;
            switch (row.Tag)
            {
                case "mass-circle":
                    actual = GeometryFunctions.ComputeCircleMass(tables.Circles[id], density);
                    break;
                case "mass-capsule":
                    actual = GeometryFunctions.ComputeCapsuleMass(tables.Capsules[id], density);
                    break;
                default:
                    actual = GeometryFunctions.ComputePolygonMass(tables.Polygons[id], density);
                    break;
            }

            Cmp.F(row, "mass", expectedMass, actual.Mass, tol);
            Cmp.V(row, "center", expectedCenter, actual.Center, tol);
            Cmp.F(row, "rotational inertia", expectedInertia, actual.RotationalInertia, tol);
            seen++;
        }

        Assert.True(seen >= 60, "expected mass records for circles, capsules and polygons, found " + seen);
    }

    [Case(Name = "box2d-geometry-aabb")]
    public static void Shape_bounds_match_the_recorded_Box2D_outputs()
    {
        var tol = Recordings.Tolerance("box2d-exact");
        var tables = Tables;
        var seen = 0;
        foreach (var row in Rows)
        {
            if (!row.Tag.StartsWith("aabb-", StringComparison.Ordinal))
            {
                continue;
            }

            var id = row.I();
            var xf = row.X();
            row.Marker(">");
            var expected = row.Box();
            Aabb actual;
            switch (row.Tag)
            {
                case "aabb-circle":
                    actual = GeometryFunctions.ComputeCircleAabb(tables.Circles[id], xf);
                    break;
                case "aabb-capsule":
                    actual = GeometryFunctions.ComputeCapsuleAabb(tables.Capsules[id], xf);
                    break;
                case "aabb-segment":
                    actual = GeometryFunctions.ComputeSegmentAabb(tables.Segments[id], xf);
                    break;
                default:
                    actual = GeometryFunctions.ComputePolygonAabb(tables.Polygons[id], xf);
                    break;
            }

            Cmp.Box(row, "aabb", expected, actual, tol);
            seen++;
        }

        Assert.True(seen >= 80, "expected bounds records for four shape kinds, found " + seen);
    }

    [Case(Name = "box2d-geometry-point-in-shape")]
    public static void Point_tests_match_the_recorded_Box2D_outputs()
    {
        var tables = Tables;
        var seen = 0;
        foreach (var row in Rows)
        {
            if (!row.Tag.StartsWith("pointin-", StringComparison.Ordinal))
            {
                continue;
            }

            var id = row.I();
            var point = row.V();
            row.Marker(">");
            var expected = row.B();
            bool actual;
            switch (row.Tag)
            {
                case "pointin-circle":
                    actual = GeometryFunctions.PointInCircle(point, tables.Circles[id]);
                    break;
                case "pointin-capsule":
                    actual = GeometryFunctions.PointInCapsule(point, tables.Capsules[id]);
                    break;
                default:
                    actual = GeometryFunctions.PointInPolygon(point, tables.Polygons[id]);
                    break;
            }

            Assert.Equal(expected, actual, row.Where);
            seen++;
        }

        Assert.True(seen >= 600, "expected point test records, found " + seen);
    }

    [Case(Name = "box2d-geometry-raycast")]
    public static void Ray_casts_match_the_recorded_Box2D_outputs()
    {
        var tol = Recordings.Tolerance("box2d-exact");
        var tables = Tables;
        var seen = 0;
        var hits = 0;
        foreach (var row in Rows)
        {
            if (!row.Tag.StartsWith("ray-", StringComparison.Ordinal))
            {
                continue;
            }

            var id = row.I();
            var oneSided = row.Tag == "ray-segment" && row.B();
            var input = new RayCastInput { Origin = row.V(), Translation = row.V(), MaxFraction = row.F() };
            row.Marker(">");
            var expected = row.Cast();
            CastOutput actual;
            switch (row.Tag)
            {
                case "ray-circle":
                    actual = GeometryFunctions.RayCastCircle(input, tables.Circles[id]);
                    break;
                case "ray-capsule":
                    actual = GeometryFunctions.RayCastCapsule(input, tables.Capsules[id]);
                    break;
                case "ray-segment":
                    actual = GeometryFunctions.RayCastSegment(input, tables.Segments[id], oneSided);
                    break;
                default:
                    actual = GeometryFunctions.RayCastPolygon(input, tables.Polygons[id]);
                    break;
            }

            Cmp.Cast(row, "cast", expected, actual, tol);
            seen++;
            if (expected.Hit)
            {
                hits++;
            }
        }

        Assert.True(seen >= 1000, "expected ray records, found " + seen);
        Assert.True(hits > 300, "the corpus should contain many hits, found " + hits);
    }

    [Case(Name = "box2d-geometry-shapecast")]
    public static void Shape_casts_match_the_recorded_Box2D_outputs()
    {
        var tol = Recordings.Tolerance("box2d-exact");
        var tables = Tables;
        var seen = 0;
        var hits = 0;
        foreach (var row in Rows)
        {
            if (!row.Tag.StartsWith("shapecast-", StringComparison.Ordinal))
            {
                continue;
            }

            var id = row.I();
            var input = new ShapeCastInput { Proxy = row.Proxy(), Translation = row.V(), MaxFraction = row.F(), CanEncroach = row.B() };
            row.Marker(">");
            var expected = row.Cast();
            CastOutput actual;
            switch (row.Tag)
            {
                case "shapecast-circle":
                    actual = GeometryFunctions.ShapeCastCircle(input, tables.Circles[id]);
                    break;
                case "shapecast-capsule":
                    actual = GeometryFunctions.ShapeCastCapsule(input, tables.Capsules[id]);
                    break;
                case "shapecast-segment":
                    actual = GeometryFunctions.ShapeCastSegment(input, tables.Segments[id]);
                    break;
                default:
                    actual = GeometryFunctions.ShapeCastPolygon(input, tables.Polygons[id]);
                    break;
            }

            Cmp.Cast(row, "cast", expected, actual, tol);
            seen++;
            if (expected.Hit)
            {
                hits++;
            }
        }

        Assert.True(seen >= 800, "expected shape cast records, found " + seen);
        Assert.True(hits > 150, "the corpus should contain many hits, found " + hits);
    }

    [Case(Name = "box2d-geometry-polygon-construction")]
    public static void Polygon_construction_and_aabb_rays_match_the_recorded_Box2D_outputs()
    {
        var tol = Recordings.Tolerance("box2d-exact");
        var tables = Tables;
        var seen = 0;
        foreach (var row in Rows)
        {
            Polygon actual;
            switch (row.Tag)
            {
                case "makesquare":
                {
                    var halfWidth = row.F();
                    row.Marker(">");
                    actual = GeometryFunctions.MakeSquare(halfWidth);
                    break;
                }

                case "makebox":
                {
                    var hw = row.F();
                    var hh = row.F();
                    row.Marker(">");
                    actual = GeometryFunctions.MakeBox(hw, hh);
                    break;
                }

                case "makeroundedbox":
                {
                    var hw = row.F();
                    var hh = row.F();
                    var radius = row.F();
                    row.Marker(">");
                    actual = GeometryFunctions.MakeRoundedBox(hw, hh, radius);
                    break;
                }

                case "makeoffsetbox":
                {
                    var hw = row.F();
                    var hh = row.F();
                    var center = row.V();
                    var rot = row.R();
                    row.Marker(">");
                    actual = GeometryFunctions.MakeOffsetBox(hw, hh, center, rot);
                    break;
                }

                case "makeoffsetroundedbox":
                {
                    var hw = row.F();
                    var hh = row.F();
                    var center = row.V();
                    var rot = row.R();
                    var radius = row.F();
                    row.Marker(">");
                    actual = GeometryFunctions.MakeOffsetRoundedBox(hw, hh, center, rot, radius);
                    break;
                }

                case "transformpolygon":
                {
                    var xf = row.X();
                    var id = row.I();
                    row.Marker(">");
                    actual = GeometryFunctions.TransformPolygon(xf, tables.Polygons[id]);
                    break;
                }

                case "aabbray":
                {
                    var box = row.Box();
                    var p1 = row.V();
                    var p2 = row.V();
                    row.Marker(">");
                    var expectedCast = row.Cast();
                    Cmp.Cast(row, "cast", expectedCast, GeometryFunctions.AabbRayCast(box, p1, p2), tol);
                    seen++;
                    continue;
                }

                default:
                    continue;
            }

            var expected = row.Poly();
            Cmp.Poly(row, "polygon", expected, actual, tol);
            seen++;
        }

        Assert.True(seen >= 500, "expected construction records, found " + seen);
    }

    [Case(Name = "box2d-geometry-mover")]
    public static void Mover_collision_planes_match_the_recorded_Box2D_outputs()
    {
        var tol = Recordings.Tolerance("box2d-exact");
        var tables = Tables;
        var seen = 0;
        var hits = 0;
        foreach (var row in Rows)
        {
            if (!row.Tag.StartsWith("mover-", StringComparison.Ordinal))
            {
                continue;
            }

            var id = row.I();
            var mover = new Capsule { Center1 = row.V(), Center2 = row.V(), Radius = row.F() };
            row.Marker(">");
            var expectedHit = row.B();
            var expectedPlane = new Plane { Normal = row.V(), Offset = row.F() };
            var expectedPoint = row.V();
            PlaneResult actual;
            switch (row.Tag)
            {
                case "mover-circle":
                    actual = GeometryFunctions.CollideMoverAndCircle(tables.Circles[id], mover);
                    break;
                case "mover-capsule":
                    actual = GeometryFunctions.CollideMoverAndCapsule(tables.Capsules[id], mover);
                    break;
                case "mover-segment":
                    actual = GeometryFunctions.CollideMoverAndSegment(tables.Segments[id], mover);
                    break;
                default:
                    actual = GeometryFunctions.CollideMoverAndPolygon(tables.Polygons[id], mover);
                    break;
            }

            Assert.Equal(expectedHit, actual.Hit, row.Where + " hit");
            Cmp.V(row, "plane normal", expectedPlane.Normal, actual.Plane.Normal, tol);
            Cmp.F(row, "plane offset", expectedPlane.Offset, actual.Plane.Offset, tol);
            Cmp.V(row, "point", expectedPoint, actual.Point, tol);
            seen++;
            if (expectedHit)
            {
                hits++;
            }
        }

        Assert.True(seen >= 700, "expected mover records, found " + seen);
        Assert.True(hits > 100, "the corpus should contain many hits, found " + hits);
    }
}
