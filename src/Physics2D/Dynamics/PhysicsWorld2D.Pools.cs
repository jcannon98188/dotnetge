// The pools of the world and how they are sized. Box2D grows every array by half when it fills up (and the hash sets and the solver's constraint arrays by doubling), which is right for a world of
// unknown size and shows up in a game as a step that allocates and, once the arrays are large, a collection: the 4,000 body frame bench had a frame that allocated 2.4 MiB. A host that knows how many
// bodies, shapes and joints it is about to create can say so with Reserve, and the pools are sized for the contacts those bodies make as well, so a step after warm-up never grows one.

using System;
using System.Collections.Generic;
using DotNetGE.Physics;

namespace DotNetGE.Physics2D;

/// <summary>One pool of the world: what it holds and what it has room for (the diagnostic <see cref="PhysicsWorld2D.PoolSnapshot"/> lists them).</summary>
internal readonly record struct PoolStat2D(string Name, int Count, int Capacity);

internal sealed partial class PhysicsWorld2D
{
    /// <summary>
    /// Contacts the world makes room for per body: the Contacts of a body are the pairs whose fat Aabb (the Aabb grown by the margin) overlaps, so they outnumber the touching ones. A grid of boxes and
    /// circles that falls into a pile peaks at about this many per body (the frame bench scene measured under it, see docs/engine/performance.md); a world that needs more grows its pools once.
    /// </summary>
    public const int ContactsPerBody = 4;

    /// <summary>
    /// Touching contacts each graph colour makes room for, per 100 bodies. The constraint graph hands a contact the lowest colour that is free at both its bodies, so the first colours fill up and the
    /// later ones thin out: the 4,000 body pile peaked at 45, 46, 35, 33, 28, 18, 7, 1 and 0 per 100 bodies (colours 0 to 8), and these are about a third more in the middle and twice as much at the
    /// tail. A colour past the table, or a world that outgrows a row, grows by half once.
    /// </summary>
    private static readonly int[] ColorContactsPer100Bodies = { 60, 60, 50, 45, 40, 25, 12, 5, 2 };

    /// <summary>Non-touching contacts of the awake set (pairs whose fat Aabbs overlap, not yet touching) per body: the pile peaked at 1.13.</summary>
    private const int AwakeContactsPer100Bodies = 200;

    /// <summary>
    /// Sizes the pools for a world of <paramref name="bodies"/> bodies, <paramref name="shapes"/> shapes and <paramref name="joints"/> joints in all (the live totals, not the ones still to create), with
    /// <see cref="ContactsPerBody"/> contacts per body. It never shrinks a pool, never changes what a pool holds and never changes the order anything is handed out in, so a world that is reserved steps
    /// bit for bit like one that is not. The step profile and the pool capacities are the only things that tell them apart.
    /// </summary>
    public void Reserve(int bodies, int shapes, int joints)
    {
        int contacts = ContactsPerBody * bodies;

        _bodies.Reserve(bodies);
        _shapes.Reserve(shapes);
        _joints.Reserve(joints);
        _contactList.Reserve(contacts);
        _islands.Reserve(bodies);
        _bodyIdPool.Reserve(bodies);
        _shapeIdPool.Reserve(shapes);
        _jointIdPool.Reserve(joints);
        _contactIdPool.Reserve(contacts);
        _islandIdPool.Reserve(bodies);

        SolverSet awake = _solverSets[SetType.Awake];
        awake.BodySims.Reserve(bodies);
        awake.BodyStates.Reserve(bodies);
        awake.IslandSims.Reserve(bodies);
        awake.JointSims.Reserve(joints);
        awake.ContactSims.Reserve((int)((long)bodies * AwakeContactsPer100Bodies / 100));

        int wide = GraphColorCount;
        for (int i = 0; i < OverflowIndex; ++i)
        {
            GraphColor color = _colors[i];
            color.BodySet.Reserve(bodies);
            int colorContacts = i < ColorContactsPer100Bodies.Length ? (int)((long)bodies * ColorContactsPer100Bodies[i] / 100) : 0;
            color.ContactSims.Reserve(colorContacts);

            // A joint takes the lowest colour that is free at both its bodies, as a contact does; a chain alternates the first two, and the next two take what the branching leaves.
            color.JointSims.Reserve(i < 2 ? joints : i < 4 ? joints / 2 : 0);
            wide += (colorContacts + WideContactKernels.Lanes - 1) / WideContactKernels.Lanes;
        }

        _colors[OverflowIndex].BodySet.Reserve(bodies);

        _broadPhase.Trees[(int)BodyType.Dynamic].Reserve(shapes);
        _broadPhase.MoveSet.Reserve(shapes);
        _broadPhase.MoveArray.Reserve(shapes);
        _broadPhase.PairSet.Reserve(contacts);
        _movePairs.Reserve(contacts);
        _moveHeads.Reserve(shapes);

        _splitStack.Reserve(bodies);
        _splitBodyIds.Reserve(bodies);
        _enlargedSimBitSet.Reserve(bodies);
        _awakeIslandBitSet.Reserve(bodies);
        _contactStateBitSet.Reserve(contacts);

        if (_wideConstraints.Length < wide)
        {
            _wideConstraints = new WideContactConstraint[wide];
        }
    }

