// Derived from Box2D v3.1.1 (https://github.com/erincatto/box2d), Copyright (c) 2023 Erin Catto, MIT licence (see Box2D-LICENSE.txt).
// Port of contact_solver.c: the scalar overflow contact solver and the preparation and storing of the wide contact constraints.

using System;
using System.Runtime.CompilerServices;

namespace DotNetGE.Physics2D;

/// <summary>A point of a scalar contact constraint (b2ContactConstraintPoint).</summary>
internal struct ContactConstraintPoint
{
    public Vec2 AnchorA;
    public Vec2 AnchorB;
    public float BaseSeparation;
    public float RelativeVelocity;
    public float NormalImpulse;
    public float TangentImpulse;
    public float TotalNormalImpulse;
    public float NormalMass;
    public float TangentMass;
}

/// <summary>Two constraint points stored inline.</summary>
[InlineArray(2)]
internal struct ConstraintPointArray2
{
    private ContactConstraintPoint _element0;
}

/// <summary>A scalar contact constraint, used for the overflow colour (b2ContactConstraint).</summary>
internal struct ContactConstraint
{
    public int IndexA;
    public int IndexB;
    public ConstraintPointArray2 Points;
    public Vec2 Normal;
    public float InvMassA;
    public float InvIA;
    public float InvMassB;
    public float InvIB;
    public float Friction;
    public float Restitution;
    public float TangentSpeed;
    public float RollingResistance;
    public float RollingMass;
    public float RollingImpulse;
    public Softness Softness;
    public int PointCount;
}

internal sealed partial class PhysicsWorld2D
{
    // step context (b2StepContext)
    private float _dt;
    private float _invDt;
    private float _h;
    private int _stepSubCount;
    private Softness _contactSoftness;
    private Softness _staticSoftness;
    private int _activeColorCount;

    private readonly int[] _activeColorIndices = new int[GraphColorCount];
    private readonly int[] _colorWideOffsets = new int[GraphColorCount];
    private readonly int[] _colorWideCounts = new int[GraphColorCount];

    private WideContactConstraint[] _wideConstraints = Array.Empty<WideContactConstraint>();
    private ContactConstraint[] _overflowConstraints = Array.Empty<ContactConstraint>();

