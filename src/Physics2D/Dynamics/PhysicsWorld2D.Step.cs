// Derived from Box2D v3.1.1 (https://github.com/erincatto/box2d), Copyright (c) 2023 Erin Catto, MIT licence (see Box2D-LICENSE.txt).
// Port of the step of world.c: b2World_Step, b2Collide (the narrow phase and the contact state changes) and the event lists.

using DotNetGE.Physics;
using static DotNetGE.Physics2D.MathFunctions;

namespace DotNetGE.Physics2D;

internal sealed partial class PhysicsWorld2D
{
    private readonly BitSet _contactStateBitSet = new(64);
    private readonly StructList<ShapeEvent2D> _events = new(64);
    private readonly StructList<ContactInfo2D> _contactInfos = new(64);

    /// <summary>b2AddNonTouchingContact: appends a copy of the sim to the awake set's non-touching contacts.</summary>
    private void AddNonTouchingContact(ref Contact contact, ref ContactSim contactSim)
    {
        SolverSet set = _solverSets[SetType.Awake];
        contact.ColorIndex = Constants.NullIndex;
        contact.LocalIndex = set.ContactSims.Count;
        int index = set.ContactSims.Add();
        set.ContactSims.Data[index] = contactSim;
    }

    /// <summary>b2RemoveNonTouchingContact.</summary>
    private void RemoveNonTouchingContact(int setIndex, int localIndex)
    {
        SolverSet set = _solverSets[setIndex];
        int movedIndex = set.ContactSims.RemoveSwap(localIndex);
        if (movedIndex != Constants.NullIndex)
        {
            ref ContactSim movedContactSim = ref set.ContactSims.Data[localIndex];
            ref Contact movedContact = ref _contactList.Data[movedContactSim.ContactId];
            movedContact.LocalIndex = localIndex;
        }
    }

    /// <summary>b2CollideTask for one contact sim.</summary>
    private void CollideContact(ref ContactSim contactSim, Shape[] shapes, Body[] bodies)
    {
        int contactId = contactSim.ContactId;

        ref Shape shapeA = ref shapes[contactSim.ShapeIdA];
        ref Shape shapeB = ref shapes[contactSim.ShapeIdB];

        // Do proxies still overlap?
        bool overlap = AabbOverlaps(shapeA.FatAabb, shapeB.FatAabb);
        if (overlap == false)
        {
            contactSim.SimFlags |= ContactSimFlags.Disjoint;
            contactSim.SimFlags &= ~ContactSimFlags.Touching;
            _contactStateBitSet.SetBit(contactId);
        }
        else
        {
            bool wasTouching = (contactSim.SimFlags & ContactSimFlags.Touching) != 0;

            // Update contact respecting shape/body order (A,B)
            ref Body bodyA = ref bodies[shapeA.BodyId];
            ref Body bodyB = ref bodies[shapeB.BodyId];
            ref BodySim bodySimA = ref GetBodySim(in bodyA);
            ref BodySim bodySimB = ref GetBodySim(in bodyB);

            // avoid cache misses in b2PrepareContactsTask
            contactSim.BodySimIndexA = bodyA.SetIndex == SetType.Awake ? bodyA.LocalIndex : Constants.NullIndex;
            contactSim.InvMassA = bodySimA.InvMass;
            contactSim.InvIA = bodySimA.InvInertia;

            contactSim.BodySimIndexB = bodyB.SetIndex == SetType.Awake ? bodyB.LocalIndex : Constants.NullIndex;
            contactSim.InvMassB = bodySimB.InvMass;
            contactSim.InvIB = bodySimB.InvInertia;

            Xform transformA = bodySimA.Transform;
            Xform transformB = bodySimB.Transform;

            Vec2 centerOffsetA = RotateVector(transformA.Q, bodySimA.LocalCenter);
            Vec2 centerOffsetB = RotateVector(transformB.Q, bodySimB.LocalCenter);

            // This updates solid contacts and sensors
            bool touching = UpdateContact(ref contactSim, ref shapeA, transformA, centerOffsetA, ref shapeB, transformB, centerOffsetB);

            // State changes that affect island connectivity. Also affects contact and sensor events.
            if (touching == true && wasTouching == false)
            {
                contactSim.SimFlags |= ContactSimFlags.StartedTouching;
                _contactStateBitSet.SetBit(contactId);
            }
            else if (touching == false && wasTouching == true)
            {
                contactSim.SimFlags |= ContactSimFlags.StoppedTouching;
                _contactStateBitSet.SetBit(contactId);
            }
        }
    }

