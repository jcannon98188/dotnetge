// Derived from Box2D v3.1.1 (https://github.com/erincatto/box2d), Copyright (c) 2023 Erin Catto, MIT licence (see Box2D-LICENSE.txt).
// Port of body.c.

using DotNetGE.Physics;
using static DotNetGE.Physics2D.MathFunctions;

namespace DotNetGE.Physics2D;

internal sealed partial class PhysicsWorld2D
{
    private void CreateIslandForBody(int setIndex, ref Body body)
    {
        int islandId = CreateIsland(setIndex);
        ref Island island = ref _islands.Data[islandId];
        body.IslandId = islandId;
        island.HeadBody = body.Id;
        island.TailBody = body.Id;
        island.BodyCount = 1;
    }

    private void RemoveBodyFromIsland(ref Body body)
    {
        if (body.IslandId == Constants.NullIndex)
        {
            return;
        }

        int islandId = body.IslandId;
        ref Island island = ref _islands.Data[islandId];

        // Fix the island's linked list of sims
        if (body.IslandPrev != Constants.NullIndex)
        {
            _bodies.Data[body.IslandPrev].IslandNext = body.IslandNext;
        }

        if (body.IslandNext != Constants.NullIndex)
        {
            _bodies.Data[body.IslandNext].IslandPrev = body.IslandPrev;
        }

        island.BodyCount -= 1;

        if (island.HeadBody == body.Id)
        {
            island.HeadBody = body.IslandNext;

            if (island.HeadBody == Constants.NullIndex)
            {
                // Destroy empty island
                DestroyIsland(island.IslandId);
            }
        }
        else if (island.TailBody == body.Id)
        {
            island.TailBody = body.IslandPrev;
        }

        body.IslandId = Constants.NullIndex;
        body.IslandPrev = Constants.NullIndex;
        body.IslandNext = Constants.NullIndex;
    }

    private void DestroyBodyContacts(ref Body body, bool wakeBodies)
    {
        int edgeKey = body.HeadContactKey;
        while (edgeKey != Constants.NullIndex)
        {
            int contactId = edgeKey >> 1;
            int edgeIndex = edgeKey & 1;

            ref Contact contact = ref _contactList.Data[contactId];
            edgeKey = contact.Edge(edgeIndex).NextKey;
            DestroyContact(ref contact, wakeBodies);
        }
    }

