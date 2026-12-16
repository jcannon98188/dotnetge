using System;
using System.Numerics;

namespace DotNetGE.Core.Cases;

/// <summary>
/// The deliberately naive, test-only model of the Transform family (ADR 0011, ADR 0020): a position, a rotation and a scale in double precision, composed as
/// scale then rotation then translation with the row-vector convention of <see cref="Matrix4x4"/>. It shares no code with the engine: the engine works in
/// single precision on <see cref="Matrix4x4"/> and <see cref="Quaternion"/>, this model works in plain <see cref="double"/> arrays written out by hand.
/// </summary>
internal readonly struct RefTrs
{
    public RefTrs(double[] position, double[] rotation, double[] scale)
    {
        Position = position;
        Rotation = rotation;
        Scale = scale;
    }

    /// <summary>x, y, z.</summary>
    public double[] Position { get; }

    /// <summary>x, y, z, w; unit length.</summary>
    public double[] Rotation { get; }

    /// <summary>x, y, z.</summary>
    public double[] Scale { get; }

    public Vector3 PositionF => new((float)Position[0], (float)Position[1], (float)Position[2]);

    public Quaternion RotationF => new((float)Rotation[0], (float)Rotation[1], (float)Rotation[2], (float)Rotation[3]);

    public Vector3 ScaleF => new((float)Scale[0], (float)Scale[1], (float)Scale[2]);
}

/// <summary>The reference arithmetic: composing, multiplying and interpolating in double precision.</summary>
internal static class TransformReference
{
    /// <summary>A random Transform: position within 50 m of the origin, any rotation, each scale axis in [0.25, 4].</summary>
    public static RefTrs Random(ref DotNetGE.Testing.Cases.SeededRandom rng)
    {
        var position = new[] { Range(ref rng, -50, 50), Range(ref rng, -50, 50), Range(ref rng, -50, 50) };
        var scale = new[] { Range(ref rng, 0.25, 4), Range(ref rng, 0.25, 4), Range(ref rng, 0.25, 4) };
        return new RefTrs(position, RandomRotation(ref rng), scale);
    }

    /// <summary>A random unit quaternion, from four uniform components that fall inside the unit ball so the direction is uniform.</summary>
    public static double[] RandomRotation(ref DotNetGE.Testing.Cases.SeededRandom rng)
    {
        while (true)
        {
            var q = new[] { Range(ref rng, -1, 1), Range(ref rng, -1, 1), Range(ref rng, -1, 1), Range(ref rng, -1, 1) };
            var length = Math.Sqrt((q[0] * q[0]) + (q[1] * q[1]) + (q[2] * q[2]) + (q[3] * q[3]));
            if (length is > 0.2 and <= 1)
            {
                return [q[0] / length, q[1] / length, q[2] / length, q[3] / length];
            }
        }
    }

    public static double Range(ref DotNetGE.Testing.Cases.SeededRandom rng, double min, double max) => min + ((max - min) * rng.NextDouble());

    /// <summary>The 4x4 matrix (row-major, translation in the last row) that scales, then rotates, then translates.</summary>
    public static double[] Compose(in RefTrs t)
    {
        double x = t.Rotation[0], y = t.Rotation[1], z = t.Rotation[2], w = t.Rotation[3];
        double sx = t.Scale[0], sy = t.Scale[1], sz = t.Scale[2];

        // The rotation of a row vector by a unit quaternion: each row is the image of one basis vector.
        var r00 = 1 - (2 * ((y * y) + (z * z)));
        var r01 = 2 * ((x * y) + (z * w));
        var r02 = 2 * ((x * z) - (y * w));
        var r10 = 2 * ((x * y) - (z * w));
        var r11 = 1 - (2 * ((x * x) + (z * z)));
        var r12 = 2 * ((y * z) + (x * w));
        var r20 = 2 * ((x * z) + (y * w));
        var r21 = 2 * ((y * z) - (x * w));
        var r22 = 1 - (2 * ((x * x) + (y * y)));

        return
        [
            r00 * sx, r01 * sx, r02 * sx, 0,
            r10 * sy, r11 * sy, r12 * sy, 0,
            r20 * sz, r21 * sz, r22 * sz, 0,
            t.Position[0], t.Position[1], t.Position[2], 1,
        ];
    }

    /// <summary>The matrix of a child with local matrix <paramref name="child"/> under a parent with world matrix <paramref name="parent"/>: row vectors, so child first.</summary>
    public static double[] Multiply(double[] child, double[] parent)
    {
        var result = new double[16];
        for (var row = 0; row < 4; row++)
        {
            for (var column = 0; column < 4; column++)
            {
                double sum = 0;
                for (var k = 0; k < 4; k++)
                {
                    sum += child[(row * 4) + k] * parent[(k * 4) + column];
                }

                result[(row * 4) + column] = sum;
            }
        }

        return result;
    }

    /// <summary>The Transform a Renderer draws between two Fixed Updates (ADR 0011): position and scale per component, rotation by shortest-arc spherical interpolation.</summary>
    public static RefTrs Interpolate(in RefTrs previous, in RefTrs current, double alpha)
    {
        var position = new double[3];
        var scale = new double[3];
        for (var i = 0; i < 3; i++)
        {
            position[i] = previous.Position[i] + ((current.Position[i] - previous.Position[i]) * alpha);
            scale[i] = previous.Scale[i] + ((current.Scale[i] - previous.Scale[i]) * alpha);
        }

        return new RefTrs(position, Slerp(previous.Rotation, current.Rotation, alpha), scale);
    }

    public static double[] Slerp(double[] a, double[] b, double t)
    {
        var dot = (a[0] * b[0]) + (a[1] * b[1]) + (a[2] * b[2]) + (a[3] * b[3]);
        var sign = dot < 0 ? -1.0 : 1.0;
        dot *= sign;
        var theta = Math.Acos(Math.Min(1.0, dot));
        double wa, wb;
        if (Math.Sin(theta) < 1e-9)
        {
            wa = 1 - t;
            wb = t;
        }
        else
        {
            wa = Math.Sin((1 - t) * theta) / Math.Sin(theta);
            wb = Math.Sin(t * theta) / Math.Sin(theta);
        }

        var q = new double[4];
        for (var i = 0; i < 4; i++)
        {
            q[i] = (wa * a[i]) + (wb * sign * b[i]);
        }

        var length = Math.Sqrt((q[0] * q[0]) + (q[1] * q[1]) + (q[2] * q[2]) + (q[3] * q[3]));
        for (var i = 0; i < 4; i++)
        {
            q[i] /= length;
        }

        return q;
    }

    public static double[] ToDoubles(in Matrix4x4 m) =>
    [
        m.M11, m.M12, m.M13, m.M14,
        m.M21, m.M22, m.M23, m.M24,
        m.M31, m.M32, m.M33, m.M34,
        m.M41, m.M42, m.M43, m.M44,
    ];

    /// <summary>
    /// The largest difference between corresponding elements of two matrices, each measured relative to the expected element when that is larger than 1
    /// and absolutely otherwise, so a translation of 50 m and a rotation element near 0 are held to the same standard.
    /// </summary>
    public static double MaxDifference(double[] expected, in Matrix4x4 actual)
    {
        var a = ToDoubles(actual);
        var worst = 0.0;
        for (var i = 0; i < 16; i++)
        {
            worst = Math.Max(worst, Math.Abs(expected[i] - a[i]) / Math.Max(1.0, Math.Abs(expected[i])));
        }

        return worst;
    }
}
