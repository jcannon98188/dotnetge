using System;
using System.Numerics;
using DotNetGE.Ecs;

namespace DotNetGE.Physics3D;

/// <summary>The kinds of joint (ADR 0019).</summary>
public enum JointKind3D : byte
{
    /// <summary>Pins two Bodies at a point and lets them rotate freely about it.</summary>
    Point = 0,

    /// <summary>Pins two Bodies at a point and lets them rotate about one axis; optional angle limit and velocity motor.</summary>
    Hinge = 1,

    /// <summary>Lets one Body slide along an axis of the other with no relative rotation; optional range limit and velocity motor.</summary>
    Slider = 2,

    /// <summary>Glues two Bodies together.</summary>
    Fixed = 3,

    /// <summary>Keeps two anchor points at a distance, as a rod, or between limits, as a rope.</summary>
    Distance = 4,

    /// <summary>Pins two Bodies at a point and keeps one axis of the second within a cone around one axis of the first.</summary>
    Cone = 5,
}

/// <summary>Switches of a <see cref="Joint3D"/>.</summary>
[Flags]
public enum JointFlags3D : byte
{
    /// <summary>None.</summary>
    None = 0,

    /// <summary>The joint's limit is on (hinge angle, slider range, distance range).</summary>
    Limit = 1,

    /// <summary>The joint's velocity motor is on (hinge, slider).</summary>
    MotorEnabled = 2,

    /// <summary>The two Bodies still collide with each other.</summary>
    CollideConnected = 4,
}

/// <summary>
/// A joint between two Bodies (ADR 0019), as a Component on its own Entity. One flat shape serves every kind; each kind reads the fields its summary names. Anchors and
/// axes are in each Body's own space (its origin and rotation), and the joint is at rest when they coincide in the world. The joint's accumulated impulses are derived
/// Scene state and are rebuilt, not stored. To fix a Body in the world, join it to a static Body.
/// </summary>
[Component]
public partial struct Joint3D
{
    /// <summary>The first Body's Entity.</summary>
    public Entity BodyA;

    /// <summary>The second Body's Entity.</summary>
    public Entity BodyB;

    /// <summary>The kind of joint.</summary>
    public JointKind3D Kind;

    /// <summary>The switches.</summary>
    public JointFlags3D Flags;

    /// <summary>The anchor on <see cref="BodyA"/>.</summary>
    public Vector3 LocalAnchorA;

    /// <summary>The anchor on <see cref="BodyB"/>.</summary>
    public Vector3 LocalAnchorB;

    /// <summary>The hinge, slider or cone axis in <see cref="BodyA"/>'s space, unit length.</summary>
    public Vector3 LocalAxisA;

    /// <summary>The same axis in <see cref="BodyB"/>'s space; the zero vector means the same as <see cref="LocalAxisA"/> (the Bodies are aligned at rest).</summary>
    public Vector3 LocalAxisB;

    /// <summary>A direction perpendicular to the hinge axis in <see cref="BodyA"/>'s space: where the hinge angle is zero. The zero vector picks one.</summary>
    public Vector3 LocalNormalA;

    /// <summary>The same direction in <see cref="BodyB"/>'s space; the zero vector means the same as <see cref="LocalNormalA"/>.</summary>
    public Vector3 LocalNormalB;

    /// <summary>The rotation of <see cref="BodyB"/> relative to <see cref="BodyA"/> when a fixed joint is at rest; the zero quaternion is the identity.</summary>
    public Quaternion ReferenceRotation;

    /// <summary>The rest length of a distance joint; it is held exactly unless <see cref="JointFlags3D.Limit"/> sets a range.</summary>
    public float Length;

    /// <summary>The lower limit: an angle in radians (hinge), a translation in metres (slider) or a length (distance).</summary>
    public float Lower;

    /// <summary>The upper limit, in the unit of <see cref="Lower"/>.</summary>
    public float Upper;

    /// <summary>The half angle of the cone of a cone joint, in radians.</summary>
    public float ConeHalfAngle;

    /// <summary>The motor's target speed: radians per second (hinge) or metres per second (slider).</summary>
    public float MotorSpeed;

    /// <summary>The motor's largest torque (hinge) or force (slider).</summary>
    public float MaxMotorForce;

    /// <summary>A point joint at the anchors.</summary>
    public static Joint3D Point(Entity bodyA, Entity bodyB, Vector3 localAnchorA, Vector3 localAnchorB) => Make(JointKind3D.Point, bodyA, bodyB, localAnchorA, localAnchorB);

    /// <summary>A hinge turning about <paramref name="localAxisA"/> (and the same axis of body B), with the bodies aligned at rest.</summary>
    public static Joint3D Hinge(Entity bodyA, Entity bodyB, Vector3 localAnchorA, Vector3 localAnchorB, Vector3 localAxisA)
    {
        var j = Make(JointKind3D.Hinge, bodyA, bodyB, localAnchorA, localAnchorB);
        j.LocalAxisA = Vector3.Normalize(localAxisA);
        return j;
    }

    /// <summary>A slider along <paramref name="localAxisA"/>, with the bodies aligned at rest.</summary>
    public static Joint3D Slider(Entity bodyA, Entity bodyB, Vector3 localAnchorA, Vector3 localAnchorB, Vector3 localAxisA)
    {
        var j = Make(JointKind3D.Slider, bodyA, bodyB, localAnchorA, localAnchorB);
        j.LocalAxisA = Vector3.Normalize(localAxisA);
        return j;
    }

    /// <summary>A fixed joint holding the bodies in the relative pose they have when the anchors coincide and <paramref name="referenceRotation"/> relates their rotations.</summary>
    public static Joint3D Fixed(Entity bodyA, Entity bodyB, Vector3 localAnchorA, Vector3 localAnchorB, Quaternion referenceRotation = default)
    {
        var j = Make(JointKind3D.Fixed, bodyA, bodyB, localAnchorA, localAnchorB);
        j.ReferenceRotation = referenceRotation;
        return j;
    }

    /// <summary>A distance joint holding the anchors <paramref name="length"/> apart.</summary>
    public static Joint3D Distance(Entity bodyA, Entity bodyB, Vector3 localAnchorA, Vector3 localAnchorB, float length)
    {
        var j = Make(JointKind3D.Distance, bodyA, bodyB, localAnchorA, localAnchorB);
        j.Length = length;
        return j;
    }

    /// <summary>A cone joint keeping axis <paramref name="localAxisA"/> of body B within <paramref name="halfAngle"/> of the same axis of body A.</summary>
    public static Joint3D Cone(Entity bodyA, Entity bodyB, Vector3 localAnchorA, Vector3 localAnchorB, Vector3 localAxisA, float halfAngle)
    {
        var j = Make(JointKind3D.Cone, bodyA, bodyB, localAnchorA, localAnchorB);
        j.LocalAxisA = Vector3.Normalize(localAxisA);
        j.ConeHalfAngle = halfAngle;
        return j;
    }

    private static Joint3D Make(JointKind3D kind, Entity bodyA, Entity bodyB, Vector3 localAnchorA, Vector3 localAnchorB) => new()
    {
        Kind = kind,
        BodyA = bodyA,
        BodyB = bodyB,
        LocalAnchorA = localAnchorA,
        LocalAnchorB = localAnchorB,
    };
}
