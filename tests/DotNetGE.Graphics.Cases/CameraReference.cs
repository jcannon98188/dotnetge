using System;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Graphics.Cases;

/// <summary>
/// The test-only model of a camera's pose (ADR 0020): a unit quaternion and a position in double precision, with a point carried between world and camera space by the
/// quaternion rotation formula <c>v' = v + 2w(q x v) + 2 q x (q x v)</c>. It shares no code with the engine, which builds 4x4 matrices in single precision.
/// </summary>
internal static class CameraReference
{
    /// <summary>A random unit quaternion, uniform on the sphere, from four components inside the unit ball.</summary>
    public static double[] RandomRotation(ref SeededRandom rng)
    {
        while (true)
        {
            var q = new[] { Random(ref rng), Random(ref rng), Random(ref rng), Random(ref rng) };
            var length = Math.Sqrt((q[0] * q[0]) + (q[1] * q[1]) + (q[2] * q[2]) + (q[3] * q[3]));
            if (length is > 0.2 and <= 1)
            {
                return [q[0] / length, q[1] / length, q[2] / length, q[3] / length];
            }
        }
    }

    private static double Random(ref SeededRandom rng) => (rng.NextDouble() * 2) - 1;

    private static double[] Cross(double[] a, double[] b) => [(a[1] * b[2]) - (a[2] * b[1]), (a[2] * b[0]) - (a[0] * b[2]), (a[0] * b[1]) - (a[1] * b[0])];

    /// <summary>Rotates <paramref name="v"/> by the unit quaternion <paramref name="q"/> (x, y, z, w).</summary>
    public static double[] Rotate(double[] q, double[] v)
    {
        double[] axis = [q[0], q[1], q[2]];
        var t = Cross(axis, v);
        var u = Cross(axis, t);
        return [v[0] + (2 * ((q[3] * t[0]) + u[0])), v[1] + (2 * ((q[3] * t[1]) + u[1])), v[2] + (2 * ((q[3] * t[2]) + u[2]))];
    }

    private static double[] Conjugate(double[] q) => [-q[0], -q[1], -q[2], q[3]];

    /// <summary>Where <paramref name="world"/> is in the space of a camera at <paramref name="position"/> turned by <paramref name="rotation"/>: undo the translation, then the rotation.</summary>
    public static double[] ToCameraSpace(double[] position, double[] rotation, double[] world) =>
        Rotate(Conjugate(rotation), [world[0] - position[0], world[1] - position[1], world[2] - position[2]]);

    /// <summary>The world position of a point given in camera space: rotate, then translate.</summary>
    public static double[] ToWorldSpace(double[] position, double[] rotation, double[] cameraSpace)
    {
        var rotated = Rotate(rotation, cameraSpace);
        return [rotated[0] + position[0], rotated[1] + position[1], rotated[2] + position[2]];
    }
}
