// Derived from Box2D v3.1.1 (https://github.com/erincatto/box2d), Copyright (c) 2023 Erin Catto, MIT licence (see Box2D-LICENSE.txt).
// Port of island.c: persistent islands (union-find merge, split on sleep).

namespace DotNetGE.Physics2D;

internal sealed partial class PhysicsWorld2D
{
    // Scratch arrays of SplitIsland (the arena allocations of Box2D).
    private readonly IntList _splitStack = new(32);
    private readonly IntList _splitBodyIds = new(32);

    /// <summary>b2CreateIsland. Returns the island id.</summary>
    private int CreateIsland(int setIndex)
    {
        int islandId = _islandIdPool.Alloc();

        if (islandId == _islands.Count)
        {
            _islands.Push(default);
        }

        SolverSet set = _solverSets[setIndex];

        ref Island island = ref _islands.Data[islandId];
        island.SetIndex = setIndex;
        island.LocalIndex = set.IslandSims.Count;
        island.IslandId = islandId;
        island.HeadBody = Constants.NullIndex;
        island.TailBody = Constants.NullIndex;
        island.BodyCount = 0;
        island.HeadContact = Constants.NullIndex;
        island.TailContact = Constants.NullIndex;
        island.ContactCount = 0;
        island.HeadJoint = Constants.NullIndex;
        island.TailJoint = Constants.NullIndex;
        island.JointCount = 0;
        island.ParentIsland = Constants.NullIndex;
        island.ConstraintRemoveCount = 0;

        int simIndex = set.IslandSims.Add();
        set.IslandSims.Data[simIndex].IslandId = islandId;

        return islandId;
    }

    /// <summary>b2DestroyIsland.</summary>
    private void DestroyIsland(int islandId)
    {
        if (_splitIslandId == islandId)
        {
            _splitIslandId = Constants.NullIndex;
        }

        // assume island is empty
        ref Island island = ref _islands.Data[islandId];
        SolverSet set = _solverSets[island.SetIndex];
        int movedIndex = set.IslandSims.RemoveSwap(island.LocalIndex);
        if (movedIndex != Constants.NullIndex)
        {
            // Fix index on moved element
            int movedId = set.IslandSims.Data[island.LocalIndex].IslandId;
            _islands.Data[movedId].LocalIndex = island.LocalIndex;
        }

        // Free island and id (preserve island revision)
        island.IslandId = Constants.NullIndex;
        island.SetIndex = Constants.NullIndex;
        island.LocalIndex = Constants.NullIndex;
        _islandIdPool.Free(islandId);
    }

    private void AddContactToIsland(int islandId, ref Contact contact)
    {
        ref Island island = ref _islands.Data[islandId];

        if (island.HeadContact != Constants.NullIndex)
        {
            contact.IslandNext = island.HeadContact;
            ref Contact headContact = ref _contactList.Data[island.HeadContact];
            headContact.IslandPrev = contact.ContactId;
        }

        island.HeadContact = contact.ContactId;
        if (island.TailContact == Constants.NullIndex)
        {
            island.TailContact = island.HeadContact;
        }

        island.ContactCount += 1;
        contact.IslandId = islandId;
    }

    /// <summary>b2LinkContact: link a contact into the island graph when it starts having contact points.</summary>
    private void LinkContact(ref Contact contact)
    {
        int bodyIdA = contact.Edge0.BodyId;
        int bodyIdB = contact.Edge1.BodyId;

        ref Body bodyA = ref _bodies.Data[bodyIdA];
        ref Body bodyB = ref _bodies.Data[bodyIdB];

        // Wake bodyB if bodyA is awake and bodyB is sleeping
        if (bodyA.SetIndex == SetType.Awake && bodyB.SetIndex >= SetType.FirstSleeping)
        {
            WakeSolverSet(bodyB.SetIndex);
        }

        if (bodyB.SetIndex == SetType.Awake && bodyA.SetIndex >= SetType.FirstSleeping)
        {
            WakeSolverSet(bodyA.SetIndex);
        }

        int islandIdA = bodyA.IslandId;
        int islandIdB = bodyB.IslandId;

        // Static bodies have null island indices.
        if (islandIdA == islandIdB)
        {
            // Contact in same island
            AddContactToIsland(islandIdA, ref contact);
            return;
        }

        // Union-find root of islandA
        bool hasA = false;
        if (islandIdA != Constants.NullIndex)
        {
            hasA = true;
            int parentId = _islands.Data[islandIdA].ParentIsland;
            while (parentId != Constants.NullIndex)
            {
                ref Island islandA = ref _islands.Data[islandIdA];
                ref Island parent = ref _islands.Data[parentId];
                if (parent.ParentIsland != Constants.NullIndex)
                {
                    // path compression
                    islandA.ParentIsland = parent.ParentIsland;
                }

                islandIdA = parentId;
                parentId = parent.ParentIsland;
            }
        }

        // Union-find root of islandB
        bool hasB = false;
        if (islandIdB != Constants.NullIndex)
        {
            hasB = true;
            int parentId = _islands.Data[islandIdB].ParentIsland;
            while (parentId != Constants.NullIndex)
            {
                ref Island islandB = ref _islands.Data[islandIdB];
                ref Island parent = ref _islands.Data[parentId];
                if (parent.ParentIsland != Constants.NullIndex)
                {
                    // path compression
                    islandB.ParentIsland = parent.ParentIsland;
                }

                islandIdB = parentId;
                parentId = parent.ParentIsland;
            }
        }

        // Make island B a child of island A
        if (hasA && hasB && islandIdA != islandIdB)
        {
            _islands.Data[islandIdB].ParentIsland = islandIdA;
        }

        if (hasA)
        {
            AddContactToIsland(islandIdA, ref contact);
        }
        else
        {
            AddContactToIsland(islandIdB, ref contact);
        }
    }

