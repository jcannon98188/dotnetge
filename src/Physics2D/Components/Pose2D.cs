using System;
using System.Numerics;
using DotNetGE.Ecs;

namespace DotNetGE.Physics2D;

/// <summary>
/// The world pose of a 2D Body: position in the XY plane and a rotation about Z stored as its cosine and sine, so the physics step reads and writes
/// it without trigonometry (ADR 0011, ADR 0019). A dynamic Body's pose is written by the step; a static or kinematic Body's pose is read at step start.
/// The Transform family of the render foundation will own this role when it lands (engine-v1-build/21); until then <see cref="Pose2D"/> is the
/// Component the step reads and writes and the one a game positions Bodies with.
/// </summary>
[Component]
public partial struct Pose2D
{
    /// <summary>The position of the Body origin in world units (metres).</summary>
    public Vector2 Position;

    /// <summary>The cosine of the rotation about Z.</summary>
    public float Cos;

    /// <summary>The sine of the rotation about Z.</summary>
    public float Sin;

    /// <summary>The identity pose at <paramref name="position"/>.</summary>
    public static Pose2D At(Vector2 position) => new() { Position = position, Cos = 1f, Sin = 0f };

    /// <summary>A pose at <paramref name="position"/> rotated by <paramref name="angle"/> radians.</summary>
    public static Pose2D At(Vector2 position, float angle) => new() { Position = position, Cos = MathF.Cos(angle), Sin = MathF.Sin(angle) };

    /// <summary>The rotation in radians, in (-pi, pi].</summary>
    public readonly float Angle => MathF.Atan2(Sin, Cos);
}
