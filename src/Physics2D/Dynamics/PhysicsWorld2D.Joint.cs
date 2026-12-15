// Derived from Box2D v3.1.1 (https://github.com/erincatto/box2d), Copyright (c) 2023 Erin Catto, MIT licence (see Box2D-LICENSE.txt).
// Port of the persistent half of joint.c: b2CreateJoint and the six b2Create*Joint functions, b2DestroyJoint(Internal) and b2Joint_SetConstraintTuning.

using System;
using DotNetGE.Physics;
using static DotNetGE.Physics2D.MathFunctions;

namespace DotNetGE.Physics2D;

internal sealed partial class PhysicsWorld2D
{
    /// <summary>
    /// Creates a joint between two bodies (b2CreateRevoluteJoint, b2CreatePrismaticJoint, b2CreateDistanceJoint, b2CreateWeldJoint, b2CreateMouseJoint or b2CreateMotorJoint by
    /// <see cref="Joint2D.Kind"/>); <see cref="Joint2D.BodyA"/> and <see cref="Joint2D.BodyB"/> of <paramref name="joint"/> are ignored in favour of the ids. The joint ids are Box2D's
    /// joint ids (a LIFO id pool). The constraint tuning of the new joint is the world's JointHertz and JointDampingRatio (b2Joint_SetConstraintTuning).
    /// </summary>
    /// <remarks>
    /// The fields map as in Joint2D's documentation: revolute reads LocalAnchorA/B, ReferenceAngle, the Spring/Limit/Motor flags with Hertz/DampingRatio, Lower/Upper (angles) and
    /// MaxMotorForce as the torque; a mouse joint's bodyA is the anchor body and bodyB is dragged; a motor joint's MaxForce is its force limit. Joints that carry no spring target
    /// (the revolute target angle and the prismatic target translation) keep Box2D's default of zero.
    /// </remarks>
    /// <exception cref="ArgumentException">The kind is unknown, a body id is not a live body or the distance joint's length is not positive.</exception>
    public int CreateJoint(in Joint2D joint, int bodyA, int bodyB, long userData)
    {
        if ((uint)bodyA >= (uint)_bodies.Count || _bodies.Data[bodyA].Id != bodyA)
        {
            throw new ArgumentException("The first body of the joint does not exist.", nameof(bodyA));
        }

        if ((uint)bodyB >= (uint)_bodies.Count || _bodies.Data[bodyB].Id != bodyB)
        {
            throw new ArgumentException("The second body of the joint does not exist.", nameof(bodyB));
        }

        bool collideConnected = (joint.Flags & JointFlags2D.CollideConnected) != 0;
        bool enableSpring = (joint.Flags & JointFlags2D.Spring) != 0;
        bool enableLimit = (joint.Flags & JointFlags2D.Limit) != 0;
        bool enableMotor = (joint.Flags & JointFlags2D.MotorEnabled) != 0;

        switch (joint.Kind)
        {
            case JointKind2D.Revolute:
            {
                int jointId = CreateJointCommon(bodyA, bodyB, userData, JointType.Revolute, collideConnected);
                ref JointSim sim = ref GetJointSim(ref _joints.Data[jointId]);
                sim.Type = JointType.Revolute;
                sim.LocalOriginAnchorA = ToVec(joint.LocalAnchorA);
                sim.LocalOriginAnchorB = ToVec(joint.LocalAnchorB);

                sim.Data.Revolute = default;
                ref RevoluteJoint revolute = ref sim.Data.Revolute;
                revolute.ReferenceAngle = ClampFloat(joint.ReferenceAngle, -Constants.Pi, Constants.Pi);
                revolute.TargetAngle = 0.0f;
                revolute.Hertz = joint.Hertz;
                revolute.DampingRatio = joint.DampingRatio;
                revolute.LowerAngle = joint.Lower;
                revolute.UpperAngle = joint.Upper;
                revolute.MaxMotorTorque = joint.MaxMotorForce;
                revolute.MotorSpeed = joint.MotorSpeed;
                revolute.EnableSpring = enableSpring;
                revolute.EnableLimit = enableLimit;
                revolute.EnableMotor = enableMotor;

                FinishJoint(bodyA, bodyB, collideConnected);
                return jointId;
            }

            case JointKind2D.Prismatic:
            {
                int jointId = CreateJointCommon(bodyA, bodyB, userData, JointType.Prismatic, collideConnected);
                ref JointSim sim = ref GetJointSim(ref _joints.Data[jointId]);
                sim.Type = JointType.Prismatic;
                sim.LocalOriginAnchorA = ToVec(joint.LocalAnchorA);
                sim.LocalOriginAnchorB = ToVec(joint.LocalAnchorB);

                sim.Data.Prismatic = default;
                ref PrismaticJoint prismatic = ref sim.Data.Prismatic;
                prismatic.LocalAxisA = Normalize(ToVec(joint.LocalAxisA));
                prismatic.ReferenceAngle = joint.ReferenceAngle;
                prismatic.TargetTranslation = 0.0f;
                prismatic.Hertz = joint.Hertz;
                prismatic.DampingRatio = joint.DampingRatio;
                prismatic.LowerTranslation = joint.Lower;
                prismatic.UpperTranslation = joint.Upper;
                prismatic.MaxMotorForce = joint.MaxMotorForce;
                prismatic.MotorSpeed = joint.MotorSpeed;
                prismatic.EnableSpring = enableSpring;
                prismatic.EnableLimit = enableLimit;
                prismatic.EnableMotor = enableMotor;

                FinishJoint(bodyA, bodyB, collideConnected);
                return jointId;
            }

            case JointKind2D.Distance:
            {
                if (!(joint.Length > 0.0f))
                {
                    throw new ArgumentException("The length of a distance joint must be positive.", nameof(joint));
                }

                int jointId = CreateJointCommon(bodyA, bodyB, userData, JointType.Distance, collideConnected);
                ref JointSim sim = ref GetJointSim(ref _joints.Data[jointId]);
                sim.Type = JointType.Distance;
                sim.LocalOriginAnchorA = ToVec(joint.LocalAnchorA);
                sim.LocalOriginAnchorB = ToVec(joint.LocalAnchorB);

                sim.Data.Distance = default;
                ref DistanceJoint distance = ref sim.Data.Distance;
                distance.Length = MaxFloat(joint.Length, Constants.LinearSlop);
                distance.Hertz = joint.Hertz;
                distance.DampingRatio = joint.DampingRatio;
                distance.MinLength = MaxFloat(joint.Lower, Constants.LinearSlop);
                distance.MaxLength = MaxFloat(joint.Lower, joint.Upper);
                distance.MaxMotorForce = joint.MaxMotorForce;
                distance.MotorSpeed = joint.MotorSpeed;
                distance.EnableSpring = enableSpring;
                distance.EnableLimit = enableLimit;
                distance.EnableMotor = enableMotor;
                distance.Impulse = 0.0f;
                distance.LowerImpulse = 0.0f;
                distance.UpperImpulse = 0.0f;
                distance.MotorImpulse = 0.0f;

                FinishJoint(bodyA, bodyB, collideConnected);
                return jointId;
            }

            case JointKind2D.Weld:
            {
                int jointId = CreateJointCommon(bodyA, bodyB, userData, JointType.Weld, collideConnected);
                ref JointSim sim = ref GetJointSim(ref _joints.Data[jointId]);
                sim.Type = JointType.Weld;
                sim.LocalOriginAnchorA = ToVec(joint.LocalAnchorA);
                sim.LocalOriginAnchorB = ToVec(joint.LocalAnchorB);

                sim.Data.Weld = default;
                ref WeldJoint weld = ref sim.Data.Weld;
                weld.ReferenceAngle = joint.ReferenceAngle;
                weld.LinearHertz = joint.Hertz;
                weld.LinearDampingRatio = joint.DampingRatio;
                weld.AngularHertz = joint.AngularHertz;
                weld.AngularDampingRatio = joint.AngularDampingRatio;
                weld.LinearImpulse = Vec2.Zero;
                weld.AngularImpulse = 0.0f;

                FinishJoint(bodyA, bodyB, collideConnected);
                return jointId;
            }

            case JointKind2D.Mouse:
            {
                Xform transformA = GetBodyTransformQuick(in _bodies.Data[bodyA]);
                Xform transformB = GetBodyTransformQuick(in _bodies.Data[bodyB]);
                Vec2 target = ToVec(joint.Target);

                int jointId = CreateJointCommon(bodyA, bodyB, userData, JointType.Mouse, collideConnected);
                ref JointSim sim = ref GetJointSim(ref _joints.Data[jointId]);
                sim.Type = JointType.Mouse;
                sim.LocalOriginAnchorA = InvTransformPoint(transformA, target);
                sim.LocalOriginAnchorB = InvTransformPoint(transformB, target);

                sim.Data.Mouse = default;
                ref MouseJoint mouse = ref sim.Data.Mouse;
                mouse.TargetA = target;
                mouse.Hertz = joint.Hertz;
                mouse.DampingRatio = joint.DampingRatio;
                mouse.MaxForce = joint.MaxForce;

                // b2CreateMouseJoint does not destroy the contacts between the bodies.
                return jointId;
            }

            case JointKind2D.Motor:
            {
                int jointId = CreateJointCommon(bodyA, bodyB, userData, JointType.Motor, collideConnected);
                ref JointSim sim = ref GetJointSim(ref _joints.Data[jointId]);
                sim.Type = JointType.Motor;
                sim.LocalOriginAnchorA = Vec2.Zero;
                sim.LocalOriginAnchorB = Vec2.Zero;

                sim.Data.Motor = default;
                ref MotorJoint motor = ref sim.Data.Motor;
                motor.LinearOffset = ToVec(joint.LinearOffset);
                motor.AngularOffset = joint.AngularOffset;
                motor.MaxForce = joint.MaxForce;
                motor.MaxTorque = joint.MaxTorque;
                motor.CorrectionFactor = ClampFloat(joint.CorrectionFactor, 0.0f, 1.0f);

                FinishJoint(bodyA, bodyB, collideConnected);
                return jointId;
            }

            default:
                throw new ArgumentException("Unknown joint kind.", nameof(joint));
        }
    }