    /// <summary>b2PrepareOverflowContacts.</summary>
    private void PrepareOverflowContacts()
    {
        GraphColor color = _colors[OverflowIndex];
        ContactConstraint[] constraints = _overflowConstraints;
        int contactCount = color.ContactSims.Count;
        ContactSim[] contacts = color.ContactSims.Data;
        BodyState[] awakeStates = _solverSets[SetType.Awake].BodyStates.Data;
        Softness contactSoftness = _contactSoftness;
        Softness staticSoftness = _staticSoftness;
        float warmStartScale = _enableWarmStarting ? 1.0f : 0.0f;

        for (int i = 0; i < contactCount; ++i)
        {
            ref ContactSim contactSim = ref contacts[i];
            ref Manifold manifold = ref contactSim.Manifold;
            int pointCount = manifold.PointCount;
            int indexA = contactSim.BodySimIndexA;
            int indexB = contactSim.BodySimIndexB;

            ref ContactConstraint constraint = ref constraints[i];
            constraint.IndexA = indexA;
            constraint.IndexB = indexB;
            constraint.Normal = manifold.Normal;
            constraint.Friction = contactSim.Friction;
            constraint.Restitution = contactSim.Restitution;
            constraint.RollingResistance = contactSim.RollingResistance;
            constraint.RollingImpulse = warmStartScale * manifold.RollingImpulse;
            constraint.TangentSpeed = contactSim.TangentSpeed;
            constraint.PointCount = pointCount;

            Vec2 vA = Vec2.Zero;
            float wA = 0.0f;
            float mA = contactSim.InvMassA;
            float iA = contactSim.InvIA;
            if (indexA != Constants.NullIndex)
            {
                ref BodyState stateA = ref awakeStates[indexA];
                vA = stateA.LinearVelocity;
                wA = stateA.AngularVelocity;
            }

            Vec2 vB = Vec2.Zero;
            float wB = 0.0f;
            float mB = contactSim.InvMassB;
            float iB = contactSim.InvIB;
            if (indexB != Constants.NullIndex)
            {
                ref BodyState stateB = ref awakeStates[indexB];
                vB = stateB.LinearVelocity;
                wB = stateB.AngularVelocity;
            }

            if (indexA == Constants.NullIndex || indexB == Constants.NullIndex)
            {
                constraint.Softness = staticSoftness;
            }
            else
            {
                constraint.Softness = contactSoftness;
            }

            constraint.InvMassA = mA;
            constraint.InvIA = iA;
            constraint.InvMassB = mB;
            constraint.InvIB = iB;

            {
                float k = iA + iB;
                constraint.RollingMass = k > 0.0f ? 1.0f / k : 0.0f;
            }

            Vec2 normal = constraint.Normal;
            Vec2 tangent = MathFunctions.RightPerp(constraint.Normal);

            for (int j = 0; j < pointCount; ++j)
            {
                ref ManifoldPoint mp = ref manifold.Points[j];
                ref ContactConstraintPoint cp = ref constraint.Points[j];

                cp.NormalImpulse = warmStartScale * mp.NormalImpulse;
                cp.TangentImpulse = warmStartScale * mp.TangentImpulse;
                cp.TotalNormalImpulse = 0.0f;

                Vec2 rA = mp.AnchorA;
                Vec2 rB = mp.AnchorB;
                cp.AnchorA = rA;
                cp.AnchorB = rB;
                cp.BaseSeparation = mp.Separation - MathFunctions.Dot(MathFunctions.Sub(rB, rA), normal);

                float rnA = MathFunctions.Cross(rA, normal);
                float rnB = MathFunctions.Cross(rB, normal);
                float kNormal = mA + mB + iA * rnA * rnA + iB * rnB * rnB;
                cp.NormalMass = kNormal > 0.0f ? 1.0f / kNormal : 0.0f;

                float rtA = MathFunctions.Cross(rA, tangent);
                float rtB = MathFunctions.Cross(rB, tangent);
                float kTangent = mA + mB + iA * rtA * rtA + iB * rtB * rtB;
                cp.TangentMass = kTangent > 0.0f ? 1.0f / kTangent : 0.0f;

                Vec2 vrA = MathFunctions.Add(vA, MathFunctions.CrossSV(wA, rA));
                Vec2 vrB = MathFunctions.Add(vB, MathFunctions.CrossSV(wB, rB));
                cp.RelativeVelocity = MathFunctions.Dot(normal, MathFunctions.Sub(vrB, vrA));
            }
        }
    }

    /// <summary>b2WarmStartOverflowContacts.</summary>
    private void WarmStartOverflowContacts()
    {
        ContactConstraint[] constraints = _overflowConstraints;
        int contactCount = _colors[OverflowIndex].ContactSims.Count;
        BodyState[] states = _solverSets[SetType.Awake].BodyStates.Data;
        BodyState dummyState = IdentityBodyState;

        for (int i = 0; i < contactCount; ++i)
        {
            ref ContactConstraint constraint = ref constraints[i];
            int indexA = constraint.IndexA;
            int indexB = constraint.IndexB;

            ref BodyState stateA = ref (indexA == Constants.NullIndex ? ref dummyState : ref states[indexA]);
            ref BodyState stateB = ref (indexB == Constants.NullIndex ? ref dummyState : ref states[indexB]);

            Vec2 vA = stateA.LinearVelocity;
            float wA = stateA.AngularVelocity;
            Vec2 vB = stateB.LinearVelocity;
            float wB = stateB.AngularVelocity;

            float mA = constraint.InvMassA;
            float iA = constraint.InvIA;
            float mB = constraint.InvMassB;
            float iB = constraint.InvIB;

            Vec2 normal = constraint.Normal;
            Vec2 tangent = MathFunctions.RightPerp(constraint.Normal);
            int pointCount = constraint.PointCount;

            for (int j = 0; j < pointCount; ++j)
            {
                ref ContactConstraintPoint cp = ref constraint.Points[j];

                Vec2 rA = cp.AnchorA;
                Vec2 rB = cp.AnchorB;

                Vec2 p = MathFunctions.Add(MathFunctions.MulSV(cp.NormalImpulse, normal), MathFunctions.MulSV(cp.TangentImpulse, tangent));
                wA -= iA * MathFunctions.Cross(rA, p);
                vA = MathFunctions.MulAdd(vA, -mA, p);
                wB += iB * MathFunctions.Cross(rB, p);
                vB = MathFunctions.MulAdd(vB, mB, p);
            }

            wA -= iA * constraint.RollingImpulse;
            wB += iB * constraint.RollingImpulse;

            stateA.LinearVelocity = vA;
            stateA.AngularVelocity = wA;
            stateB.LinearVelocity = vB;
            stateB.AngularVelocity = wB;
        }
    }

