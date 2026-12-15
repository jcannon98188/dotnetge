// Derived from Box2D v3.1.1 (https://github.com/erincatto/box2d), Copyright (c) 2023 Erin Catto, MIT licence (see Box2D-LICENSE.txt).
// Port of the solver half of joint.c, revolute_joint.c, prismatic_joint.c, distance_joint.c, weld_joint.c, mouse_joint.c and motor_joint.c:
// b2PrepareJoint, b2WarmStartJoint, b2SolveJoint and the overflow variants. Float expressions keep Box2D's operation order.

using DotNetGE.Physics;
using static DotNetGE.Physics2D.MathFunctions;

namespace DotNetGE.Physics2D;

internal sealed partial class PhysicsWorld2D
{
    /// <summary>b2PrepareJointsTask over every joint of the non-overflow colours (the order does not matter, each joint is independent).</summary>
    private void PrepareJoints()
    {
        for (int c = 0; c < OverflowIndex; ++c)
        {
            GraphColor color = _colors[c];
            int count = color.JointSims.Count;
            JointSim[] joints = color.JointSims.Data;
            for (int i = 0; i < count; ++i)
            {
                PrepareJoint(ref joints[i]);
            }
        }
    }

    /// <summary>b2PrepareOverflowJoints.</summary>
    private void PrepareOverflowJoints()
    {
        GraphColor color = _colors[OverflowIndex];
        int count = color.JointSims.Count;
        JointSim[] joints = color.JointSims.Data;
        for (int i = 0; i < count; ++i)
        {
            PrepareJoint(ref joints[i]);
        }
    }

    /// <summary>b2WarmStartOverflowJoints.</summary>
    private void WarmStartOverflowJoints()
    {
        GraphColor color = _colors[OverflowIndex];
        int count = color.JointSims.Count;
        JointSim[] joints = color.JointSims.Data;
        BodyState[] states = _solverSets[SetType.Awake].BodyStates.Data;
        for (int i = 0; i < count; ++i)
        {
            WarmStartJoint(ref joints[i], states);
        }
    }

    /// <summary>b2SolveOverflowJoints.</summary>
    private void SolveOverflowJoints(bool useBias)
    {
        GraphColor color = _colors[OverflowIndex];
        int count = color.JointSims.Count;
        JointSim[] joints = color.JointSims.Data;
        BodyState[] states = _solverSets[SetType.Awake].BodyStates.Data;
        for (int i = 0; i < count; ++i)
        {
            SolveJoint(ref joints[i], states, useBias);
        }
    }

    /// <summary>b2WarmStartJointsTask for one colour.</summary>
    private void WarmStartJointsColor(int colorIndex)
    {
        GraphColor color = _colors[colorIndex];
        int count = color.JointSims.Count;
        JointSim[] joints = color.JointSims.Data;
        BodyState[] states = _solverSets[SetType.Awake].BodyStates.Data;
        for (int i = 0; i < count; ++i)
        {
            WarmStartJoint(ref joints[i], states);
        }
    }

    /// <summary>b2SolveJointsTask for one colour.</summary>
    private void SolveJointsColor(int colorIndex, bool useBias)
    {
        GraphColor color = _colors[colorIndex];
        int count = color.JointSims.Count;
        JointSim[] joints = color.JointSims.Data;
        BodyState[] states = _solverSets[SetType.Awake].BodyStates.Data;
        for (int i = 0; i < count; ++i)
        {
            SolveJoint(ref joints[i], states, useBias);
        }
    }

    /// <summary>b2PrepareJoint.</summary>
    private void PrepareJoint(ref JointSim joint)
    {
        // Clamp joint hertz based on the time step to reduce jitter.
        float hertz = MinFloat(joint.ConstraintHertz, 0.25f * _invH);
        joint.ConstraintSoftness = Softness.Make(hertz, joint.ConstraintDampingRatio, _h);

        switch (joint.Type)
        {
            case JointType.Distance:
                PrepareDistanceJoint(ref joint);
                break;
            case JointType.Motor:
                PrepareMotorJoint(ref joint);
                break;
            case JointType.Mouse:
                PrepareMouseJoint(ref joint);
                break;
            case JointType.Prismatic:
                PreparePrismaticJoint(ref joint);
                break;
            case JointType.Revolute:
                PrepareRevoluteJoint(ref joint);
                break;
            case JointType.Weld:
                PrepareWeldJoint(ref joint);
                break;
        }
    }

    /// <summary>b2WarmStartJoint.</summary>
    private void WarmStartJoint(ref JointSim joint, BodyState[] states)
    {
        switch (joint.Type)
        {
            case JointType.Distance:
                WarmStartDistanceJoint(ref joint, states);
                break;
            case JointType.Motor:
                WarmStartMotorJoint(ref joint, states);
                break;
            case JointType.Mouse:
                WarmStartMouseJoint(ref joint, states);
                break;
            case JointType.Prismatic:
                WarmStartPrismaticJoint(ref joint, states);
                break;
            case JointType.Revolute:
                WarmStartRevoluteJoint(ref joint, states);
                break;
            case JointType.Weld:
                WarmStartWeldJoint(ref joint, states);
                break;
        }
    }

    /// <summary>b2SolveJoint.</summary>
    private void SolveJoint(ref JointSim joint, BodyState[] states, bool useBias)
    {
        switch (joint.Type)
        {
            case JointType.Distance:
                SolveDistanceJoint(ref joint, states, useBias);
                break;
            case JointType.Motor:
                SolveMotorJoint(ref joint, states);
                break;
            case JointType.Mouse:
                SolveMouseJoint(ref joint, states);
                break;
            case JointType.Prismatic:
                SolvePrismaticJoint(ref joint, states, useBias);
                break;
            case JointType.Revolute:
                SolveRevoluteJoint(ref joint, states, useBias);
                break;
            case JointType.Weld:
                SolveWeldJoint(ref joint, states, useBias);
                break;
        }
    }

    /// <summary>The body sim of a joint's body, wherever the body lives, and the body's index in the awake set (NullIndex when it is not awake).</summary>
    private ref BodySim JointBodySim(int bodyId, out int awakeIndex)
    {
        ref Body body = ref _bodies.Data[bodyId];
        awakeIndex = body.SetIndex == SetType.Awake ? body.LocalIndex : Constants.NullIndex;
        return ref _solverSets[body.SetIndex].BodySims.Data[body.LocalIndex];
    }

    // ---------------------------------------------------------------------------------------------------------------------------------
    // Revolute

    private void PrepareRevoluteJoint(ref JointSim b)
    {
        ref BodySim simA = ref JointBodySim(b.BodyIdA, out int indexA);
        ref BodySim simB = ref JointBodySim(b.BodyIdB, out int indexB);

        float mA = simA.InvMass;
        float iA = simA.InvInertia;
        float mB = simB.InvMass;
        float iB = simB.InvInertia;
        b.InvMassA = mA;
        b.InvMassB = mB;
        b.InvIA = iA;
        b.InvIB = iB;

        ref RevoluteJoint joint = ref b.Data.Revolute;
        joint.IndexA = indexA;
        joint.IndexB = indexB;

        // initial anchors in world space
        joint.AnchorA = RotateVector(simA.Transform.Q, Sub(b.LocalOriginAnchorA, simA.LocalCenter));
        joint.AnchorB = RotateVector(simB.Transform.Q, Sub(b.LocalOriginAnchorB, simB.LocalCenter));
        joint.DeltaCenter = Sub(simB.Center, simA.Center);
        joint.DeltaAngle = RelativeAngle(simB.Transform.Q, simA.Transform.Q);

        float k = iA + iB;
        joint.AxialMass = k > 0.0f ? 1.0f / k : 0.0f;

        joint.SpringSoftness = Softness.Make(joint.Hertz, joint.DampingRatio, _h);

        if (_enableWarmStarting == false)
        {
            joint.LinearImpulse = Vec2.Zero;
            joint.SpringImpulse = 0.0f;
            joint.MotorImpulse = 0.0f;
            joint.LowerImpulse = 0.0f;
            joint.UpperImpulse = 0.0f;
        }
    }

