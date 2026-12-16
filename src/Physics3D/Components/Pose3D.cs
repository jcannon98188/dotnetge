using System.Numerics;
using DotNetGE.Ecs;

namespace DotNetGE.Physics3D;

/// <summary>
/// The world pose of a 3D Body: the position of the Body origin and its rotation (ADR 0011, ADR 0019). A dynamic Body's pose is written by the step; a static or
/// kinematic Body's pose is read at step start. The Transform family of the render foundation will own this role when it lands (engine-v1-build/21); until then
/// <see cref="Pose3D"/> is the Component the step reads and writes and the one a game positions Bodies with. A rotation of zero length is taken as the identity.
/// </summary>
[Component]
public partial struct Pose3D
{
    /// <summary>The position of the Body origin in world units (metres).</summary>
    public Vector3 Position;

    /// <summary>The rotation of the Body, a unit quaternion.</summary>
    public Quaternion Rotation;

    /// <summary>The identity rotation at <paramref name="position"/>.</summary>
    public static Pose3D At(Vector3 position) => new() { Position = position, Rotation = Quaternion.Identity };

    /// <summary>A pose at <paramref name="position"/> with <paramref name="rotation"/>.</summary>
    public static Pose3D At(Vector3 position, Quaternion rotation) => new() { Position = position, Rotation = rotation };
}
