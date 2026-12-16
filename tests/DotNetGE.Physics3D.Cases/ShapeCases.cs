using System;
using System.Numerics;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Physics3D.Cases;

/// <summary>
/// Mass properties and bounds of the shapes against the Recorded Oracle Outputs of Jolt (ADR 0020): each Case builds the shape the recording names and compares mass,
/// the inertia tensor about the centre of mass, the centre of mass, the local bounds and the inner radius.
/// </summary>
public static class ShapeCases
{
    internal static Vector3[] Wedge() =>
    [
        new(-1f, 0f, -0.5f), new(1f, 0f, -0.5f), new(1f, 0f, 0.5f), new(-1f, 0f, 0.5f),
        new(-0.5f, 1f, -0.25f), new(0.5f, 1f, -0.25f), new(0.5f, 1f, 0.25f), new(-0.5f, 1f, 0.25f),
    ];

    internal static Vector3[] Cube(float h)
    {
        var p = new Vector3[8];
        for (var i = 0; i < 8; i++)
        {
            p[i] = new Vector3((i & 1) != 0 ? h : -h, (i & 2) != 0 ? h : -h, (i & 4) != 0 ? h : -h);
        }

        return p;
    }

    internal static Shape3D BoxA() => new BoxShape3D(new Vector3(0.5f, 0.25f, 0.75f));

    internal static Shape3D SphereA() => new SphereShape3D(0.5f);

    internal static Shape3D CapsuleA() => new CapsuleShape3D(0.5f, 0.25f);

    internal static Shape3D HullA() => new HullShape3D(HullData.Build(Wedge()));

    internal static Shape3D CubeHull() => new HullShape3D(HullData.Build(Cube(0.5f)));

    [Case(Name = "jolt-shape-box")]
    public static void Box() => Compare("box", BoxA(), 1000f);

    [Case(Name = "jolt-shape-sphere")]
    public static void Sphere() => Compare("sphere", SphereA(), 1000f);

    [Case(Name = "jolt-shape-capsule")]
    public static void Capsule() => Compare("capsule", CapsuleA(), 1000f);

    [Case(Name = "jolt-shape-hull")]
    public static void Hull() => Compare("hull", HullA(), 1000f);

    [Case(Name = "jolt-shape-box-density")]
    public static void BoxDensity() => Compare("box-d250", BoxA(), 250f);

    private static void Compare(string tag, Shape3D shape, float density)
    {
        var row = Jolt.Row("shapes.txt", tag);
        var relative = Jolt.Tolerance("mass-relative");
        var mass = shape.ComputeMass(density);

        Near.Value(row.Where, "mass", row[0], mass.Mass, row[0] * relative);
        var scale = row[1] + row[2] + row[3];
        Near.Value(row.Where, "inertia xx", row[1], mass.Inertia.C0.X, row[1] * relative);
        Near.Value(row.Where, "inertia yy", row[2], mass.Inertia.C1.Y, row[2] * relative);
        Near.Value(row.Where, "inertia zz", row[3], mass.Inertia.C2.Z, row[3] * relative);
        Near.Value(row.Where, "inertia xy", row[4], mass.Inertia.C0.Y, scale * relative);
        Near.Value(row.Where, "inertia xz", row[5], mass.Inertia.C0.Z, scale * relative);
        Near.Value(row.Where, "inertia yz", row[6], mass.Inertia.C1.Z, scale * relative);

        var position = Jolt.Tolerance("shape-geometry-m");
        Near.Vec(row.Where, "centre of mass", row.V(7), shape.Com, position);

        // Jolt measures the local bounds from the centre of mass; the engine keeps them in the shape's own space.
        Near.Vec(row.Where, "bounds min", row.V(10) + row.V(7), shape.LocalBounds.Min, position);
        Near.Vec(row.Where, "bounds max", row.V(13) + row.V(7), shape.LocalBounds.Max, position);
        Near.Value(row.Where, "inner radius", row[16], shape.InnerRadius, position);
    }
}