    private static void WarmStartRevoluteJoint(ref JointSim b, BodyState[] states)
    {
        float mA = b.InvMassA;
        float mB = b.InvMassB;
        float iA = b.InvIA;
        float iB = b.InvIB;

        // dummy state for static bodies
        BodyState dummyA = BodyState.Identity;
        BodyState dummyB = BodyState.Identity;

        ref RevoluteJoint joint = ref b.Data.Revolute;
        ref BodyState stateA = ref (joint.IndexA == Constants.NullIndex ? ref dummyA : ref states[joint.IndexA]);
        ref BodyState stateB = ref (joint.IndexB == Constants.NullIndex ? ref dummyB : ref states[joint.IndexB]);

        Vec2 rA = RotateVector(stateA.DeltaRotation, joint.AnchorA);
        Vec2 rB = RotateVector(stateB.DeltaRotation, joint.AnchorB);

        float axialImpulse = joint.SpringImpulse + joint.MotorImpulse + joint.LowerImpulse - joint.UpperImpulse;

        stateA.LinearVelocity = MulSub(stateA.LinearVelocity, mA, joint.LinearImpulse);
        stateA.AngularVelocity -= iA * (Cross(rA, joint.LinearImpulse) + axialImpulse);

        stateB.LinearVelocity = MulAdd(stateB.LinearVelocity, mB, joint.LinearImpulse);
        stateB.AngularVelocity += iB * (Cross(rB, joint.LinearImpulse) + axialImpulse);
    }

    private void SolveRevoluteJoint(ref JointSim b, BodyState[] states, bool useBias)
    {
        float mA = b.InvMassA;
        float mB = b.InvMassB;
        float iA = b.InvIA;
        float iB = b.InvIB;

        // dummy state for static bodies
        BodyState dummyA = BodyState.Identity;
        BodyState dummyB = BodyState.Identity;

        ref RevoluteJoint joint = ref b.Data.Revolute;
        ref BodyState stateA = ref (joint.IndexA == Constants.NullIndex ? ref dummyA : ref states[joint.IndexA]);
        ref BodyState stateB = ref (joint.IndexB == Constants.NullIndex ? ref dummyB : ref states[joint.IndexB]);

        Vec2 vA = stateA.LinearVelocity;
        float wA = stateA.AngularVelocity;
        Vec2 vB = stateB.LinearVelocity;
        float wB = stateB.AngularVelocity;

        Rot dqA = stateA.DeltaRotation;
        Rot dqB = stateB.DeltaRotation;

        bool fixedRotation = iA + iB == 0.0f;

        // Solve spring.
        if (joint.EnableSpring && fixedRotation == false)
        {
            float jointAngle = RelativeAngle(stateB.DeltaRotation, stateA.DeltaRotation) + joint.DeltaAngle;
            float jointAngleDelta = UnwindAngle(jointAngle - joint.TargetAngle);

            float c = jointAngleDelta;
            float bias = joint.SpringSoftness.BiasRate * c;
            float massScale = joint.SpringSoftness.MassScale;
            float impulseScale = joint.SpringSoftness.ImpulseScale;

            float cdot = wB - wA;
            float impulse = -massScale * joint.AxialMass * (cdot + bias) - impulseScale * joint.SpringImpulse;
            joint.SpringImpulse += impulse;

            wA -= iA * impulse;
            wB += iB * impulse;
        }

        // Solve motor constraint.
        if (joint.EnableMotor && fixedRotation == false)
        {
            float cdot = wB - wA - joint.MotorSpeed;
            float impulse = -joint.AxialMass * cdot;
            float oldImpulse = joint.MotorImpulse;
            float maxImpulse = _h * joint.MaxMotorTorque;
            joint.MotorImpulse = ClampFloat(joint.MotorImpulse + impulse, -maxImpulse, maxImpulse);
            impulse = joint.MotorImpulse - oldImpulse;

            wA -= iA * impulse;
            wB += iB * impulse;
        }

        if (joint.EnableLimit && fixedRotation == false)
        {
            float jointAngle = RelativeAngle(dqB, dqA) + joint.DeltaAngle - joint.ReferenceAngle;
            jointAngle = UnwindAngle(jointAngle);

            // Lower limit
            {
                float c = jointAngle - joint.LowerAngle;
                float bias = 0.0f;
                float massScale = 1.0f;
                float impulseScale = 0.0f;
                if (c > 0.0f)
                {
                    // speculation
                    bias = c * _invH;
                }
                else if (useBias)
                {
                    bias = b.ConstraintSoftness.BiasRate * c;
                    massScale = b.ConstraintSoftness.MassScale;
                    impulseScale = b.ConstraintSoftness.ImpulseScale;
                }

                float cdot = wB - wA;
                float oldImpulse = joint.LowerImpulse;
                float impulse = -massScale * joint.AxialMass * (cdot + bias) - impulseScale * oldImpulse;
                joint.LowerImpulse = MaxFloat(oldImpulse + impulse, 0.0f);
                impulse = joint.LowerImpulse - oldImpulse;

                wA -= iA * impulse;
                wB += iB * impulse;
            }

            // Upper limit
            // Note: signs are flipped to keep C positive when the constraint is satisfied.
            // This also keeps the impulse positive when the limit is active.
            {
                float c = joint.UpperAngle - jointAngle;
                float bias = 0.0f;
                float massScale = 1.0f;
                float impulseScale = 0.0f;
                if (c > 0.0f)
                {
                    // speculation
                    bias = c * _invH;
                }
                else if (useBias)
                {
                    bias = b.ConstraintSoftness.BiasRate * c;
                    massScale = b.ConstraintSoftness.MassScale;
                    impulseScale = b.ConstraintSoftness.ImpulseScale;
                }

                // sign flipped on Cdot
                float cdot = wA - wB;
                float oldImpulse = joint.UpperImpulse;
                float impulse = -massScale * joint.AxialMass * (cdot + bias) - impulseScale * oldImpulse;
                joint.UpperImpulse = MaxFloat(oldImpulse + impulse, 0.0f);
                impulse = joint.UpperImpulse - oldImpulse;

                // sign flipped on applied impulse
                wA += iA * impulse;
                wB -= iB * impulse;
            }
        }

        // Solve point-to-point constraint
        {
            // current anchors
            Vec2 rA = RotateVector(stateA.DeltaRotation, joint.AnchorA);
            Vec2 rB = RotateVector(stateB.DeltaRotation, joint.AnchorB);

            Vec2 cdot = Sub(Add(vB, CrossSV(wB, rB)), Add(vA, CrossSV(wA, rA)));

            Vec2 bias = Vec2.Zero;
            float massScale = 1.0f;
            float impulseScale = 0.0f;
            if (useBias)
            {
                Vec2 dcA = stateA.DeltaPosition;
                Vec2 dcB = stateB.DeltaPosition;

                Vec2 separation = Add(Add(Sub(dcB, dcA), Sub(rB, rA)), joint.DeltaCenter);
                bias = MulSV(b.ConstraintSoftness.BiasRate, separation);
                massScale = b.ConstraintSoftness.MassScale;
                impulseScale = b.ConstraintSoftness.ImpulseScale;
            }

            Mat22 k;
            k.Cx.X = mA + mB + rA.Y * rA.Y * iA + rB.Y * rB.Y * iB;
            k.Cy.X = -rA.Y * rA.X * iA - rB.Y * rB.X * iB;
            k.Cx.Y = k.Cy.X;
            k.Cy.Y = mA + mB + rA.X * rA.X * iA + rB.X * rB.X * iB;
            Vec2 solved = Solve22(k, Add(cdot, bias));

            Vec2 impulse;
            impulse.X = -massScale * solved.X - impulseScale * joint.LinearImpulse.X;
            impulse.Y = -massScale * solved.Y - impulseScale * joint.LinearImpulse.Y;
            joint.LinearImpulse.X += impulse.X;
            joint.LinearImpulse.Y += impulse.Y;

            vA = MulSub(vA, mA, impulse);
            wA -= iA * Cross(rA, impulse);
            vB = MulAdd(vB, mB, impulse);
            wB += iB * Cross(rB, impulse);
        }

        stateA.LinearVelocity = vA;
        stateA.AngularVelocity = wA;
        stateB.LinearVelocity = vB;
        stateB.AngularVelocity = wB;
    }