    /// <summary>b2UnlinkContact: this is called when a contact no longer has contact points or when a contact is destroyed.</summary>
    private void UnlinkContact(ref Contact contact)
    {
        int islandId = contact.IslandId;
        ref Island island = ref _islands.Data[islandId];

        if (contact.IslandPrev != Constants.NullIndex)
        {
            ref Contact prevContact = ref _contactList.Data[contact.IslandPrev];
            prevContact.IslandNext = contact.IslandNext;
        }

        if (contact.IslandNext != Constants.NullIndex)
        {
            ref Contact nextContact = ref _contactList.Data[contact.IslandNext];
            nextContact.IslandPrev = contact.IslandPrev;
        }

        if (island.HeadContact == contact.ContactId)
        {
            island.HeadContact = contact.IslandNext;
        }

        if (island.TailContact == contact.ContactId)
        {
            island.TailContact = contact.IslandPrev;
        }

        island.ContactCount -= 1;
        island.ConstraintRemoveCount += 1;

        contact.IslandId = Constants.NullIndex;
        contact.IslandPrev = Constants.NullIndex;
        contact.IslandNext = Constants.NullIndex;
    }

    private void AddJointToIsland(int islandId, ref Joint joint)
    {
        ref Island island = ref _islands.Data[islandId];

        if (island.HeadJoint != Constants.NullIndex)
        {
            joint.IslandNext = island.HeadJoint;
            ref Joint headJoint = ref _joints.Data[island.HeadJoint];
            headJoint.IslandPrev = joint.JointId;
        }

        island.HeadJoint = joint.JointId;
        if (island.TailJoint == Constants.NullIndex)
        {
            island.TailJoint = island.HeadJoint;
        }

        island.JointCount += 1;
        joint.IslandId = islandId;
    }

    /// <summary>b2LinkJoint.</summary>
    private void LinkJoint(ref Joint joint, bool mergeIslands)
    {
        ref Body bodyA = ref _bodies.Data[joint.Edge0.BodyId];
        ref Body bodyB = ref _bodies.Data[joint.Edge1.BodyId];

        if (bodyA.SetIndex == SetType.Awake && bodyB.SetIndex >= SetType.FirstSleeping)
        {
            WakeSolverSet(bodyB.SetIndex);
        }
        else if (bodyB.SetIndex == SetType.Awake && bodyA.SetIndex >= SetType.FirstSleeping)
        {
            WakeSolverSet(bodyA.SetIndex);
        }

        int islandIdA = bodyA.IslandId;
        int islandIdB = bodyB.IslandId;

        if (islandIdA == islandIdB)
        {
            // Joint in same island
            AddJointToIsland(islandIdA, ref joint);
            return;
        }

        // Union-find root of islandA
        bool hasA = false;
        if (islandIdA != Constants.NullIndex)
        {
            hasA = true;
            int current = islandIdA;
            while (_islands.Data[current].ParentIsland != Constants.NullIndex)
            {
                ref Island islandA = ref _islands.Data[current];
                int parentId = islandA.ParentIsland;
                ref Island parent = ref _islands.Data[parentId];
                if (parent.ParentIsland != Constants.NullIndex)
                {
                    // path compression
                    islandA.ParentIsland = parent.ParentIsland;
                }

                islandIdA = parentId;
                current = parentId;
            }
        }

        // Union-find root of islandB
        bool hasB = false;
        if (islandIdB != Constants.NullIndex)
        {
            hasB = true;
            int current = islandIdB;
            while (_islands.Data[current].ParentIsland != Constants.NullIndex)
            {
                ref Island islandB = ref _islands.Data[current];
                int parentId = islandB.ParentIsland;
                ref Island parent = ref _islands.Data[parentId];
                if (parent.ParentIsland != Constants.NullIndex)
                {
                    // path compression
                    islandB.ParentIsland = parent.ParentIsland;
                }

                islandIdB = parentId;
                current = parentId;
            }
        }

        // Make island B a child of island A
        if (hasA && hasB && islandIdA != islandIdB)
        {
            _islands.Data[islandIdB].ParentIsland = islandIdA;
        }

        if (hasA)
        {
            AddJointToIsland(islandIdA, ref joint);
        }
        else
        {
            AddJointToIsland(islandIdB, ref joint);
        }

        // Joints need to have islands merged immediately when they are created
        // to keep the island graph valid.
        // However, when a body type is being changed the merge can be deferred until
        // all joints are linked.
        if (mergeIslands)
        {
            MergeAwakeIslands();
        }
    }