    /// <summary>b2CreateBody. The Body2D maps to b2BodyDef; a frozen body is a static body.</summary>
    private int CreateBodyInternal(in Body2D def, in Pose2D pose, long userData, bool frozen)
    {
        BodyType type = frozen ? BodyType.Static : def.Type;
        bool isEnabled = (def.Flags & BodyFlags.Disabled) == 0;
        bool enableSleep = (def.Flags & BodyFlags.DisableSleep) == 0;
        bool defIsAwake = (def.Flags & BodyFlags.Awake) != 0;

        bool isAwake = (defIsAwake || enableSleep == false) && isEnabled;

        // determine the solver set
        int setId;
        if (isEnabled == false)
        {
            setId = SetType.Disabled;
        }
        else if (type == BodyType.Static)
        {
            setId = SetType.Static;
        }
        else if (isAwake)
        {
            setId = SetType.Awake;
        }
        else
        {
            // new set for a sleeping body in its own island
            setId = _solverSetIdPool.Alloc();
            if (setId == _solverSets.Count)
            {
                _solverSets.Add(new SolverSet());
            }

            _solverSets[setId].SetIndex = setId;
        }

        int bodyId = _bodyIdPool.Alloc();

        SolverSet set = _solverSets[setId];

        int simIndex = set.BodySims.Add();
        ref BodySim bodySim = ref set.BodySims.Data[simIndex];
        Rot q = new(pose.Cos, pose.Sin);
        Vec2 position = ToVec(pose.Position);
        bodySim.Transform.P = position;
        bodySim.Transform.Q = q;
        bodySim.Center = position;
        bodySim.Rotation0 = bodySim.Transform.Q;
        bodySim.Center0 = bodySim.Center;
        bodySim.MinExtent = Constants.Huge;
        bodySim.MaxExtent = 0.0f;
        bodySim.LinearDamping = def.LinearDamping;
        bodySim.AngularDamping = def.AngularDamping;
        bodySim.GravityScale = def.GravityScale;
        bodySim.BodyId = bodyId;
        bodySim.IsBullet = (def.Flags & BodyFlags.Bullet) != 0;
        bodySim.AllowFastRotation = (def.Flags & BodyFlags.AllowFastRotation) != 0;

        if (setId == SetType.Awake)
        {
            int stateIndex = set.BodyStates.Add();
            ref BodyState bodyState = ref set.BodyStates.Data[stateIndex];
            bodyState.LinearVelocity = ToVec(def.LinearVelocity);
            bodyState.AngularVelocity = def.AngularVelocity;
            bodyState.DeltaRotation = new Rot(1.0f, 0.0f);
        }

        if (bodyId == _bodies.Count)
        {
            _bodies.Push(default);
        }

        ref Body body = ref _bodies.Data[bodyId];
        body = default;
        body.Generation = (ushort)(body.Generation + 1);
        body.UserData = userData;
        body.SetIndex = setId;
        body.LocalIndex = set.BodySims.Count - 1;
        body.HeadShapeId = Constants.NullIndex;
        body.ShapeCount = 0;
        body.HeadChainId = Constants.NullIndex;
        body.HeadContactKey = Constants.NullIndex;
        body.ContactCount = 0;
        body.HeadJointKey = Constants.NullIndex;
        body.JointCount = 0;
        body.IslandId = Constants.NullIndex;
        body.IslandPrev = Constants.NullIndex;
        body.IslandNext = Constants.NullIndex;
        body.Id = bodyId;
        body.Mass = 0.0f;
        body.Inertia = 0.0f;
        body.SleepThreshold = def.SleepThreshold;
        body.SleepTime = 0.0f;
        body.Type = type;
        body.EnableSleep = enableSleep;
        body.FixedRotation = (def.Flags & BodyFlags.FixedRotation) != 0;
        body.IsSpeedCapped = false;
        body.IsMarked = false;
        body.Def = def;
        body.Frozen = frozen;

        // dynamic and kinematic bodies that are not disabled have an island
        if (setId >= SetType.Awake)
        {
            CreateIslandForBody(setId, ref body);
        }

        return bodyId;
    }

    private bool WakeBody(ref Body body)
    {
        if (body.SetIndex >= SetType.FirstSleeping)
        {
            WakeSolverSet(body.SetIndex);
            return true;
        }

        return false;
    }

    /// <summary>b2DestroyBody.</summary>
    private void DestroyBodyInternal(int bodyId)
    {
        ref Body body = ref _bodies.Data[bodyId];
        bool wakeBodies = true;

        // Destroy the attached joints
        int edgeKey = body.HeadJointKey;
        while (edgeKey != Constants.NullIndex)
        {
            int jointId = edgeKey >> 1;
            int edgeIndex = edgeKey & 1;

            ref Joint joint = ref _joints.Data[jointId];
            edgeKey = joint.Edge(edgeIndex).NextKey;

            // Careful because this modifies the list being traversed
            DestroyJointInternal(ref joint, wakeBodies);
        }

        // Destroy all contacts attached to this body.
        DestroyBodyContacts(ref body, wakeBodies);

        // Destroy the attached shapes and their broad-phase proxies.
        int shapeId = body.HeadShapeId;
        while (shapeId != Constants.NullIndex)
        {
            ref Shape shape = ref _shapes.Data[shapeId];

            if (shape.SensorIndex != Constants.NullIndex)
            {
                DestroySensor(ref shape);
            }

            DestroyShapeProxy(ref shape);

            // Return shape to free list.
            _shapeIdPool.Free(shapeId);
            shape.Id = Constants.NullIndex;

            shapeId = shape.NextShapeId;
        }

        // Remove the body from its island.
        RemoveBodyFromIsland(ref body);

        // Remove body sim from solver set that owns it
        SolverSet set = _solverSets[body.SetIndex];
        int movedIndex = set.BodySims.RemoveSwap(body.LocalIndex);
        if (movedIndex != Constants.NullIndex)
        {
            // Fix moved body index
            int movedId = set.BodySims.Data[body.LocalIndex].BodyId;
            _bodies.Data[movedId].LocalIndex = body.LocalIndex;
        }

        // Remove body state from awake set
        if (body.SetIndex == SetType.Awake)
        {
            set.BodyStates.RemoveSwap(body.LocalIndex);
        }
        else if (set.SetIndex >= SetType.FirstSleeping && set.BodySims.Count == 0)
        {
            // Remove solver set if it's now an orphan.
            DestroySolverSet(set.SetIndex);
        }

        // Free body and id (preserve body generation)
        _bodyIdPool.Free(body.Id);

        body.SetIndex = Constants.NullIndex;
        body.LocalIndex = Constants.NullIndex;
        body.Id = Constants.NullIndex;
    }