    // ---------------------------------------------------------------------------------------------------------------------------------
    // Distance

    private void PrepareDistanceJoint(ref JointSim b)
    {
        ref BodySim simA = ref JointBodySim(b.BodyIdA, out int indexA);
        ref BodySim simB = ref JointBodySim(b.BodyIdB, out int indexB);

        float mA = simA.InvMass;
        float iA = simA.InvInertia;
        float mB = simB.InvMass;
        float iB = simB.InvInertia;
        b.InvMassA = mA;
        b.InvMassB = mB;
        b.InvIA = iA;
        b.InvIB = iB;

        ref DistanceJoint joint = ref b.Data.Distance;
        joint.IndexA = indexA;
        joint.IndexB = indexB;

        // initial anchors in world space
        joint.AnchorA = RotateVector(simA.Transform.Q, Sub(b.LocalOriginAnchorA, simA.LocalCenter));
        joint.AnchorB = RotateVector(simB.Transform.Q, Sub(b.LocalOriginAnchorB, simB.LocalCenter));
        joint.DeltaCenter = Sub(simB.Center, simA.Center);

        Vec2 rA = joint.AnchorA;
        Vec2 rB = joint.AnchorB;
        Vec2 separation = Add(Sub(rB, rA), joint.DeltaCenter);
        Vec2 axis = Normalize(separation);

        // compute effective mass
        float crA = Cross(rA, axis);
        float crB = Cross(rB, axis);
        float k = mA + mB + iA * crA * crA + iB * crB * crB;
        joint.AxialMass = k > 0.0f ? 1.0f / k : 0.0f;

        joint.DistanceSoftness = Softness.Make(joint.Hertz, joint.DampingRatio, _h);

        if (_enableWarmStarting == false)
        {
            joint.Impulse = 0.0f;
            joint.LowerImpulse = 0.0f;
            joint.UpperImpulse = 0.0f;
            joint.MotorImpulse = 0.0f;
        }
    }

    private static void WarmStartDistanceJoint(ref JointSim b, BodyState[] states)
    {
        float mA = b.InvMassA;
        float mB = b.InvMassB;
        float iA = b.InvIA;
        float iB = b.InvIB;

        // dummy state for static bodies
        BodyState dummyA = BodyState.Identity;
        BodyState dummyB = BodyState.Identity;

        ref DistanceJoint joint = ref b.Data.Distance;
        ref BodyState stateA = ref (joint.IndexA == Constants.NullIndex ? ref dummyA : ref states[joint.IndexA]);
        ref BodyState stateB = ref (joint.IndexB == Constants.NullIndex ? ref dummyB : ref states[joint.IndexB]);

        Vec2 rA = RotateVector(stateA.DeltaRotation, joint.AnchorA);
        Vec2 rB = RotateVector(stateB.DeltaRotation, joint.AnchorB);

        Vec2 ds = Add(Sub(stateB.DeltaPosition, stateA.DeltaPosition), Sub(rB, rA));
        Vec2 separation = Add(joint.DeltaCenter, ds);
        Vec2 axis = Normalize(separation);

        float axialImpulse = joint.Impulse + joint.LowerImpulse - joint.UpperImpulse + joint.MotorImpulse;
        Vec2 p = MulSV(axialImpulse, axis);

        stateA.LinearVelocity = MulSub(stateA.LinearVelocity, mA, p);
        stateA.AngularVelocity -= iA * Cross(rA, p);
        stateB.LinearVelocity = MulAdd(stateB.LinearVelocity, mB, p);
        stateB.AngularVelocity += iB * Cross(rB, p);
    }

