// Derived from Box2D v3.1.1 (https://github.com/erincatto/box2d), Copyright (c) 2023 Erin Catto, MIT licence (see Box2D-LICENSE.txt).
// Port of the SIMD contact solver of contact_solver.c (b2ContactConstraintSIMD, b2WarmStartContactsTask, b2SolveContactsTask, b2ApplyRestitutionTask).
// The kernels are generic over IFloatW so the scalar and the Vector128 implementations run the very same source; the expression order is the order of the C code.

using System.Runtime.CompilerServices;

namespace DotNetGE.Physics2D;

/// <summary>Four contacts of one graph colour solved together (b2ContactConstraintSIMD with a width of four).</summary>
internal struct WideContactConstraint
{
    public Int4 IndexA;
    public Int4 IndexB;
    public F4 InvMassA;
    public F4 InvMassB;
    public F4 InvIA;
    public F4 InvIB;
    public F4 NormalX;
    public F4 NormalY;
    public F4 Friction;
    public F4 TangentSpeed;
    public F4 RollingResistance;
    public F4 RollingMass;
    public F4 RollingImpulse;
    public F4 BiasRate;
    public F4 MassScale;
    public F4 ImpulseScale;
    public F4 AnchorA1X;
    public F4 AnchorA1Y;
    public F4 AnchorB1X;
    public F4 AnchorB1Y;
    public F4 NormalMass1;
    public F4 TangentMass1;
    public F4 BaseSeparation1;
    public F4 NormalImpulse1;
    public F4 TotalNormalImpulse1;
    public F4 TangentImpulse1;
    public F4 AnchorA2X;
    public F4 AnchorA2Y;
    public F4 AnchorB2X;
    public F4 AnchorB2Y;
    public F4 BaseSeparation2;
    public F4 NormalImpulse2;
    public F4 TotalNormalImpulse2;
    public F4 TangentImpulse2;
    public F4 NormalMass2;
    public F4 TangentMass2;
    public F4 Restitution;
    public F4 RelativeVelocity1;
    public F4 RelativeVelocity2;
}

/// <summary>The body state of four lanes in structure of arrays form (b2BodyStateW).</summary>
internal struct BodyW<TW>
    where TW : struct, IFloatW<TW>
{
    public TW Vx;
    public TW Vy;
    public TW W;
    public TW DpX;
    public TW DpY;
    public TW DqC;
    public TW DqS;
}