    /// <summary>Destroys a joint (b2DestroyJoint). The attached bodies are woken.</summary>
    public void DestroyJoint(int jointId)
    {
        if ((uint)jointId >= (uint)_joints.Count || _joints.Data[jointId].JointId != jointId)
        {
            throw new ArgumentException("The joint does not exist.", nameof(jointId));
        }

        DestroyJointInternal(ref _joints.Data[jointId], true);
    }

    /// <summary>The end of every b2Create*Joint: if the joint prevents collisions, destroy all contacts between the attached bodies.</summary>
    private void FinishJoint(int bodyIdA, int bodyIdB, bool collideConnected)
    {
        if (collideConnected == false)
        {
            DestroyContactsBetweenBodies(ref _bodies.Data[bodyIdA], ref _bodies.Data[bodyIdB]);
        }
    }

    /// <summary>b2GetJointSim.</summary>
    private ref JointSim GetJointSim(ref Joint joint)
    {
        if (joint.SetIndex == SetType.Awake)
        {
            return ref _colors[joint.ColorIndex].JointSims.Data[joint.LocalIndex];
        }

        return ref _solverSets[joint.SetIndex].JointSims.Data[joint.LocalIndex];
    }

    /// <summary>b2DestroyContactsBetweenBodies.</summary>
    private void DestroyContactsBetweenBodies(ref Body bodyA, ref Body bodyB)
    {
        int contactKey;
        int otherBodyId;

        // use the smaller of the two contact lists
        if (bodyA.ContactCount < bodyB.ContactCount)
        {
            contactKey = bodyA.HeadContactKey;
            otherBodyId = bodyB.Id;
        }
        else
        {
            contactKey = bodyB.HeadContactKey;
            otherBodyId = bodyA.Id;
        }

        // no need to wake bodies when a joint removes collision between them
        bool wakeBodies = false;

        // destroy the contacts
        while (contactKey != Constants.NullIndex)
        {
            int contactId = contactKey >> 1;
            int edgeIndex = contactKey & 1;

            ref Contact contact = ref _contactList.Data[contactId];
            contactKey = contact.Edge(edgeIndex).NextKey;

            int otherEdgeIndex = edgeIndex ^ 1;
            if (contact.Edge(otherEdgeIndex).BodyId == otherBodyId)
            {
                // Careful, this removes the contact from the current doubly linked list
                DestroyContact(ref contact, wakeBodies);
            }
        }
    }

