// Derived from Box2D v3.1.1 (https://github.com/erincatto/box2d), Copyright (c) 2023 Erin Catto, MIT licence (see Box2D-LICENSE.txt).
// Port of solver.c: the soft step solver pipeline, finalize bodies, continuous collision, enlarged proxies and island sleeping. Single threaded.

using DotNetGE.Physics;
using static DotNetGE.Physics2D.MathFunctions;

namespace DotNetGE.Physics2D;

internal sealed partial class PhysicsWorld2D
{
    private const int SolverIterations = 1;
    private const int SolverRelaxIterations = 1;

    // b2TaskContext of the single worker
    private readonly BitSet _enlargedSimBitSet = new(64);
    private readonly BitSet _awakeIslandBitSet = new(64);
    private int _taskSplitIslandId = Constants.NullIndex;
    private float _taskSplitSleepTime;

    // bullet bodies found by FinalizeBodies (indices into the awake body sims)
    private readonly IntList _bulletBodies = new(16);

    /// <summary>b2IntegrateVelocitiesTask for all awake bodies.</summary>
    private void IntegrateVelocities()
    {
        SolverSet awakeSet = _solverSets[SetType.Awake];
        BodyState[] states = awakeSet.BodyStates.Data;
        BodySim[] sims = awakeSet.BodySims.Data;
        int count = awakeSet.BodySims.Count;

        Vec2 gravity = _gravity;
        float h = _h;
        float maxLinearSpeed = _maxLinearSpeed;
        float maxAngularSpeed = Constants.MaxRotation * _invDt;
        float maxLinearSpeedSquared = maxLinearSpeed * maxLinearSpeed;
        float maxAngularSpeedSquared = maxAngularSpeed * maxAngularSpeed;

        for (int i = 0; i < count; ++i)
        {
            ref BodySim sim = ref sims[i];
            ref BodyState state = ref states[i];

            Vec2 v = state.LinearVelocity;
            float w = state.AngularVelocity;

            // Apply forces, torque, gravity, and damping
            // Apply damping.
            // Differential equation: dv/dt + c * v = 0
            // Solution: v(t) = v0 * exp(-c * t)
            // Time step: v(t + dt) = v0 * exp(-c * (t + dt)) = v0 * exp(-c * t) * exp(-c * dt) = v(t) * exp(-c * dt)
            // v2 = exp(-c * dt) * v1
            // Pade approximation:
            // v2 = v1 * 1 / (1 + c * dt)
            float linearDamping = 1.0f / (1.0f + h * sim.LinearDamping);
            float angularDamping = 1.0f / (1.0f + h * sim.AngularDamping);

            // Gravity scale will be zero for kinematic bodies
            float gravityScale = sim.InvMass > 0.0f ? sim.GravityScale : 0.0f;

            // lvd = h * im * f + h * g
            Vec2 linearVelocityDelta = Add(MulSV(h * sim.InvMass, sim.Force), MulSV(h * gravityScale, gravity));
            float angularVelocityDelta = h * sim.InvInertia * sim.Torque;

            v = MulAdd(linearVelocityDelta, linearDamping, v);
            w = angularVelocityDelta + angularDamping * w;

            // Clamp to max linear speed
            if (Dot(v, v) > maxLinearSpeedSquared)
            {
                float ratio = maxLinearSpeed / Length(v);
                v = MulSV(ratio, v);
                sim.IsSpeedCapped = true;
            }

            // Clamp to max angular speed
            if (w * w > maxAngularSpeedSquared && sim.AllowFastRotation == false)
            {
                float ratio = maxAngularSpeed / AbsFloat(w);
                w *= ratio;
                sim.IsSpeedCapped = true;
            }

            state.LinearVelocity = v;
            state.AngularVelocity = w;
        }
    }