    /// <summary>b2ShouldBodiesCollide.</summary>
    private bool ShouldBodiesCollide(in Body bodyA, in Body bodyB)
    {
        if (bodyA.Type != BodyType.Dynamic && bodyB.Type != BodyType.Dynamic)
        {
            return false;
        }

        int jointKey;
        int otherBodyId;
        if (bodyA.JointCount < bodyB.JointCount)
        {
            jointKey = bodyA.HeadJointKey;
            otherBodyId = bodyB.Id;
        }
        else
        {
            jointKey = bodyB.HeadJointKey;
            otherBodyId = bodyA.Id;
        }

        while (jointKey != Constants.NullIndex)
        {
            int jointId = jointKey >> 1;
            int edgeIndex = jointKey & 1;
            int otherEdgeIndex = edgeIndex ^ 1;

            ref Joint joint = ref _joints.Data[jointId];
            if (joint.CollideConnected == false && joint.Edge(otherEdgeIndex).BodyId == otherBodyId)
            {
                return false;
            }

            jointKey = joint.Edge(edgeIndex).NextKey;
        }

        return true;
    }

    /// <summary>b2UpdateBodyMassData.</summary>
    private void UpdateBodyMassData(ref Body body)
    {
        ref BodySim bodySim = ref GetBodySim(body);

        // Compute mass data from shapes. Each shape has its own density.
        body.Mass = 0.0f;
        body.Inertia = 0.0f;

        bodySim.InvMass = 0.0f;
        bodySim.InvInertia = 0.0f;
        bodySim.LocalCenter = default;
        bodySim.MinExtent = Constants.Huge;
        bodySim.MaxExtent = 0.0f;

        // Static and kinematic sims have zero mass.
        if (body.Type != BodyType.Dynamic)
        {
            bodySim.Center = bodySim.Transform.P;

            // Need extents for kinematic bodies for sleeping to work correctly.
            if (body.Type == BodyType.Kinematic)
            {
                int kShapeId = body.HeadShapeId;
                while (kShapeId != Constants.NullIndex)
                {
                    ref Shape s = ref _shapes.Data[kShapeId];

                    ShapeExtent extent = ComputeShapeExtent(in s, default);
                    bodySim.MinExtent = MinFloat(bodySim.MinExtent, extent.MinExtent);
                    bodySim.MaxExtent = MaxFloat(bodySim.MaxExtent, extent.MaxExtent);

                    kShapeId = s.NextShapeId;
                }
            }

            return;
        }

        // Accumulate mass over all shapes.
        Vec2 localCenter = default;
        int shapeId = body.HeadShapeId;
        while (shapeId != Constants.NullIndex)
        {
            ref Shape s = ref _shapes.Data[shapeId];
            shapeId = s.NextShapeId;

            if (s.Density == 0.0f)
            {
                continue;
            }

            MassData massData = ComputeShapeMass(in s);
            body.Mass += massData.Mass;
            localCenter = MulAdd(localCenter, massData.Mass, massData.Center);
            body.Inertia += massData.RotationalInertia;
        }

        // Compute center of mass.
        if (body.Mass > 0.0f)
        {
            bodySim.InvMass = 1.0f / body.Mass;
            localCenter = MulSV(bodySim.InvMass, localCenter);
        }

        if (body.Inertia > 0.0f && body.FixedRotation == false)
        {
            // Center the inertia about the center of mass.
            body.Inertia -= body.Mass * Dot(localCenter, localCenter);
            bodySim.InvInertia = 1.0f / body.Inertia;
        }
        else
        {
            body.Inertia = 0.0f;
            bodySim.InvInertia = 0.0f;
        }

        // Move center of mass.
        Vec2 oldCenter = bodySim.Center;
        bodySim.LocalCenter = localCenter;
        bodySim.Center = TransformPoint(bodySim.Transform, bodySim.LocalCenter);
        bodySim.Center0 = bodySim.Center;

        // Update center of mass velocity.
        ref BodyState state = ref GetBodyState(body);
        if (!System.Runtime.CompilerServices.Unsafe.IsNullRef(ref state))
        {
            Vec2 deltaLinear = CrossSV(state.AngularVelocity, Sub(bodySim.Center, oldCenter));
            state.LinearVelocity = Add(state.LinearVelocity, deltaLinear);
        }

        // Compute body extents relative to center of mass
        shapeId = body.HeadShapeId;
        while (shapeId != Constants.NullIndex)
        {
            ref Shape s = ref _shapes.Data[shapeId];

            ShapeExtent extent = ComputeShapeExtent(in s, localCenter);
            bodySim.MinExtent = MinFloat(bodySim.MinExtent, extent.MinExtent);
            bodySim.MaxExtent = MaxFloat(bodySim.MaxExtent, extent.MaxExtent);

            shapeId = s.NextShapeId;
        }
    }

