// Derived from Box2D v3.1.1 (https://github.com/erincatto/box2d), Copyright (c) 2023 Erin Catto, MIT licence (see Box2D-LICENSE.txt).
// Port of solver_set.c: waking, sleeping, merging and destroying solver sets.

namespace DotNetGE.Physics2D;

internal sealed partial class PhysicsWorld2D
{
    /// <summary>b2DestroySolverSet: the lists are kept for reuse (their storage is not released).</summary>
    private void DestroySolverSet(int setIndex)
    {
        SolverSet set = _solverSets[setIndex];
        set.BodySims.Clear();
        set.BodyStates.Clear();
        set.ContactSims.Clear();
        set.JointSims.Clear();
        set.IslandSims.Clear();
        _solverSetIdPool.Free(setIndex);
        set.SetIndex = Constants.NullIndex;
    }

    /// <summary>b2WakeSolverSet.</summary>
    private void WakeSolverSet(int setIndex)
    {
        SolverSet set = _solverSets[setIndex];
        SolverSet awakeSet = _solverSets[SetType.Awake];
        SolverSet disabledSet = _solverSets[SetType.Disabled];

        Body[] bodies = _bodies.Data;

        int bodyCount = set.BodySims.Count;
        for (int i = 0; i < bodyCount; ++i)
        {
            ref BodySim simSrc = ref set.BodySims.Data[i];

            ref Body body = ref bodies[simSrc.BodyId];
            body.SetIndex = SetType.Awake;
            body.LocalIndex = awakeSet.BodySims.Count;

            // Reset sleep timer
            body.SleepTime = 0.0f;

            int simIndex = awakeSet.BodySims.Add();
            awakeSet.BodySims.Data[simIndex] = simSrc;

            int stateIndex = awakeSet.BodyStates.Add();
            awakeSet.BodyStates.Data[stateIndex] = IdentityBodyState;

            // move non-touching contacts to the awake set
            // touching contacts may be in the disabled set
            int contactKey = body.HeadContactKey;
            while (contactKey != Constants.NullIndex)
            {
                int edgeIndex = contactKey & 1;
                int contactId = contactKey >> 1;

                ref Contact contact = ref _contactList.Data[contactId];

                contactKey = contact.Edge(edgeIndex).NextKey;

                if (contact.SetIndex != SetType.Disabled)
                {
                    // already moved to awake set (other body)
                    continue;
                }

                int localIndex = contact.LocalIndex;
                ref ContactSim contactSim = ref disabledSet.ContactSims.Data[localIndex];

                contact.SetIndex = SetType.Awake;
                contact.LocalIndex = awakeSet.ContactSims.Count;

                int awakeIndex = awakeSet.ContactSims.Add();
                awakeSet.ContactSims.Data[awakeIndex] = contactSim;

                int movedLocalIndex = disabledSet.ContactSims.RemoveSwap(localIndex);
                if (movedLocalIndex != Constants.NullIndex)
                {
                    // fix moved element
                    int movedContactId = disabledSet.ContactSims.Data[localIndex].ContactId;
                    _contactList.Data[movedContactId].LocalIndex = localIndex;
                }
            }
        }

        // transfer touching contacts from sleeping set to contact graph
        {
            int contactCount = set.ContactSims.Count;
            for (int i = 0; i < contactCount; ++i)
            {
                ref ContactSim contactSim = ref set.ContactSims.Data[i];
                ref Contact contact = ref _contactList.Data[contactSim.ContactId];
                AddContactToGraph(ref contactSim, ref contact);
                contact.SetIndex = SetType.Awake;
            }
        }

        // transfer joints from sleeping set to awake set
        {
            int jointCount = set.JointSims.Count;
            for (int i = 0; i < jointCount; ++i)
            {
                ref JointSim jointSim = ref set.JointSims.Data[i];
                ref Joint joint = ref _joints.Data[jointSim.JointId];
                AddJointToGraph(ref jointSim, ref joint);
                joint.SetIndex = SetType.Awake;
            }
        }

        // transfer island from sleeping set to awake set
        // Usually a sleeping set has only one island, but it is possible
        // that joints are created between sleeping islands and they
        // are moved to the same sleeping set.
        {
            int islandCount = set.IslandSims.Count;
            for (int i = 0; i < islandCount; ++i)
            {
                int islandId = set.IslandSims.Data[i].IslandId;
                ref Island island = ref _islands.Data[islandId];
                island.SetIndex = SetType.Awake;
                island.LocalIndex = awakeSet.IslandSims.Count;

                int dstIndex = awakeSet.IslandSims.Add();
                awakeSet.IslandSims.Data[dstIndex].IslandId = islandId;
            }
        }

        // destroy the sleeping set
        DestroySolverSet(setIndex);
    }