    /// <summary>b2Collide: rebuilds the broad phase trees, updates every awake contact and applies the touching state changes in contact id order.</summary>
    private void Collide()
    {
        // Task that can be done in parallel with the narrow-phase.
        long lap = StepProfile2D.Start();
        _broadPhase.RebuildTrees();
        lap = StepProfile2D.Lap(StepPhase2D.TreeRebuild, lap);

        // gather contacts into a single array for easier parallel-for
        int contactCount = 0;
        GraphColor[] graphColors = _colors;
        for (int i = 0; i < GraphColorCount; ++i)
        {
            contactCount += graphColors[i].ContactSims.Count;
        }

        SolverSet awakeSet = _solverSets[SetType.Awake];
        int nonTouchingCount = awakeSet.ContactSims.Count;
        contactCount += nonTouchingCount;

        if (contactCount == 0)
        {
            return;
        }

        int contactIdCapacity = _contactIdPool.NextIndex;
        _contactStateBitSet.SetBitCountAndClear(contactIdCapacity);

        Shape[] shapes = _shapes.Data;
        Body[] bodies = _bodies.Data;

        for (int i = 0; i < GraphColorCount; ++i)
        {
            GraphColor color = graphColors[i];
            int count = color.ContactSims.Count;
            ContactSim[] sims = color.ContactSims.Data;
            for (int j = 0; j < count; ++j)
            {
                CollideContact(ref sims[j], shapes, bodies);
            }
        }

        {
            ContactSim[] sims = awakeSet.ContactSims.Data;
            for (int i = 0; i < nonTouchingCount; ++i)
            {
                CollideContact(ref sims[i], shapes, bodies);
            }
        }

        lap = StepProfile2D.Lap(StepPhase2D.Narrowphase, lap);

        // Process contact state changes. Iterate over set bits
        BitSet bitSet = _contactStateBitSet;
        int endEventArrayIndex = _endEventArrayIndex;

        for (int k = 0; k < bitSet.BlockCount; ++k)
        {
            ulong bits = bitSet.Bits[k];
            while (bits != 0)
            {
                int ctz = System.Numerics.BitOperations.TrailingZeroCount(bits);
                int contactId = (64 * k) + ctz;

                ref Contact contact = ref _contactList.Data[contactId];

                int colorIndex = contact.ColorIndex;
                int localIndex = contact.LocalIndex;

                ref ContactSim contactSim = ref (colorIndex != Constants.NullIndex
                    ? ref graphColors[colorIndex].ContactSims.Data[localIndex]
                    : ref awakeSet.ContactSims.Data[localIndex]);

                uint flags = contact.Flags;
                uint simFlags = contactSim.SimFlags;

                if ((simFlags & ContactSimFlags.Disjoint) != 0)
                {
                    // Bounding boxes no longer overlap
                    DestroyContact(ref contact, false);
                }
                else if ((simFlags & ContactSimFlags.StartedTouching) != 0)
                {
                    // Contact is solid
                    if ((flags & ContactFlags.EnableContactEvents) != 0)
                    {
                        _contactBeginEvents.Push(MakeEvent(ContactEventKind.BeginContact, in shapes[contact.ShapeIdA], in shapes[contact.ShapeIdB]));
                    }

                    contact.Flags |= ContactFlags.Touching;

                    // Link first because this wakes colliding bodies and ensures the body sims are in the correct place.
                    LinkContact(ref contact);

                    // Make sure these didn't change
                    // The sim may have moved because linking can merge solver sets.
                    ref ContactSim awakeSim = ref awakeSet.ContactSims.Data[localIndex];
                    awakeSim.SimFlags &= ~ContactSimFlags.StartedTouching;

                    AddContactToGraph(ref awakeSim, ref contact);
                    RemoveNonTouchingContact(SetType.Awake, localIndex);
                }
                else if ((simFlags & ContactSimFlags.StoppedTouching) != 0)
                {
                    contactSim.SimFlags &= ~ContactSimFlags.StoppedTouching;
                    contact.Flags &= ~ContactFlags.Touching;

                    if ((contact.Flags & ContactFlags.EnableContactEvents) != 0)
                    {
                        _contactEndEvents[endEventArrayIndex].Push(MakeEvent(ContactEventKind.EndContact, in shapes[contact.ShapeIdA], in shapes[contact.ShapeIdB]));
                    }

                    UnlinkContact(ref contact);
                    int bodyIdA = contact.Edge0.BodyId;
                    int bodyIdB = contact.Edge1.BodyId;

                    AddNonTouchingContact(ref contact, ref contactSim);
                    RemoveContactFromGraph(bodyIdA, bodyIdB, colorIndex, localIndex);
                }

                // Clear the smallest set bit
                bits &= bits - 1;
            }
        }

        StepProfile2D.Lap(StepPhase2D.ContactStateChanges, lap);
    }

