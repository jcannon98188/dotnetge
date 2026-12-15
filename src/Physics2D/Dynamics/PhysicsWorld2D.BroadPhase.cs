// Derived from Box2D v3.1.1 (https://github.com/erincatto/box2d), Copyright (c) 2023 Erin Catto, MIT licence (see Box2D-LICENSE.txt).
// Port of broad_phase.c / broad_phase.h: three trees by body type, the move buffer and the pair set. The pair search is single threaded.

using DotNetGE.Physics;

namespace DotNetGE.Physics2D;

/// <summary>The broad phase (b2BroadPhase): one dynamic tree per body type plus the buffered moves and the existing pairs.</summary>
internal sealed class BroadPhase
{
    public readonly DynamicTree[] Trees = { DynamicTree.Create(), DynamicTree.Create(), DynamicTree.Create() };
    public readonly U64Set MoveSet = new(16);
    public readonly IntList MoveArray = new(16);
    public readonly U64Set PairSet = new(32);

    public static int ProxyType(int key) => key & 3;

    public static int ProxyId(int key) => key >> 2;

    public static int ProxyKey(int id, int type) => (id << 2) | type;

    public static ulong ShapePairKey(int k1, int k2) => k1 < k2 ? ((ulong)k1 << 32) | (uint)k2 : ((ulong)k2 << 32) | (uint)k1;

    /// <summary>b2BufferMove.</summary>
    public void BufferMove(int queryProxy)
    {
        // Adding 1 because 0 is the sentinel
        bool alreadyAdded = MoveSet.Add((ulong)(queryProxy + 1));
        if (alreadyAdded == false)
        {
            MoveArray.Push(queryProxy);
        }
    }

    private void UnBufferMove(int proxyKey)
    {
        bool found = MoveSet.Remove((ulong)(proxyKey + 1));
        if (found)
        {
            // Purge from move buffer. Linear search.
            int count = MoveArray.Count;
            for (int i = 0; i < count; ++i)
            {
                if (MoveArray.Data[i] == proxyKey)
                {
                    MoveArray.RemoveSwap(i);
                    break;
                }
            }
        }
    }

    public int CreateProxy(BodyType proxyType, Aabb aabb, ulong categoryBits, int shapeIndex, bool forcePairCreation)
    {
        int proxyId = Trees[(int)proxyType].CreateProxy(aabb, categoryBits, (ulong)shapeIndex);
        int proxyKey = ProxyKey(proxyId, (int)proxyType);
        if (proxyType != BodyType.Static || forcePairCreation)
        {
            BufferMove(proxyKey);
        }

        return proxyKey;
    }

    public void DestroyProxy(int proxyKey)
    {
        UnBufferMove(proxyKey);
        Trees[ProxyType(proxyKey)].DestroyProxy(ProxyId(proxyKey));
    }

    public void MoveProxy(int proxyKey, Aabb aabb)
    {
        Trees[ProxyType(proxyKey)].MoveProxy(ProxyId(proxyKey), aabb);
        BufferMove(proxyKey);
    }

    public void EnlargeProxy(int proxyKey, Aabb aabb)
    {
        Trees[ProxyType(proxyKey)].EnlargeProxy(ProxyId(proxyKey), aabb);
        BufferMove(proxyKey);
    }

    public void RebuildTrees()
    {
        Trees[(int)BodyType.Dynamic].Rebuild(false);
        Trees[(int)BodyType.Kinematic].Rebuild(false);
    }

    public int GetShapeIndex(int proxyKey) => (int)Trees[ProxyType(proxyKey)].GetUserData(ProxyId(proxyKey));
}

internal sealed partial class PhysicsWorld2D
{
    // The pairs found by the move buffer queries. Each move has a linked list of pairs (the newest pair first, as b2PairQueryCallback prepends).
    private struct MovePair
    {
        public int ShapeIdA;
        public int ShapeIdB;
        public int Next;
    }

    private readonly StructList<MovePair> _movePairs = new(64);
    private readonly IntList _moveHeads = new(64);

    private struct PairQuery : ITreeQueryCallback
    {
        public PhysicsWorld2D World;
        public int QueryTreeType;
        public int QueryProxyKey;
        public int QueryShapeIndex;
        public int MoveIndex;

