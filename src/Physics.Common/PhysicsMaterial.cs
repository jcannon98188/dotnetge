using System;

namespace DotNetGE.Physics;

/// <summary>
/// The surface properties of a Collider (ADR 0019). When two Colliders touch, friction is mixed by the geometric mean and restitution by the maximum,
/// the rules Box2D v3 uses.
/// </summary>
public readonly struct PhysicsMaterial
{
    /// <summary>Friction 0.6, no bounce and no rolling resistance.</summary>
    public static PhysicsMaterial Default => new(0.6f, 0f);

    /// <summary>Creates a material.</summary>
    /// <param name="friction">The Coulomb friction coefficient, 0 or more.</param>
    /// <param name="restitution">The bounciness, 0 for none to 1 for a perfect bounce.</param>
    /// <param name="rollingResistance">The resistance to rolling, as a coefficient scaled by the contact radius; 0 for none.</param>
    public PhysicsMaterial(float friction, float restitution, float rollingResistance = 0f)
    {
        Friction = friction;
        Restitution = restitution;
        RollingResistance = rollingResistance;
    }

    /// <summary>The Coulomb friction coefficient.</summary>
    public float Friction { get; }

    /// <summary>The bounciness.</summary>
    public float Restitution { get; }

    /// <summary>The rolling resistance coefficient.</summary>
    public float RollingResistance { get; }

    /// <summary>The friction between two materials: the geometric mean.</summary>
    public static float MixFriction(PhysicsMaterial a, PhysicsMaterial b) => MathF.Sqrt(a.Friction * b.Friction);

    /// <summary>The restitution between two materials: the larger of the two.</summary>
    public static float MixRestitution(PhysicsMaterial a, PhysicsMaterial b) => a.Restitution > b.Restitution ? a.Restitution : b.Restitution;
}
