using System;
using System.Numerics;
using DotNetGE.Ecs;

namespace DotNetGE.Physics2D;

/// <summary>The kinds of joint (ADR 0019).</summary>
public enum JointKind2D : byte
{
    /// <summary>Pins two Bodies at a point and lets them rotate about it; optional spring, limit and motor.</summary>
    Revolute = 0,

    /// <summary>Lets one Body slide along an axis of the other with no relative rotation; optional spring, limit and motor.</summary>
    Prismatic = 1,

    /// <summary>Keeps two anchor points at a distance, as a rod or a spring; optional limits and motor.</summary>
    Distance = 2,

    /// <summary>Glues two Bodies together, optionally softly.</summary>
    Weld = 3,

    /// <summary>Pulls one Body's anchor towards a target point like a soft pin, for dragging.</summary>
    Mouse = 4,

    /// <summary>Drives one Body towards a relative pose with bounded force and torque.</summary>
    Motor = 5,
}

/// <summary>Switches of a <see cref="Joint2D"/>.</summary>
[Flags]
public enum JointFlags2D : byte
{
    /// <summary>None.</summary>
    None = 0,

    /// <summary>The joint's spring is on (revolute, prismatic, distance).</summary>
    Spring = 1,

    /// <summary>The joint's limit is on (revolute, prismatic, distance).</summary>
    Limit = 2,

    /// <summary>The joint's motor is on (revolute, prismatic, distance).</summary>
    MotorEnabled = 4,

    /// <summary>The two Bodies still collide with each other.</summary>
    CollideConnected = 8,
}

/// <summary>
/// A joint between two Bodies (ADR 0019), as a Component on its own Entity. One flat shape serves every kind; each kind reads the fields its summary names.
/// The joint's accumulated impulses are derived Scene state and are rebuilt, not stored.
/// </summary>
[Component]
public partial struct Joint2D
{
    /// <summary>The first Body's Entity.</summary>
    public Entity BodyA;

    /// <summary>The second Body's Entity. For a <see cref="JointKind2D.Mouse"/> joint, the Body that is dragged.</summary>
    public Entity BodyB;

    /// <summary>The kind of joint.</summary>
    public JointKind2D Kind;

    /// <summary>The switches.</summary>
    public JointFlags2D Flags;

    /// <summary>The anchor on <see cref="BodyA"/> in its local space. Revolute, prismatic, distance, weld.</summary>
    public Vector2 LocalAnchorA;

    /// <summary>The anchor on <see cref="BodyB"/> in its local space. Revolute, prismatic, distance, weld.</summary>
    public Vector2 LocalAnchorB;

    /// <summary>The prismatic axis in <see cref="BodyA"/>'s local space, unit length.</summary>
    public Vector2 LocalAxisA;

    /// <summary>BodyB's angle minus BodyA's angle when the joint is at rest, in radians. Revolute, prismatic, weld.</summary>
    public float ReferenceAngle;

    /// <summary>The rest length of a distance joint.</summary>
    public float Length;

    /// <summary>The lower limit: an angle (revolute), a translation (prismatic) or a length (distance).</summary>
    public float Lower;

    /// <summary>The upper limit: an angle (revolute), a translation (prismatic) or a length (distance).</summary>
    public float Upper;

    /// <summary>The spring stiffness in Hertz (revolute, prismatic, distance); the linear stiffness of a weld (0 is rigid); the stiffness of a mouse joint.</summary>
    public float Hertz;

    /// <summary>The spring damping ratio, matching <see cref="Hertz"/>.</summary>
    public float DampingRatio;

    /// <summary>The angular stiffness of a weld in Hertz; 0 is rigid.</summary>
    public float AngularHertz;

    /// <summary>The angular damping ratio of a weld.</summary>
    public float AngularDampingRatio;

    /// <summary>The motor's target speed: radians per second (revolute) or metres per second (prismatic, distance).</summary>
    public float MotorSpeed;

    /// <summary>The motor's largest torque (revolute) or force (prismatic, distance).</summary>
    public float MaxMotorForce;

    /// <summary>The point a mouse joint pulls towards, in world space.</summary>
    public Vector2 Target;

    /// <summary>The largest force of a mouse joint.</summary>
    public float MaxForce;

    /// <summary>The target offset of a motor joint in <see cref="BodyA"/>'s local space.</summary>
    public Vector2 LinearOffset;

    /// <summary>The target angle of a motor joint relative to <see cref="BodyA"/>, in radians.</summary>
    public float AngularOffset;

    /// <summary>The largest torque of a motor joint.</summary>
    public float MaxTorque;

    /// <summary>How strongly a motor joint corrects its position error, 0 to 1.</summary>
    public float CorrectionFactor;

    /// <summary>A revolute joint at the world point <paramref name="worldAnchor"/>, given each Body's current pose.</summary>
    public static Joint2D Revolute(Entity bodyA, Entity bodyB, Vector2 localAnchorA, Vector2 localAnchorB) => new()
    {
        Kind = JointKind2D.Revolute,
        BodyA = bodyA,
        BodyB = bodyB,
        LocalAnchorA = localAnchorA,
        LocalAnchorB = localAnchorB,
    };

    /// <summary>A distance joint holding the anchors <paramref name="length"/> apart.</summary>
    public static Joint2D Distance(Entity bodyA, Entity bodyB, Vector2 localAnchorA, Vector2 localAnchorB, float length) => new()
    {
        Kind = JointKind2D.Distance,
        BodyA = bodyA,
        BodyB = bodyB,
        LocalAnchorA = localAnchorA,
        LocalAnchorB = localAnchorB,
        Length = length,
        Lower = 0f,
        Upper = 100000f,
    };

    /// <summary>A prismatic joint sliding along <paramref name="localAxisA"/>.</summary>
    public static Joint2D Prismatic(Entity bodyA, Entity bodyB, Vector2 localAnchorA, Vector2 localAnchorB, Vector2 localAxisA) => new()
    {
        Kind = JointKind2D.Prismatic,
        BodyA = bodyA,
        BodyB = bodyB,
        LocalAnchorA = localAnchorA,
        LocalAnchorB = localAnchorB,
        LocalAxisA = Vector2.Normalize(localAxisA),
    };

    /// <summary>A weld joint.</summary>
    public static Joint2D Weld(Entity bodyA, Entity bodyB, Vector2 localAnchorA, Vector2 localAnchorB) => new()
    {
        Kind = JointKind2D.Weld,
        BodyA = bodyA,
        BodyB = bodyB,
        LocalAnchorA = localAnchorA,
        LocalAnchorB = localAnchorB,
    };

    /// <summary>A mouse joint dragging <paramref name="body"/> towards <paramref name="target"/>.</summary>
    public static Joint2D Mouse(Entity anchorBody, Entity body, Vector2 target, float maxForce) => new()
    {
        Kind = JointKind2D.Mouse,
        BodyA = anchorBody,
        BodyB = body,
        Target = target,
        MaxForce = maxForce,
        Hertz = 5f,
        DampingRatio = 0.7f,
    };

    /// <summary>A motor joint holding <paramref name="bodyB"/> at the offset from <paramref name="bodyA"/>.</summary>
    public static Joint2D Motor(Entity bodyA, Entity bodyB, Vector2 linearOffset, float angularOffset, float maxForce, float maxTorque) => new()
    {
        Kind = JointKind2D.Motor,
        BodyA = bodyA,
        BodyB = bodyB,
        LinearOffset = linearOffset,
        AngularOffset = angularOffset,
        MaxForce = maxForce,
        MaxTorque = maxTorque,
        CorrectionFactor = 0.3f,
    };
}
