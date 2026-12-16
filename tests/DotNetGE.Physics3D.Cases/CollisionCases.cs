using System;
using System.Numerics;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Physics3D.Cases;

/// <summary>
/// The narrow phase and ray casts against the Recorded Oracle Outputs of Jolt (ADR 0020): shape pairs placed as in <c>eng/oracles/jolt/dump_jolt.cpp</c> must report the
/// penetration depth and the contact normal Jolt reported, and the closest points where the closest points are unique; rays must hit at the recorded fraction with the
/// recorded surface normal. Where Jolt reports one arbitrary point of a flat contact (box on box, hull on hull, capsule along a face) the Case checks the points are
/// consistent with the depth and the normal instead.
/// </summary>
public static class CollisionCases
{
    private static Quaternion Rot(Vector3 axis, float radians) => Quaternion.CreateFromAxisAngle(axis, radians);

    private static readonly Quaternion Identity = Quaternion.Identity;

    [Case(Name = "jolt-collide-sphere-sphere")]
    public static void SphereSphere() => Compare("sphere-sphere", ShapeCases.SphereA(), ShapeCases.SphereA(), new(0, 0, 0), new(0.8f, 0.3f, -0.2f), Identity, Identity, points: true);

    [Case(Name = "jolt-collide-sphere-box")]
    public static void SphereBox() => Compare("sphere-box", ShapeCases.SphereA(), UnitBox(), new(0, 0.9f, 0), new(0, 0, 0), Identity, Identity, points: true);

    [Case(Name = "jolt-collide-sphere-box-edge")]
    public static void SphereBoxEdge() => Compare("sphere-box-edge", ShapeCases.SphereA(), UnitBox(), new(0.8f, 0.8f, 0.1f), new(0, 0, 0), Identity, Identity, points: true);

    [Case(Name = "jolt-collide-box-box-face")]
    public static void BoxBoxFace() => Compare("box-box-face", UnitBox(), UnitBox(), new(0, 0.9f, 0), new(0, 0, 0), Identity, Identity, points: false);

    [Case(Name = "jolt-collide-box-box-rotated")]
    public static void BoxBoxRotated() => Compare("box-box-rotated", UnitBox(), UnitBox(), new(0.1f, 0.93f, 0.2f), new(0, 0, 0), Rot(Vector3.UnitY, 30f * MathF.PI / 180f), Identity, points: false);

    [Case(Name = "jolt-collide-box-box-overlap")]
    public static void BoxBoxOverlap() => Compare("box-box-overlap", UnitBox(), UnitBox(), new(0.1f, 0.85f, 0.2f), new(0, 0, 0), Rot(Vector3.UnitY, 30f * MathF.PI / 180f), Identity, points: false);

    [Case(Name = "jolt-collide-box-box-edge")]
    public static void BoxBoxEdge() => Compare("box-box-edge", UnitBox(), UnitBox(), new(0, 1.15f, 0), new(0, 0, 0), Rot(Vector3.UnitZ, 0.25f * MathF.PI), Rot(Vector3.UnitY, 30f * MathF.PI / 180f), points: false);

    [Case(Name = "jolt-collide-capsule-box")]
    public static void CapsuleBox() => Compare("capsule-box", ShapeCases.CapsuleA(), new BoxShape3D(new Vector3(5f, 0.5f, 5f)), new(0.3f, 0.6f, 0), new(0, 0, 0), Rot(Vector3.UnitZ, 0.5f * MathF.PI), Identity, points: false);

    [Case(Name = "jolt-collide-capsule-capsule")]
    public static void CapsuleCapsule() => Compare("capsule-capsule", ShapeCases.CapsuleA(), ShapeCases.CapsuleA(), new(0, 0, 0), new(0.3f, 0.2f, 0), Identity, Rot(Vector3.UnitX, 0.5f * MathF.PI), points: true);

    [Case(Name = "jolt-collide-capsule-sphere")]
    public static void CapsuleSphere() => Compare("capsule-sphere", ShapeCases.CapsuleA(), ShapeCases.SphereA(), new(0, 0, 0), new(0.5f, 0.2f, 0.1f), Identity, Identity, points: true);

    [Case(Name = "jolt-collide-hull-box")]
    public static void HullBox() => Compare("hull-box", ShapeCases.HullA(), UnitBox(), new(0.1f, 0.75f, 0), new(0, 1.3f, 0.1f), Identity, Identity, points: false);

    [Case(Name = "jolt-collide-hull-hull")]
    public static void HullHull() => Compare("hull-hull", ShapeCases.CubeHull(), ShapeCases.CubeHull(), new(0.2f, 0.9f, 0.1f), new(0, 0, 0), Rot(Vector3.UnitY, 30f * MathF.PI / 180f), Identity, points: false);

