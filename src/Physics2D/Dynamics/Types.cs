// Derived from Box2D v3.1.1 (https://github.com/erincatto/box2d), Copyright (c) 2023 Erin Catto, MIT licence (see Box2D-LICENSE.txt).
// Port of the internal world types: body.h, shape.h, contact.h, island.h, solver_set.h, constraint_graph.h, sensor.h, joint.h, solver.h.

using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices;
using DotNetGE.Physics;

namespace DotNetGE.Physics2D;

/// <summary>Shape types in Box2D's order (b2ShapeType). The order matters for the contact registers.</summary>
internal enum ShapeType : byte
{
    Circle = 0,
    Capsule = 1,
    Segment = 2,
    Polygon = 3,
    ChainSegment = 4,
}

/// <summary>Constants for the id sets of the world (b2SetType).</summary>
internal static class SetType
{
    public const int Static = 0;
    public const int Disabled = 1;
    public const int Awake = 2;
    public const int FirstSleeping = 3;
}

/// <summary>Body, persistent part (b2Body).</summary>
internal struct Body
{
    public long UserData;
    public int SetIndex;
    public int LocalIndex;
    public int HeadContactKey;
    public int ContactCount;
    public int HeadShapeId;
    public int ShapeCount;
    public int HeadChainId;
    public int HeadJointKey;
    public int JointCount;
    public int IslandId;
    public int IslandPrev;
    public int IslandNext;
    public float Mass;
    public float Inertia;
    public float SleepThreshold;
    public float SleepTime;
    public int Id;
    public BodyType Type;
    public ushort Generation;
    public bool EnableSleep;
    public bool FixedRotation;
    public bool IsSpeedCapped;
    public bool IsMarked;

    /// <summary>The Body2D as given at creation (and updated by SetBodyState), returned by GetBodyState for the fields the world does not simulate.</summary>
    public Body2D Def;

    /// <summary>True for a body built from a frozen request: it is a static body for the simulation.</summary>
    public bool Frozen;
}

/// <summary>Body state of an awake body (b2BodyState): the hot data of the solver, 32 bytes.</summary>
internal struct BodyState
{
    public Vec2 LinearVelocity;
    public float AngularVelocity;
    public int Flags;
    public Vec2 DeltaPosition;
    public Rot DeltaRotation;

    public static BodyState Identity => new() { DeltaRotation = new Rot(1.0f, 0.0f) };
}

/// <summary>Body simulation data (b2BodySim).</summary>
internal struct BodySim
{
    public Xform Transform;
    public Vec2 Center;
    public Rot Rotation0;
    public Vec2 Center0;
    public Vec2 LocalCenter;
    public Vec2 Force;
    public float Torque;
    public float InvMass;
    public float InvInertia;
    public float MinExtent;
    public float MaxExtent;
    public float LinearDamping;
    public float AngularDamping;
    public float GravityScale;
    public int BodyId;
    public bool IsFast;
    public bool IsBullet;
    public bool IsSpeedCapped;
    public bool AllowFastRotation;
    public bool EnlargeAabb;

    public Sweep MakeSweep()
    {
        Sweep s;
        s.C1 = Center0;
        s.C2 = Center;
        s.Q1 = Rotation0;
        s.Q2 = Transform.Q;
        s.LocalCenter = LocalCenter;
        return s;
    }
}

/// <summary>Filter data of a shape (b2Filter).</summary>
internal struct Filter
{
    public ulong CategoryBits;
    public ulong MaskBits;
    public int GroupIndex;

    public static bool ShouldShapesCollide(in Filter a, in Filter b)
    {
        if (a.GroupIndex == b.GroupIndex && a.GroupIndex != 0)
        {
            return a.GroupIndex > 0;
        }

        return (a.MaskBits & b.CategoryBits) != 0 && (a.CategoryBits & b.MaskBits) != 0;
    }
}