    /// <summary>b2TrySleepIsland.</summary>
    private void TrySleepIsland(int islandId)
    {
        ref Island island = ref _islands.Data[islandId];

        // cannot put an island to sleep while it has a pending constraint removal
        if (island.ConstraintRemoveCount > 0)
        {
            return;
        }

        // island is sleeping
        // - create new sleeping solver set
        // - move island to sleeping solver set
        // - identify non-touching contacts that should move to sleeping solver set or disabled set
        // - remove old island
        // - fix island
        int sleepSetId = _solverSetIdPool.Alloc();
        if (sleepSetId == _solverSets.Count)
        {
            _solverSets.Add(new SolverSet { SetIndex = Constants.NullIndex });
        }

        SolverSet sleepSet = _solverSets[sleepSetId];
        sleepSet.BodySims.Clear();
        sleepSet.BodyStates.Clear();
        sleepSet.ContactSims.Clear();
        sleepSet.JointSims.Clear();
        sleepSet.IslandSims.Clear();

        SolverSet awakeSet = _solverSets[SetType.Awake];

        sleepSet.SetIndex = sleepSetId;
        sleepSet.BodySims.Reserve(island.BodyCount);
        sleepSet.ContactSims.Reserve(island.ContactCount);
        sleepSet.JointSims.Reserve(island.JointCount);

        // grab awake set after creating the sleep set because the solver set array may have been resized
        // move awake bodies to sleeping set
        // this shuffles around bodies in the awake set
        {
            SolverSet disabledSet = _solverSets[SetType.Disabled];
            int bodyId = island.HeadBody;
            while (bodyId != Constants.NullIndex)
            {
                ref Body body = ref _bodies.Data[bodyId];

                // Update the body move event to indicate this body fell asleep
                // It could happen the body is forced asleep before it ever moves.
                int awakeBodyIndex = body.LocalIndex;
                ref BodySim awakeSim = ref awakeSet.BodySims.Data[awakeBodyIndex];

                // move body sim to sleep set
                int sleepBodyIndex = sleepSet.BodySims.Count;
                int sleepSimIndex = sleepSet.BodySims.Add();
                sleepSet.BodySims.Data[sleepSimIndex] = awakeSim;

                int movedIndex = awakeSet.BodySims.RemoveSwap(awakeBodyIndex);
                if (movedIndex != Constants.NullIndex)
                {
                    // fix local index on moved element
                    int movedId = awakeSet.BodySims.Data[awakeBodyIndex].BodyId;
                    _bodies.Data[movedId].LocalIndex = awakeBodyIndex;
                }

                // destroy state, no need to clone
                awakeSet.BodyStates.RemoveSwap(awakeBodyIndex);

                body.SetIndex = sleepSetId;
                body.LocalIndex = sleepBodyIndex;

                // Move non-touching contacts to the disabled set.
                // Non-touching contacts may exist between sleeping islands and there is no clear ownership.
                int contactKey = body.HeadContactKey;
                while (contactKey != Constants.NullIndex)
                {
                    int contactId = contactKey >> 1;
                    int edgeIndex = contactKey & 1;

                    ref Contact contact = ref _contactList.Data[contactId];

                    // Next key
                    contactKey = contact.Edge(edgeIndex).NextKey;

                    if (contact.SetIndex == SetType.Disabled)
                    {
                        // already moved to disabled set by another body in the island
                        continue;
                    }

                    if (contact.ColorIndex != Constants.NullIndex)
                    {
                        // contact is touching and will be moved separately
                        continue;
                    }

                    // the other body may still be awake, it still may go to sleep and then it will be responsible
                    // for moving this contact to the disabled set
                    int otherEdgeIndex = edgeIndex ^ 1;
                    int otherBodyId = contact.Edge(otherEdgeIndex).BodyId;
                    ref Body otherBody = ref _bodies.Data[otherBodyId];
                    if (otherBody.SetIndex == SetType.Awake)
                    {
                        continue;
                    }

                    int localIndex = contact.LocalIndex;
                    ref ContactSim contactSim = ref awakeSet.ContactSims.Data[localIndex];

                    // move the non-touching contact to the disabled set
                    contact.SetIndex = SetType.Disabled;
                    contact.LocalIndex = disabledSet.ContactSims.Count;

                    int disabledIndex = disabledSet.ContactSims.Add();
                    disabledSet.ContactSims.Data[disabledIndex] = contactSim;

                    int movedLocalIndex = awakeSet.ContactSims.RemoveSwap(localIndex);
                    if (movedLocalIndex != Constants.NullIndex)
                    {
                        // fix moved element
                        int movedContactId = awakeSet.ContactSims.Data[localIndex].ContactId;
                        _contactList.Data[movedContactId].LocalIndex = localIndex;
                    }
                }

                bodyId = body.IslandNext;
            }
        }

        // move touching contacts
        // this shuffles contacts in the awake set
        {
            int contactId = island.HeadContact;
            while (contactId != Constants.NullIndex)
            {
                ref Contact contact = ref _contactList.Data[contactId];

                int colorIndex = contact.ColorIndex;

                GraphColor color = _colors[colorIndex];

                // Remove bodies from graph coloring associated with this constraint
                if (colorIndex != OverflowIndex)
                {
                    // might clear a bit for a static body, but this has no effect
                    color.BodySet.ClearBit(contact.Edge0.BodyId);
                    color.BodySet.ClearBit(contact.Edge1.BodyId);
                }

                int localIndex = contact.LocalIndex;
                ref ContactSim awakeContactSim = ref color.ContactSims.Data[localIndex];

                int sleepContactIndex = sleepSet.ContactSims.Count;
                int sleepIndex = sleepSet.ContactSims.Add();
                sleepSet.ContactSims.Data[sleepIndex] = awakeContactSim;

                int movedLocalIndex = color.ContactSims.RemoveSwap(localIndex);
                if (movedLocalIndex != Constants.NullIndex)
                {
                    // fix moved element
                    int movedContactId = color.ContactSims.Data[localIndex].ContactId;
                    _contactList.Data[movedContactId].LocalIndex = localIndex;
                }

                contact.SetIndex = sleepSetId;
                contact.ColorIndex = Constants.NullIndex;
                contact.LocalIndex = sleepContactIndex;

                contactId = contact.IslandNext;
            }
        }

        // move joints
        // this shuffles joints in the awake set
        {
            int jointId = island.HeadJoint;
            while (jointId != Constants.NullIndex)
            {
                ref Joint joint = ref _joints.Data[jointId];

                int colorIndex = joint.ColorIndex;
                int localIndex = joint.LocalIndex;

                GraphColor color = _colors[colorIndex];

                ref JointSim awakeJointSim = ref color.JointSims.Data[localIndex];

                if (colorIndex != OverflowIndex)
                {
                    // might clear a bit for a static body, but this has no effect
                    color.BodySet.ClearBit(joint.Edge0.BodyId);
                    color.BodySet.ClearBit(joint.Edge1.BodyId);
                }

                int sleepJointIndex = sleepSet.JointSims.Count;
                int sleepIndex = sleepSet.JointSims.Add();
                sleepSet.JointSims.Data[sleepIndex] = awakeJointSim;

                int movedIndex = color.JointSims.RemoveSwap(localIndex);
                if (movedIndex != Constants.NullIndex)
                {
                    // fix moved element
                    int movedId = color.JointSims.Data[localIndex].JointId;
                    _joints.Data[movedId].LocalIndex = localIndex;
                }

                joint.SetIndex = sleepSetId;
                joint.ColorIndex = Constants.NullIndex;
                joint.LocalIndex = sleepJointIndex;

                jointId = joint.IslandNext;
            }
        }

        // move island struct
        {
            int islandIndex = island.LocalIndex;
            int sleepIslandIndex = sleepSet.IslandSims.Add();
            sleepSet.IslandSims.Data[sleepIslandIndex].IslandId = islandId;

            int movedIslandIndex = awakeSet.IslandSims.RemoveSwap(islandIndex);
            if (movedIslandIndex != Constants.NullIndex)
            {
                // fix index on moved element
                int movedIslandId = awakeSet.IslandSims.Data[islandIndex].IslandId;
                _islands.Data[movedIslandId].LocalIndex = islandIndex;
            }

            island.SetIndex = sleepSetId;
            island.LocalIndex = 0;
        }
    }