    private void SolveDistanceJoint(ref JointSim b, BodyState[] states, bool useBias)
    {
        float mA = b.InvMassA;
        float mB = b.InvMassB;
        float iA = b.InvIA;
        float iB = b.InvIB;

        // dummy state for static bodies
        BodyState dummyA = BodyState.Identity;
        BodyState dummyB = BodyState.Identity;

        ref DistanceJoint joint = ref b.Data.Distance;
        ref BodyState stateA = ref (joint.IndexA == Constants.NullIndex ? ref dummyA : ref states[joint.IndexA]);
        ref BodyState stateB = ref (joint.IndexB == Constants.NullIndex ? ref dummyB : ref states[joint.IndexB]);

        Vec2 vA = stateA.LinearVelocity;
        float wA = stateA.AngularVelocity;
        Vec2 vB = stateB.LinearVelocity;
        float wB = stateB.AngularVelocity;

        // current anchors
        Vec2 rA = RotateVector(stateA.DeltaRotation, joint.AnchorA);
        Vec2 rB = RotateVector(stateB.DeltaRotation, joint.AnchorB);

        // current separation
        Vec2 ds = Add(Sub(stateB.DeltaPosition, stateA.DeltaPosition), Sub(rB, rA));
        Vec2 separation = Add(joint.DeltaCenter, ds);

        float length = Length(separation);
        Vec2 axis = Normalize(separation);

        // joint is soft if
        // - spring is enabled
        // - and (joint limit is disabled or limits are not equal)
        if (joint.EnableSpring && (joint.MinLength < joint.MaxLength || joint.EnableLimit == false))
        {
            // spring
            if (joint.Hertz > 0.0f)
            {
                // Cdot = dot(u, v + cross(w, r))
                Vec2 vr = Add(Sub(vB, vA), Sub(CrossSV(wB, rB), CrossSV(wA, rA)));
                float cdot = Dot(axis, vr);
                float c = length - joint.Length;
                float bias = joint.DistanceSoftness.BiasRate * c;
                float m = joint.DistanceSoftness.MassScale * joint.AxialMass;
                float impulse = -m * (cdot + bias) - joint.DistanceSoftness.ImpulseScale * joint.Impulse;
                joint.Impulse += impulse;

                Vec2 p = MulSV(impulse, axis);
                vA = MulSub(vA, mA, p);
                wA -= iA * Cross(rA, p);
                vB = MulAdd(vB, mB, p);
                wB += iB * Cross(rB, p);
            }

            if (joint.EnableLimit)
            {
                // lower limit
                {
                    Vec2 vr = Add(Sub(vB, vA), Sub(CrossSV(wB, rB), CrossSV(wA, rA)));
                    float cdot = Dot(axis, vr);

                    float c = length - joint.MinLength;
                    float bias = 0.0f;
                    float massCoeff = 1.0f;
                    float impulseCoeff = 0.0f;
                    if (c > 0.0f)
                    {
                        // speculative
                        bias = c * _invH;
                    }
                    else if (useBias)
                    {
                        bias = b.ConstraintSoftness.BiasRate * c;
                        massCoeff = b.ConstraintSoftness.MassScale;
                        impulseCoeff = b.ConstraintSoftness.ImpulseScale;
                    }

                    float impulse = -massCoeff * joint.AxialMass * (cdot + bias) - impulseCoeff * joint.LowerImpulse;
                    float newImpulse = MaxFloat(0.0f, joint.LowerImpulse + impulse);
                    impulse = newImpulse - joint.LowerImpulse;
                    joint.LowerImpulse = newImpulse;

                    Vec2 p = MulSV(impulse, axis);
                    vA = MulSub(vA, mA, p);
                    wA -= iA * Cross(rA, p);
                    vB = MulAdd(vB, mB, p);
                    wB += iB * Cross(rB, p);
                }

                // upper
                {
                    Vec2 vr = Add(Sub(vA, vB), Sub(CrossSV(wA, rA), CrossSV(wB, rB)));
                    float cdot = Dot(axis, vr);

                    float c = joint.MaxLength - length;
                    float bias = 0.0f;
                    float massScale = 1.0f;
                    float impulseScale = 0.0f;
                    if (c > 0.0f)
                    {
                        // speculative
                        bias = c * _invH;
                    }
                    else if (useBias)
                    {
                        bias = b.ConstraintSoftness.BiasRate * c;
                        massScale = b.ConstraintSoftness.MassScale;
                        impulseScale = b.ConstraintSoftness.ImpulseScale;
                    }

                    float impulse = -massScale * joint.AxialMass * (cdot + bias) - impulseScale * joint.UpperImpulse;
                    float newImpulse = MaxFloat(0.0f, joint.UpperImpulse + impulse);
                    impulse = newImpulse - joint.UpperImpulse;
                    joint.UpperImpulse = newImpulse;

                    Vec2 p = MulSV(-impulse, axis);
                    vA = MulSub(vA, mA, p);
                    wA -= iA * Cross(rA, p);
                    vB = MulAdd(vB, mB, p);
                    wB += iB * Cross(rB, p);
                }
            }

            if (joint.EnableMotor)
            {
                Vec2 vr = Add(Sub(vB, vA), Sub(CrossSV(wB, rB), CrossSV(wA, rA)));
                float cdot = Dot(axis, vr);
                float impulse = joint.AxialMass * (joint.MotorSpeed - cdot);
                float oldImpulse = joint.MotorImpulse;
                float maxImpulse = _h * joint.MaxMotorForce;
                joint.MotorImpulse = ClampFloat(joint.MotorImpulse + impulse, -maxImpulse, maxImpulse);
                impulse = joint.MotorImpulse - oldImpulse;

                Vec2 p = MulSV(impulse, axis);
                vA = MulSub(vA, mA, p);
                wA -= iA * Cross(rA, p);
                vB = MulAdd(vB, mB, p);
                wB += iB * Cross(rB, p);
            }
        }
        else
        {
            // rigid constraint
            Vec2 vr = Add(Sub(vB, vA), Sub(CrossSV(wB, rB), CrossSV(wA, rA)));
            float cdot = Dot(axis, vr);

            float c = length - joint.Length;
            float bias = 0.0f;
            float massScale = 1.0f;
            float impulseScale = 0.0f;
            if (useBias)
            {
                bias = b.ConstraintSoftness.BiasRate * c;
                massScale = b.ConstraintSoftness.MassScale;
                impulseScale = b.ConstraintSoftness.ImpulseScale;
            }

            float impulse = -massScale * joint.AxialMass * (cdot + bias) - impulseScale * joint.Impulse;
            joint.Impulse += impulse;

            Vec2 p = MulSV(impulse, axis);
            vA = MulSub(vA, mA, p);
            wA -= iA * Cross(rA, p);
            vB = MulAdd(vB, mB, p);
            wB += iB * Cross(rB, p);
        }

        stateA.LinearVelocity = vA;
        stateA.AngularVelocity = wA;
        stateB.LinearVelocity = vB;
        stateB.AngularVelocity = wB;
    }

    // ---------------------------------------------------------------------------------------------------------------------------------
    // Prismatic

    private void PreparePrismaticJoint(ref JointSim b)
    {
        ref BodySim simA = ref JointBodySim(b.BodyIdA, out int indexA);
        ref BodySim simB = ref JointBodySim(b.BodyIdB, out int indexB);

        float mA = simA.InvMass;
        float iA = simA.InvInertia;
        float mB = simB.InvMass;
        float iB = simB.InvInertia;
        b.InvMassA = mA;
        b.InvMassB = mB;
        b.InvIA = iA;
        b.InvIB = iB;

        ref PrismaticJoint joint = ref b.Data.Prismatic;
        joint.IndexA = indexA;
        joint.IndexB = indexB;

        Rot qA = simA.Transform.Q;
        Rot qB = simB.Transform.Q;

        joint.AnchorA = RotateVector(qA, Sub(b.LocalOriginAnchorA, simA.LocalCenter));
        joint.AnchorB = RotateVector(qB, Sub(b.LocalOriginAnchorB, simB.LocalCenter));
        joint.AxisA = RotateVector(qA, joint.LocalAxisA);
        joint.DeltaCenter = Sub(simB.Center, simA.Center);
        joint.DeltaAngle = RelativeAngle(qB, qA) - joint.ReferenceAngle;
        joint.DeltaAngle = UnwindAngle(joint.DeltaAngle);

        Vec2 rA = joint.AnchorA;
        Vec2 rB = joint.AnchorB;

        Vec2 d = Add(joint.DeltaCenter, Sub(rB, rA));
        float a1 = Cross(Add(d, rA), joint.AxisA);
        float a2 = Cross(rB, joint.AxisA);

        // effective masses
        float k = mA + mB + iA * a1 * a1 + iB * a2 * a2;
        joint.AxialMass = k > 0.0f ? 1.0f / k : 0.0f;

        joint.SpringSoftness = Softness.Make(joint.Hertz, joint.DampingRatio, _h);

        if (_enableWarmStarting == false)
        {
            joint.Impulse = Vec2.Zero;
            joint.SpringImpulse = 0.0f;
            joint.MotorImpulse = 0.0f;
            joint.LowerImpulse = 0.0f;
            joint.UpperImpulse = 0.0f;
        }
    }