/// <summary>The generic wide contact kernels.</summary>
internal static class WideContactKernels
{
    public const int Lanes = 4;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static BodyW<TW> Gather<TW>(BodyState[] states, in Int4 indices)
        where TW : struct, IFloatW<TW>
    {
        int i0 = indices[0];
        int i1 = indices[1];
        int i2 = indices[2];
        int i3 = indices[3];
        BodyState s0 = i0 == Constants.NullIndex ? BodyState.Identity : states[i0];
        BodyState s1 = i1 == Constants.NullIndex ? BodyState.Identity : states[i1];
        BodyState s2 = i2 == Constants.NullIndex ? BodyState.Identity : states[i2];
        BodyState s3 = i3 == Constants.NullIndex ? BodyState.Identity : states[i3];
        BodyW<TW> b;
        b.Vx = TW.Create(s0.LinearVelocity.X, s1.LinearVelocity.X, s2.LinearVelocity.X, s3.LinearVelocity.X);
        b.Vy = TW.Create(s0.LinearVelocity.Y, s1.LinearVelocity.Y, s2.LinearVelocity.Y, s3.LinearVelocity.Y);
        b.W = TW.Create(s0.AngularVelocity, s1.AngularVelocity, s2.AngularVelocity, s3.AngularVelocity);
        b.DpX = TW.Create(s0.DeltaPosition.X, s1.DeltaPosition.X, s2.DeltaPosition.X, s3.DeltaPosition.X);
        b.DpY = TW.Create(s0.DeltaPosition.Y, s1.DeltaPosition.Y, s2.DeltaPosition.Y, s3.DeltaPosition.Y);
        b.DqC = TW.Create(s0.DeltaRotation.C, s1.DeltaRotation.C, s2.DeltaRotation.C, s3.DeltaRotation.C);
        b.DqS = TW.Create(s0.DeltaRotation.S, s1.DeltaRotation.S, s2.DeltaRotation.S, s3.DeltaRotation.S);
        return b;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void ScatterLane<TW>(BodyState[] states, int index, in BodyW<TW> b, int lane)
        where TW : struct, IFloatW<TW>
    {
        if (index != Constants.NullIndex)
        {
            ref BodyState state = ref states[index];
            state.LinearVelocity.X = TW.GetLane(b.Vx, lane);
            state.LinearVelocity.Y = TW.GetLane(b.Vy, lane);
            state.AngularVelocity = TW.GetLane(b.W, lane);
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void Scatter<TW>(BodyState[] states, in Int4 indices, in BodyW<TW> b)
        where TW : struct, IFloatW<TW>
    {
        ScatterLane(states, indices[0], in b, 0);
        ScatterLane(states, indices[1], in b, 1);
        ScatterLane(states, indices[2], in b, 2);
        ScatterLane(states, indices[3], in b, 3);
    }

    /// <summary>b2CrossW.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static TW Cross<TW>(TW ax, TW ay, TW bx, TW by)
        where TW : struct, IFloatW<TW>
    {
        return TW.Sub(TW.Mul(ax, by), TW.Mul(ay, bx));
    }

    /// <summary>Applies an impulse at the anchors of one point: bA -= P, bB += P with the angular terms.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void ApplyImpulse<TW>(
        ref BodyW<TW> bA, ref BodyW<TW> bB, TW invMassA, TW invIA, TW invMassB, TW invIB, TW rAx, TW rAy, TW rBx, TW rBy, TW px, TW py)
        where TW : struct, IFloatW<TW>
    {
        bA.Vx = TW.MulSub(bA.Vx, invMassA, px);
        bA.Vy = TW.MulSub(bA.Vy, invMassA, py);
        bA.W = TW.MulSub(bA.W, invIA, TW.Sub(TW.Mul(rAx, py), TW.Mul(rAy, px)));
        bB.Vx = TW.MulAdd(bB.Vx, invMassB, px);
        bB.Vy = TW.MulAdd(bB.Vy, invMassB, py);
        bB.W = TW.MulAdd(bB.W, invIB, TW.Sub(TW.Mul(rBx, py), TW.Mul(rBy, px)));
    }

    public static void WarmStart<TW>(WideContactConstraint[] constraints, int start, int end, BodyState[] states)
        where TW : struct, IFloatW<TW>
    {
        for (int i = start; i < end; ++i)
        {
            ref WideContactConstraint c = ref constraints[i];
            BodyW<TW> bA = Gather<TW>(states, in c.IndexA);
            BodyW<TW> bB = Gather<TW>(states, in c.IndexB);
            TW nx = TW.Load(in c.NormalX);
            TW ny = TW.Load(in c.NormalY);
            TW invMassA = TW.Load(in c.InvMassA);
            TW invMassB = TW.Load(in c.InvMassB);
            TW invIA = TW.Load(in c.InvIA);
            TW invIB = TW.Load(in c.InvIB);
            TW tangentX = ny;
            TW tangentY = TW.Sub(TW.Zero, nx);
            {
                TW rAx = TW.Load(in c.AnchorA1X);
                TW rAy = TW.Load(in c.AnchorA1Y);
                TW rBx = TW.Load(in c.AnchorB1X);
                TW rBy = TW.Load(in c.AnchorB1Y);
                TW normalImpulse = TW.Load(in c.NormalImpulse1);
                TW tangentImpulse = TW.Load(in c.TangentImpulse1);
                TW px = TW.Add(TW.Mul(normalImpulse, nx), TW.Mul(tangentImpulse, tangentX));
                TW py = TW.Add(TW.Mul(normalImpulse, ny), TW.Mul(tangentImpulse, tangentY));
                bA.W = TW.MulSub(bA.W, invIA, Cross(rAx, rAy, px, py));
                bA.Vx = TW.MulSub(bA.Vx, invMassA, px);
                bA.Vy = TW.MulSub(bA.Vy, invMassA, py);
                bB.W = TW.MulAdd(bB.W, invIB, Cross(rBx, rBy, px, py));
                bB.Vx = TW.MulAdd(bB.Vx, invMassB, px);
                bB.Vy = TW.MulAdd(bB.Vy, invMassB, py);
            }

            {
                TW rAx = TW.Load(in c.AnchorA2X);
                TW rAy = TW.Load(in c.AnchorA2Y);
                TW rBx = TW.Load(in c.AnchorB2X);
                TW rBy = TW.Load(in c.AnchorB2Y);
                TW normalImpulse = TW.Load(in c.NormalImpulse2);
                TW tangentImpulse = TW.Load(in c.TangentImpulse2);
                TW px = TW.Add(TW.Mul(normalImpulse, nx), TW.Mul(tangentImpulse, tangentX));
                TW py = TW.Add(TW.Mul(normalImpulse, ny), TW.Mul(tangentImpulse, tangentY));
                bA.W = TW.MulSub(bA.W, invIA, Cross(rAx, rAy, px, py));
                bA.Vx = TW.MulSub(bA.Vx, invMassA, px);
                bA.Vy = TW.MulSub(bA.Vy, invMassA, py);
                bB.W = TW.MulAdd(bB.W, invIB, Cross(rBx, rBy, px, py));
                bB.Vx = TW.MulAdd(bB.Vx, invMassB, px);
                bB.Vy = TW.MulAdd(bB.Vy, invMassB, py);
            }

            TW rollingImpulse = TW.Load(in c.RollingImpulse);
            bA.W = TW.MulSub(bA.W, invIA, rollingImpulse);
            bB.W = TW.MulAdd(bB.W, invIB, rollingImpulse);
            Scatter(states, in c.IndexA, in bA);
            Scatter(states, in c.IndexB, in bB);
        }
    }

    /// <summary>The normal part of one manifold point of b2SolveContactsTask.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void SolveNormalPoint<TW>(
        ref BodyW<TW> bA,
        ref BodyW<TW> bB,
        TW nx,
        TW ny,
        TW invMassA,
        TW invIA,
        TW invMassB,
        TW invIB,
        TW dpx,
        TW dpy,
        TW rAx,
        TW rAy,
        TW rBx,
        TW rBy,
        TW baseSeparation,
        TW normalMass,
        ref F4 normalImpulseField,
        ref F4 totalNormalImpulseField,
        TW biasRate,
        TW massScale,
        TW impulseScale,
        TW invH,
        TW minBiasVel,
        TW one,
        ref TW totalNormalImpulse)
        where TW : struct, IFloatW<TW>
    {
        // b2RotateVectorW( bA.dq, rA ) and b2RotateVectorW( bB.dq, rB )
        TW rsAx = TW.Sub(TW.Mul(bA.DqC, rAx), TW.Mul(bA.DqS, rAy));
        TW rsAy = TW.Add(TW.Mul(bA.DqS, rAx), TW.Mul(bA.DqC, rAy));
        TW rsBx = TW.Sub(TW.Mul(bB.DqC, rBx), TW.Mul(bB.DqS, rBy));
        TW rsBy = TW.Add(TW.Mul(bB.DqS, rBx), TW.Mul(bB.DqC, rBy));
        TW dsx = TW.Add(dpx, TW.Sub(rsBx, rsAx));
        TW dsy = TW.Add(dpy, TW.Sub(rsBy, rsAy));
        TW s = TW.Add(TW.Add(TW.Mul(nx, dsx), TW.Mul(ny, dsy)), baseSeparation);
        TW mask = TW.GreaterThan(s, TW.Zero);
        TW specBias = TW.Mul(s, invH);
        TW softBias = TW.Max(TW.Mul(biasRate, s), minBiasVel);
        TW bias = TW.Blend(softBias, specBias, mask);
        TW pointMassScale = TW.Blend(massScale, one, mask);
        TW pointImpulseScale = TW.Blend(impulseScale, TW.Zero, mask);
        TW dvx = TW.Sub(TW.Sub(bB.Vx, TW.Mul(bB.W, rBy)), TW.Sub(bA.Vx, TW.Mul(bA.W, rAy)));
        TW dvy = TW.Sub(TW.Add(bB.Vy, TW.Mul(bB.W, rBx)), TW.Add(bA.Vy, TW.Mul(bA.W, rAx)));
        TW vn = TW.Add(TW.Mul(dvx, nx), TW.Mul(dvy, ny));
        TW normalImpulse = TW.Load(in normalImpulseField);
        TW negImpulse = TW.Add(TW.Mul(normalMass, TW.Mul(pointMassScale, TW.Add(vn, bias))), TW.Mul(pointImpulseScale, normalImpulse));
        TW newImpulse = TW.Max(TW.Sub(normalImpulse, negImpulse), TW.Zero);
        TW impulse = TW.Sub(newImpulse, normalImpulse);
        TW.Store(ref normalImpulseField, newImpulse);
        TW.Store(ref totalNormalImpulseField, TW.Add(TW.Load(in totalNormalImpulseField), newImpulse));
        totalNormalImpulse = TW.Add(totalNormalImpulse, newImpulse);
        TW px = TW.Mul(impulse, nx);
        TW py = TW.Mul(impulse, ny);
        ApplyImpulse(ref bA, ref bB, invMassA, invIA, invMassB, invIB, rAx, rAy, rBx, rBy, px, py);
    }

    /// <summary>The friction part of one manifold point of b2SolveContactsTask.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void SolveTangentPoint<TW>(
        ref BodyW<TW> bA,
        ref BodyW<TW> bB,
        TW tangentX,
        TW tangentY,
        TW invMassA,
        TW invIA,
        TW invMassB,
        TW invIB,
        TW rAx,
        TW rAy,
        TW rBx,
        TW rBy,
        TW tangentMass,
        TW friction,
        TW tangentSpeed,
        TW normalImpulse,
        ref F4 tangentImpulseField)
        where TW : struct, IFloatW<TW>
    {
        TW dvx = TW.Sub(TW.Sub(bB.Vx, TW.Mul(bB.W, rBy)), TW.Sub(bA.Vx, TW.Mul(bA.W, rAy)));
        TW dvy = TW.Sub(TW.Add(bB.Vy, TW.Mul(bB.W, rBx)), TW.Add(bA.Vy, TW.Mul(bA.W, rAx)));
        TW vt = TW.Add(TW.Mul(dvx, tangentX), TW.Mul(dvy, tangentY));
        vt = TW.Sub(vt, tangentSpeed);
        TW negImpulse = TW.Mul(tangentMass, vt);
        TW maxFriction = TW.Mul(friction, normalImpulse);
        TW tangentImpulse = TW.Load(in tangentImpulseField);
        TW newImpulse = TW.Sub(tangentImpulse, negImpulse);
        newImpulse = TW.Max(TW.Sub(TW.Zero, maxFriction), TW.Min(newImpulse, maxFriction));
        TW impulse = TW.Sub(newImpulse, tangentImpulse);
        TW.Store(ref tangentImpulseField, newImpulse);
        TW px = TW.Mul(impulse, tangentX);
        TW py = TW.Mul(impulse, tangentY);
        ApplyImpulse(ref bA, ref bB, invMassA, invIA, invMassB, invIB, rAx, rAy, rBx, rBy, px, py);
    }