/// <summary>A shape on a body (b2Shape).</summary>
internal struct Shape
{
    public int Id;
    public int BodyId;
    public int PrevShapeId;
    public int NextShapeId;
    public int SensorIndex;
    public ShapeType Type;
    public float Density;
    public float Friction;
    public float Restitution;
    public float RollingResistance;
    public float TangentSpeed;
    public Aabb Aabb;
    public Aabb FatAabb;
    public Vec2 LocalCentroid;
    public int ProxyKey;
    public Filter Filter;
    public long UserData;

    // The union of b2Shape: only the member selected by Type is meaningful.
    public Capsule Capsule;
    public Circle Circle;
    public Polygon Polygon;
    public Segment Segment;
    public ChainSegment ChainSegment;

    public ushort Generation;
    public bool EnableSensorEvents;
    public bool EnableContactEvents;
    public bool EnableHitEvents;
    public bool EnablePreSolveEvents;
    public bool EnlargedAabb;

    public float GetRadius()
    {
        switch (Type)
        {
            case ShapeType.Capsule:
                return Capsule.Radius;
            case ShapeType.Circle:
                return Circle.Radius;
            case ShapeType.Polygon:
                return Polygon.Radius;
            default:
                return 0.0f;
        }
    }
}

/// <summary>Contact flags kept in the persistent contact (b2ContactFlags).</summary>
internal static class ContactFlags
{
    public const uint Touching = 0x00000001;
    public const uint HitEvent = 0x00000002;
    public const uint EnableContactEvents = 0x00000004;
}

/// <summary>Contact sim flags (b2ContactSimFlags).</summary>
internal static class ContactSimFlags
{
    public const uint Touching = 0x00010000;
    public const uint Disjoint = 0x00020000;
    public const uint StartedTouching = 0x00040000;
    public const uint StoppedTouching = 0x00080000;
    public const uint EnableHitEvent = 0x00100000;
    public const uint EnablePreSolveEvents = 0x00200000;
}

/// <summary>Edge linking a contact into a body's contact list (b2ContactEdge).</summary>
internal struct ContactEdge
{
    public int BodyId;
    public int PrevKey;
    public int NextKey;
}

/// <summary>Persistent contact (b2Contact).</summary>
internal struct Contact
{
    public int SetIndex;
    public int ColorIndex;
    public int LocalIndex;
    public ContactEdge Edge0;
    public ContactEdge Edge1;
    public int ShapeIdA;
    public int ShapeIdB;
    public int IslandPrev;
    public int IslandNext;
    public int IslandId;
    public int ContactId;
    public uint Flags;
    public bool IsMarked;

    [UnscopedRef]

    public ref ContactEdge Edge(int index)
    {
        if (index == 0)
        {
            return ref Edge0;
        }

        return ref Edge1;
    }
}

/// <summary>Contact simulation data (b2ContactSim).</summary>
internal struct ContactSim
{
    public int ContactId;
    public int BodySimIndexA;
    public int BodySimIndexB;
    public int ShapeIdA;
    public int ShapeIdB;
    public float InvMassA;
    public float InvIA;
    public float InvMassB;
    public float InvIB;
    public Manifold Manifold;
    public float Friction;
    public float Restitution;
    public float RollingResistance;
    public float TangentSpeed;
    public uint SimFlags;
    public SimplexCache Cache;
}

/// <summary>Persistent island (b2Island).</summary>
internal struct Island
{
    public int SetIndex;
    public int LocalIndex;
    public int IslandId;
    public int HeadBody;
    public int TailBody;
    public int BodyCount;
    public int HeadContact;
    public int TailContact;
    public int ContactCount;
    public int HeadJoint;
    public int TailJoint;
    public int JointCount;
    public int ParentIsland;
    public int ConstraintRemoveCount;
}

/// <summary>Island simulation data (b2IslandSim).</summary>
internal struct IslandSim
{
    public int IslandId;
}