        public bool Callback(int proxyId, ulong userData)
        {
            int shapeId = (int)userData;
            PhysicsWorld2D world = World;
            BroadPhase broadPhase = world._broadPhase;

            int proxyKey = BroadPhase.ProxyKey(proxyId, QueryTreeType);
            int queryProxyKey = QueryProxyKey;

            // A proxy cannot form a pair with itself.
            if (proxyKey == queryProxyKey)
            {
                return true;
            }

            int treeType = QueryTreeType;
            int queryProxyType = BroadPhase.ProxyType(queryProxyKey);

            // De-duplication: it is important to prevent duplicate contacts from being created. Ideally I can prevent duplicates
            // early, in the tree query. This is not possible because of the order of the queries.
            if (queryProxyType == (int)BodyType.Dynamic)
            {
                if (treeType == (int)BodyType.Dynamic && proxyKey < queryProxyKey)
                {
                    bool moved = broadPhase.MoveSet.Contains((ulong)(proxyKey + 1));
                    if (moved)
                    {
                        // Both proxies are moving. Avoid duplicate pairs.
                        return true;
                    }
                }
            }
            else
            {
                bool moved = broadPhase.MoveSet.Contains((ulong)(proxyKey + 1));
                if (moved)
                {
                    // Both proxies are moving. Avoid duplicate pairs.
                    return true;
                }
            }

            ulong pairKey = BroadPhase.ShapePairKey(shapeId, QueryShapeIndex);
            if (broadPhase.PairSet.Contains(pairKey))
            {
                // contact exists
                return true;
            }

            int shapeIdA;
            int shapeIdB;
            if (proxyKey < queryProxyKey)
            {
                shapeIdA = shapeId;
                shapeIdB = QueryShapeIndex;
            }
            else
            {
                shapeIdA = QueryShapeIndex;
                shapeIdB = shapeId;
            }

            ref Shape shapeA = ref world._shapes.Data[shapeIdA];
            ref Shape shapeB = ref world._shapes.Data[shapeIdB];

            // Are sensor events enabled on the other shape? Sensors don't collide with anything.
            int bodyIdA = shapeA.BodyId;
            int bodyIdB = shapeB.BodyId;

            // Are the shapes on the same body?
            if (bodyIdA == bodyIdB)
            {
                return true;
            }

            // Sensors are handled elsewhere
            if (shapeA.SensorIndex != Constants.NullIndex || shapeB.SensorIndex != Constants.NullIndex)
            {
                return true;
            }

            if (Filter.ShouldShapesCollide(in shapeA.Filter, in shapeB.Filter) == false)
            {
                return true;
            }

            // Does a joint override collision? Is at least one body dynamic?
            ref Body bodyA = ref world._bodies.Data[bodyIdA];
            ref Body bodyB = ref world._bodies.Data[bodyIdB];
            if (world.ShouldBodiesCollide(in bodyA, in bodyB) == false)
            {
                return true;
            }

            // Prepend to the list of this move.
            int pairIndex = world._movePairs.Add();
            ref MovePair pair = ref world._movePairs.Data[pairIndex];
            pair.ShapeIdA = shapeIdA;
            pair.ShapeIdB = shapeIdB;
            pair.Next = world._moveHeads.Data[MoveIndex];
            world._moveHeads.Data[MoveIndex] = pairIndex;
            return true;
        }
    }

    /// <summary>b2UpdateBroadPhasePairs: find the new pairs of the buffered moves and create their contacts.</summary>
    private void UpdateBroadPhasePairs()
    {
        BroadPhase bp = _broadPhase;
        int moveCount = bp.MoveArray.Count;
        if (moveCount == 0)
        {
            return;
        }

        _movePairs.Clear();
        _moveHeads.Resize(moveCount);

        var query = new PairQuery { World = this };
        for (int i = 0; i < moveCount; ++i)
        {
            _moveHeads.Data[i] = Constants.NullIndex;
            int proxyKey = bp.MoveArray.Data[i];
            if (proxyKey == Constants.NullIndex)
            {
                // proxy was destroyed after it moved
                continue;
            }

            int proxyType = BroadPhase.ProxyType(proxyKey);
            int proxyId = BroadPhase.ProxyId(proxyKey);
            query.QueryProxyKey = proxyKey;
            query.MoveIndex = i;

            DynamicTree baseTree = bp.Trees[proxyType];

            // We have to query the tree with the fat AABB so that
            // we don't fail to create a contact that may touch later.
            Aabb fatAabb = baseTree.GetAabb(proxyId);
            query.QueryShapeIndex = (int)baseTree.GetUserData(proxyId);

            // Query trees. Only dynamic proxies collide with kinematic and static proxies.
            // Using B2_DEFAULT_MASK_BITS so that b2Filter::groupIndex works.
            if (proxyType == (int)BodyType.Dynamic)
            {
                // consider using bits = groupIndex > 0 ? B2_DEFAULT_MASK_BITS : maskBits
                query.QueryTreeType = (int)BodyType.Kinematic;
                bp.Trees[(int)BodyType.Kinematic].Query(fatAabb, Constants.DefaultMaskBits, ref query);

                query.QueryTreeType = (int)BodyType.Static;
                bp.Trees[(int)BodyType.Static].Query(fatAabb, Constants.DefaultMaskBits, ref query);
            }

            // All proxies collide with dynamic proxies
            query.QueryTreeType = (int)BodyType.Dynamic;
            bp.Trees[(int)BodyType.Dynamic].Query(fatAabb, Constants.DefaultMaskBits, ref query);
        }

        // Create contacts in deterministic order
        for (int i = 0; i < moveCount; ++i)
        {
            int pairIndex = _moveHeads.Data[i];
            while (pairIndex != Constants.NullIndex)
            {
                MovePair pair = _movePairs.Data[pairIndex];
                CreateContact(pair.ShapeIdA, pair.ShapeIdB);
                pairIndex = pair.Next;
            }
        }

        // Reset move buffer
        bp.MoveArray.Clear();
        bp.MoveSet.Clear();
    }
}