    /// <summary>
    /// b2CreateJoint: allocates the joint, links it into the two bodies' joint lists, puts a zeroed joint sim into the right solver set (the constraint graph when a body is awake) and
    /// links the islands. Returns the joint id; the caller fills the sim through <see cref="GetJointSim"/>.
    /// </summary>
    private int CreateJointCommon(int bodyIdA, int bodyIdB, long userData, JointType type, bool collideConnected)
    {
        ref Body bodyA = ref _bodies.Data[bodyIdA];
        ref Body bodyB = ref _bodies.Data[bodyIdB];
        int maxSetIndex = MaxInt(bodyA.SetIndex, bodyB.SetIndex);

        // Create joint id and joint
        int jointId = _jointIdPool.Alloc();
        if (jointId == _joints.Count)
        {
            _joints.Add();
        }

        ref Joint joint = ref _joints.Data[jointId];
        joint.JointId = jointId;
        joint.UserData = userData;
        joint.Generation += 1;
        joint.SetIndex = Constants.NullIndex;
        joint.ColorIndex = Constants.NullIndex;
        joint.LocalIndex = Constants.NullIndex;
        joint.IslandId = Constants.NullIndex;
        joint.IslandPrev = Constants.NullIndex;
        joint.IslandNext = Constants.NullIndex;
        joint.Type = type;
        joint.CollideConnected = collideConnected;
        joint.IsMarked = false;

        // Doubly linked list on bodyA
        joint.Edge0.BodyId = bodyIdA;
        joint.Edge0.PrevKey = Constants.NullIndex;
        joint.Edge0.NextKey = bodyA.HeadJointKey;

        int keyA = (jointId << 1) | 0;
        if (bodyA.HeadJointKey != Constants.NullIndex)
        {
            ref Joint jointA = ref _joints.Data[bodyA.HeadJointKey >> 1];
            jointA.Edge(bodyA.HeadJointKey & 1).PrevKey = keyA;
        }

        bodyA.HeadJointKey = keyA;
        bodyA.JointCount += 1;

        // Doubly linked list on bodyB
        joint.Edge1.BodyId = bodyIdB;
        joint.Edge1.PrevKey = Constants.NullIndex;
        joint.Edge1.NextKey = bodyB.HeadJointKey;

        int keyB = (jointId << 1) | 1;
        if (bodyB.HeadJointKey != Constants.NullIndex)
        {
            ref Joint jointB = ref _joints.Data[bodyB.HeadJointKey >> 1];
            jointB.Edge(bodyB.HeadJointKey & 1).PrevKey = keyB;
        }

        bodyB.HeadJointKey = keyB;
        bodyB.JointCount += 1;

        if (bodyA.SetIndex == SetType.Disabled || bodyB.SetIndex == SetType.Disabled)
        {
            // if either body is disabled, create in disabled set
            AddJointSimToSet(ref joint, SetType.Disabled, bodyIdA, bodyIdB);
        }
        else if (bodyA.SetIndex == SetType.Static && bodyB.SetIndex == SetType.Static)
        {
            // joint is connecting static bodies
            AddJointSimToSet(ref joint, SetType.Static, bodyIdA, bodyIdB);
        }
        else if (bodyA.SetIndex == SetType.Awake || bodyB.SetIndex == SetType.Awake)
        {
            // if either body is sleeping, wake it
            if (maxSetIndex >= SetType.FirstSleeping)
            {
                WakeSolverSet(maxSetIndex);
            }

            joint.SetIndex = SetType.Awake;

            int index = CreateJointInGraph(ref joint);
            ref JointSim jointSim = ref _colors[joint.ColorIndex].JointSims.Data[index];
            jointSim.JointId = jointId;
            jointSim.BodyIdA = bodyIdA;
            jointSim.BodyIdB = bodyIdB;
        }
        else
        {
            // joint connected between sleeping and/or static bodies
            // joint should go into the sleeping set (not static set)
            AddJointSimToSet(ref joint, maxSetIndex, bodyIdA, bodyIdB);

            if (bodyA.SetIndex != bodyB.SetIndex && bodyA.SetIndex >= SetType.FirstSleeping && bodyB.SetIndex >= SetType.FirstSleeping)
            {
                // merge sleeping sets
                MergeSolverSets(bodyA.SetIndex, bodyB.SetIndex);
            }
        }

        ref JointSim createdSim = ref GetJointSim(ref joint);
        createdSim.ConstraintHertz = _jointHertz;
        createdSim.ConstraintDampingRatio = _jointDampingRatio;
        createdSim.ConstraintSoftness = new Softness { BiasRate = 0.0f, MassScale = 1.0f, ImpulseScale = 0.0f };

        if (joint.SetIndex > SetType.Disabled)
        {
            // Add edge to island graph
            bool mergeIslands = true;
            LinkJoint(ref joint, mergeIslands);
        }

        return jointId;
    }