    /// <summary>b2UnlinkJoint.</summary>
    private void UnlinkJoint(ref Joint joint)
    {
        int islandId = joint.IslandId;
        ref Island island = ref _islands.Data[islandId];

        if (joint.IslandPrev != Constants.NullIndex)
        {
            ref Joint prevJoint = ref _joints.Data[joint.IslandPrev];
            prevJoint.IslandNext = joint.IslandNext;
        }

        if (joint.IslandNext != Constants.NullIndex)
        {
            ref Joint nextJoint = ref _joints.Data[joint.IslandNext];
            nextJoint.IslandPrev = joint.IslandPrev;
        }

        if (island.HeadJoint == joint.JointId)
        {
            island.HeadJoint = joint.IslandNext;
        }

        if (island.TailJoint == joint.JointId)
        {
            island.TailJoint = joint.IslandPrev;
        }

        island.JointCount -= 1;
        island.ConstraintRemoveCount += 1;

        joint.IslandId = Constants.NullIndex;
        joint.IslandPrev = Constants.NullIndex;
        joint.IslandNext = Constants.NullIndex;
    }

    // Merge an island into its root island.
    private void MergeIsland(ref Island island)
    {
        int rootId = island.ParentIsland;
        ref Island rootIsland = ref _islands.Data[rootId];

        // remap island indices
        int bodyId = island.HeadBody;
        while (bodyId != Constants.NullIndex)
        {
            ref Body body = ref _bodies.Data[bodyId];
            body.IslandId = rootId;
            bodyId = body.IslandNext;
        }

        int contactId = island.HeadContact;
        while (contactId != Constants.NullIndex)
        {
            ref Contact contact = ref _contactList.Data[contactId];
            contact.IslandId = rootId;
            contactId = contact.IslandNext;
        }

        int jointId = island.HeadJoint;
        while (jointId != Constants.NullIndex)
        {
            ref Joint joint = ref _joints.Data[jointId];
            joint.IslandId = rootId;
            jointId = joint.IslandNext;
        }

        // connect body lists
        ref Body tailBody = ref _bodies.Data[rootIsland.TailBody];
        tailBody.IslandNext = island.HeadBody;

        ref Body headBody = ref _bodies.Data[island.HeadBody];
        headBody.IslandPrev = rootIsland.TailBody;

        rootIsland.TailBody = island.TailBody;
        rootIsland.BodyCount += island.BodyCount;

        // connect contact lists
        if (rootIsland.HeadContact == Constants.NullIndex)
        {
            // Root island has no contacts
            rootIsland.HeadContact = island.HeadContact;
            rootIsland.TailContact = island.TailContact;
            rootIsland.ContactCount = island.ContactCount;
        }
        else if (island.HeadContact != Constants.NullIndex)
        {
            // Both islands have contacts
            ref Contact tailContact = ref _contactList.Data[rootIsland.TailContact];
            tailContact.IslandNext = island.HeadContact;

            ref Contact headContact = ref _contactList.Data[island.HeadContact];
            headContact.IslandPrev = rootIsland.TailContact;

            rootIsland.TailContact = island.TailContact;
            rootIsland.ContactCount += island.ContactCount;
        }

        if (rootIsland.HeadJoint == Constants.NullIndex)
        {
            // Root island has no joints
            rootIsland.HeadJoint = island.HeadJoint;
            rootIsland.TailJoint = island.TailJoint;
            rootIsland.JointCount = island.JointCount;
        }
        else if (island.HeadJoint != Constants.NullIndex)
        {
            // Both islands have joints
            ref Joint tailJoint = ref _joints.Data[rootIsland.TailJoint];
            tailJoint.IslandNext = island.HeadJoint;

            ref Joint headJoint = ref _joints.Data[island.HeadJoint];
            headJoint.IslandPrev = rootIsland.TailJoint;

            rootIsland.TailJoint = island.TailJoint;
            rootIsland.JointCount += island.JointCount;
        }

        // Track removed constraints
        rootIsland.ConstraintRemoveCount += island.ConstraintRemoveCount;
    }

