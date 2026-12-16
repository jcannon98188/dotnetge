using System.Numerics;

namespace DotNetGE.Physics3D;

/// <summary>A rigid transform: a rotation followed by a translation. The engine's own type so every operation goes through <see cref="Jm"/>'s fixed operation order.</summary>
internal readonly struct Xf
{
    public readonly Vector3 P;
    public readonly Quaternion Q;

    public Xf(Vector3 position, Quaternion rotation)
    {
        P = position;
        Q = rotation;
    }

    public static Xf Identity => new(Vector3.Zero, Quaternion.Identity);

    /// <summary>Local point to world point.</summary>
    public Vector3 Apply(Vector3 local) => P + Jm.Rotate(Q, local);

    /// <summary>World point to local point.</summary>
    public Vector3 ApplyInverse(Vector3 world) => Jm.RotateInverse(Q, world - P);

    /// <summary>Local direction to world direction.</summary>
    public Vector3 Rotate(Vector3 local) => Jm.Rotate(Q, local);

    /// <summary>World direction to local direction.</summary>
    public Vector3 RotateInverse(Vector3 world) => Jm.RotateInverse(Q, world);
}