    /// <summary>b2MergeSolverSets: merge set 2 into set 1 then destroy set 2. Warning: any pointers into these sets will be orphaned.</summary>
    private void MergeSolverSets(int setId1, int setId2)
    {
        SolverSet set1 = _solverSets[setId1];
        SolverSet set2 = _solverSets[setId2];

        // Move the fewest number of bodies
        if (set1.BodySims.Count < set2.BodySims.Count)
        {
            SolverSet tempSet = set1;
            set1 = set2;
            set2 = tempSet;

            int tempId = setId1;
            setId1 = setId2;
            setId2 = tempId;
        }

        // transfer bodies
        {
            Body[] bodies = _bodies.Data;
            int bodyCount = set2.BodySims.Count;
            for (int i = 0; i < bodyCount; ++i)
            {
                ref BodySim simSrc = ref set2.BodySims.Data[i];

                ref Body body = ref bodies[simSrc.BodyId];
                body.SetIndex = setId1;
                body.LocalIndex = set1.BodySims.Count;

                int dstIndex = set1.BodySims.Add();
                set1.BodySims.Data[dstIndex] = simSrc;
            }
        }

        // transfer contacts
        {
            int contactCount = set2.ContactSims.Count;
            for (int i = 0; i < contactCount; ++i)
            {
                ref ContactSim contactSrc = ref set2.ContactSims.Data[i];

                ref Contact contact = ref _contactList.Data[contactSrc.ContactId];
                contact.SetIndex = setId1;
                contact.LocalIndex = set1.ContactSims.Count;

                int dstIndex = set1.ContactSims.Add();
                set1.ContactSims.Data[dstIndex] = contactSrc;
            }
        }

        // transfer joints
        {
            int jointCount = set2.JointSims.Count;
            for (int i = 0; i < jointCount; ++i)
            {
                ref JointSim jointSrc = ref set2.JointSims.Data[i];

                ref Joint joint = ref _joints.Data[jointSrc.JointId];
                joint.SetIndex = setId1;
                joint.LocalIndex = set1.JointSims.Count;

                int dstIndex = set1.JointSims.Add();
                set1.JointSims.Data[dstIndex] = jointSrc;
            }
        }

        // transfer islands
        {
            int islandCount = set2.IslandSims.Count;
            for (int i = 0; i < islandCount; ++i)
            {
                int islandId = set2.IslandSims.Data[i].IslandId;
                ref Island island = ref _islands.Data[islandId];
                island.SetIndex = setId1;
                island.LocalIndex = set1.IslandSims.Count;

                int dstIndex = set1.IslandSims.Add();
                set1.IslandSims.Data[dstIndex].IslandId = islandId;
            }
        }

        // destroy the merged set
        DestroySolverSet(setId2);
    }