    /// <summary>b2SolveOverflowContacts.</summary>
    private void SolveOverflowContacts(bool useBias)
    {
        ContactConstraint[] constraints = _overflowConstraints;
        int contactCount = _colors[OverflowIndex].ContactSims.Count;
        BodyState[] states = _solverSets[SetType.Awake].BodyStates.Data;

        float invH = _invH;
        float pushout = _maxContactPushSpeed;
        BodyState dummyState = IdentityBodyState;

        for (int i = 0; i < contactCount; ++i)
        {
            ref ContactConstraint constraint = ref constraints[i];
            float mA = constraint.InvMassA;
            float iA = constraint.InvIA;
            float mB = constraint.InvMassB;
            float iB = constraint.InvIB;

            ref BodyState stateA = ref (constraint.IndexA == Constants.NullIndex ? ref dummyState : ref states[constraint.IndexA]);
            Vec2 vA = stateA.LinearVelocity;
            float wA = stateA.AngularVelocity;
            Rot dqA = stateA.DeltaRotation;

            ref BodyState stateB = ref (constraint.IndexB == Constants.NullIndex ? ref dummyState : ref states[constraint.IndexB]);
            Vec2 vB = stateB.LinearVelocity;
            float wB = stateB.AngularVelocity;
            Rot dqB = stateB.DeltaRotation;

            Vec2 dp = MathFunctions.Sub(stateB.DeltaPosition, stateA.DeltaPosition);

            Vec2 normal = constraint.Normal;
            Vec2 tangent = MathFunctions.RightPerp(normal);
            float friction = constraint.Friction;
            Softness softness = constraint.Softness;

            int pointCount = constraint.PointCount;
            float totalNormalImpulse = 0.0f;

            for (int j = 0; j < pointCount; ++j)
            {
                ref ContactConstraintPoint cp = ref constraint.Points[j];

                Vec2 rA = cp.AnchorA;
                Vec2 rB = cp.AnchorB;

                Vec2 ds = MathFunctions.Add(dp, MathFunctions.Sub(MathFunctions.RotateVector(dqB, rB), MathFunctions.RotateVector(dqA, rA)));
                float s = cp.BaseSeparation + MathFunctions.Dot(ds, normal);

                float velocityBias = 0.0f;
                float massScale = 1.0f;
                float impulseScale = 0.0f;
                if (s > 0.0f)
                {
                    velocityBias = s * invH;
                }
                else if (useBias)
                {
                    velocityBias = MathFunctions.MaxFloat(softness.BiasRate * s, -pushout);
                    massScale = softness.MassScale;
                    impulseScale = softness.ImpulseScale;
                }

                Vec2 vrA = MathFunctions.Add(vA, MathFunctions.CrossSV(wA, rA));
                Vec2 vrB = MathFunctions.Add(vB, MathFunctions.CrossSV(wB, rB));
                float vn = MathFunctions.Dot(MathFunctions.Sub(vrB, vrA), normal);

                float impulse = -cp.NormalMass * massScale * (vn + velocityBias) - impulseScale * cp.NormalImpulse;
                float newImpulse = MathFunctions.MaxFloat(cp.NormalImpulse + impulse, 0.0f);
                impulse = newImpulse - cp.NormalImpulse;
                cp.NormalImpulse = newImpulse;
                cp.TotalNormalImpulse += newImpulse;

                totalNormalImpulse += newImpulse;

                Vec2 p = MathFunctions.MulSV(impulse, normal);
                vA = MathFunctions.MulSub(vA, mA, p);
                wA -= iA * MathFunctions.Cross(rA, p);

                vB = MathFunctions.MulAdd(vB, mB, p);
                wB += iB * MathFunctions.Cross(rB, p);
            }

            for (int j = 0; j < pointCount; ++j)
            {
                ref ContactConstraintPoint cp = ref constraint.Points[j];

                Vec2 rA = cp.AnchorA;
                Vec2 rB = cp.AnchorB;

                Vec2 vrB = MathFunctions.Add(vB, MathFunctions.CrossSV(wB, rB));
                Vec2 vrA = MathFunctions.Add(vA, MathFunctions.CrossSV(wA, rA));
                float vt = MathFunctions.Dot(MathFunctions.Sub(vrB, vrA), tangent) - constraint.TangentSpeed;

                float impulse = cp.TangentMass * (-vt);
                float maxFriction = friction * cp.NormalImpulse;
                float newImpulse = MathFunctions.ClampFloat(cp.TangentImpulse + impulse, -maxFriction, maxFriction);
                impulse = newImpulse - cp.TangentImpulse;
                cp.TangentImpulse = newImpulse;

                Vec2 p = MathFunctions.MulSV(impulse, tangent);
                vA = MathFunctions.MulSub(vA, mA, p);
                wA -= iA * MathFunctions.Cross(rA, p);
                vB = MathFunctions.MulAdd(vB, mB, p);
                wB += iB * MathFunctions.Cross(rB, p);
            }

            {
                float deltaLambda = -constraint.RollingMass * (wB - wA);
                float lambda = constraint.RollingImpulse;
                float maxLambda = constraint.RollingResistance * totalNormalImpulse;
                constraint.RollingImpulse = MathFunctions.ClampFloat(lambda + deltaLambda, -maxLambda, maxLambda);
                deltaLambda = constraint.RollingImpulse - lambda;

                wA -= iA * deltaLambda;
                wB += iB * deltaLambda;
            }

            stateA.LinearVelocity = vA;
            stateA.AngularVelocity = wA;
            stateB.LinearVelocity = vB;
            stateB.AngularVelocity = wB;
        }
    }