    public static void Solve<TW>(WideContactConstraint[] constraints, int start, int end, BodyState[] states, float invHScalar, float contactSpeed, bool useBias)
        where TW : struct, IFloatW<TW>
    {
        TW invH = TW.Splat(invHScalar);
        TW minBiasVel = TW.Splat(-contactSpeed);
        TW one = TW.Splat(1.0f);
        for (int i = start; i < end; ++i)
        {
            ref WideContactConstraint c = ref constraints[i];
            BodyW<TW> bA = Gather<TW>(states, in c.IndexA);
            BodyW<TW> bB = Gather<TW>(states, in c.IndexB);
            TW biasRate;
            TW massScale;
            TW impulseScale;
            if (useBias)
            {
                biasRate = TW.Load(in c.BiasRate);
                massScale = TW.Load(in c.MassScale);
                impulseScale = TW.Load(in c.ImpulseScale);
            }
            else
            {
                biasRate = TW.Zero;
                massScale = one;
                impulseScale = TW.Zero;
            }

            TW nx = TW.Load(in c.NormalX);
            TW ny = TW.Load(in c.NormalY);
            TW invMassA = TW.Load(in c.InvMassA);
            TW invMassB = TW.Load(in c.InvMassB);
            TW invIA = TW.Load(in c.InvIA);
            TW invIB = TW.Load(in c.InvIB);
            TW totalNormalImpulse = TW.Zero;
            TW dpx = TW.Sub(bB.DpX, bA.DpX);
            TW dpy = TW.Sub(bB.DpY, bA.DpY);

            TW rA1x = TW.Load(in c.AnchorA1X);
            TW rA1y = TW.Load(in c.AnchorA1Y);
            TW rB1x = TW.Load(in c.AnchorB1X);
            TW rB1y = TW.Load(in c.AnchorB1Y);
            TW rA2x = TW.Load(in c.AnchorA2X);
            TW rA2y = TW.Load(in c.AnchorA2Y);
            TW rB2x = TW.Load(in c.AnchorB2X);
            TW rB2y = TW.Load(in c.AnchorB2Y);

            SolveNormalPoint(
                ref bA,
                ref bB,
                nx,
                ny,
                invMassA,
                invIA,
                invMassB,
                invIB,
                dpx,
                dpy,
                rA1x,
                rA1y,
                rB1x,
                rB1y,
                TW.Load(in c.BaseSeparation1),
                TW.Load(in c.NormalMass1),
                ref c.NormalImpulse1,
                ref c.TotalNormalImpulse1,
                biasRate,
                massScale,
                impulseScale,
                invH,
                minBiasVel,
                one,
                ref totalNormalImpulse);
            SolveNormalPoint(
                ref bA,
                ref bB,
                nx,
                ny,
                invMassA,
                invIA,
                invMassB,
                invIB,
                dpx,
                dpy,
                rA2x,
                rA2y,
                rB2x,
                rB2y,
                TW.Load(in c.BaseSeparation2),
                TW.Load(in c.NormalMass2),
                ref c.NormalImpulse2,
                ref c.TotalNormalImpulse2,
                biasRate,
                massScale,
                impulseScale,
                invH,
                minBiasVel,
                one,
                ref totalNormalImpulse);

            TW tangentX = ny;
            TW tangentY = TW.Sub(TW.Zero, nx);
            TW friction = TW.Load(in c.Friction);
            TW tangentSpeed = TW.Load(in c.TangentSpeed);
            SolveTangentPoint(
                ref bA,
                ref bB,
                tangentX,
                tangentY,
                invMassA,
                invIA,
                invMassB,
                invIB,
                rA1x,
                rA1y,
                rB1x,
                rB1y,
                TW.Load(in c.TangentMass1),
                friction,
                tangentSpeed,
                TW.Load(in c.NormalImpulse1),
                ref c.TangentImpulse1);
            SolveTangentPoint(
                ref bA,
                ref bB,
                tangentX,
                tangentY,
                invMassA,
                invIA,
                invMassB,
                invIB,
                rA2x,
                rA2y,
                rB2x,
                rB2y,
                TW.Load(in c.TangentMass2),
                friction,
                tangentSpeed,
                TW.Load(in c.NormalImpulse2),
                ref c.TangentImpulse2);

            {
                TW rollingMass = TW.Load(in c.RollingMass);
                TW deltaLambda = TW.Mul(rollingMass, TW.Sub(bA.W, bB.W));
                TW lambda = TW.Load(in c.RollingImpulse);
                TW maxLambda = TW.Mul(TW.Load(in c.RollingResistance), totalNormalImpulse);
                TW rollingImpulse = TW.SymClamp(TW.Add(lambda, deltaLambda), maxLambda);
                TW.Store(ref c.RollingImpulse, rollingImpulse);
                deltaLambda = TW.Sub(rollingImpulse, lambda);
                bA.W = TW.MulSub(bA.W, invIA, deltaLambda);
                bB.W = TW.MulAdd(bB.W, invIB, deltaLambda);
            }

            Scatter(states, in c.IndexA, in bA);
            Scatter(states, in c.IndexB, in bB);
        }
    }