    /// <summary>b2TransferBody.</summary>
    private void TransferBody(SolverSet targetSet, SolverSet sourceSet, ref Body body)
    {
        if (targetSet == sourceSet)
        {
            return;
        }

        int sourceIndex = body.LocalIndex;
        ref BodySim sourceSim = ref sourceSet.BodySims.Data[sourceIndex];

        int targetIndex = targetSet.BodySims.Count;
        int dstIndex = targetSet.BodySims.Add();
        targetSet.BodySims.Data[dstIndex] = sourceSim;

        // Remove body sim from solver set that owns it
        int movedIndex = sourceSet.BodySims.RemoveSwap(sourceIndex);
        if (movedIndex != Constants.NullIndex)
        {
            // Fix moved body index
            int movedId = sourceSet.BodySims.Data[sourceIndex].BodyId;
            _bodies.Data[movedId].LocalIndex = sourceIndex;
        }

        if (sourceSet.SetIndex == SetType.Awake)
        {
            sourceSet.BodyStates.RemoveSwap(sourceIndex);
        }
        else if (targetSet.SetIndex == SetType.Awake)
        {
            int stateIndex = targetSet.BodyStates.Add();
            targetSet.BodyStates.Data[stateIndex] = IdentityBodyState;
        }

        body.SetIndex = targetSet.SetIndex;
        body.LocalIndex = targetIndex;
    }

    /// <summary>b2TransferJoint.</summary>
    private void TransferJoint(SolverSet targetSet, SolverSet sourceSet, ref Joint joint)
    {
        int localIndex = joint.LocalIndex;
        int colorIndex = joint.ColorIndex;

        // Retrieve source.
        JointSim sourceSim;
        if (sourceSet.SetIndex == SetType.Awake)
        {
            sourceSim = _colors[colorIndex].JointSims.Data[localIndex];
        }
        else
        {
            sourceSim = sourceSet.JointSims.Data[localIndex];
        }

        // Create target and copy. Fix joint.
        if (targetSet.SetIndex == SetType.Awake)
        {
            AddJointToGraph(ref sourceSim, ref joint);
            joint.SetIndex = SetType.Awake;
        }
        else
        {
            joint.SetIndex = targetSet.SetIndex;
            joint.LocalIndex = targetSet.JointSims.Count;
            joint.ColorIndex = Constants.NullIndex;

            int dstIndex = targetSet.JointSims.Add();
            targetSet.JointSims.Data[dstIndex] = sourceSim;
        }

        // Destroy source.
        if (sourceSet.SetIndex == SetType.Awake)
        {
            RemoveJointFromGraph(joint.Edge0.BodyId, joint.Edge1.BodyId, colorIndex, localIndex);
        }
        else
        {
            int movedIndex = sourceSet.JointSims.RemoveSwap(localIndex);
            if (movedIndex != Constants.NullIndex)
            {
                // fix moved element
                int movedId = sourceSet.JointSims.Data[localIndex].JointId;
                _joints.Data[movedId].LocalIndex = localIndex;
            }
        }
    }
}