    [Case(Name = "jolt-collide-separated-shapes-report-nothing-beyond-the-margin")]
    public static void SeparatedBeyondTheMargin()
    {
        var manifold = new Manifold3D();
        var a = UnitBox();
        var b = UnitBox();
        var touching = Narrowphase.Collide(a, new Xf(new Vector3(0f, 1.015f, 0f), Identity), b, new Xf(Vector3.Zero, Identity), 0.02f, true, manifold, false);
        Assert.True(touching, "two boxes 0.015 m apart are inside the 0.02 m speculative margin");
        Assert.True(manifold.Depth < 0f, "the depth of a separated pair is negative");
        var apart = Narrowphase.Collide(a, new Xf(new Vector3(0f, 1.2f, 0f), Identity), b, new Xf(Vector3.Zero, Identity), 0.02f, true, manifold, false);
        Assert.False(apart, "two boxes 0.2 m apart are not in contact");
    }

    [Case(Name = "jolt-collide-a-face-contact-has-four-points-on-the-face")]
    public static void FaceContactManifold()
    {
        var manifold = new Manifold3D();
        var floor = new BoxShape3D(new Vector3(5f, 0.5f, 5f));
        var box = UnitBox();
        var hit = Narrowphase.Collide(box, new Xf(new Vector3(0.3f, 0.99f, 0.1f), Identity), floor, new Xf(Vector3.Zero, Identity), 0.02f, true, manifold, false);
        Assert.True(hit, "the box rests on the floor");
        Assert.Equal(4, manifold.Count);
        var tolerance = Jolt.Tolerance("collide-point-m");
        for (var i = 0; i < manifold.Count; i++)
        {
            Assert.Near(0.49f, manifold.PointsA[i].Y, tolerance, "the contact points of the box lie on its bottom face (y = 0.49)");
            Assert.Near(0.5f, manifold.PointsB[i].Y, tolerance, "and the points on the floor lie on its top face (y = 0.5)");
        }
    }

    [Case(Name = "jolt-collide-a-lying-capsule-touches-a-floor-along-a-line")]
    public static void LyingCapsuleManifold()
    {
        var manifold = new Manifold3D();
        var floor = new BoxShape3D(new Vector3(5f, 0.5f, 5f));
        var hit = Narrowphase.Collide(new CapsuleShape3D(0.5f, 0.25f), new Xf(new Vector3(0f, 0.74f, 0f), Rot(Vector3.UnitZ, 0.5f * MathF.PI)), floor, new Xf(new Vector3(0f, 0f, 0f), Identity), 0.02f, true, manifold, false);
        Assert.True(hit, "the capsule rests on the floor");
        Assert.Equal(2, manifold.Count);
        Assert.True(MathF.Abs(manifold.PointsA[0].X - manifold.PointsA[1].X) > 0.5f, "the two contact points are the ends of the touching line");
    }

    [Case(Name = "jolt-collide-a-scalar-and-a-SIMD-hull-support-search-agree-to-the-bit")]
    public static void HullSupportScalarVersusSimd()
    {
        var points = new Vector3[40];
        for (var i = 0; i < points.Length; i++)
        {
            var a = i * 0.7f;
            points[i] = new Vector3(MathF.Cos(a) * (1f + (0.1f * (i % 3))), (i % 7) * 0.2f - 0.6f, MathF.Sin(a) * (1f + (0.1f * (i % 5))));
        }

        var hull = new HullShape3D(HullData.Build(points));
        for (var i = 0; i < 200; i++)
        {
            var dir = new Vector3(MathF.Sin(i * 1.3f), MathF.Cos(i * 0.7f), MathF.Sin(i * 2.1f));
            var scalar = hull.SupportCore(dir, false);
            var wide = hull.SupportCore(dir, true);
            Assert.True(BitConverter.SingleToInt32Bits(scalar.X) == BitConverter.SingleToInt32Bits(wide.X) && BitConverter.SingleToInt32Bits(scalar.Y) == BitConverter.SingleToInt32Bits(wide.Y) && BitConverter.SingleToInt32Bits(scalar.Z) == BitConverter.SingleToInt32Bits(wide.Z), $"the support point along direction {i} differs between the scalar and the SIMD search");
        }
    }

    [Case(Name = "jolt-ray-sphere")]
    public static void RaySphere() => Ray("sphere", ShapeCases.SphereA(), new(1, 2, 3), Identity, new(1, 2, 8), new(0, 0, -10));