    private static void WarmStartPrismaticJoint(ref JointSim b, BodyState[] states)
    {
        float mA = b.InvMassA;
        float mB = b.InvMassB;
        float iA = b.InvIA;
        float iB = b.InvIB;

        // dummy state for static bodies
        BodyState dummyA = BodyState.Identity;
        BodyState dummyB = BodyState.Identity;

        ref PrismaticJoint joint = ref b.Data.Prismatic;
        ref BodyState stateA = ref (joint.IndexA == Constants.NullIndex ? ref dummyA : ref states[joint.IndexA]);
        ref BodyState stateB = ref (joint.IndexB == Constants.NullIndex ? ref dummyB : ref states[joint.IndexB]);

        Vec2 rA = RotateVector(stateA.DeltaRotation, joint.AnchorA);
        Vec2 rB = RotateVector(stateB.DeltaRotation, joint.AnchorB);

        Vec2 d = Add(Add(Sub(stateB.DeltaPosition, stateA.DeltaPosition), joint.DeltaCenter), Sub(rB, rA));
        Vec2 axisA = RotateVector(stateA.DeltaRotation, joint.AxisA);

        // impulse is applied at anchor point on body B
        float a1 = Cross(Add(d, rA), axisA);
        float a2 = Cross(rB, axisA);
        float axialImpulse = joint.SpringImpulse + joint.MotorImpulse + joint.LowerImpulse - joint.UpperImpulse;

        // perpendicular constraint
        Vec2 perpA = LeftPerp(axisA);
        float s1 = Cross(Add(d, rA), perpA);
        float s2 = Cross(rB, perpA);
        float perpImpulse = joint.Impulse.X;
        float angleImpulse = joint.Impulse.Y;

        Vec2 p = Add(MulSV(axialImpulse, axisA), MulSV(perpImpulse, perpA));
        float la = axialImpulse * a1 + perpImpulse * s1 + angleImpulse;
        float lb = axialImpulse * a2 + perpImpulse * s2 + angleImpulse;

        stateA.LinearVelocity = MulSub(stateA.LinearVelocity, mA, p);
        stateA.AngularVelocity -= iA * la;
        stateB.LinearVelocity = MulAdd(stateB.LinearVelocity, mB, p);
        stateB.AngularVelocity += iB * lb;
    }

    private void SolvePrismaticJoint(ref JointSim b, BodyState[] states, bool useBias)
    {
        float mA = b.InvMassA;
        float mB = b.InvMassB;
        float iA = b.InvIA;
        float iB = b.InvIB;

        // dummy state for static bodies
        BodyState dummyA = BodyState.Identity;
        BodyState dummyB = BodyState.Identity;

        ref PrismaticJoint joint = ref b.Data.Prismatic;
        ref BodyState stateA = ref (joint.IndexA == Constants.NullIndex ? ref dummyA : ref states[joint.IndexA]);
        ref BodyState stateB = ref (joint.IndexB == Constants.NullIndex ? ref dummyB : ref states[joint.IndexB]);

        Vec2 vA = stateA.LinearVelocity;
        float wA = stateA.AngularVelocity;
        Vec2 vB = stateB.LinearVelocity;
        float wB = stateB.AngularVelocity;

        // current anchors
        Vec2 rA = RotateVector(stateA.DeltaRotation, joint.AnchorA);
        Vec2 rB = RotateVector(stateB.DeltaRotation, joint.AnchorB);

        Vec2 d = Add(Add(Sub(stateB.DeltaPosition, stateA.DeltaPosition), joint.DeltaCenter), Sub(rB, rA));
        Vec2 axisA = RotateVector(stateA.DeltaRotation, joint.AxisA);
        float translation = Dot(axisA, d);

        // These scalars are for torques generated by axial forces
        float a1 = Cross(Add(d, rA), axisA);
        float a2 = Cross(rB, axisA);

        // spring constraint
        if (joint.EnableSpring)
        {
            // This is a real spring and should be applied even during relax
            float c = translation - joint.TargetTranslation;
            float bias = joint.SpringSoftness.BiasRate * c;
            float massScale = joint.SpringSoftness.MassScale;
            float impulseScale = joint.SpringSoftness.ImpulseScale;

            float cdot = Dot(axisA, Sub(vB, vA)) + a2 * wB - a1 * wA;
            float deltaImpulse = -massScale * joint.AxialMass * (cdot + bias) - impulseScale * joint.SpringImpulse;
            joint.SpringImpulse += deltaImpulse;

            Vec2 p = MulSV(deltaImpulse, axisA);
            float la = deltaImpulse * a1;
            float lb = deltaImpulse * a2;

            vA = MulSub(vA, mA, p);
            wA -= iA * la;
            vB = MulAdd(vB, mB, p);
            wB += iB * lb;
        }

        // Solve motor constraint
        if (joint.EnableMotor)
        {
            float cdot = Dot(axisA, Sub(vB, vA)) + a2 * wB - a1 * wA;
            float impulse = joint.AxialMass * (joint.MotorSpeed - cdot);
            float oldImpulse = joint.MotorImpulse;
            float maxImpulse = _h * joint.MaxMotorForce;
            joint.MotorImpulse = ClampFloat(joint.MotorImpulse + impulse, -maxImpulse, maxImpulse);
            impulse = joint.MotorImpulse - oldImpulse;

            Vec2 p = MulSV(impulse, axisA);
            float la = impulse * a1;
            float lb = impulse * a2;

            vA = MulSub(vA, mA, p);
            wA -= iA * la;
            vB = MulAdd(vB, mB, p);
            wB += iB * lb;
        }

        if (joint.EnableLimit)
        {
            // Lower limit
            {
                float c = translation - joint.LowerTranslation;
                float bias = 0.0f;
                float massScale = 1.0f;
                float impulseScale = 0.0f;

                if (c > 0.0f)
                {
                    // speculation
                    bias = c * _invH;
                }
                else if (useBias)
                {
                    bias = b.ConstraintSoftness.BiasRate * c;
                    massScale = b.ConstraintSoftness.MassScale;
                    impulseScale = b.ConstraintSoftness.ImpulseScale;
                }

                float oldImpulse = joint.LowerImpulse;
                float cdot = Dot(axisA, Sub(vB, vA)) + a2 * wB - a1 * wA;
                float impulse = -joint.AxialMass * massScale * (cdot + bias) - impulseScale * oldImpulse;
                joint.LowerImpulse = MaxFloat(oldImpulse + impulse, 0.0f);
                impulse = joint.LowerImpulse - oldImpulse;

                Vec2 p = MulSV(impulse, axisA);
                float la = impulse * a1;
                float lb = impulse * a2;

                vA = MulSub(vA, mA, p);
                wA -= iA * la;
                vB = MulAdd(vB, mB, p);
                wB += iB * lb;
            }

            // Upper limit
            // Note: signs are flipped to keep C positive when the constraint is satisfied.
            // This also keeps the impulse positive when the limit is active.
            {
                // sign flipped
                float c = joint.UpperTranslation - translation;
                float bias = 0.0f;
                float massScale = 1.0f;
                float impulseScale = 0.0f;

                if (c > 0.0f)
                {
                    // speculation
                    bias = c * _invH;
                }
                else if (useBias)
                {
                    bias = b.ConstraintSoftness.BiasRate * c;
                    massScale = b.ConstraintSoftness.MassScale;
                    impulseScale = b.ConstraintSoftness.ImpulseScale;
                }

                float oldImpulse = joint.UpperImpulse;
                // sign flipped
                float cdot = Dot(axisA, Sub(vA, vB)) + a1 * wA - a2 * wB;
                float impulse = -joint.AxialMass * massScale * (cdot + bias) - impulseScale * oldImpulse;
                joint.UpperImpulse = MaxFloat(oldImpulse + impulse, 0.0f);
                impulse = joint.UpperImpulse - oldImpulse;

                Vec2 p = MulSV(impulse, axisA);
                float la = impulse * a1;
                float lb = impulse * a2;

                // sign flipped
                vA = MulAdd(vA, mA, p);
                wA += iA * la;
                vB = MulSub(vB, mB, p);
                wB -= iB * lb;
            }
        }

        // Solve the prismatic constraint in block form
        {
            Vec2 perpA = LeftPerp(axisA);

            // These scalars are for torques generated by the perpendicular constraint force
            float s1 = Cross(Add(d, rA), perpA);
            float s2 = Cross(rB, perpA);

            Vec2 cdot;
            cdot.X = Dot(perpA, Sub(vB, vA)) + s2 * wB - s1 * wA;
            cdot.Y = wB - wA;

            Vec2 bias = Vec2.Zero;
            float massScale = 1.0f;
            float impulseScale = 0.0f;
            if (useBias)
            {
                Vec2 c;
                c.X = Dot(perpA, d);
                c.Y = RelativeAngle(stateB.DeltaRotation, stateA.DeltaRotation) + joint.DeltaAngle;

                bias = MulSV(b.ConstraintSoftness.BiasRate, c);
                massScale = b.ConstraintSoftness.MassScale;
                impulseScale = b.ConstraintSoftness.ImpulseScale;
            }

            float k11 = mA + mB + iA * s1 * s1 + iB * s2 * s2;
            float k12 = iA * s1 + iB * s2;
            float k22 = iA + iB;
            if (k22 == 0.0f)
            {
                // For bodies with fixed rotation.
                k22 = 1.0f;
            }

            Mat22 k;
            k.Cx = new Vec2(k11, k12);
            k.Cy = new Vec2(k12, k22);

            Vec2 solved = Solve22(k, Add(cdot, bias));

            Vec2 impulse;
            impulse.X = -massScale * solved.X - impulseScale * joint.Impulse.X;
            impulse.Y = -massScale * solved.Y - impulseScale * joint.Impulse.Y;

            joint.Impulse.X += impulse.X;
            joint.Impulse.Y += impulse.Y;

            Vec2 p = MulSV(impulse.X, perpA);
            float la = impulse.X * s1 + impulse.Y;
            float lb = impulse.X * s2 + impulse.Y;

            vA = MulSub(vA, mA, p);
            wA -= iA * la;
            vB = MulAdd(vB, mB, p);
            wB += iB * lb;
        }

        stateA.LinearVelocity = vA;
        stateA.AngularVelocity = wA;
        stateB.LinearVelocity = vB;
        stateB.AngularVelocity = wB;
    }