    /// <summary>b2MergeAwakeIslands: merge all awake islands that were linked this step into their roots.</summary>
    private void MergeAwakeIslands()
    {
        SolverSet awakeSet = _solverSets[SetType.Awake];
        IslandSim[] islandSims = awakeSet.IslandSims.Data;
        int awakeIslandCount = awakeSet.IslandSims.Count;

        // Step 1: Ensure every child island points to its root island. This avoids merging a child island with
        // a parent island that has already been merged with a grand-parent island.
        for (int i = 0; i < awakeIslandCount; ++i)
        {
            int islandId = islandSims[i].IslandId;

            int rootId = islandId;
            int rootCurrent = islandId;
            while (_islands.Data[rootCurrent].ParentIsland != Constants.NullIndex)
            {
                ref Island r = ref _islands.Data[rootCurrent];
                int parentId = r.ParentIsland;
                ref Island parent = ref _islands.Data[parentId];
                if (parent.ParentIsland != Constants.NullIndex)
                {
                    // path compression
                    r.ParentIsland = parent.ParentIsland;
                }

                rootId = r.ParentIsland;
                rootCurrent = parentId;
            }

            if (rootId != islandId)
            {
                _islands.Data[islandId].ParentIsland = rootId;
            }
        }

        // Step 2: merge every awake island into its parent (which must be a root island)
        // Reverse to support removal from awake array.
        for (int i = awakeIslandCount - 1; i >= 0; --i)
        {
            int islandId = islandSims[i].IslandId;
            ref Island island = ref _islands.Data[islandId];

            if (island.ParentIsland == Constants.NullIndex)
            {
                continue;
            }

            MergeIsland(ref island);

            // this call does a remove swap from the end of the island sim array
            DestroyIsland(islandId);
        }
    }