/// <summary>A solver set: the static set, the disabled set, the awake set or a sleeping set (b2SolverSet).</summary>
internal sealed class SolverSet
{
    public readonly StructList<BodySim> BodySims = new();
    public readonly StructList<BodyState> BodyStates = new();
    public readonly StructList<JointSim> JointSims = new();
    public readonly StructList<ContactSim> ContactSims = new();
    public readonly StructList<IslandSim> IslandSims = new();
    public int SetIndex;
}

/// <summary>Softness parameters of a constraint (b2Softness).</summary>
internal struct Softness
{
    public float BiasRate;
    public float MassScale;
    public float ImpulseScale;

    /// <summary>b2MakeSoft.</summary>
    public static Softness Make(float hertz, float zeta, float h)
    {
        if (hertz == 0.0f)
        {
            return new Softness { BiasRate = 0.0f, MassScale = 1.0f, ImpulseScale = 0.0f };
        }

        float omega = 2.0f * Constants.Pi * hertz;
        float a1 = 2.0f * zeta + h * omega;
        float a2 = h * omega * a1;
        float a3 = 1.0f / (1.0f + a2);
        return new Softness { BiasRate = omega / a1, MassScale = a2 * a3, ImpulseScale = a3 };
    }
}

/// <summary>A reference to a shape with a generation (b2ShapeRef), used by sensor overlaps.</summary>
internal struct ShapeRef
{
    public int ShapeId;
    public ushort Generation;

    /// <summary>The user data of the shape when the overlap was found, so end events stay meaningful after the shape is destroyed.</summary>
    public long UserData;
}

/// <summary>A sensor shape's overlap sets (b2Sensor). Two arrays swap each step so begin and end events can be found by comparison.</summary>
internal sealed class Sensor
{
    public StructList<ShapeRef> Overlaps1 = new();
    public StructList<ShapeRef> Overlaps2 = new();
    public int ShapeId;
}

/// <summary>A chain shape (b2ChainShape). Chain links are ordinary ChainSegment shapes; this only keeps the links together.</summary>
internal struct ChainShape
{
    public int Id;
    public int BodyId;
    public int NextChainId;
    public int Count;
    public int[] ShapeIndices;
    public ushort Generation;
}

/// <summary>Joint kinds in Box2D's order (b2JointType, without the wheel and null joints).</summary>
internal enum JointType : byte
{
    Distance = 0,
    Motor = 1,
    Mouse = 2,
    Revolute = 3,
    Prismatic = 4,
    Weld = 5,
}

/// <summary>Edge linking a joint into a body's joint list (b2JointEdge).</summary>
internal struct JointEdge
{
    public int BodyId;
    public int PrevKey;
    public int NextKey;
}

/// <summary>Persistent joint (b2Joint).</summary>
internal struct Joint
{
    public long UserData;
    public int SetIndex;
    public int ColorIndex;
    public int LocalIndex;
    public JointEdge Edge0;
    public JointEdge Edge1;
    public int JointId;
    public int IslandId;
    public int IslandPrev;
    public int IslandNext;
    public JointType Type;
    public ushort Generation;
    public bool IsMarked;
    public bool CollideConnected;

    [UnscopedRef]

    public ref JointEdge Edge(int index)
    {
        if (index == 0)
        {
            return ref Edge0;
        }

        return ref Edge1;
    }
}

internal struct DistanceJoint
{
    public float Length;
    public float Hertz;
    public float DampingRatio;
    public float MinLength;
    public float MaxLength;
    public float MaxMotorForce;
    public float MotorSpeed;
    public float Impulse;
    public float LowerImpulse;
    public float UpperImpulse;
    public float MotorImpulse;
    public int IndexA;
    public int IndexB;
    public Vec2 AnchorA;
    public Vec2 AnchorB;
    public Vec2 DeltaCenter;
    public Softness DistanceSoftness;
    public float AxialMass;
    public bool EnableSpring;
    public bool EnableLimit;
    public bool EnableMotor;
}

internal struct MotorJoint
{
    public Vec2 LinearOffset;
    public float AngularOffset;
    public Vec2 LinearImpulse;
    public float AngularImpulse;
    public float MaxForce;
    public float MaxTorque;
    public float CorrectionFactor;
    public int IndexA;
    public int IndexB;
    public Vec2 AnchorA;
    public Vec2 AnchorB;
    public Vec2 DeltaCenter;
    public float DeltaAngle;
    public Mat22 LinearMass;
    public float AngularMass;
}