    /// <summary>b2ApplyOverflowRestitution.</summary>
    private void ApplyOverflowRestitution()
    {
        ContactConstraint[] constraints = _overflowConstraints;
        int contactCount = _colors[OverflowIndex].ContactSims.Count;
        BodyState[] states = _solverSets[SetType.Awake].BodyStates.Data;

        float threshold = _restitutionThreshold;
        BodyState dummyState = IdentityBodyState;

        for (int i = 0; i < contactCount; ++i)
        {
            ref ContactConstraint constraint = ref constraints[i];

            float restitution = constraint.Restitution;
            if (restitution == 0.0f)
            {
                continue;
            }

            float mA = constraint.InvMassA;
            float iA = constraint.InvIA;
            float mB = constraint.InvMassB;
            float iB = constraint.InvIB;

            ref BodyState stateA = ref (constraint.IndexA == Constants.NullIndex ? ref dummyState : ref states[constraint.IndexA]);
            Vec2 vA = stateA.LinearVelocity;
            float wA = stateA.AngularVelocity;

            ref BodyState stateB = ref (constraint.IndexB == Constants.NullIndex ? ref dummyState : ref states[constraint.IndexB]);
            Vec2 vB = stateB.LinearVelocity;
            float wB = stateB.AngularVelocity;

            Vec2 normal = constraint.Normal;
            int pointCount = constraint.PointCount;

            for (int j = 0; j < pointCount; ++j)
            {
                ref ContactConstraintPoint cp = ref constraint.Points[j];

                // if the normal impulse is zero then there was no collision
                // this skips speculative contact points that didn't generate an impulse
                // The max normal impulse is used in case there was a collision that moved away within the sub-step process
                if (cp.RelativeVelocity > -threshold || cp.TotalNormalImpulse == 0.0f)
                {
                    continue;
                }

                Vec2 rA = cp.AnchorA;
                Vec2 rB = cp.AnchorB;

                Vec2 vrB = MathFunctions.Add(vB, MathFunctions.CrossSV(wB, rB));
                Vec2 vrA = MathFunctions.Add(vA, MathFunctions.CrossSV(wA, rA));
                float vn = MathFunctions.Dot(MathFunctions.Sub(vrB, vrA), normal);

                float impulse = -cp.NormalMass * (vn + restitution * cp.RelativeVelocity);
                float newImpulse = MathFunctions.MaxFloat(cp.NormalImpulse + impulse, 0.0f);
                impulse = newImpulse - cp.NormalImpulse;
                cp.NormalImpulse = newImpulse;
                cp.TotalNormalImpulse += impulse;

                Vec2 p = MathFunctions.MulSV(impulse, normal);
                vA = MathFunctions.MulSub(vA, mA, p);
                wA -= iA * MathFunctions.Cross(rA, p);
                vB = MathFunctions.MulAdd(vB, mB, p);
                wB += iB * MathFunctions.Cross(rB, p);
            }

            stateA.LinearVelocity = vA;
            stateA.AngularVelocity = wA;
            stateB.LinearVelocity = vB;
            stateB.AngularVelocity = wB;
        }
    }