    /// <summary>One manifold point of b2ApplyRestitutionTask.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void RestitutionPoint<TW>(
        ref BodyW<TW> bA,
        ref BodyW<TW> bB,
        TW nx,
        TW ny,
        TW invMassA,
        TW invIA,
        TW invMassB,
        TW invIB,
        TW rAx,
        TW rAy,
        TW rBx,
        TW rBy,
        TW relativeVelocity,
        TW totalNormalImpulse,
        TW normalMassValue,
        TW restitution,
        TW restitutionMask,
        TW threshold,
        ref F4 normalImpulseField)
        where TW : struct, IFloatW<TW>
    {
        TW zero = TW.Zero;
        TW mask1 = TW.GreaterThan(TW.Add(relativeVelocity, threshold), zero);
        TW mask2 = TW.EqualTo(totalNormalImpulse, zero);
        TW mask = TW.Or(TW.Or(mask1, mask2), restitutionMask);
        TW mass = TW.Blend(normalMassValue, zero, mask);
        TW dvx = TW.Sub(TW.Sub(bB.Vx, TW.Mul(bB.W, rBy)), TW.Sub(bA.Vx, TW.Mul(bA.W, rAy)));
        TW dvy = TW.Sub(TW.Add(bB.Vy, TW.Mul(bB.W, rBx)), TW.Add(bA.Vy, TW.Mul(bA.W, rAx)));
        TW vn = TW.Add(TW.Mul(dvx, nx), TW.Mul(dvy, ny));
        TW negImpulse = TW.Mul(mass, TW.Add(vn, TW.Mul(restitution, relativeVelocity)));
        TW normalImpulse = TW.Load(in normalImpulseField);
        TW newImpulse = TW.Max(TW.Sub(normalImpulse, negImpulse), TW.Zero);
        TW impulse = TW.Sub(newImpulse, normalImpulse);
        TW.Store(ref normalImpulseField, newImpulse);
        TW px = TW.Mul(impulse, nx);
        TW py = TW.Mul(impulse, ny);
        ApplyImpulse(ref bA, ref bB, invMassA, invIA, invMassB, invIB, rAx, rAy, rBx, rBy, px, py);
    }

    public static void ApplyRestitution<TW>(WideContactConstraint[] constraints, int start, int end, BodyState[] states, float restitutionThreshold)
        where TW : struct, IFloatW<TW>
    {
        TW threshold = TW.Splat(restitutionThreshold);
        TW zero = TW.Zero;
        for (int i = start; i < end; ++i)
        {
            ref WideContactConstraint c = ref constraints[i];
            TW restitution = TW.Load(in c.Restitution);
            if (TW.AllZero(restitution))
            {
                continue;
            }

            TW restitutionMask = TW.EqualTo(restitution, zero);
            BodyW<TW> bA = Gather<TW>(states, in c.IndexA);
            BodyW<TW> bB = Gather<TW>(states, in c.IndexB);
            TW nx = TW.Load(in c.NormalX);
            TW ny = TW.Load(in c.NormalY);
            TW invMassA = TW.Load(in c.InvMassA);
            TW invMassB = TW.Load(in c.InvMassB);
            TW invIA = TW.Load(in c.InvIA);
            TW invIB = TW.Load(in c.InvIB);
            RestitutionPoint(
                ref bA,
                ref bB,
                nx,
                ny,
                invMassA,
                invIA,
                invMassB,
                invIB,
                TW.Load(in c.AnchorA1X),
                TW.Load(in c.AnchorA1Y),
                TW.Load(in c.AnchorB1X),
                TW.Load(in c.AnchorB1Y),
                TW.Load(in c.RelativeVelocity1),
                TW.Load(in c.TotalNormalImpulse1),
                TW.Load(in c.NormalMass1),
                restitution,
                restitutionMask,
                threshold,
                ref c.NormalImpulse1);
            RestitutionPoint(
                ref bA,
                ref bB,
                nx,
                ny,
                invMassA,
                invIA,
                invMassB,
                invIB,
                TW.Load(in c.AnchorA2X),
                TW.Load(in c.AnchorA2Y),
                TW.Load(in c.AnchorB2X),
                TW.Load(in c.AnchorB2Y),
                TW.Load(in c.RelativeVelocity2),
                TW.Load(in c.TotalNormalImpulse2),
                TW.Load(in c.NormalMass2),
                restitution,
                restitutionMask,
                threshold,
                ref c.NormalImpulse2);
            Scatter(states, in c.IndexA, in bA);
            Scatter(states, in c.IndexB, in bB);
        }
    }
}