internal struct MouseJoint
{
    public Vec2 TargetA;
    public float Hertz;
    public float DampingRatio;
    public float MaxForce;
    public Vec2 LinearImpulse;
    public float AngularImpulse;
    public Softness LinearSoftness;
    public Softness AngularSoftness;
    public int IndexB;
    public Vec2 AnchorB;
    public Vec2 DeltaCenter;
    public Mat22 LinearMass;
}

internal struct PrismaticJoint
{
    public Vec2 LocalAxisA;
    public Vec2 Impulse;
    public float SpringImpulse;
    public float MotorImpulse;
    public float LowerImpulse;
    public float UpperImpulse;
    public float Hertz;
    public float DampingRatio;
    public float TargetTranslation;
    public float MaxMotorForce;
    public float MotorSpeed;
    public float ReferenceAngle;
    public float LowerTranslation;
    public float UpperTranslation;
    public int IndexA;
    public int IndexB;
    public Vec2 AnchorA;
    public Vec2 AnchorB;
    public Vec2 AxisA;
    public Vec2 DeltaCenter;
    public float DeltaAngle;
    public float AxialMass;
    public Softness SpringSoftness;
    public bool EnableSpring;
    public bool EnableLimit;
    public bool EnableMotor;
}

internal struct RevoluteJoint
{
    public Vec2 LinearImpulse;
    public float SpringImpulse;
    public float MotorImpulse;
    public float LowerImpulse;
    public float UpperImpulse;
    public float Hertz;
    public float DampingRatio;
    public float TargetAngle;
    public float MaxMotorTorque;
    public float MotorSpeed;
    public float ReferenceAngle;
    public float LowerAngle;
    public float UpperAngle;
    public int IndexA;
    public int IndexB;
    public Vec2 AnchorA;
    public Vec2 AnchorB;
    public Vec2 DeltaCenter;
    public float DeltaAngle;
    public float AxialMass;
    public Softness SpringSoftness;
    public bool EnableSpring;
    public bool EnableMotor;
    public bool EnableLimit;
}

internal struct WeldJoint
{
    public float ReferenceAngle;
    public float LinearHertz;
    public float LinearDampingRatio;
    public float AngularHertz;
    public float AngularDampingRatio;
    public Softness LinearSoftness;
    public Softness AngularSoftness;
    public Vec2 LinearImpulse;
    public float AngularImpulse;
    public int IndexA;
    public int IndexB;
    public Vec2 AnchorA;
    public Vec2 AnchorB;
    public Vec2 DeltaCenter;
    public float DeltaAngle;
    public float AxialMass;
}

/// <summary>The union of the joint specific data of b2JointSim. Only the member selected by the type is meaningful; they overlay each other.</summary>
[StructLayout(LayoutKind.Explicit)]
internal struct JointUnion
{
    [FieldOffset(0)]
    public DistanceJoint Distance;

    [FieldOffset(0)]
    public MotorJoint Motor;

    [FieldOffset(0)]
    public MouseJoint Mouse;

    [FieldOffset(0)]
    public RevoluteJoint Revolute;

    [FieldOffset(0)]
    public PrismaticJoint Prismatic;

    [FieldOffset(0)]
    public WeldJoint Weld;
}

/// <summary>Joint simulation data (b2JointSim).</summary>
internal struct JointSim
{
    public int JointId;
    public int BodyIdA;
    public int BodyIdB;
    public JointType Type;
    public Vec2 LocalOriginAnchorA;
    public Vec2 LocalOriginAnchorB;
    public float InvMassA;
    public float InvMassB;
    public float InvIA;
    public float InvIB;
    public float ConstraintHertz;
    public float ConstraintDampingRatio;
    public Softness ConstraintSoftness;
    public JointUnion Data;
}