    /// <summary>Appends a zeroed joint sim to a non-awake solver set for b2CreateJoint.</summary>
    private void AddJointSimToSet(ref Joint joint, int setIndex, int bodyIdA, int bodyIdB)
    {
        SolverSet set = _solverSets[setIndex];
        joint.SetIndex = setIndex;
        joint.LocalIndex = set.JointSims.Count;

        int index = set.JointSims.Add();
        ref JointSim jointSim = ref set.JointSims.Data[index];
        jointSim = default;
        jointSim.JointId = joint.JointId;
        jointSim.BodyIdA = bodyIdA;
        jointSim.BodyIdB = bodyIdB;
    }

    /// <summary>b2DestroyJointInternal.</summary>
    private void DestroyJointInternal(ref Joint joint, bool wakeBodies)
    {
        int jointId = joint.JointId;

        int idA = joint.Edge0.BodyId;
        int idB = joint.Edge1.BodyId;
        ref Body bodyA = ref _bodies.Data[idA];
        ref Body bodyB = ref _bodies.Data[idB];

        // Remove from body A
        if (joint.Edge0.PrevKey != Constants.NullIndex)
        {
            ref Joint prevJoint = ref _joints.Data[joint.Edge0.PrevKey >> 1];
            prevJoint.Edge(joint.Edge0.PrevKey & 1).NextKey = joint.Edge0.NextKey;
        }

        if (joint.Edge0.NextKey != Constants.NullIndex)
        {
            ref Joint nextJoint = ref _joints.Data[joint.Edge0.NextKey >> 1];
            nextJoint.Edge(joint.Edge0.NextKey & 1).PrevKey = joint.Edge0.PrevKey;
        }

        int edgeKeyA = (jointId << 1) | 0;
        if (bodyA.HeadJointKey == edgeKeyA)
        {
            bodyA.HeadJointKey = joint.Edge0.NextKey;
        }

        bodyA.JointCount -= 1;

        // Remove from body B
        if (joint.Edge1.PrevKey != Constants.NullIndex)
        {
            ref Joint prevJoint = ref _joints.Data[joint.Edge1.PrevKey >> 1];
            prevJoint.Edge(joint.Edge1.PrevKey & 1).NextKey = joint.Edge1.NextKey;
        }

        if (joint.Edge1.NextKey != Constants.NullIndex)
        {
            ref Joint nextJoint = ref _joints.Data[joint.Edge1.NextKey >> 1];
            nextJoint.Edge(joint.Edge1.NextKey & 1).PrevKey = joint.Edge1.PrevKey;
        }

        int edgeKeyB = (jointId << 1) | 1;
        if (bodyB.HeadJointKey == edgeKeyB)
        {
            bodyB.HeadJointKey = joint.Edge1.NextKey;
        }

        bodyB.JointCount -= 1;

        if (joint.IslandId != Constants.NullIndex)
        {
            UnlinkJoint(ref joint);
        }

        // Remove joint from solver set that owns it
        int setIndex = joint.SetIndex;
        int localIndex = joint.LocalIndex;

        if (setIndex == SetType.Awake)
        {
            RemoveJointFromGraph(joint.Edge0.BodyId, joint.Edge1.BodyId, joint.ColorIndex, localIndex);
        }
        else
        {
            SolverSet set = _solverSets[setIndex];
            int movedIndex = set.JointSims.RemoveSwap(localIndex);
            if (movedIndex != Constants.NullIndex)
            {
                // Fix moved joint
                int movedId = set.JointSims.Data[localIndex].JointId;
                _joints.Data[movedId].LocalIndex = localIndex;
            }
        }

        // Free joint and id (preserve joint generation)
        joint.SetIndex = Constants.NullIndex;
        joint.LocalIndex = Constants.NullIndex;
        joint.ColorIndex = Constants.NullIndex;
        joint.JointId = Constants.NullIndex;
        _jointIdPool.Free(jointId);

        if (wakeBodies)
        {
            WakeBody(ref bodyA);
            WakeBody(ref bodyB);
        }
    }

    /// <summary>b2Joint_SetConstraintTuning for every joint (used when the world's joint tuning changes).</summary>
    private void ApplyJointTuning()
    {
        int setCount = _solverSets.Count;
        for (int i = 0; i < setCount; ++i)
        {
            SolverSet set = _solverSets[i];
            int count = set.JointSims.Count;
            for (int j = 0; j < count; ++j)
            {
                ref JointSim sim = ref set.JointSims.Data[j];
                sim.ConstraintHertz = _jointHertz;
                sim.ConstraintDampingRatio = _jointDampingRatio;
            }
        }

        for (int c = 0; c < _colors.Length; ++c)
        {
            GraphColor color = _colors[c];
            int count = color.JointSims.Count;
            for (int j = 0; j < count; ++j)
            {
                ref JointSim sim = ref color.JointSims.Data[j];
                sim.ConstraintHertz = _jointHertz;
                sim.ConstraintDampingRatio = _jointDampingRatio;
            }
        }
    }
}