    // ---------------------------------------------------------------------------------------------------------------------------------
    // Weld

    private void PrepareWeldJoint(ref JointSim b)
    {
        ref BodySim simA = ref JointBodySim(b.BodyIdA, out int indexA);
        ref BodySim simB = ref JointBodySim(b.BodyIdB, out int indexB);

        float mA = simA.InvMass;
        float iA = simA.InvInertia;
        float mB = simB.InvMass;
        float iB = simB.InvInertia;
        b.InvMassA = mA;
        b.InvMassB = mB;
        b.InvIA = iA;
        b.InvIB = iB;

        ref WeldJoint joint = ref b.Data.Weld;
        joint.IndexA = indexA;
        joint.IndexB = indexB;

        Rot qA = simA.Transform.Q;
        Rot qB = simB.Transform.Q;

        joint.AnchorA = RotateVector(qA, Sub(b.LocalOriginAnchorA, simA.LocalCenter));
        joint.AnchorB = RotateVector(qB, Sub(b.LocalOriginAnchorB, simB.LocalCenter));
        joint.DeltaCenter = Sub(simB.Center, simA.Center);
        joint.DeltaAngle = RelativeAngle(qB, qA) - joint.ReferenceAngle;
        joint.DeltaAngle = UnwindAngle(joint.DeltaAngle);

        float ka = iA + iB;
        joint.AxialMass = ka > 0.0f ? 1.0f / ka : 0.0f;

        if (joint.LinearHertz == 0.0f)
        {
            joint.LinearSoftness = b.ConstraintSoftness;
        }
        else
        {
            joint.LinearSoftness = Softness.Make(joint.LinearHertz, joint.LinearDampingRatio, _h);
        }

        if (joint.AngularHertz == 0.0f)
        {
            joint.AngularSoftness = b.ConstraintSoftness;
        }
        else
        {
            joint.AngularSoftness = Softness.Make(joint.AngularHertz, joint.AngularDampingRatio, _h);
        }

        if (_enableWarmStarting == false)
        {
            joint.LinearImpulse = Vec2.Zero;
            joint.AngularImpulse = 0.0f;
        }
    }

    private static void WarmStartWeldJoint(ref JointSim b, BodyState[] states)
    {
        float mA = b.InvMassA;
        float mB = b.InvMassB;
        float iA = b.InvIA;
        float iB = b.InvIB;

        // dummy state for static bodies
        BodyState dummyA = BodyState.Identity;
        BodyState dummyB = BodyState.Identity;

        ref WeldJoint joint = ref b.Data.Weld;
        ref BodyState stateA = ref (joint.IndexA == Constants.NullIndex ? ref dummyA : ref states[joint.IndexA]);
        ref BodyState stateB = ref (joint.IndexB == Constants.NullIndex ? ref dummyB : ref states[joint.IndexB]);

        Vec2 rA = RotateVector(stateA.DeltaRotation, joint.AnchorA);
        Vec2 rB = RotateVector(stateB.DeltaRotation, joint.AnchorB);

        stateA.LinearVelocity = MulSub(stateA.LinearVelocity, mA, joint.LinearImpulse);
        stateA.AngularVelocity -= iA * (Cross(rA, joint.LinearImpulse) + joint.AngularImpulse);

        stateB.LinearVelocity = MulAdd(stateB.LinearVelocity, mB, joint.LinearImpulse);
        stateB.AngularVelocity += iB * (Cross(rB, joint.LinearImpulse) + joint.AngularImpulse);
    }

