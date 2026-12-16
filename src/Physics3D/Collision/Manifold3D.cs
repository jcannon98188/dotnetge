using System.Numerics;

namespace DotNetGE.Physics3D;

/// <summary>
/// The contact between two convex shapes: a unit normal from shape A to shape B, the penetration depth along it (negative when the shapes are apart but inside the speculative
/// margin), and up to four contact points as pairs of world points, one on each surface.
/// </summary>
internal sealed class Manifold3D
{
    public const int MaxPoints = 4;

    public Vector3 Normal;
    public float Depth;
    public int Count;
    public readonly Vector3[] PointsA = new Vector3[MaxPoints];
    public readonly Vector3[] PointsB = new Vector3[MaxPoints];

    public void Clear()
    {
        Normal = Vector3.UnitY;
        Depth = 0f;
        Count = 0;
    }

    /// <summary>The distance along the normal by which point <paramref name="i"/> penetrates: positive when the surfaces overlap there.</summary>
    public float Penetration(int i) => Jm.Dot(PointsA[i] - PointsB[i], Normal);
}