    /// <summary>b2IntegratePositionsTask for all awake bodies.</summary>
    private void IntegratePositions()
    {
        SolverSet awakeSet = _solverSets[SetType.Awake];
        BodyState[] states = awakeSet.BodyStates.Data;
        int count = awakeSet.BodyStates.Count;
        float h = _h;

        for (int i = 0; i < count; ++i)
        {
            ref BodyState state = ref states[i];
            state.DeltaRotation = IntegrateRotation(state.DeltaRotation, h * state.AngularVelocity);
            state.DeltaPosition = MulAdd(state.DeltaPosition, h, state.LinearVelocity);
        }
    }

    /// <summary>The state of one b2ContinuousQueryCallback run: the fast body and shape, and the smallest hit fraction so far.</summary>
    private struct ContinuousQuery : ITreeQueryCallback
    {
        public PhysicsWorld2D World;
        public int FastBodySimIndex;
        public int FastShapeId;
        public Vec2 Centroid1;
        public Vec2 Centroid2;
        public Sweep Sweep;
        public float Fraction;

        public bool Callback(int proxyId, ulong userData)
        {
            int shapeId = (int)userData;
            PhysicsWorld2D world = World;
            ref Shape fastShape = ref world._shapes.Data[FastShapeId];
            ref BodySim fastBodySim = ref world._solverSets[SetType.Awake].BodySims.Data[FastBodySimIndex];

            // Skip same shape
            if (shapeId == fastShape.Id)
            {
                return true;
            }

            ref Shape shape = ref world._shapes.Data[shapeId];

            // Skip same body
            if (shape.BodyId == fastShape.BodyId)
            {
                return true;
            }

            // Skip sensors
            if (shape.SensorIndex != Constants.NullIndex)
            {
                return true;
            }

            // Skip filtered shapes
            bool canCollide = Filter.ShouldShapesCollide(in fastShape.Filter, in shape.Filter);
            if (canCollide == false)
            {
                return true;
            }

            ref Body body = ref world._bodies.Data[shape.BodyId];
            ref BodySim bodySim = ref world.GetBodySim(in body);

            // Skip bullets
            if (bodySim.IsBullet)
            {
                return true;
            }

            // Skip filtered bodies
            ref Body fastBody = ref world._bodies.Data[fastBodySim.BodyId];
            canCollide = world.ShouldBodiesCollide(in fastBody, in body);
            if (canCollide == false)
            {
                return true;
            }

            // Custom user filtering is not supported.

            // To prevent pausing on chain segments, only collide with the front side
            if (shape.Type == ShapeType.ChainSegment)
            {
                Xform transform = bodySim.Transform;
                Vec2 p1 = TransformPoint(transform, shape.ChainSegment.Segment.Point1);
                Vec2 p2 = TransformPoint(transform, shape.ChainSegment.Segment.Point2);
                Vec2 e = Sub(p2, p1);
                Vec2 normalizedE = GetLengthAndNormalize(out float length, e);
                if (length > Constants.LinearSlop)
                {
                    Vec2 c1 = Centroid1;
                    float offset1 = Cross(Sub(c1, p1), normalizedE);

                    Vec2 c2 = Centroid2;
                    float offset2 = Cross(Sub(c2, p1), normalizedE);

                    const float allowedFraction = 0.25f;
                    if (offset1 < 0.0f || offset1 - offset2 < allowedFraction * fastBodySim.MinExtent)
                    {
                        // Minimal clipping
                        return true;
                    }
                }
            }

            // b2_toi: time of impact between the fast shape and the static or non-bullet shape
            ToiInput input;
            input.ProxyA = MakeShapeDistanceProxy(in shape);
            input.ProxyB = MakeShapeDistanceProxy(in fastShape);
            input.SweepA = bodySim.MakeSweep();
            input.SweepB = Sweep;
            input.MaxFraction = Fraction;

            float hitFraction = Fraction;

            bool didHit = false;
            ToiOutput output = DistanceFunctions.TimeOfImpact(in input);
            if (0.0f < output.Fraction && output.Fraction < Fraction)
            {
                hitFraction = output.Fraction;
                didHit = true;
            }
            else if (0.0f == output.Fraction)
            {
                // fallback to TOI of a small circle around the fast shape centroid
                Vec2 centroid = GetShapeCentroid(in fastShape);
                ShapeExtent extent = ComputeShapeExtent(in fastShape, centroid);
                float radius = 0.25f * extent.MinExtent;
                input.ProxyB = DistanceFunctions.MakeProxy1(centroid, radius);
                output = DistanceFunctions.TimeOfImpact(in input);
                if (0.0f < output.Fraction && output.Fraction < Fraction)
                {
                    hitFraction = output.Fraction;
                    didHit = true;
                }
            }

            // Pre-solve callbacks are not supported.
            if (didHit)
            {
                Fraction = hitFraction;
            }

            return true;
        }
    }