    private static void SolveWeldJoint(ref JointSim b, BodyState[] states, bool useBias)
    {
        float mA = b.InvMassA;
        float mB = b.InvMassB;
        float iA = b.InvIA;
        float iB = b.InvIB;

        // dummy state for static bodies
        BodyState dummyA = BodyState.Identity;
        BodyState dummyB = BodyState.Identity;

        ref WeldJoint joint = ref b.Data.Weld;
        ref BodyState stateA = ref (joint.IndexA == Constants.NullIndex ? ref dummyA : ref states[joint.IndexA]);
        ref BodyState stateB = ref (joint.IndexB == Constants.NullIndex ? ref dummyB : ref states[joint.IndexB]);

        Vec2 vA = stateA.LinearVelocity;
        float wA = stateA.AngularVelocity;
        Vec2 vB = stateB.LinearVelocity;
        float wB = stateB.AngularVelocity;

        // angular constraint
        {
            float bias = 0.0f;
            float massScale = 1.0f;
            float impulseScale = 0.0f;
            if (useBias || joint.AngularHertz > 0.0f)
            {
                float c = RelativeAngle(stateB.DeltaRotation, stateA.DeltaRotation) + joint.DeltaAngle;
                bias = joint.AngularSoftness.BiasRate * c;
                massScale = joint.AngularSoftness.MassScale;
                impulseScale = joint.AngularSoftness.ImpulseScale;
            }

            float cdot = wB - wA;
            float impulse = -massScale * joint.AxialMass * (cdot + bias) - impulseScale * joint.AngularImpulse;
            joint.AngularImpulse += impulse;

            wA -= iA * impulse;
            wB += iB * impulse;
        }

        // linear constraint
        {
            Vec2 rA = RotateVector(stateA.DeltaRotation, joint.AnchorA);
            Vec2 rB = RotateVector(stateB.DeltaRotation, joint.AnchorB);

            Vec2 bias = Vec2.Zero;
            float massScale = 1.0f;
            float impulseScale = 0.0f;
            if (useBias || joint.LinearHertz > 0.0f)
            {
                Vec2 dcA = stateA.DeltaPosition;
                Vec2 dcB = stateB.DeltaPosition;
                Vec2 c = Add(Add(Sub(dcB, dcA), Sub(rB, rA)), joint.DeltaCenter);

                bias = MulSV(joint.LinearSoftness.BiasRate, c);
                massScale = joint.LinearSoftness.MassScale;
                impulseScale = joint.LinearSoftness.ImpulseScale;
            }

            Vec2 cdot = Sub(Add(vB, CrossSV(wB, rB)), Add(vA, CrossSV(wA, rA)));

            Mat22 k;
            k.Cx.X = mA + mB + rA.Y * rA.Y * iA + rB.Y * rB.Y * iB;
            k.Cy.X = -rA.Y * rA.X * iA - rB.Y * rB.X * iB;
            k.Cx.Y = k.Cy.X;
            k.Cy.Y = mA + mB + rA.X * rA.X * iA + rB.X * rB.X * iB;
            Vec2 solved = Solve22(k, Add(cdot, bias));

            Vec2 impulse = new(
                -massScale * solved.X - impulseScale * joint.LinearImpulse.X,
                -massScale * solved.Y - impulseScale * joint.LinearImpulse.Y);

            joint.LinearImpulse = Add(joint.LinearImpulse, impulse);

            vA = MulSub(vA, mA, impulse);
            wA -= iA * Cross(rA, impulse);
            vB = MulAdd(vB, mB, impulse);
            wB += iB * Cross(rB, impulse);
        }

        stateA.LinearVelocity = vA;
        stateA.AngularVelocity = wA;
        stateB.LinearVelocity = vB;
        stateB.AngularVelocity = wB;
    }

    // ---------------------------------------------------------------------------------------------------------------------------------
    // Mouse

    private void PrepareMouseJoint(ref JointSim b)
    {
        ref BodySim simB = ref JointBodySim(b.BodyIdB, out int indexB);

        b.InvMassB = simB.InvMass;
        b.InvIB = simB.InvInertia;

        ref MouseJoint joint = ref b.Data.Mouse;
        joint.IndexB = indexB;
        joint.AnchorB = RotateVector(simB.Transform.Q, Sub(b.LocalOriginAnchorB, simB.LocalCenter));

        joint.LinearSoftness = Softness.Make(joint.Hertz, joint.DampingRatio, _h);

        float angularHertz = 0.5f;
        float angularDampingRatio = 0.1f;
        joint.AngularSoftness = Softness.Make(angularHertz, angularDampingRatio, _h);

        Vec2 rB = joint.AnchorB;
        float mB = simB.InvMass;
        float iB = simB.InvInertia;

        // K = [(1/m1 + 1/m2) * eye(2) - skew(r1) * invI1 * skew(r1) - skew(r2) * invI2 * skew(r2)]
        Mat22 k;
        k.Cx.X = mB + iB * rB.Y * rB.Y;
        k.Cx.Y = -iB * rB.X * rB.Y;
        k.Cy.X = k.Cx.Y;
        k.Cy.Y = mB + iB * rB.X * rB.X;

        joint.LinearMass = GetInverse22(k);
        joint.DeltaCenter = Sub(simB.Center, joint.TargetA);

        if (_enableWarmStarting == false)
        {
            joint.LinearImpulse = Vec2.Zero;
            joint.AngularImpulse = 0.0f;
        }
    }

    private static void WarmStartMouseJoint(ref JointSim b, BodyState[] states)
    {
        float mB = b.InvMassB;
        float iB = b.InvIB;

        ref MouseJoint joint = ref b.Data.Mouse;
        BodyState dummyB = BodyState.Identity;
        ref BodyState stateB = ref (joint.IndexB == Constants.NullIndex ? ref dummyB : ref states[joint.IndexB]);

        Vec2 vB = stateB.LinearVelocity;
        float wB = stateB.AngularVelocity;

        Rot dqB = stateB.DeltaRotation;
        Vec2 rB = RotateVector(dqB, joint.AnchorB);

        vB = MulAdd(vB, mB, joint.LinearImpulse);
        wB += iB * (Cross(rB, joint.LinearImpulse) + joint.AngularImpulse);

        stateB.LinearVelocity = vB;
        stateB.AngularVelocity = wB;
    }

    private void SolveMouseJoint(ref JointSim b, BodyState[] states)
    {
        float mB = b.InvMassB;
        float iB = b.InvIB;

        ref MouseJoint joint = ref b.Data.Mouse;
        BodyState dummyB = BodyState.Identity;
        ref BodyState stateB = ref (joint.IndexB == Constants.NullIndex ? ref dummyB : ref states[joint.IndexB]);

        Vec2 vB = stateB.LinearVelocity;
        float wB = stateB.AngularVelocity;

        // Softness with no bias to reduce rotation speed
        {
            float massScale = joint.AngularSoftness.MassScale;
            float impulseScale = joint.AngularSoftness.ImpulseScale;

            float impulse = iB > 0.0f ? -wB / iB : 0.0f;
            impulse = massScale * impulse - impulseScale * joint.AngularImpulse;
            joint.AngularImpulse += impulse;

            wB += iB * impulse;
        }

        float maxImpulse = joint.MaxForce * _h;

        {
            Rot dqB = stateB.DeltaRotation;
            Vec2 rB = RotateVector(dqB, joint.AnchorB);

            Vec2 cdot = Add(vB, CrossSV(wB, rB));

            Vec2 separation = Add(Add(stateB.DeltaPosition, rB), joint.DeltaCenter);
            Vec2 bias = MulSV(joint.LinearSoftness.BiasRate, separation);

            float massScale = joint.LinearSoftness.MassScale;
            float impulseScale = joint.LinearSoftness.ImpulseScale;

            Vec2 solved = MulMV(joint.LinearMass, Add(cdot, bias));

            Vec2 impulse;
            impulse.X = -massScale * solved.X - impulseScale * joint.LinearImpulse.X;
            impulse.Y = -massScale * solved.Y - impulseScale * joint.LinearImpulse.Y;

            Vec2 oldImpulse = joint.LinearImpulse;
            joint.LinearImpulse.X += impulse.X;
            joint.LinearImpulse.Y += impulse.Y;

            float mag = Length(joint.LinearImpulse);
            if (mag > maxImpulse)
            {
                joint.LinearImpulse = MulSV(maxImpulse, Normalize(joint.LinearImpulse));
            }

            impulse.X = joint.LinearImpulse.X - oldImpulse.X;
            impulse.Y = joint.LinearImpulse.Y - oldImpulse.Y;

            vB = MulAdd(vB, mB, impulse);
            wB += iB * Cross(rB, impulse);
        }

        stateB.LinearVelocity = vB;
        stateB.AngularVelocity = wB;
    }