    /// <summary>b2Body_SetTransform.</summary>
    private void SetTransformInternal(ref Body body, Vec2 position, Rot rotation)
    {
        ref BodySim bodySim = ref GetBodySim(body);
        bodySim.Transform.P = position;
        bodySim.Transform.Q = rotation;
        bodySim.Center = TransformPoint(bodySim.Transform, bodySim.LocalCenter);

        bodySim.Rotation0 = bodySim.Transform.Q;
        bodySim.Center0 = bodySim.Center;

        Xform transform = bodySim.Transform;
        const float margin = Constants.AabbMargin;
        const float speculativeDistance = Constants.SpeculativeDistance;

        int shapeId = body.HeadShapeId;
        while (shapeId != Constants.NullIndex)
        {
            ref Shape shape = ref _shapes.Data[shapeId];
            Aabb aabb = ComputeShapeAabb(in shape, transform);
            aabb.LowerBound.X -= speculativeDistance;
            aabb.LowerBound.Y -= speculativeDistance;
            aabb.UpperBound.X += speculativeDistance;
            aabb.UpperBound.Y += speculativeDistance;
            shape.Aabb = aabb;

            if (AabbContains(shape.FatAabb, aabb) == false)
            {
                Aabb fatAabb;
                fatAabb.LowerBound.X = aabb.LowerBound.X - margin;
                fatAabb.LowerBound.Y = aabb.LowerBound.Y - margin;
                fatAabb.UpperBound.X = aabb.UpperBound.X + margin;
                fatAabb.UpperBound.Y = aabb.UpperBound.Y + margin;
                shape.FatAabb = fatAabb;

                // They body could be disabled
                if (shape.ProxyKey != Constants.NullIndex)
                {
                    _broadPhase.MoveProxy(shape.ProxyKey, fatAabb);
                }
            }

            shapeId = shape.NextShapeId;
        }
    }

    /// <summary>b2Body_SetLinearVelocity.</summary>
    private void SetLinearVelocityInternal(ref Body body, Vec2 linearVelocity)
    {
        if (body.Type == BodyType.Static)
        {
            return;
        }

        if (LengthSquared(linearVelocity) > 0.0f)
        {
            WakeBody(ref body);
        }

        ref BodyState state = ref GetBodyState(body);
        if (System.Runtime.CompilerServices.Unsafe.IsNullRef(ref state))
        {
            return;
        }

        state.LinearVelocity = linearVelocity;
    }

    /// <summary>b2Body_SetAngularVelocity.</summary>
    private void SetAngularVelocityInternal(ref Body body, float angularVelocity)
    {
        if (body.Type == BodyType.Static || body.FixedRotation)
        {
            return;
        }

        if (angularVelocity != 0.0f)
        {
            WakeBody(ref body);
        }

        ref BodyState state = ref GetBodyState(body);
        if (System.Runtime.CompilerServices.Unsafe.IsNullRef(ref state))
        {
            return;
        }

        state.AngularVelocity = angularVelocity;
    }

    /// <summary>b2Body_SetAwake.</summary>
    private void SetAwakeInternal(ref Body body, bool awake)
    {
        if (awake && body.SetIndex >= SetType.FirstSleeping)
        {
            WakeBody(ref body);
        }
        else if (awake == false && body.SetIndex == SetType.Awake)
        {
            ref Island island = ref _islands.Data[body.IslandId];
            if (island.ConstraintRemoveCount > 0)
            {
                // Must split the island before sleeping. This is expensive.
                SplitIsland(body.IslandId);
            }

            TrySleepIsland(body.IslandId);
        }
    }
}