    /// <summary>The pools of the world with what they hold and what they have room for: a diagnostic, and the evidence that a step after warm-up grew none of them.</summary>
    public List<PoolStat2D> PoolSnapshot()
    {
        var pools = new List<PoolStat2D>();
        void Add(string name, int count, int capacity) => pools.Add(new PoolStat2D(name, count, capacity));

        Add("bodies", _bodies.Count, _bodies.Capacity);
        Add("shapes", _shapes.Count, _shapes.Capacity);
        Add("contacts", _contactList.Count, _contactList.Capacity);
        Add("joints", _joints.Count, _joints.Capacity);
        Add("islands", _islands.Count, _islands.Capacity);
        Add("bodyIds.free", _bodyIdPool.FreeCount, _bodyIdPool.FreeCapacity);
        Add("shapeIds.free", _shapeIdPool.FreeCount, _shapeIdPool.FreeCapacity);
        Add("contactIds.free", _contactIdPool.FreeCount, _contactIdPool.FreeCapacity);
        Add("jointIds.free", _jointIdPool.FreeCount, _jointIdPool.FreeCapacity);
        Add("islandIds.free", _islandIdPool.FreeCount, _islandIdPool.FreeCapacity);

        SolverSet awake = _solverSets[SetType.Awake];
        Add("awake.bodySims", awake.BodySims.Count, awake.BodySims.Capacity);
        Add("awake.bodyStates", awake.BodyStates.Count, awake.BodyStates.Capacity);
        Add("awake.islandSims", awake.IslandSims.Count, awake.IslandSims.Capacity);
        Add("awake.jointSims", awake.JointSims.Count, awake.JointSims.Capacity);
        Add("awake.contactSims", awake.ContactSims.Count, awake.ContactSims.Capacity);
        SolverSet fixedSet = _solverSets[SetType.Static];
        Add("static.bodySims", fixedSet.BodySims.Count, fixedSet.BodySims.Capacity);

        for (int i = 0; i < GraphColorCount; ++i)
        {
            GraphColor color = _colors[i];
            Add($"color{i}.bodySet", color.BodySet.BlockCount * 64, color.BodySet.Capacity);
            Add($"color{i}.contactSims", color.ContactSims.Count, color.ContactSims.Capacity);
            Add($"color{i}.jointSims", color.JointSims.Count, color.JointSims.Capacity);
        }

        for (int i = 0; i < _broadPhase.Trees.Length; ++i)
        {
            DynamicTree tree = _broadPhase.Trees[i];
            Add($"tree{i}.nodes", tree.NodeCount, tree.NodeCapacity);
            Add($"tree{i}.rebuild", tree.ProxyCount, tree.RebuildCapacity);
        }

        Add("moveSet", _broadPhase.MoveSet.Count, _broadPhase.MoveSet.Capacity / 2);
        Add("moveArray", _broadPhase.MoveArray.Count, _broadPhase.MoveArray.Capacity);
        Add("pairSet", _broadPhase.PairSet.Count, _broadPhase.PairSet.Capacity / 2);
        Add("movePairs", _movePairs.Count, _movePairs.Capacity);
        Add("moveHeads", _moveHeads.Count, _moveHeads.Capacity);
        Add("splitStack", _splitStack.Count, _splitStack.Capacity);
        Add("splitBodyIds", _splitBodyIds.Count, _splitBodyIds.Capacity);
        Add("enlargedSimBits", _enlargedSimBitSet.BlockCount * 64, _enlargedSimBitSet.Capacity);
        Add("awakeIslandBits", _awakeIslandBitSet.BlockCount * 64, _awakeIslandBitSet.Capacity);
        Add("contactStateBits", _contactStateBitSet.BlockCount * 64, _contactStateBitSet.Capacity);
        Add("bulletBodies", _bulletBodies.Count, _bulletBodies.Capacity);
        Add("wideConstraints", 0, _wideConstraints.Length);
        Add("overflowConstraints", 0, _overflowConstraints.Length);
        Add("events", _events.Count, _events.Capacity);
        Add("contactInfos", _contactInfos.Count, _contactInfos.Capacity);
        return pools;
    }
}