    // ---------------------------------------------------------------------------------------------------------------------------------
    // Motor

    private void PrepareMotorJoint(ref JointSim b)
    {
        ref BodySim simA = ref JointBodySim(b.BodyIdA, out int indexA);
        ref BodySim simB = ref JointBodySim(b.BodyIdB, out int indexB);

        float mA = simA.InvMass;
        float iA = simA.InvInertia;
        float mB = simB.InvMass;
        float iB = simB.InvInertia;
        b.InvMassA = mA;
        b.InvMassB = mB;
        b.InvIA = iA;
        b.InvIB = iB;

        ref MotorJoint joint = ref b.Data.Motor;
        joint.IndexA = indexA;
        joint.IndexB = indexB;

        joint.AnchorA = RotateVector(simA.Transform.Q, Sub(b.LocalOriginAnchorA, simA.LocalCenter));
        joint.AnchorB = RotateVector(simB.Transform.Q, Sub(b.LocalOriginAnchorB, simB.LocalCenter));

        joint.DeltaCenter = Sub(Sub(simB.Center, simA.Center), joint.LinearOffset);
        joint.DeltaAngle = RelativeAngle(simB.Transform.Q, simA.Transform.Q) - joint.AngularOffset;

        Vec2 rA = joint.AnchorA;
        Vec2 rB = joint.AnchorB;

        Mat22 k;
        k.Cx.X = mA + mB + rA.Y * rA.Y * iA + rB.Y * rB.Y * iB;
        k.Cx.Y = -rA.Y * rA.X * iA - rB.Y * rB.X * iB;
        k.Cy.X = k.Cx.Y;
        k.Cy.Y = mA + mB + rA.X * rA.X * iA + rB.X * rB.X * iB;
        joint.LinearMass = GetInverse22(k);

        float ka = iA + iB;
        joint.AngularMass = ka > 0.0f ? 1.0f / ka : 0.0f;

        if (_enableWarmStarting == false)
        {
            joint.LinearImpulse = Vec2.Zero;
            joint.AngularImpulse = 0.0f;
        }
    }

    private static void WarmStartMotorJoint(ref JointSim b, BodyState[] states)
    {
        float mA = b.InvMassA;
        float mB = b.InvMassB;
        float iA = b.InvIA;
        float iB = b.InvIB;

        ref MotorJoint joint = ref b.Data.Motor;

        // dummy state for static bodies
        BodyState dummyA = BodyState.Identity;
        BodyState dummyB = BodyState.Identity;
        ref BodyState bodyA = ref (joint.IndexA == Constants.NullIndex ? ref dummyA : ref states[joint.IndexA]);
        ref BodyState bodyB = ref (joint.IndexB == Constants.NullIndex ? ref dummyB : ref states[joint.IndexB]);

        Vec2 rA = RotateVector(bodyA.DeltaRotation, joint.AnchorA);
        Vec2 rB = RotateVector(bodyB.DeltaRotation, joint.AnchorB);

        bodyA.LinearVelocity = MulSub(bodyA.LinearVelocity, mA, joint.LinearImpulse);
        bodyA.AngularVelocity -= iA * (Cross(rA, joint.LinearImpulse) + joint.AngularImpulse);
        bodyB.LinearVelocity = MulAdd(bodyB.LinearVelocity, mB, joint.LinearImpulse);
        bodyB.AngularVelocity += iB * (Cross(rB, joint.LinearImpulse) + joint.AngularImpulse);
    }

    private void SolveMotorJoint(ref JointSim b, BodyState[] states)
    {
        float mA = b.InvMassA;
        float mB = b.InvMassB;
        float iA = b.InvIA;
        float iB = b.InvIB;

        ref MotorJoint joint = ref b.Data.Motor;

        // dummy state for static bodies
        BodyState dummyA = BodyState.Identity;
        BodyState dummyB = BodyState.Identity;
        ref BodyState bodyA = ref (joint.IndexA == Constants.NullIndex ? ref dummyA : ref states[joint.IndexA]);
        ref BodyState bodyB = ref (joint.IndexB == Constants.NullIndex ? ref dummyB : ref states[joint.IndexB]);

        Vec2 vA = bodyA.LinearVelocity;
        float wA = bodyA.AngularVelocity;
        Vec2 vB = bodyB.LinearVelocity;
        float wB = bodyB.AngularVelocity;

        // angular constraint
        {
            float angularSeparation = RelativeAngle(bodyB.DeltaRotation, bodyA.DeltaRotation) + joint.DeltaAngle;
            angularSeparation = UnwindAngle(angularSeparation);

            float angularBias = _invH * joint.CorrectionFactor * angularSeparation;

            float cdot = wB - wA;
            float impulse = -joint.AngularMass * (cdot + angularBias);
            float oldImpulse = joint.AngularImpulse;
            float maxImpulse = _h * joint.MaxTorque;
            joint.AngularImpulse = ClampFloat(joint.AngularImpulse + impulse, -maxImpulse, maxImpulse);
            impulse = joint.AngularImpulse - oldImpulse;

            wA -= iA * impulse;
            wB += iB * impulse;
        }

        // linear constraint
        {
            Vec2 rA = RotateVector(bodyA.DeltaRotation, joint.AnchorA);
            Vec2 rB = RotateVector(bodyB.DeltaRotation, joint.AnchorB);

            Vec2 ds = Add(Sub(bodyB.DeltaPosition, bodyA.DeltaPosition), Sub(rB, rA));
            Vec2 linearSeparation = Add(joint.DeltaCenter, ds);
            Vec2 linearBias = MulSV(_invH * joint.CorrectionFactor, linearSeparation);

            Vec2 cdot = Sub(Add(vB, CrossSV(wB, rB)), Add(vA, CrossSV(wA, rA)));

            Vec2 solved = MulMV(joint.LinearMass, Add(cdot, linearBias));
            Vec2 impulse = new(-solved.X, -solved.Y);

            Vec2 oldImpulse = joint.LinearImpulse;
            float maxImpulse = _h * joint.MaxForce;
            joint.LinearImpulse = Add(joint.LinearImpulse, impulse);

            if (LengthSquared(joint.LinearImpulse) > maxImpulse * maxImpulse)
            {
                joint.LinearImpulse = Normalize(joint.LinearImpulse);
                joint.LinearImpulse.X *= maxImpulse;
                joint.LinearImpulse.Y *= maxImpulse;
            }

            impulse = Sub(joint.LinearImpulse, oldImpulse);

            vA = MulSub(vA, mA, impulse);
            wA -= iA * Cross(rA, impulse);
            vB = MulAdd(vB, mB, impulse);
            wB += iB * Cross(rB, impulse);
        }

        bodyA.LinearVelocity = vA;
        bodyA.AngularVelocity = wA;
        bodyB.LinearVelocity = vB;
        bodyB.AngularVelocity = wB;
    }
}