    /// <summary>b2SplitIsland: split an island because some contacts and/or joints have been removed. This is called during the constraint solve while islands are not being touched.</summary>
    private void SplitIsland(int baseId)
    {
        ref Island baseIsland = ref _islands.Data[baseId];
        int setIndex = baseIsland.SetIndex;

        if (setIndex != SetType.Awake)
        {
            // can only split awake island
            return;
        }

        if (baseIsland.ConstraintRemoveCount == 0)
        {
            // this island doesn't need to be split
            return;
        }

        int bodyCount = baseIsland.BodyCount;

        Body[] bodies = _bodies.Data;

        // No lock is needed because I ensure the allocator is not used while this task is active.
        _splitStack.Resize(bodyCount);
        _splitBodyIds.Resize(bodyCount);
        int[] stack = _splitStack.Data;
        int[] bodyIds = _splitBodyIds.Data;

        // Build array containing all body indices from base island. These
        // serve as seed bodies for the depth first search (DFS).
        int index = 0;
        int nextBody = baseIsland.HeadBody;
        while (nextBody != Constants.NullIndex)
        {
            bodyIds[index++] = nextBody;
            ref Body body = ref bodies[nextBody];

            // Clear visitation mark
            body.IsMarked = false;

            nextBody = body.IslandNext;
        }

        // Clear contact island flags. Only need to consider contacts
        // already in the base island.
        int nextContactId = baseIsland.HeadContact;
        while (nextContactId != Constants.NullIndex)
        {
            ref Contact contact = ref _contactList.Data[nextContactId];
            contact.IsMarked = false;
            nextContactId = contact.IslandNext;
        }

        // Clear joint island flags.
        int nextJoint = baseIsland.HeadJoint;
        while (nextJoint != Constants.NullIndex)
        {
            ref Joint joint = ref _joints.Data[nextJoint];
            joint.IsMarked = false;
            nextJoint = joint.IslandNext;
        }

        // Done with the base split island.
        DestroyIsland(baseId);

        // Each island is found as a depth first search starting from a seed body
        for (int i = 0; i < bodyCount; ++i)
        {
            int seedIndex = bodyIds[i];
            ref Body seed = ref bodies[seedIndex];

            if (seed.IsMarked == true)
            {
                // The body has already been visited
                continue;
            }

            int stackCount = 0;
            stack[stackCount++] = seedIndex;
            seed.IsMarked = true;

            // Create new island
            // No lock needed because only a single island can split per time step. No islands are being used during the constraint
            // solve. However, islands are touched during body finalization.
            int islandId = CreateIsland(setIndex);
            ref Island island = ref _islands.Data[islandId];

            // Perform a depth first search (DFS) on the constraint graph.
            while (stackCount > 0)
            {
                // Grab the next body off the stack and add it to the island.
                int bodyId = stack[--stackCount];
                ref Body body = ref bodies[bodyId];

                // Add body to island
                body.IslandId = islandId;
                if (island.TailBody != Constants.NullIndex)
                {
                    bodies[island.TailBody].IslandNext = bodyId;
                }

                body.IslandPrev = island.TailBody;
                body.IslandNext = Constants.NullIndex;
                island.TailBody = bodyId;

                if (island.HeadBody == Constants.NullIndex)
                {
                    island.HeadBody = bodyId;
                }

                island.BodyCount += 1;

                // Search all contacts connected to this body.
                int contactKey = body.HeadContactKey;
                while (contactKey != Constants.NullIndex)
                {
                    int contactId = contactKey >> 1;
                    int edgeIndex = contactKey & 1;

                    ref Contact contact = ref _contactList.Data[contactId];

                    // Next key
                    contactKey = contact.Edge(edgeIndex).NextKey;

                    // Has this contact already been added to this island?
                    if (contact.IsMarked)
                    {
                        continue;
                    }

                    // Is this contact enabled and touching?
                    if ((contact.Flags & ContactFlags.Touching) == 0)
                    {
                        continue;
                    }

                    contact.IsMarked = true;

                    int otherEdgeIndex = edgeIndex ^ 1;
                    int otherBodyId = contact.Edge(otherEdgeIndex).BodyId;
                    ref Body otherBody = ref bodies[otherBodyId];

                    // Maybe add other body to stack
                    if (otherBody.IsMarked == false && otherBody.SetIndex != SetType.Static)
                    {
                        stack[stackCount++] = otherBodyId;
                        otherBody.IsMarked = true;
                    }

                    // Add contact to island
                    contact.IslandId = islandId;
                    if (island.TailContact != Constants.NullIndex)
                    {
                        ref Contact tailContact = ref _contactList.Data[island.TailContact];
                        tailContact.IslandNext = contactId;
                    }

                    contact.IslandPrev = island.TailContact;
                    contact.IslandNext = Constants.NullIndex;
                    island.TailContact = contactId;

                    if (island.HeadContact == Constants.NullIndex)
                    {
                        island.HeadContact = contactId;
                    }

                    island.ContactCount += 1;
                }

                // Search all joints connect to this body.
                int jointKey = body.HeadJointKey;
                while (jointKey != Constants.NullIndex)
                {
                    int jointId = jointKey >> 1;
                    int edgeIndex = jointKey & 1;

                    ref Joint joint = ref _joints.Data[jointId];

                    // Next key
                    jointKey = joint.Edge(edgeIndex).NextKey;

                    // Has this joint already been added to this island?
                    if (joint.IsMarked)
                    {
                        continue;
                    }

                    joint.IsMarked = true;

                    int otherEdgeIndex = edgeIndex ^ 1;
                    int otherBodyId = joint.Edge(otherEdgeIndex).BodyId;
                    ref Body otherBody = ref bodies[otherBodyId];

                    // Don't simulate joints connected to disabled bodies.
                    if (otherBody.SetIndex == SetType.Disabled)
                    {
                        continue;
                    }

                    // Maybe add other body to stack
                    if (otherBody.IsMarked == false && otherBody.SetIndex == SetType.Awake)
                    {
                        stack[stackCount++] = otherBodyId;
                        otherBody.IsMarked = true;
                    }

                    // Add joint to island
                    joint.IslandId = islandId;
                    if (island.TailJoint != Constants.NullIndex)
                    {
                        ref Joint tailJoint = ref _joints.Data[island.TailJoint];
                        tailJoint.IslandNext = jointId;
                    }

                    joint.IslandPrev = island.TailJoint;
                    joint.IslandNext = Constants.NullIndex;
                    island.TailJoint = jointId;

                    if (island.HeadJoint == Constants.NullIndex)
                    {
                        island.HeadJoint = jointId;
                    }

                    island.JointCount += 1;
                }
            }
        }
    }
}