    /// <summary>b2SolveContinuous: continuous collision of one fast body against static shapes (and non-bullet shapes for a bullet).</summary>
    private void SolveContinuous(int bodySimIndex)
    {
        SolverSet awakeSet = _solverSets[SetType.Awake];
        ref BodySim fastBodySim = ref awakeSet.BodySims.Data[bodySimIndex];
        Sweep sweep = fastBodySim.MakeSweep();

        Xform xf1;
        xf1.Q = sweep.Q1;
        xf1.P = Sub(sweep.C1, RotateVector(sweep.Q1, sweep.LocalCenter));

        Xform xf2;
        xf2.Q = sweep.Q2;
        xf2.P = Sub(sweep.C2, RotateVector(sweep.Q2, sweep.LocalCenter));

        DynamicTree staticTree = _broadPhase.Trees[(int)BodyType.Static];
        DynamicTree kinematicTree = _broadPhase.Trees[(int)BodyType.Kinematic];
        DynamicTree dynamicTree = _broadPhase.Trees[(int)BodyType.Dynamic];
        ref Body fastBody = ref _bodies.Data[fastBodySim.BodyId];

        ContinuousQuery query = default;
        query.World = this;
        query.Sweep = sweep;
        query.FastBodySimIndex = bodySimIndex;
        query.Fraction = 1.0f;

        bool isBullet = fastBodySim.IsBullet;

        int shapeId = fastBody.HeadShapeId;
        while (shapeId != Constants.NullIndex)
        {
            ref Shape fastShape = ref _shapes.Data[shapeId];
            shapeId = fastShape.NextShapeId;

            query.FastShapeId = fastShape.Id;
            query.Centroid1 = TransformPoint(xf1, fastShape.LocalCentroid);
            query.Centroid2 = TransformPoint(xf2, fastShape.LocalCentroid);

            Aabb box1 = fastShape.Aabb;
            Aabb box2 = ComputeShapeAabb(in fastShape, xf2);
            Aabb box = AabbUnion(box1, box2);

            // Store this to avoid double computation in the case there is no impact event (see below)
            fastShape.Aabb = box2;

            // No continuous collision for sensors (but still need the updated bounds)
            if (fastShape.SensorIndex != Constants.NullIndex)
            {
                continue;
            }

            staticTree.Query(box, Constants.DefaultMaskBits, ref query);

            if (isBullet)
            {
                kinematicTree.Query(box, Constants.DefaultMaskBits, ref query);
                dynamicTree.Query(box, Constants.DefaultMaskBits, ref query);
            }
        }

        const float speculativeDistance = Constants.SpeculativeDistance;
        const float aabbMargin = Constants.AabbMargin;

        if (query.Fraction < 1.0f)
        {
            // Handle time of impact event
            Rot q = NLerp(sweep.Q1, sweep.Q2, query.Fraction);
            Vec2 c = Lerp(sweep.C1, sweep.C2, query.Fraction);
            Vec2 origin = Sub(c, RotateVector(q, sweep.LocalCenter));

            // Prepare AABBs for the broad-phase.
            // Even though a body is fast, it may not move much. So the AABB may not need enlargement.
            Xform transform = new() { P = origin, Q = q };
            fastBodySim.Transform = transform;
            fastBodySim.Center = c;
            fastBodySim.Rotation0 = q;
            fastBodySim.Center0 = c;

            shapeId = fastBody.HeadShapeId;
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
                    fatAabb.LowerBound.X = aabb.LowerBound.X - aabbMargin;
                    fatAabb.LowerBound.Y = aabb.LowerBound.Y - aabbMargin;
                    fatAabb.UpperBound.X = aabb.UpperBound.X + aabbMargin;
                    fatAabb.UpperBound.Y = aabb.UpperBound.Y + aabbMargin;
                    shape.FatAabb = fatAabb;

                    shape.EnlargedAabb = true;
                    fastBodySim.EnlargeAabb = true;
                }

                shapeId = shape.NextShapeId;
            }
        }
        else
        {
            // No time of impact event

            // Advance body
            fastBodySim.Rotation0 = fastBodySim.Transform.Q;
            fastBodySim.Center0 = fastBodySim.Center;

            // Prepare AABBs for the broad-phase
            shapeId = fastBody.HeadShapeId;
            while (shapeId != Constants.NullIndex)
            {
                ref Shape shape = ref _shapes.Data[shapeId];

                // shape.Aabb is still valid from above
                if (AabbContains(shape.FatAabb, shape.Aabb) == false)
                {
                    Aabb fatAabb;
                    fatAabb.LowerBound.X = shape.Aabb.LowerBound.X - aabbMargin;
                    fatAabb.LowerBound.Y = shape.Aabb.LowerBound.Y - aabbMargin;
                    fatAabb.UpperBound.X = shape.Aabb.UpperBound.X + aabbMargin;
                    fatAabb.UpperBound.Y = shape.Aabb.UpperBound.Y + aabbMargin;
                    shape.FatAabb = fatAabb;

                    shape.EnlargedAabb = true;
                    fastBodySim.EnlargeAabb = true;
                }

                shapeId = shape.NextShapeId;
            }
        }
    }

    /// <summary>b2FinalizeBodiesTask for all awake bodies.</summary>
    private void FinalizeBodies()
    {
        SolverSet awakeSet = _solverSets[SetType.Awake];
        BodyState[] states = awakeSet.BodyStates.Data;
        BodySim[] sims = awakeSet.BodySims.Data;
        int count = awakeSet.BodySims.Count;
        Body[] bodies = _bodies.Data;
        bool enableSleep = _enableSleep;
        float timeStep = _dt;
        float invTimeStep = _invDt;
        bool enableContinuous = _enableContinuous;
        BitSet enlargedSimBitSet = _enlargedSimBitSet;
        BitSet awakeIslandBitSet = _awakeIslandBitSet;

        const float speculativeDistance = Constants.SpeculativeDistance;
        const float aabbMargin = Constants.AabbMargin;

        for (int simIndex = 0; simIndex < count; ++simIndex)
        {
            ref BodyState state = ref states[simIndex];
            ref BodySim sim = ref sims[simIndex];

            Vec2 v = state.LinearVelocity;
            float w = state.AngularVelocity;

            sim.Center = Add(sim.Center, state.DeltaPosition);
            sim.Transform.Q = NormalizeRot(MulRot(state.DeltaRotation, sim.Transform.Q));

            // Use the velocity of the farthest point on the body to account for rotation.
            float maxVelocity = Length(v) + AbsFloat(w) * sim.MaxExtent;

            // Sleep needs to observe position correction movement because other position correction in the constraint
            // graph may be keeping a body awake.
            float maxDeltaPosition = Length(state.DeltaPosition) + AbsFloat(state.DeltaRotation.S) * sim.MaxExtent;

            // Position correction is not as important for sleep as true velocity.
            float positionSleepFactor = 0.5f;

            float sleepVelocity = MaxFloat(maxVelocity, positionSleepFactor * invTimeStep * maxDeltaPosition);

            // reset state deltas
            state.DeltaPosition = Vec2.Zero;
            state.DeltaRotation = new Rot(1.0f, 0.0f);

            sim.Transform.P = Sub(sim.Center, RotateVector(sim.Transform.Q, sim.LocalCenter));

            ref Body body = ref bodies[sim.BodyId];

            // reset applied force and torque
            sim.Force = Vec2.Zero;
            sim.Torque = 0.0f;

            body.IsSpeedCapped = sim.IsSpeedCapped;
            sim.IsSpeedCapped = false;

            sim.IsFast = false;

            if (enableSleep == false || body.EnableSleep == false || sleepVelocity > body.SleepThreshold)
            {
                // Body is not sleepy
                body.SleepTime = 0.0f;

                if (body.Type == BodyType.Dynamic && enableContinuous && maxVelocity * timeStep > 0.5f * sim.MinExtent)
                {
                    // This flag is only retained for debug draw
                    sim.IsFast = true;

                    // Store in fast array for the continuous collision stage
                    // This is deterministic because the order of the fast bodies doesn't matter
                    if (sim.IsBullet)
                    {
                        _bulletBodies.Push(simIndex);
                    }
                    else
                    {
                        SolveContinuous(simIndex);
                    }
                }
                else
                {
                    // Body is safe to advance
                    sim.Center0 = sim.Center;
                    sim.Rotation0 = sim.Transform.Q;
                }
            }
            else
            {
                // Body is safe to advance
                sim.Center0 = sim.Center;
                sim.Rotation0 = sim.Transform.Q;
                body.SleepTime += timeStep;
            }

            // Any single body in an island can keep it awake
            ref Island island = ref _islands.Data[body.IslandId];
            if (body.SleepTime < Constants.TimeToSleep)
            {
                // keep the island awake
                int islandIndex = island.LocalIndex;
                awakeIslandBitSet.SetBit(islandIndex);
            }
            else
            {
                // body wants to sleep. If the island has constraints removed then it needs to be split
                if (island.ConstraintRemoveCount > 0)
                {
                    // body wants to sleep but its island needs splitting first
                    if (body.SleepTime > _taskSplitSleepTime)
                    {
                        // pick the sleepiest candidate
                        _taskSplitIslandId = body.IslandId;
                        _taskSplitSleepTime = body.SleepTime;
                    }
                }
            }

            // Update shapes AABBs
            Xform transform = sim.Transform;
            bool isFast = sim.IsFast;
            int shapeId = body.HeadShapeId;
            while (shapeId != Constants.NullIndex)
            {
                ref Shape shape = ref _shapes.Data[shapeId];

                if (isFast)
                {
                    // For fast non-bullet bodies the AABB has already been updated in b2SolveContinuous
                    // For fast bullet bodies the AABB will be updated at a later stage

                    // Add to enlarged shapes regardless of AABB changes.
                    // Bit-set to keep the move array sorted
                    enlargedSimBitSet.SetBit(simIndex);
                }
                else
                {
                    Aabb aabb = ComputeShapeAabb(in shape, transform);
                    aabb.LowerBound.X -= speculativeDistance;
                    aabb.LowerBound.Y -= speculativeDistance;
                    aabb.UpperBound.X += speculativeDistance;
                    aabb.UpperBound.Y += speculativeDistance;
                    shape.Aabb = aabb;

                    if (AabbContains(shape.FatAabb, aabb) == false)
                    {
                        Aabb fatAabb;
                        fatAabb.LowerBound.X = aabb.LowerBound.X - aabbMargin;
                        fatAabb.LowerBound.Y = aabb.LowerBound.Y - aabbMargin;
                        fatAabb.UpperBound.X = aabb.UpperBound.X + aabbMargin;
                        fatAabb.UpperBound.Y = aabb.UpperBound.Y + aabbMargin;
                        shape.FatAabb = fatAabb;

                        shape.EnlargedAabb = true;
                        enlargedSimBitSet.SetBit(simIndex);
                    }
                }

                shapeId = shape.NextShapeId;
            }
        }
    }

    /// <summary>b2Solve: the island merge, the constraint solver stages, finalize, proxy enlargement, bullets and island sleep.</summary>
    private void Solve()
    {
        long lap = StepProfile2D.Start();
        MergeAwakeIslands();
        lap = StepProfile2D.Lap(StepPhase2D.IslandMerge, lap);

        SolverSet awakeSet = _solverSets[SetType.Awake];
        int awakeBodyCount = awakeSet.BodySims.Count;
        if (awakeBodyCount == 0)
        {
            // Nothing to simulate, however the tree rebuild must be finished.
            return;
        }

        _bulletBodies.Clear();

        // Solve constraints using graph coloring
        {
            // Prepare buffers for bullets
            GraphColor[] colors = _colors;

            int activeColorCount = 0;
            int simdContactCount = 0;
            for (int i = 0; i < OverflowIndex; ++i)
            {
                int colorContactCount = colors[i].ContactSims.Count;
                int colorJointCount = colors[i].JointSims.Count;

                if (colorContactCount + colorJointCount > 0)
                {
                    _activeColorIndices[activeColorCount] = i;
                    int wideCount = colorContactCount > 0 ? ((colorContactCount - 1) / WideContactKernels.Lanes) + 1 : 0;
                    _colorWideOffsets[i] = simdContactCount;
                    _colorWideCounts[i] = wideCount;
                    simdContactCount += wideCount;
                    activeColorCount += 1;
                }
                else
                {
                    _colorWideOffsets[i] = 0;
                    _colorWideCounts[i] = 0;
                }
            }

            _activeColorCount = activeColorCount;

            if (_wideConstraints.Length < simdContactCount)
            {
                int capacity = _wideConstraints.Length == 0 ? 16 : _wideConstraints.Length;
                while (capacity < simdContactCount)
                {
                    capacity *= 2;
                }

                _wideConstraints = new WideContactConstraint[capacity];
            }

            int overflowContactCount = colors[OverflowIndex].ContactSims.Count;
            if (_overflowConstraints.Length < overflowContactCount)
            {
                int capacity = _overflowConstraints.Length == 0 ? 8 : _overflowConstraints.Length;
                while (capacity < overflowContactCount)
                {
                    capacity *= 2;
                }

                _overflowConstraints = new ContactConstraint[capacity];
            }

            // The split island task runs concurrently with the solver in Box2D, and touches no solver data.
            // Single threaded it runs first.
            if (_splitIslandId != Constants.NullIndex)
            {
                SplitIsland(_splitIslandId);
            }

            lap = StepProfile2D.Lap(StepPhase2D.SolverSetup, lap);

            // stage: prepare joints, prepare contacts
            PrepareJoints();
            lap = StepProfile2D.Lap(StepPhase2D.PrepareJoints, lap);
            PrepareWideContacts();

            int subStepCount = _stepSubCount;

            // b2PrepareOverflowJoints and b2PrepareOverflowContacts
            PrepareOverflowJoints();
            PrepareOverflowContacts();
            lap = StepProfile2D.Lap(StepPhase2D.PrepareContacts, lap);

            for (int i = 0; i < subStepCount; ++i)
            {
                // stage index restarted each iteration
                // syncBits still increases monotonically because the upper bits increase each sub-step
                IntegrateVelocities();
                lap = StepProfile2D.Lap(StepPhase2D.IntegrateVelocities, lap);

                // warm start constraints
                WarmStartOverflowJoints();
                WarmStartOverflowContacts();

                for (int a = 0; a < activeColorCount; ++a)
                {
                    int colorIndex = _activeColorIndices[a];
                    WarmStartJointsColor(colorIndex);
                    WarmStartWideContacts(colorIndex);
                }

                lap = StepProfile2D.Lap(StepPhase2D.WarmStart, lap);

                // solve constraints
                bool useBias = true;
                for (int j = 0; j < SolverIterations; ++j)
                {
                    SolveOverflowJoints(useBias);
                    SolveOverflowContacts(useBias);

                    for (int a = 0; a < activeColorCount; ++a)
                    {
                        int colorIndex = _activeColorIndices[a];
                        SolveJointsColor(colorIndex, useBias);
                        SolveWideContacts(colorIndex, useBias);
                    }
                }

                lap = StepProfile2D.Lap(StepPhase2D.SolveConstraints, lap);

                // integrate positions
                IntegratePositions();
                lap = StepProfile2D.Lap(StepPhase2D.IntegratePositions, lap);

                // relax constraints
                useBias = false;
                for (int j = 0; j < SolverRelaxIterations; ++j)
                {
                    SolveOverflowJoints(useBias);
                    SolveOverflowContacts(useBias);

                    for (int a = 0; a < activeColorCount; ++a)
                    {
                        int colorIndex = _activeColorIndices[a];
                        SolveJointsColor(colorIndex, useBias);
                        SolveWideContacts(colorIndex, useBias);
                    }
                }

                lap = StepProfile2D.Lap(StepPhase2D.Relax, lap);
            }

            // advance the stage according to the sub-stepping
            // restitution
            {
                ApplyOverflowRestitution();

                for (int a = 0; a < activeColorCount; ++a)
                {
                    ApplyWideRestitution(_activeColorIndices[a]);
                }
            }

            StoreOverflowImpulses();
            StoreWideImpulses();
            lap = StepProfile2D.Lap(StepPhase2D.RestitutionAndStore, lap);

            _splitIslandId = Constants.NullIndex;

            // Prepare contact, enlarged body, and island bit sets used in body finalization.
            int awakeIslandCount = awakeSet.IslandSims.Count;
            _enlargedSimBitSet.SetBitCountAndClear(awakeBodyCount);
            _awakeIslandBitSet.SetBitCountAndClear(awakeIslandCount);
            _taskSplitIslandId = Constants.NullIndex;
            _taskSplitSleepTime = 0.0f;

            // Finalize bodies. Must happen after the constraint solver and after island splitting.
            FinalizeBodies();
            lap = StepProfile2D.Lap(StepPhase2D.Finalize, lap);
        }

        // Hit events are not reported by this engine.

        // Gather bits for all sim bodies that have enlarged AABBs
        {
            BitSet enlargedBodyBitSet = _enlargedSimBitSet;

            // Enlarge broad-phase proxies and build move array
            // Apply shape AABB changes to broad-phase. This also create the move array which must be
            // in deterministic order. I'm tracking sim bodies because the number of shape ids can be huge.
            BroadPhase broadPhase = _broadPhase;

            // Fast array access is important here
            int wordCount = enlargedBodyBitSet.BlockCount;
            ulong[] bits = enlargedBodyBitSet.Bits;
            Body[] bodyArray = _bodies.Data;
            BodySim[] bodySimArray = awakeSet.BodySims.Data;
            Shape[] shapeArray = _shapes.Data;

            for (int k = 0; k < wordCount; ++k)
            {
                ulong word = bits[k];
                while (word != 0)
                {
                    int ctz = System.Numerics.BitOperations.TrailingZeroCount(word);
                    int bodySimIndex = (64 * k) + ctz;

                    ref BodySim bodySim = ref bodySimArray[bodySimIndex];
                    ref Body body = ref bodyArray[bodySim.BodyId];

                    int shapeId = body.HeadShapeId;
                    if (bodySim.IsBullet && bodySim.IsFast)
                    {
                        // Fast bullet bodies don't have their final AABB yet
                        while (shapeId != Constants.NullIndex)
                        {
                            ref Shape shape = ref shapeArray[shapeId];

                            // Shape is fast. It's aabb will be enlarged in continuous collision.
                            // Update the move array here for determinism because bullets are processed
                            // below in non-deterministic order.
                            broadPhase.BufferMove(shape.ProxyKey);

                            shapeId = shape.NextShapeId;
                        }
                    }
                    else
                    {
                        while (shapeId != Constants.NullIndex)
                        {
                            ref Shape shape = ref shapeArray[shapeId];

                            // The AABB may not have been enlarged, despite the body being flagged as enlarged.
                            // For example, a body with multiple shapes may have not have all shapes enlarged.
                            // A fast body may have been flagged as enlarged despite having no shapes enlarged.
                            if (shape.EnlargedAabb)
                            {
                                broadPhase.EnlargeProxy(shape.ProxyKey, shape.FatAabb);
                                shape.EnlargedAabb = false;
                            }

                            shapeId = shape.NextShapeId;
                        }
                    }

                    // Clear the smallest set bit
                    word &= word - 1;
                }
            }
        }

        lap = StepProfile2D.Lap(StepPhase2D.EnlargeProxies, lap);

        // Continuous collision
        int bulletBodyCount = _bulletBodies.Count;
        if (bulletBodyCount > 0)
        {
            // Run bullet tasks
            for (int i = 0; i < bulletBodyCount; ++i)
            {
                SolveContinuous(_bulletBodies.Data[i]);
            }

            // Serially enlarge broad-phase proxies for bullet shapes
            BroadPhase broadPhase = _broadPhase;
            DynamicTree dynamicTree = broadPhase.Trees[(int)BodyType.Dynamic];

            // Fast array access is important here
            Body[] bodyArray = _bodies.Data;
            BodySim[] bodySimArray = awakeSet.BodySims.Data;
            Shape[] shapeArray = _shapes.Data;

            // Serially enlarge broad-phase proxies for bullet shapes
            int[] bulletBodySimIndices = _bulletBodies.Data;

            // This loop has non-deterministic order but it shouldn't affect the result
            for (int i = 0; i < bulletBodyCount; ++i)
            {
                ref BodySim bulletBodySim = ref bodySimArray[bulletBodySimIndices[i]];
                if (bulletBodySim.EnlargeAabb == false)
                {
                    continue;
                }

                // clear flag
                bulletBodySim.EnlargeAabb = false;

                int bodyId = bulletBodySim.BodyId;
                ref Body bulletBody = ref bodyArray[bodyId];

                int shapeId = bulletBody.HeadShapeId;
                while (shapeId != Constants.NullIndex)
                {
                    ref Shape shape = ref shapeArray[shapeId];
                    if (shape.EnlargedAabb == false)
                    {
                        shapeId = shape.NextShapeId;
                        continue;
                    }

                    // clear flag
                    shape.EnlargedAabb = false;

                    int proxyKey = shape.ProxyKey;
                    int proxyId = BroadPhase.ProxyId(proxyKey);

                    // all fast bullet shapes should already be in the move buffer
                    dynamicTree.EnlargeProxy(proxyId, shape.FatAabb);

                    shapeId = shape.NextShapeId;
                }
            }
        }

        _bulletBodies.Clear();
        lap = StepProfile2D.Lap(StepPhase2D.Continuous, lap);

        // Island sleeping
        // This must be done last because putting islands to sleep invalidates the enlarged body bits.
        // todo_erin figure out how to do this in parallel with tree refit
        if (_enableSleep)
        {
            // Collect split island candidate for the next time step. No need to split if sleeping is disabled.
            float splitSleepTimer = 0.0f;
            if (_taskSplitIslandId != Constants.NullIndex && _taskSplitSleepTime >= splitSleepTimer)
            {
                _splitIslandId = _taskSplitIslandId;
                splitSleepTimer = _taskSplitSleepTime;
            }

            BitSet awakeIslandBitSet = _awakeIslandBitSet;

            // Need to process in reverse because this moves islands to sleeping solver sets.
            IslandSim[] islands = awakeSet.IslandSims.Data;
            int count = awakeSet.IslandSims.Count;
            for (int islandIndex = count - 1; islandIndex >= 0; islandIndex -= 1)
            {
                if (awakeIslandBitSet.GetBit(islandIndex))
                {
                    // this island is still awake
                    continue;
                }

                int islandId = islands[islandIndex].IslandId;

                TrySleepIsland(islandId);
            }
        }

        StepProfile2D.Lap(StepPhase2D.Sleep, lap);
    }
}
