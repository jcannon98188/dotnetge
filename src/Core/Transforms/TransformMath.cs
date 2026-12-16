using System.Numerics;

namespace DotNetGE.Transforms;

/// <summary>The arithmetic of the Transform family (ADR 0011): composing, decomposing and interpolating, in single precision with the row-vector convention of <see cref="Matrix4x4"/>.</summary>
[UnstableApi]
public static class TransformMath
{
    /// <summary>The matrix that scales, then rotates, then translates. A zero rotation counts as no rotation.</summary>
    public static Matrix4x4 Compose(Vector3 position, Quaternion rotation, Vector3 scale)
    {
        if (rotation == default)
        {
            rotation = Quaternion.Identity;
        }

        return Matrix4x4.CreateScale(scale) * Matrix4x4.CreateFromQuaternion(rotation) * Matrix4x4.CreateTranslation(position);
    }

    /// <summary>
    /// Splits <paramref name="matrix"/> into a position, a rotation and a scale. A negative determinant becomes a negative X scale. An axis with no length (a collapsed scale) gets a
    /// scale of zero and keeps the rotation of the other axes where it can; a matrix that cannot be split at all yields the identity rotation.
    /// </summary>
    public static void Decompose(in Matrix4x4 matrix, out Vector3 position, out Quaternion rotation, out Vector3 scale)
    {
        position = matrix.Translation;
        var x = new Vector3(matrix.M11, matrix.M12, matrix.M13);
        var y = new Vector3(matrix.M21, matrix.M22, matrix.M23);
        var z = new Vector3(matrix.M31, matrix.M32, matrix.M33);
        var sx = x.Length();
        var sy = y.Length();
        var sz = z.Length();
        scale = new Vector3(sx, sy, sz);
        if (sx < 1e-12f || sy < 1e-12f || sz < 1e-12f)
        {
            rotation = Quaternion.Identity;
            return;
        }

        x /= sx;
        y /= sy;
        z /= sz;
        if (Vector3.Dot(Vector3.Cross(x, y), z) < 0)
        {
            // A reflection: fold it into the X scale so the rest is a proper rotation.
            scale.X = -sx;
            x = -x;
        }

        var rotationMatrix = new Matrix4x4(x.X, x.Y, x.Z, 0, y.X, y.Y, y.Z, 0, z.X, z.Y, z.Z, 0, 0, 0, 0, 1);
        rotation = Quaternion.Normalize(Quaternion.CreateFromRotationMatrix(rotationMatrix));
    }

    /// <summary>The Transform of <paramref name="world"/> as the position, rotation and scale a <see cref="PreviousWorldTransform"/> keeps.</summary>
    public static PreviousWorldTransform Capture(in WorldTransform world)
    {
        Decompose(world.Matrix, out var position, out var rotation, out var scale);
        return new PreviousWorldTransform { Position = position, Rotation = rotation, Scale = scale };
    }

    /// <summary>
    /// The matrix a Renderer draws an <see cref="Interpolated"/> Entity with at <paramref name="alpha"/> (the Interpolation Alpha, 0 at <paramref name="previous"/> and 1 at <paramref name="current"/>):
    /// position and scale blended per component and rotation by shortest-arc spherical interpolation (ADR 0011).
    /// </summary>
    public static Matrix4x4 Interpolate(in PreviousWorldTransform previous, in WorldTransform current, float alpha)
    {
        if (!previous.HasValue)
        {
            return current.Matrix;
        }

        Decompose(current.Matrix, out var position, out var rotation, out var scale);
        var previousRotation = previous.Rotation == default ? Quaternion.Identity : previous.Rotation;
        return Compose(
            Vector3.Lerp(previous.Position, position, alpha),
            Quaternion.Slerp(previousRotation, rotation, alpha),
            Vector3.Lerp(previous.Scale, scale, alpha));
    }
}