    /// <summary>b2StoreOverflowImpulses.</summary>
    private void StoreOverflowImpulses()
    {
        ContactConstraint[] constraints = _overflowConstraints;
        GraphColor color = _colors[OverflowIndex];
        ContactSim[] contacts = color.ContactSims.Data;
        int contactCount = color.ContactSims.Count;

        for (int i = 0; i < contactCount; ++i)
        {
            ref ContactConstraint constraint = ref constraints[i];
            ref Manifold manifold = ref contacts[i].Manifold;
            int pointCount = manifold.PointCount;

            for (int j = 0; j < pointCount; ++j)
            {
                ref ManifoldPoint mp = ref manifold.Points[j];
                ref ContactConstraintPoint cp = ref constraint.Points[j];
                mp.NormalImpulse = cp.NormalImpulse;
                mp.TangentImpulse = cp.TangentImpulse;
                mp.TotalNormalImpulse = cp.TotalNormalImpulse;
                mp.NormalVelocity = cp.RelativeVelocity;
            }

            manifold.RollingImpulse = constraint.RollingImpulse;
        }
    }

    /// <summary>b2PrepareContactsTask for every active colour: fills the wide constraints from the contact sims. Lane k of wide constraint w holds contact sim 4w+k of the colour.</summary>
    private void PrepareWideContacts()
    {
        BodyState[] awakeStates = _solverSets[SetType.Awake].BodyStates.Data;
        Softness contactSoftness = _contactSoftness;
        Softness staticSoftness = _staticSoftness;
        float warmStartScale = _enableWarmStarting ? 1.0f : 0.0f;

        for (int a = 0; a < _activeColorCount; ++a)
        {
            int colorIndex = _activeColorIndices[a];
            GraphColor color = _colors[colorIndex];
            int contactCount = color.ContactSims.Count;
            if (contactCount == 0)
            {
                continue;
            }

            ContactSim[] contacts = color.ContactSims.Data;
            int offset = _colorWideOffsets[colorIndex];
            int wideCount = _colorWideCounts[colorIndex];

            for (int i = 0; i < wideCount; ++i)
            {
                ref WideContactConstraint constraint = ref _wideConstraints[offset + i];

                for (int j = 0; j < WideContactKernels.Lanes; ++j)
                {
                    int k = (WideContactKernels.Lanes * i) + j;
                    if (k < contactCount)
                    {
                        ref ContactSim contactSim = ref contacts[k];
                        ref Manifold manifold = ref contactSim.Manifold;

                        int indexA = contactSim.BodySimIndexA;
                        int indexB = contactSim.BodySimIndexB;

                        constraint.IndexA[j] = indexA;
                        constraint.IndexB[j] = indexB;

                        Vec2 vA = Vec2.Zero;
                        float wA = 0.0f;
                        float mA = contactSim.InvMassA;
                        float iA = contactSim.InvIA;
                        if (indexA != Constants.NullIndex)
                        {
                            ref BodyState stateA = ref awakeStates[indexA];
                            vA = stateA.LinearVelocity;
                            wA = stateA.AngularVelocity;
                        }

                        Vec2 vB = Vec2.Zero;
                        float wB = 0.0f;
                        float mB = contactSim.InvMassB;
                        float iB = contactSim.InvIB;
                        if (indexB != Constants.NullIndex)
                        {
                            ref BodyState stateB = ref awakeStates[indexB];
                            vB = stateB.LinearVelocity;
                            wB = stateB.AngularVelocity;
                        }

                        constraint.InvMassA[j] = mA;
                        constraint.InvMassB[j] = mB;
                        constraint.InvIA[j] = iA;
                        constraint.InvIB[j] = iB;

                        {
                            float kRolling = iA + iB;
                            constraint.RollingMass[j] = kRolling > 0.0f ? 1.0f / kRolling : 0.0f;
                        }

                        Softness soft = (indexA == Constants.NullIndex || indexB == Constants.NullIndex) ? staticSoftness : contactSoftness;

                        Vec2 normal = manifold.Normal;
                        constraint.NormalX[j] = normal.X;
                        constraint.NormalY[j] = normal.Y;
                        constraint.Friction[j] = contactSim.Friction;
                        constraint.TangentSpeed[j] = contactSim.TangentSpeed;
                        constraint.Restitution[j] = contactSim.Restitution;
                        constraint.RollingResistance[j] = contactSim.RollingResistance;
                        constraint.RollingImpulse[j] = warmStartScale * manifold.RollingImpulse;

                        constraint.BiasRate[j] = soft.BiasRate;
                        constraint.MassScale[j] = soft.MassScale;
                        constraint.ImpulseScale[j] = soft.ImpulseScale;

                        Vec2 tangent = MathFunctions.RightPerp(normal);

                        {
                            ref ManifoldPoint mp = ref manifold.Points[0];

                            Vec2 rA = mp.AnchorA;
                            Vec2 rB = mp.AnchorB;

                            constraint.AnchorA1X[j] = rA.X;
                            constraint.AnchorA1Y[j] = rA.Y;
                            constraint.AnchorB1X[j] = rB.X;
                            constraint.AnchorB1Y[j] = rB.Y;

                            constraint.BaseSeparation1[j] = mp.Separation - MathFunctions.Dot(MathFunctions.Sub(rB, rA), normal);

                            constraint.NormalImpulse1[j] = warmStartScale * mp.NormalImpulse;
                            constraint.TangentImpulse1[j] = warmStartScale * mp.TangentImpulse;
                            constraint.TotalNormalImpulse1[j] = 0.0f;

                            float rnA = MathFunctions.Cross(rA, normal);
                            float rnB = MathFunctions.Cross(rB, normal);
                            float kNormal = mA + mB + iA * rnA * rnA + iB * rnB * rnB;
                            constraint.NormalMass1[j] = kNormal > 0.0f ? 1.0f / kNormal : 0.0f;

                            float rtA = MathFunctions.Cross(rA, tangent);
                            float rtB = MathFunctions.Cross(rB, tangent);
                            float kTangent = mA + mB + iA * rtA * rtA + iB * rtB * rtB;
                            constraint.TangentMass1[j] = kTangent > 0.0f ? 1.0f / kTangent : 0.0f;

                            Vec2 vrA = MathFunctions.Add(vA, MathFunctions.CrossSV(wA, rA));
                            Vec2 vrB = MathFunctions.Add(vB, MathFunctions.CrossSV(wB, rB));
                            constraint.RelativeVelocity1[j] = MathFunctions.Dot(normal, MathFunctions.Sub(vrB, vrA));
                        }

                        int pointCount = manifold.PointCount;
                        if (pointCount == 2)
                        {
                            ref ManifoldPoint mp = ref manifold.Points[1];

                            Vec2 rA = mp.AnchorA;
                            Vec2 rB = mp.AnchorB;

                            constraint.AnchorA2X[j] = rA.X;
                            constraint.AnchorA2Y[j] = rA.Y;
                            constraint.AnchorB2X[j] = rB.X;
                            constraint.AnchorB2Y[j] = rB.Y;

                            constraint.BaseSeparation2[j] = mp.Separation - MathFunctions.Dot(MathFunctions.Sub(rB, rA), normal);

                            constraint.NormalImpulse2[j] = warmStartScale * mp.NormalImpulse;
                            constraint.TangentImpulse2[j] = warmStartScale * mp.TangentImpulse;
                            constraint.TotalNormalImpulse2[j] = 0.0f;

                            float rnA = MathFunctions.Cross(rA, normal);
                            float rnB = MathFunctions.Cross(rB, normal);
                            float kNormal = mA + mB + iA * rnA * rnA + iB * rnB * rnB;
                            constraint.NormalMass2[j] = kNormal > 0.0f ? 1.0f / kNormal : 0.0f;

                            float rtA = MathFunctions.Cross(rA, tangent);
                            float rtB = MathFunctions.Cross(rB, tangent);
                            float kTangent = mA + mB + iA * rtA * rtA + iB * rtB * rtB;
                            constraint.TangentMass2[j] = kTangent > 0.0f ? 1.0f / kTangent : 0.0f;

                            Vec2 vrA = MathFunctions.Add(vA, MathFunctions.CrossSV(wA, rA));
                            Vec2 vrB = MathFunctions.Add(vB, MathFunctions.CrossSV(wB, rB));
                            constraint.RelativeVelocity2[j] = MathFunctions.Dot(normal, MathFunctions.Sub(vrB, vrA));
                        }
                        else
                        {
                            // dummy data that has no effect
                            constraint.BaseSeparation2[j] = 0.0f;
                            constraint.NormalImpulse2[j] = 0.0f;
                            constraint.TangentImpulse2[j] = 0.0f;
                            constraint.TotalNormalImpulse2[j] = 0.0f;
                            constraint.AnchorA2X[j] = 0.0f;
                            constraint.AnchorA2Y[j] = 0.0f;
                            constraint.AnchorB2X[j] = 0.0f;
                            constraint.AnchorB2Y[j] = 0.0f;
                            constraint.NormalMass2[j] = 0.0f;
                            constraint.TangentMass2[j] = 0.0f;
                            constraint.RelativeVelocity2[j] = 0.0f;
                        }
                    }
                    else
                    {
                        // SIMD remainder
                        constraint.IndexA[j] = Constants.NullIndex;
                        constraint.IndexB[j] = Constants.NullIndex;

                        constraint.InvMassA[j] = 0.0f;
                        constraint.InvMassB[j] = 0.0f;
                        constraint.InvIA[j] = 0.0f;
                        constraint.InvIB[j] = 0.0f;

                        constraint.NormalX[j] = 0.0f;
                        constraint.NormalY[j] = 0.0f;
                        constraint.Friction[j] = 0.0f;
                        constraint.TangentSpeed[j] = 0.0f;
                        constraint.RollingResistance[j] = 0.0f;
                        constraint.RollingMass[j] = 0.0f;
                        constraint.RollingImpulse[j] = 0.0f;

                        constraint.BiasRate[j] = 0.0f;
                        constraint.MassScale[j] = 0.0f;
                        constraint.ImpulseScale[j] = 0.0f;

                        constraint.AnchorA1X[j] = 0.0f;
                        constraint.AnchorA1Y[j] = 0.0f;
                        constraint.AnchorB1X[j] = 0.0f;
                        constraint.AnchorB1Y[j] = 0.0f;
                        constraint.BaseSeparation1[j] = 0.0f;
                        constraint.NormalImpulse1[j] = 0.0f;
                        constraint.TangentImpulse1[j] = 0.0f;
                        constraint.TotalNormalImpulse1[j] = 0.0f;
                        constraint.NormalMass1[j] = 0.0f;
                        constraint.TangentMass1[j] = 0.0f;

                        constraint.AnchorA2X[j] = 0.0f;
                        constraint.AnchorA2Y[j] = 0.0f;
                        constraint.AnchorB2X[j] = 0.0f;
                        constraint.AnchorB2Y[j] = 0.0f;
                        constraint.BaseSeparation2[j] = 0.0f;
                        constraint.NormalImpulse2[j] = 0.0f;
                        constraint.TangentImpulse2[j] = 0.0f;
                        constraint.TotalNormalImpulse2[j] = 0.0f;
                        constraint.NormalMass2[j] = 0.0f;
                        constraint.TangentMass2[j] = 0.0f;

                        constraint.Restitution[j] = 0.0f;
                        constraint.RelativeVelocity1[j] = 0.0f;
                        constraint.RelativeVelocity2[j] = 0.0f;
                    }
                }
            }
        }
    }

