// Derived from Box2D v3.1.1 (https://github.com/erincatto/box2d), Copyright (c) 2023 Erin Catto, MIT licence (see Box2D-LICENSE.txt).
// Port of joint.c (milestone 1 stubs: joints are not simulated yet).

using System;
using DotNetGE.Physics;

namespace DotNetGE.Physics2D;

internal sealed partial class PhysicsWorld2D
{
    /// <summary>Creates a joint between two bodies.</summary>
    public int CreateJoint(in Joint2D joint, int bodyA, int bodyB, long userData)
    {
        throw new NotImplementedException();
    }

    /// <summary>Destroys a joint.</summary>
    public void DestroyJoint(int jointId)
    {
        throw new NotImplementedException();
    }

    private void DestroyJointInternal(ref Joint joint, bool wakeBodies)
    {
        throw new NotImplementedException();
    }

    private void PrepareJoints()
    {
    }

    private void PrepareOverflowJoints()
    {
    }

    private void WarmStartOverflowJoints()
    {
    }

    private void SolveOverflowJoints(bool useBias)
    {
    }

    private void WarmStartJointsColor(int colorIndex)
    {
    }

    private void SolveJointsColor(int colorIndex, bool useBias)
    {
    }
}