    /// <summary>b2World_Step with the sub step count of the settings, then rebuilds the event and contact lists.</summary>
    private void StepInternal(float timeStep, int subStepCount)
    {
        // Prepare to capture events
        // Ensure user does not access stale data if there is an early return
        _sensorBeginEvents.Clear();
        _contactBeginEvents.Clear();

        // world stepping is non-reentrant

        if (timeStep == 0.0f)
        {
            // todo would be useful to still process collision while paused
            _endEventArrayIndex = 1 - _endEventArrayIndex;
            _sensorEndEvents[_endEventArrayIndex].Clear();
            _contactEndEvents[_endEventArrayIndex].Clear();
            return;
        }

        // Update contacts
        long lap = StepProfile2D.Start();
        UpdateBroadPhasePairs();
        StepProfile2D.Lap(StepPhase2D.BroadPhasePairs, lap);

        // Update contacts
        _dt = timeStep;
        _stepSubCount = MaxInt(1, subStepCount);

        if (timeStep > 0.0f)
        {
            _invDt = 1.0f / timeStep;
            _h = timeStep / _stepSubCount;
            _invH = _stepSubCount * _invDt;
        }
        else
        {
            _invDt = 0.0f;
            _h = 0.0f;
            _invH = 0.0f;
        }

        // Hertz values get reduced for large time steps
        float contactHertz = MinFloat(_contactHertz, 0.125f * _invH);
        _contactSoftness = Softness.Make(contactHertz, _contactDampingRatio, _h);
        _staticSoftness = Softness.Make(2.0f * contactHertz, _contactDampingRatio, _h);

        _contactSpeed = _maxContactPushSpeed / _staticSoftness.MassScale;

        // Update contacts
        Collide();

        // Solve constraints, integrate velocities, and update transforms
        if (_dt > 0.0f)
        {
            Solve();
        }

        // Update sensors
        lap = StepProfile2D.Start();
        OverlapSensors();
        StepProfile2D.Lap(StepPhase2D.Sensors, lap);

        // Swap end event array buffers
        _endEventArrayIndex = 1 - _endEventArrayIndex;
        _sensorEndEvents[_endEventArrayIndex].Clear();
        _contactEndEvents[_endEventArrayIndex].Clear();
    }

    /// <summary>Collects the events (begin contacts, end contacts, sensor begins, sensor ends) and, when asked, the touching contacts of the step that just ran.</summary>
    private void RebuildOutputs(bool collectContacts)
    {
        long lap = StepProfile2D.Start();
        RebuildOutputsCore(collectContacts);
        StepProfile2D.Lap(StepPhase2D.Outputs, lap);
    }

    private void RebuildOutputsCore(bool collectContacts)
    {
        _events.Clear();

        // The end events of the step that just ran live in the array that is not being filled now.
        int endIndex = 1 - _endEventArrayIndex;

        StructList<ShapeEvent2D> list = _contactBeginEvents;
        for (int i = 0; i < list.Count; ++i)
        {
            _events.Push(list.Data[i]);
        }

        list = _contactEndEvents[endIndex];
        for (int i = 0; i < list.Count; ++i)
        {
            _events.Push(list.Data[i]);
        }

        list = _sensorBeginEvents;
        for (int i = 0; i < list.Count; ++i)
        {
            _events.Push(list.Data[i]);
        }

        list = _sensorEndEvents[endIndex];
        for (int i = 0; i < list.Count; ++i)
        {
            _events.Push(list.Data[i]);
        }

        _contactInfos.Clear();
        if (!collectContacts)
        {
            return;
        }

        int capacity = _contactIdPool.NextIndex;
        for (int contactId = 0; contactId < capacity; ++contactId)
        {
            ref Contact contact = ref _contactList.Data[contactId];
            if (contact.ContactId == Constants.NullIndex || (contact.Flags & ContactFlags.Touching) == 0 || contact.SetIndex == SetType.Disabled)
            {
                continue;
            }

            ref ContactSim sim = ref GetContactSim(in contact);
            ref Manifold manifold = ref sim.Manifold;
            if (manifold.PointCount == 0)
            {
                continue;
            }

            int index = _contactInfos.Add();
            ref ContactInfo2D info = ref _contactInfos.Data[index];
            info = default;
            info.ShapeA = contact.ShapeIdA;
            info.ShapeB = contact.ShapeIdB;
            info.PointCount = manifold.PointCount;
            info.Normal = ToVector2(manifold.Normal);

            ref ManifoldPoint mp0 = ref manifold.Points[0];
            info.Point0 = ToVector2(mp0.Point);
            info.Separation0 = mp0.Separation;
            info.NormalImpulse0 = mp0.NormalImpulse;

            if (manifold.PointCount > 1)
            {
                ref ManifoldPoint mp1 = ref manifold.Points[1];
                info.Point1 = ToVector2(mp1.Point);
                info.Separation1 = mp1.Separation;
                info.NormalImpulse1 = mp1.NormalImpulse;
            }
        }
    }
}