    /// <summary>b2StoreImpulsesTask for every active colour.</summary>
    private void StoreWideImpulses()
    {
        for (int a = 0; a < _activeColorCount; ++a)
        {
            int colorIndex = _activeColorIndices[a];
            GraphColor color = _colors[colorIndex];
            int contactCount = color.ContactSims.Count;
            if (contactCount == 0)
            {
                continue;
            }

            ContactSim[] contacts = color.ContactSims.Data;
            int offset = _colorWideOffsets[colorIndex];
            int wideCount = _colorWideCounts[colorIndex];

            for (int i = 0; i < wideCount; ++i)
            {
                ref WideContactConstraint c = ref _wideConstraints[offset + i];
                for (int j = 0; j < WideContactKernels.Lanes; ++j)
                {
                    int k = (WideContactKernels.Lanes * i) + j;
                    if (k >= contactCount)
                    {
                        break;
                    }

                    ref Manifold m = ref contacts[k].Manifold;
                    m.RollingImpulse = c.RollingImpulse[j];

                    ref ManifoldPoint mp0 = ref m.Points[0];
                    mp0.NormalImpulse = c.NormalImpulse1[j];
                    mp0.TangentImpulse = c.TangentImpulse1[j];
                    mp0.TotalNormalImpulse = c.TotalNormalImpulse1[j];
                    mp0.NormalVelocity = c.RelativeVelocity1[j];

                    ref ManifoldPoint mp1 = ref m.Points[1];
                    mp1.NormalImpulse = c.NormalImpulse2[j];
                    mp1.TangentImpulse = c.TangentImpulse2[j];
                    mp1.TotalNormalImpulse = c.TotalNormalImpulse2[j];
                    mp1.NormalVelocity = c.RelativeVelocity2[j];
                }
            }
        }
    }