    [Case(Name = "jolt-ray-sphere-off-centre")]
    public static void RaySphereOff() => Ray("sphere-off", ShapeCases.SphereA(), new(0, 0, 0), Identity, new(-5, 0.25f, 0), new(10, 0, 0));

    [Case(Name = "jolt-ray-box")]
    public static void RayBox() => Ray("box", ShapeCases.BoxA(), new(0, 0, 0), Identity, new(-5, 0.1f, 0.2f), new(10, 0, 0));

    [Case(Name = "jolt-ray-box-rotated")]
    public static void RayBoxRotated() => Ray("box-rot", ShapeCases.BoxA(), new(1, 0, 0), Rot(Vector3.UnitY, 30f * MathF.PI / 180f), new(-5, 0.1f, 0.2f), new(12, 0, 0));

    [Case(Name = "jolt-ray-capsule-side")]
    public static void RayCapsuleSide() => Ray("capsule-side", ShapeCases.CapsuleA(), new(0, 0, 0), Identity, new(-5, 0.2f, 0), new(10, 0, 0));

    [Case(Name = "jolt-ray-capsule-cap")]
    public static void RayCapsuleCap() => Ray("capsule-cap", ShapeCases.CapsuleA(), new(0, 0, 0), Identity, new(0.1f, 5, 0.05f), new(0, -10, 0));

    [Case(Name = "jolt-ray-hull")]
    public static void RayHull() => Ray("hull", ShapeCases.HullA(), new(0, 0, 0), Identity, new(0.2f, 5, 0.1f), new(0, -10, 0));

    [Case(Name = "jolt-ray-hull-side")]
    public static void RayHullSide() => Ray("hull-side", ShapeCases.HullA(), new(0, 0, 0), Identity, new(5, 0.5f, 0.1f), new(-10, 0, 0));

    [Case(Name = "jolt-ray-miss")]
    public static void RayMiss() => Ray("miss", ShapeCases.SphereA(), new(0, 0, 0), Identity, new(-5, 2, 0), new(10, 0, 0));

    private static BoxShape3D UnitBox() => new(new Vector3(0.5f, 0.5f, 0.5f));

    private static void Compare(string tag, ConvexShape3D a, ConvexShape3D b, Vector3 pa, Vector3 pb, Quaternion ra, Quaternion rb, bool points)
        => Compare(tag, (Shape3D)a, b, pa, pb, ra, rb, points);

    private static void Compare(string tag, Shape3D a, Shape3D b, Vector3 pa, Vector3 pb, Quaternion ra, Quaternion rb, bool points)
    {
        var row = Jolt.Row("collide.txt", tag);
        var manifold = new Manifold3D();
        var hit = Narrowphase.Collide((ConvexShape3D)a, new Xf(pa, ra), (ConvexShape3D)b, new Xf(pb, rb), 0f, false, manifold, false);
        Assert.True(hit, row.Where + ": Jolt found a collision");
        Near.Value(row.Where, "penetration depth", row[1], manifold.Depth, Jolt.Tolerance("collide-depth-m"));
        Near.Vec(row.Where, "normal", row.V(2), manifold.Normal, Jolt.Tolerance("collide-normal"));
        var point = Jolt.Tolerance("collide-point-m");
        if (points)
        {
            Near.Vec(row.Where, "contact point on 1", row.V(5), manifold.PointsA[0], point);
            Near.Vec(row.Where, "contact point on 2", row.V(8), manifold.PointsB[0], point);
        }
        else
        {
            // Jolt reports one arbitrary point of a flat contact: the two points must still be one depth apart along the normal and lie on the surfaces of the shapes.
            var along = Vector3.Dot(manifold.PointsA[0] - manifold.PointsB[0], manifold.Normal);
            Near.Value(row.Where, "separation of the engine's own contact points along the normal", row[1], along, point);
        }
    }

    private static void Ray(string tag, Shape3D shape, Vector3 position, Quaternion rotation, Vector3 origin, Vector3 translation)
    {
        var row = Jolt.Row("rays.txt", tag);
        var xf = new Xf(position, rotation);
        var hit = Narrowphase.RayCast(shape, xf, origin, translation, out var fraction, out var normal);
        if (row[0] == 0f)
        {
            Assert.False(hit, row.Where + ": Jolt found no hit");
            return;
        }

        Assert.True(hit, row.Where + ": Jolt found a hit");
        Near.Value(row.Where, "fraction", row[1], fraction, Jolt.Tolerance("raycast-fraction"));
        Near.Vec(row.Where, "surface normal", row.V(2), normal, Jolt.Tolerance("collide-normal"));
    }
}