    /// <summary>Runs the wide warm start of one colour.</summary>
    private void WarmStartWideContacts(int colorIndex)
    {
        int count = _colorWideCounts[colorIndex];
        if (count == 0)
        {
            return;
        }

        BodyState[] states = _solverSets[SetType.Awake].BodyStates.Data;
        if (_useSimd)
        {
            WideContactKernels.WarmStart<VectorW>(_wideConstraints, _colorWideOffsets[colorIndex], _colorWideOffsets[colorIndex] + count, states);
        }
        else
        {
            WideContactKernels.WarmStart<ScalarW>(_wideConstraints, _colorWideOffsets[colorIndex], _colorWideOffsets[colorIndex] + count, states);
        }
    }

    /// <summary>Runs the wide solve (or relax, when useBias is false) of one colour.</summary>
    private void SolveWideContacts(int colorIndex, bool useBias)
    {
        int count = _colorWideCounts[colorIndex];
        if (count == 0)
        {
            return;
        }

        BodyState[] states = _solverSets[SetType.Awake].BodyStates.Data;
        int start = _colorWideOffsets[colorIndex];
        if (_useSimd)
        {
            WideContactKernels.Solve<VectorW>(_wideConstraints, start, start + count, states, _invH, _contactSpeed, useBias);
        }
        else
        {
            WideContactKernels.Solve<ScalarW>(_wideConstraints, start, start + count, states, _invH, _contactSpeed, useBias);
        }
    }

    /// <summary>Runs the wide restitution of one colour.</summary>
    private void ApplyWideRestitution(int colorIndex)
    {
        int count = _colorWideCounts[colorIndex];
        if (count == 0)
        {
            return;
        }

        BodyState[] states = _solverSets[SetType.Awake].BodyStates.Data;
        int start = _colorWideOffsets[colorIndex];
        if (_useSimd)
        {
            WideContactKernels.ApplyRestitution<VectorW>(_wideConstraints, start, start + count, states, _restitutionThreshold);
        }
        else
        {
            WideContactKernels.ApplyRestitution<ScalarW>(_wideConstraints, start, start + count, states, _restitutionThreshold);
        }
    }
}
