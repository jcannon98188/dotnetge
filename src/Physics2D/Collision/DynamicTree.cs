// Derived from Box2D v3.1.1 (https://github.com/erincatto/box2d), Copyright (c) 2023 Erin Catto, MIT licence (see Box2D-LICENSE.txt).
// Port of src/dynamic_tree.c: a dynamic AABB tree (a bounding volume hierarchy) for the broad phase.

using System;
using System.Runtime.CompilerServices;

namespace DotNetGE.Physics2D;

/// <summary>Performance results returned by dynamic tree queries (b2TreeStats).</summary>
internal struct TreeStats
{
    /// <summary>Number of nodes visited during the query (Box2D documents this as internal nodes).</summary>
    public int NodeVisits;

    /// <summary>Number of leaf nodes visited during the query.</summary>
    public int LeafVisits;
}

/// <summary>Receives the proxies found by <see cref="DynamicTree.Query{TCallback}"/>. Return false to stop the query.</summary>
internal interface ITreeQueryCallback
{
    bool Callback(int proxyId, ulong userData);
}

/// <summary>
/// Receives clipped ray cast input for a proxy (b2TreeRayCastCallbackFcn). Return 0 to terminate the ray cast, a value less than the input's
/// maximum fraction to clip the ray, the maximum fraction to continue without clipping, or -1 to skip this proxy.
/// </summary>
internal interface ITreeRayCastCallback
{
    float Callback(in RayCastInput input, int proxyId, ulong userData);
}

/// <summary>Receives clipped shape cast input for a proxy (b2TreeShapeCastCallbackFcn), with the same return convention as the ray cast callback.</summary>
internal interface ITreeShapeCastCallback
{
    float Callback(in ShapeCastInput input, int proxyId, ulong userData);
}

/// <summary>
/// A dynamic AABB tree (b2DynamicTree). Proxies are leaves identified by an int node id. Nodes live in a managed array that grows by half;
/// the algorithms (insertion heuristic with rotations, enlarged flags, median split rebuild) are Box2D's.
/// </summary>
internal sealed class DynamicTree
{
    private const int StackSize = 1024;

    private const ushort AllocatedNode = 0x0001;
    private const ushort EnlargedNode = 0x0002;
    private const ushort LeafNode = 0x0004;

    /// <summary>A node in the dynamic tree (b2TreeNode). Box2D overlays the children with the user data and the parent with the free list link.</summary>
    private struct TreeNode
    {
        public Aabb Aabb;
        public ulong CategoryBits;
        public int Child1;
        public int Child2;
        public ulong UserData;

        /// <summary>The node parent index (allocated node) or the free list next index (free node).</summary>
        public int Parent;

        public ushort Height;
        public ushort Flags;
    }

    private static TreeNode DefaultTreeNode() => new()
    {
        Aabb = default,
        CategoryBits = Constants.DefaultCategoryBits,
        Child1 = Constants.NullIndex,
        Child2 = Constants.NullIndex,
        UserData = ulong.MaxValue,
        Parent = Constants.NullIndex,
        Height = 0,
        Flags = AllocatedNode,
    };

    private TreeNode[] _nodes;
    private int _root;
    private int _nodeCount;
    private int _nodeCapacity;
    private int _freeList;
    private int _proxyCount;

    // Rebuild scratch space
    private int[] _leafIndices = Array.Empty<int>();
    private Vec2[] _leafCenters = Array.Empty<Vec2>();
    private int _rebuildCapacity;

    /// <summary>Constructing the tree initializes the node pool (b2DynamicTree_Create).</summary>
    public DynamicTree()
    {
        _root = Constants.NullIndex;

        _nodeCapacity = 16;
        _nodeCount = 0;
        _nodes = new TreeNode[_nodeCapacity];

        // Build a linked list for the free list.
        for (int i = 0; i < _nodeCapacity - 1; ++i)
        {
            _nodes[i].Parent = i + 1;
        }

        _nodes[_nodeCapacity - 1].Parent = Constants.NullIndex;
        _freeList = 0;

        _proxyCount = 0;
        _rebuildCapacity = 0;
    }

    /// <summary>Create an empty tree (b2DynamicTree_Create).</summary>
    public static DynamicTree Create() => new();

    /// <summary>Release the node pool and rebuild scratch space (b2DynamicTree_Destroy). The tree is empty and unusable afterwards.</summary>
    public void Destroy()
    {
        _nodes = Array.Empty<TreeNode>();
        _leafIndices = Array.Empty<int>();
        _leafCenters = Array.Empty<Vec2>();
        _root = Constants.NullIndex;
        _nodeCount = 0;
        _nodeCapacity = 0;
        _freeList = Constants.NullIndex;
        _proxyCount = 0;
        _rebuildCapacity = 0;
    }

    /// <summary>The number of proxies created (b2DynamicTree_GetProxyCount).</summary>
    public int ProxyCount => _proxyCount;

    /// <summary>The root node index, or <see cref="Constants.NullIndex"/> when empty.</summary>
    public int Root => _root;

    /// <summary>The number of allocated nodes (leaves and internal nodes).</summary>
    public int NodeCount => _nodeCount;

    /// <summary>The size of the node pool.</summary>
    public int NodeCapacity => _nodeCapacity;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static ushort MaxUInt16(ushort a, ushort b) => a > b ? a : b;

    /// <summary>The size of the rebuild scratch space, in proxies.</summary>
    public int RebuildCapacity => _rebuildCapacity;

    /// <summary>
    /// Sizes the node pool and the rebuild scratch space for <paramref name="proxyCount"/> proxies, so inserting them and rebuilding never reallocate. The new nodes join the free list after the ones
    /// already on it, which is the order an incremental growth would have handed them out in: node indices, and so proxy ids, come out the same.
    /// </summary>
    public void Reserve(int proxyCount)
    {
        int wanted = (2 * proxyCount) + 1;
        if (wanted > _nodeCapacity)
        {
            var newNodes = new TreeNode[wanted];
            Array.Copy(_nodes, newNodes, _nodeCapacity);
            _nodes = newNodes;

            // The new range goes on the end of the free chain.
            if (_freeList == Constants.NullIndex)
            {
                _freeList = _nodeCapacity;
            }
            else
            {
                int tail = _freeList;
                while (_nodes[tail].Parent != Constants.NullIndex)
                {
                    tail = _nodes[tail].Parent;
                }

                _nodes[tail].Parent = _nodeCapacity;
            }

            for (int i = _nodeCapacity; i < wanted - 1; ++i)
            {
                _nodes[i].Parent = i + 1;
            }

            _nodes[wanted - 1].Parent = Constants.NullIndex;
            _nodeCapacity = wanted;
        }

        int rebuild = proxyCount + (proxyCount / 2);
        if (rebuild > _rebuildCapacity)
        {
            _leafIndices = new int[rebuild];
            _leafCenters = new Vec2[rebuild];
            _rebuildCapacity = rebuild;
        }
    }

    // Allocate a node from the pool. Grow the pool if necessary.
    private int AllocateNode()
    {
        // Expand the node pool as needed.
        if (_freeList == Constants.NullIndex)
        {
            // The free list is empty. Rebuild a bigger pool.
            int oldCapacity = _nodeCapacity;
            _nodeCapacity += oldCapacity >> 1;
            var newNodes = new TreeNode[_nodeCapacity];
            Array.Copy(_nodes, newNodes, _nodeCount);
            _nodes = newNodes;

            // Build a linked list for the free list. The parent pointer becomes the "next" pointer.
            for (int i = _nodeCount; i < _nodeCapacity - 1; ++i)
            {
                _nodes[i].Parent = i + 1;
            }

            _nodes[_nodeCapacity - 1].Parent = Constants.NullIndex;
            _freeList = _nodeCount;
        }

        // Peel a node off the free list.
        int nodeIndex = _freeList;
        _freeList = _nodes[nodeIndex].Parent;
        _nodes[nodeIndex] = DefaultTreeNode();
        ++_nodeCount;
        return nodeIndex;
    }

    // Return a node to the pool.
    private void FreeNode(int nodeId)
    {
        _nodes[nodeId].Parent = _freeList;
        _nodes[nodeId].Flags = 0;
        _freeList = nodeId;
        --_nodeCount;
    }

    // Greedy algorithm for sibling selection using the SAH
    // We have three nodes A-(B,C) and want to add a leaf D, there are three choices.
    // 1: make a new parent for A and D : E-(A-(B,C), D)
    // 2: associate D with B
    //   a: B is a leaf : A-(E-(B,D), C)
    //   b: B is an internal node: A-(B{D},C)
    // 3: associate D with C
    //   a: C is a leaf : A-(B, E-(C,D))
    //   b: C is an internal node: A-(B, C{D})
    // All of these have a clear cost except when B or C is an internal node. Hence we need to be greedy.

    // The cost for cases 1, 2a, and 3a can be computed using the sibling cost formula.
    // cost of sibling H = area(union(H, D)) + increased area of ancestors

    // Suppose B (or C) is an internal node, then the lowest cost would be one of two cases:
    // case1: D becomes a sibling of B
    // case2: D becomes a descendant of B along with a new internal node of area(D).
    private int FindBestSibling(Aabb boxD)
    {
        Vec2 centerD = MathFunctions.AabbCenter(boxD);
        float areaD = MathFunctions.Perimeter(boxD);

        TreeNode[] nodes = _nodes;
        int rootIndex = _root;

        Aabb rootBox = nodes[rootIndex].Aabb;

        // Area of current node
        float areaBase = MathFunctions.Perimeter(rootBox);

        // Area of inflated node
        float directCost = MathFunctions.Perimeter(MathFunctions.AabbUnion(rootBox, boxD));
        float inheritedCost = 0.0f;

        int bestSibling = rootIndex;
        float bestCost = directCost;

        // Descend the tree from root, following a single greedy path.
        int index = rootIndex;
        while (nodes[index].Height > 0)
        {
            int child1 = nodes[index].Child1;
            int child2 = nodes[index].Child2;

            // Cost of creating a new parent for this node and the new leaf
            float cost = directCost + inheritedCost;

            // Sometimes there are multiple identical costs within tolerance.
            // This breaks the ties using the centroid distance.
            if (cost < bestCost)
            {
                bestSibling = index;
                bestCost = cost;
            }

            // Inheritance cost seen by children
            inheritedCost += directCost - areaBase;

            bool leaf1 = nodes[child1].Height == 0;
            bool leaf2 = nodes[child2].Height == 0;

            // Cost of descending into child 1
            float lowerCost1 = Constants.FltMax;
            Aabb box1 = nodes[child1].Aabb;
            float directCost1 = MathFunctions.Perimeter(MathFunctions.AabbUnion(box1, boxD));
            float area1 = 0.0f;
            if (leaf1)
            {
                // Child 1 is a leaf
                // Cost of creating new node and increasing area of node P
                float cost1 = directCost1 + inheritedCost;

                // Need this here due to while condition above
                if (cost1 < bestCost)
                {
                    bestSibling = child1;
                    bestCost = cost1;
                }
            }
            else
            {
                // Child 1 is an internal node
                area1 = MathFunctions.Perimeter(box1);

                // Lower bound cost of inserting under child 1. The minimum accounts for two possibilities:
                // 1. Child1 could be the sibling with cost1 = inheritedCost + directCost1
                // 2. A descendent of child1 could be the sibling with the lower bound cost of
                //       cost1 = inheritedCost + (directCost1 - area1) + areaD
                // This minimum here leads to the minimum of these two costs.
                lowerCost1 = inheritedCost + directCost1 + MathFunctions.MinFloat(areaD - area1, 0.0f);
            }

            // Cost of descending into child 2
            float lowerCost2 = Constants.FltMax;
            Aabb box2 = nodes[child2].Aabb;
            float directCost2 = MathFunctions.Perimeter(MathFunctions.AabbUnion(box2, boxD));
            float area2 = 0.0f;
            if (leaf2)
            {
                float cost2 = directCost2 + inheritedCost;

                if (cost2 < bestCost)
                {
                    bestSibling = child2;
                    bestCost = cost2;
                }
            }
            else
            {
                area2 = MathFunctions.Perimeter(box2);
                lowerCost2 = inheritedCost + directCost2 + MathFunctions.MinFloat(areaD - area2, 0.0f);
            }

            if (leaf1 && leaf2)
            {
                break;
            }

            // Can the cost possibly be decreased?
            if (bestCost <= lowerCost1 && bestCost <= lowerCost2)
            {
                break;
            }

            if (lowerCost1 == lowerCost2 && leaf1 == false)
            {
                // No clear choice based on lower bound surface area. This can happen when both
                // children fully contain D. Fall back to node distance.
                Vec2 d1 = MathFunctions.Sub(MathFunctions.AabbCenter(box1), centerD);
                Vec2 d2 = MathFunctions.Sub(MathFunctions.AabbCenter(box2), centerD);
                lowerCost1 = MathFunctions.LengthSquared(d1);
                lowerCost2 = MathFunctions.LengthSquared(d2);
            }

            // Descend
            if (lowerCost1 < lowerCost2 && leaf1 == false)
            {
                index = child1;
                areaBase = area1;
                directCost = directCost1;
            }
            else
            {
                index = child2;
                areaBase = area2;
                directCost = directCost2;
            }
        }

        return bestSibling;
    }

    private enum RotateType
    {
        None,
        BF,
        BG,
        CD,
        CE,
    }

    // Perform a left or right rotation if node A is imbalanced.
    private void RotateNodes(int iA)
    {
        TreeNode[] nodes = _nodes;

        ref TreeNode a = ref nodes[iA];
        if (a.Height < 2)
        {
            return;
        }

        int iB = a.Child1;
        int iC = a.Child2;

        ref TreeNode b = ref nodes[iB];
        ref TreeNode c = ref nodes[iC];

        if (b.Height == 0)
        {
            // B is a leaf and C is internal
            int iF = c.Child1;
            int iG = c.Child2;
            ref TreeNode f = ref nodes[iF];
            ref TreeNode g = ref nodes[iG];

            // Base cost
            float costBase = MathFunctions.Perimeter(c.Aabb);

            // Cost of swapping B and F
            Aabb aabbBG = MathFunctions.AabbUnion(b.Aabb, g.Aabb);
            float costBF = MathFunctions.Perimeter(aabbBG);

            // Cost of swapping B and G
            Aabb aabbBF = MathFunctions.AabbUnion(b.Aabb, f.Aabb);
            float costBG = MathFunctions.Perimeter(aabbBF);

            if (costBase < costBF && costBase < costBG)
            {
                // Rotation does not improve cost
                return;
            }

            if (costBF < costBG)
            {
                // Swap B and F
                a.Child1 = iF;
                c.Child1 = iB;

                b.Parent = iC;
                f.Parent = iA;

                c.Aabb = aabbBG;

                c.Height = (ushort)(1 + MaxUInt16(b.Height, g.Height));
                a.Height = (ushort)(1 + MaxUInt16(c.Height, f.Height));
                c.CategoryBits = b.CategoryBits | g.CategoryBits;
                a.CategoryBits = c.CategoryBits | f.CategoryBits;
                c.Flags |= (ushort)((b.Flags | g.Flags) & EnlargedNode);
                a.Flags |= (ushort)((c.Flags | f.Flags) & EnlargedNode);
            }
            else
            {
                // Swap B and G
                a.Child1 = iG;
                c.Child2 = iB;

                b.Parent = iC;
                g.Parent = iA;

                c.Aabb = aabbBF;

                c.Height = (ushort)(1 + MaxUInt16(b.Height, f.Height));
                a.Height = (ushort)(1 + MaxUInt16(c.Height, g.Height));
                c.CategoryBits = b.CategoryBits | f.CategoryBits;
                a.CategoryBits = c.CategoryBits | g.CategoryBits;
                c.Flags |= (ushort)((b.Flags | f.Flags) & EnlargedNode);
                a.Flags |= (ushort)((c.Flags | g.Flags) & EnlargedNode);
            }
        }
        else if (c.Height == 0)
        {
            // C is a leaf and B is internal
            int iD = b.Child1;
            int iE = b.Child2;
            ref TreeNode d = ref nodes[iD];
            ref TreeNode e = ref nodes[iE];

            // Base cost
            float costBase = MathFunctions.Perimeter(b.Aabb);

            // Cost of swapping C and D
            Aabb aabbCE = MathFunctions.AabbUnion(c.Aabb, e.Aabb);
            float costCD = MathFunctions.Perimeter(aabbCE);

            // Cost of swapping C and E
            Aabb aabbCD = MathFunctions.AabbUnion(c.Aabb, d.Aabb);
            float costCE = MathFunctions.Perimeter(aabbCD);

            if (costBase < costCD && costBase < costCE)
            {
                // Rotation does not improve cost
                return;
            }

            if (costCD < costCE)
            {
                // Swap C and D
                a.Child2 = iD;
                b.Child1 = iC;

                c.Parent = iB;
                d.Parent = iA;

                b.Aabb = aabbCE;

                b.Height = (ushort)(1 + MaxUInt16(c.Height, e.Height));
                a.Height = (ushort)(1 + MaxUInt16(b.Height, d.Height));
                b.CategoryBits = c.CategoryBits | e.CategoryBits;
                a.CategoryBits = b.CategoryBits | d.CategoryBits;
                b.Flags |= (ushort)((c.Flags | e.Flags) & EnlargedNode);
                a.Flags |= (ushort)((b.Flags | d.Flags) & EnlargedNode);
            }
            else
            {
                // Swap C and E
                a.Child2 = iE;
                b.Child2 = iC;

                c.Parent = iB;
                e.Parent = iA;

                b.Aabb = aabbCD;
                b.Height = (ushort)(1 + MaxUInt16(c.Height, d.Height));
                a.Height = (ushort)(1 + MaxUInt16(b.Height, e.Height));
                b.CategoryBits = c.CategoryBits | d.CategoryBits;
                a.CategoryBits = b.CategoryBits | e.CategoryBits;
                b.Flags |= (ushort)((c.Flags | d.Flags) & EnlargedNode);
                a.Flags |= (ushort)((b.Flags | e.Flags) & EnlargedNode);
            }
        }
        else
        {
            int iD = b.Child1;
            int iE = b.Child2;
            int iF = c.Child1;
            int iG = c.Child2;

            ref TreeNode d = ref nodes[iD];
            ref TreeNode e = ref nodes[iE];
            ref TreeNode f = ref nodes[iF];
            ref TreeNode g = ref nodes[iG];

            // Base cost
            float areaB = MathFunctions.Perimeter(b.Aabb);
            float areaC = MathFunctions.Perimeter(c.Aabb);
            float costBase = areaB + areaC;
            RotateType bestRotation = RotateType.None;
            float bestCost = costBase;

            // Cost of swapping B and F
            Aabb aabbBG = MathFunctions.AabbUnion(b.Aabb, g.Aabb);
            float costBF = areaB + MathFunctions.Perimeter(aabbBG);
            if (costBF < bestCost)
            {
                bestRotation = RotateType.BF;
                bestCost = costBF;
            }

            // Cost of swapping B and G
            Aabb aabbBF = MathFunctions.AabbUnion(b.Aabb, f.Aabb);
            float costBG = areaB + MathFunctions.Perimeter(aabbBF);
            if (costBG < bestCost)
            {
                bestRotation = RotateType.BG;
                bestCost = costBG;
            }

            // Cost of swapping C and D
            Aabb aabbCE = MathFunctions.AabbUnion(c.Aabb, e.Aabb);
            float costCD = areaC + MathFunctions.Perimeter(aabbCE);
            if (costCD < bestCost)
            {
                bestRotation = RotateType.CD;
                bestCost = costCD;
            }

            // Cost of swapping C and E
            Aabb aabbCD = MathFunctions.AabbUnion(c.Aabb, d.Aabb);
            float costCE = areaC + MathFunctions.Perimeter(aabbCD);
            if (costCE < bestCost)
            {
                bestRotation = RotateType.CE;
            }

            switch (bestRotation)
            {
                case RotateType.None:
                    break;

                case RotateType.BF:
                    a.Child1 = iF;
                    c.Child1 = iB;

                    b.Parent = iC;
                    f.Parent = iA;

                    c.Aabb = aabbBG;
                    c.Height = (ushort)(1 + MaxUInt16(b.Height, g.Height));
                    a.Height = (ushort)(1 + MaxUInt16(c.Height, f.Height));
                    c.CategoryBits = b.CategoryBits | g.CategoryBits;
                    a.CategoryBits = c.CategoryBits | f.CategoryBits;
                    c.Flags |= (ushort)((b.Flags | g.Flags) & EnlargedNode);
                    a.Flags |= (ushort)((c.Flags | f.Flags) & EnlargedNode);
                    break;

                case RotateType.BG:
                    a.Child1 = iG;
                    c.Child2 = iB;

                    b.Parent = iC;
                    g.Parent = iA;

                    c.Aabb = aabbBF;
                    c.Height = (ushort)(1 + MaxUInt16(b.Height, f.Height));
                    a.Height = (ushort)(1 + MaxUInt16(c.Height, g.Height));
                    c.CategoryBits = b.CategoryBits | f.CategoryBits;
                    a.CategoryBits = c.CategoryBits | g.CategoryBits;
                    c.Flags |= (ushort)((b.Flags | f.Flags) & EnlargedNode);
                    a.Flags |= (ushort)((c.Flags | g.Flags) & EnlargedNode);
                    break;

                case RotateType.CD:
                    a.Child2 = iD;
                    b.Child1 = iC;

                    c.Parent = iB;
                    d.Parent = iA;

                    b.Aabb = aabbCE;
                    b.Height = (ushort)(1 + MaxUInt16(c.Height, e.Height));
                    a.Height = (ushort)(1 + MaxUInt16(b.Height, d.Height));
                    b.CategoryBits = c.CategoryBits | e.CategoryBits;
                    a.CategoryBits = b.CategoryBits | d.CategoryBits;
                    b.Flags |= (ushort)((c.Flags | e.Flags) & EnlargedNode);
                    a.Flags |= (ushort)((b.Flags | d.Flags) & EnlargedNode);
                    break;

                case RotateType.CE:
                    a.Child2 = iE;
                    b.Child2 = iC;

                    c.Parent = iB;
                    e.Parent = iA;

                    b.Aabb = aabbCD;
                    b.Height = (ushort)(1 + MaxUInt16(c.Height, d.Height));
                    a.Height = (ushort)(1 + MaxUInt16(b.Height, e.Height));
                    b.CategoryBits = c.CategoryBits | d.CategoryBits;
                    a.CategoryBits = b.CategoryBits | e.CategoryBits;
                    b.Flags |= (ushort)((c.Flags | d.Flags) & EnlargedNode);
                    a.Flags |= (ushort)((b.Flags | e.Flags) & EnlargedNode);
                    break;
            }
        }
    }

    private void InsertLeaf(int leaf, bool shouldRotate)
    {
        if (_root == Constants.NullIndex)
        {
            _root = leaf;
            _nodes[_root].Parent = Constants.NullIndex;
            return;
        }

        // Stage 1: find the best sibling for this node
        Aabb leafAabb = _nodes[leaf].Aabb;
        int sibling = FindBestSibling(leafAabb);

        // Stage 2: create a new parent for the leaf and sibling
        int oldParent = _nodes[sibling].Parent;
        int newParent = AllocateNode();

        // warning: the node array can change after allocation
        TreeNode[] nodes = _nodes;
        nodes[newParent].Parent = oldParent;
        nodes[newParent].UserData = ulong.MaxValue;
        nodes[newParent].Aabb = MathFunctions.AabbUnion(leafAabb, nodes[sibling].Aabb);
        nodes[newParent].CategoryBits = nodes[leaf].CategoryBits | nodes[sibling].CategoryBits;
        nodes[newParent].Height = (ushort)(nodes[sibling].Height + 1);

        if (oldParent != Constants.NullIndex)
        {
            // The sibling was not the root.
            if (nodes[oldParent].Child1 == sibling)
            {
                nodes[oldParent].Child1 = newParent;
            }
            else
            {
                nodes[oldParent].Child2 = newParent;
            }

            nodes[newParent].Child1 = sibling;
            nodes[newParent].Child2 = leaf;
            nodes[sibling].Parent = newParent;
            nodes[leaf].Parent = newParent;
        }
        else
        {
            // The sibling was the root.
            nodes[newParent].Child1 = sibling;
            nodes[newParent].Child2 = leaf;
            nodes[sibling].Parent = newParent;
            nodes[leaf].Parent = newParent;
            _root = newParent;
        }

        // Stage 3: walk back up the tree fixing heights and AABBs
        int index = nodes[leaf].Parent;
        while (index != Constants.NullIndex)
        {
            int child1 = nodes[index].Child1;
            int child2 = nodes[index].Child2;

            nodes[index].Aabb = MathFunctions.AabbUnion(nodes[child1].Aabb, nodes[child2].Aabb);
            nodes[index].CategoryBits = nodes[child1].CategoryBits | nodes[child2].CategoryBits;
            nodes[index].Height = (ushort)(1 + MaxUInt16(nodes[child1].Height, nodes[child2].Height));
            nodes[index].Flags |= (ushort)((nodes[child1].Flags | nodes[child2].Flags) & EnlargedNode);

            if (shouldRotate)
            {
                RotateNodes(index);
            }

            index = nodes[index].Parent;
        }
    }

    private void RemoveLeaf(int leaf)
    {
        if (leaf == _root)
        {
            _root = Constants.NullIndex;
            return;
        }

        TreeNode[] nodes = _nodes;

        int parent = nodes[leaf].Parent;
        int grandParent = nodes[parent].Parent;
        int sibling;
        if (nodes[parent].Child1 == leaf)
        {
            sibling = nodes[parent].Child2;
        }
        else
        {
            sibling = nodes[parent].Child1;
        }

        if (grandParent != Constants.NullIndex)
        {
            // Destroy parent and connect sibling to grandParent.
            if (nodes[grandParent].Child1 == parent)
            {
                nodes[grandParent].Child1 = sibling;
            }
            else
            {
                nodes[grandParent].Child2 = sibling;
            }

            nodes[sibling].Parent = grandParent;
            FreeNode(parent);

            // Adjust ancestor bounds.
            int index = grandParent;
            while (index != Constants.NullIndex)
            {
                ref TreeNode node = ref nodes[index];
                ref TreeNode child1 = ref nodes[node.Child1];
                ref TreeNode child2 = ref nodes[node.Child2];

                node.Aabb = MathFunctions.AabbUnion(child1.Aabb, child2.Aabb);
                node.CategoryBits = child1.CategoryBits | child2.CategoryBits;
                node.Height = (ushort)(1 + MaxUInt16(child1.Height, child2.Height));

                index = node.Parent;
            }
        }
        else
        {
            _root = sibling;
            _nodes[sibling].Parent = Constants.NullIndex;
            FreeNode(parent);
        }
    }

    /// <summary>
    /// Create a proxy in the tree as a leaf node (b2DynamicTree_CreateProxy). Returns the index of the node so that the node pool can grow.
    /// </summary>
    public int CreateProxy(Aabb aabb, ulong categoryBits, ulong userData)
    {
        int proxyId = AllocateNode();
        ref TreeNode node = ref _nodes[proxyId];

        node.Aabb = aabb;
        node.UserData = userData;
        node.CategoryBits = categoryBits;
        node.Height = 0;
        node.Flags = AllocatedNode | LeafNode;

        bool shouldRotate = true;
        InsertLeaf(proxyId, shouldRotate);

        _proxyCount += 1;

        return proxyId;
    }

    /// <summary>Destroy a proxy (b2DynamicTree_DestroyProxy). The proxy id must refer to a leaf.</summary>
    public void DestroyProxy(int proxyId)
    {
        RemoveLeaf(proxyId);
        FreeNode(proxyId);

        _proxyCount -= 1;
    }

    /// <summary>Move a proxy to a new AABB by removing and reinserting into the tree (b2DynamicTree_MoveProxy).</summary>
    public void MoveProxy(int proxyId, Aabb aabb)
    {
        RemoveLeaf(proxyId);

        _nodes[proxyId].Aabb = aabb;

        bool shouldRotate = false;
        InsertLeaf(proxyId, shouldRotate);
    }

    /// <summary>
    /// Enlarge a proxy and enlarge ancestors as necessary (b2DynamicTree_EnlargeProxy). The caller must ensure the new AABB is not contained
    /// by the current one.
    /// </summary>
    public void EnlargeProxy(int proxyId, Aabb aabb)
    {
        TreeNode[] nodes = _nodes;

        nodes[proxyId].Aabb = aabb;

        int parentIndex = nodes[proxyId].Parent;
        while (parentIndex != Constants.NullIndex)
        {
            bool changed = MathFunctions.EnlargeAabb(ref nodes[parentIndex].Aabb, aabb);
            nodes[parentIndex].Flags |= EnlargedNode;
            parentIndex = nodes[parentIndex].Parent;

            if (changed == false)
            {
                break;
            }
        }

        while (parentIndex != Constants.NullIndex)
        {
            if ((nodes[parentIndex].Flags & EnlargedNode) != 0)
            {
                // early out because this ancestor was previously ascended and marked as enlarged
                break;
            }

            nodes[parentIndex].Flags |= EnlargedNode;
            parentIndex = nodes[parentIndex].Parent;
        }
    }

    /// <summary>Modify the category bits on a proxy and fix up the ancestors (b2DynamicTree_SetCategoryBits).</summary>
    public void SetCategoryBits(int proxyId, ulong categoryBits)
    {
        TreeNode[] nodes = _nodes;

        nodes[proxyId].CategoryBits = categoryBits;

        // Fix up category bits in ancestor internal nodes
        int nodeIndex = nodes[proxyId].Parent;
        while (nodeIndex != Constants.NullIndex)
        {
            ref TreeNode node = ref nodes[nodeIndex];
            int child1 = node.Child1;
            int child2 = node.Child2;
            node.CategoryBits = nodes[child1].CategoryBits | nodes[child2].CategoryBits;

            nodeIndex = node.Parent;
        }
    }

    /// <summary>Get the category bits on a proxy (b2DynamicTree_GetCategoryBits).</summary>
    public ulong GetCategoryBits(int proxyId) => _nodes[proxyId].CategoryBits;

    /// <summary>Get the height of the binary tree (b2DynamicTree_GetHeight).</summary>
    public int GetHeight()
    {
        if (_root == Constants.NullIndex)
        {
            return 0;
        }

        return _nodes[_root].Height;
    }

    /// <summary>Get the ratio of the sum of the node areas to the root area (b2DynamicTree_GetAreaRatio).</summary>
    public float GetAreaRatio()
    {
        if (_root == Constants.NullIndex)
        {
            return 0.0f;
        }

        float rootArea = MathFunctions.Perimeter(_nodes[_root].Aabb);

        float totalArea = 0.0f;
        for (int i = 0; i < _nodeCapacity; ++i)
        {
            ref readonly TreeNode node = ref _nodes[i];
            if ((node.Flags & AllocatedNode) == 0 || (node.Flags & LeafNode) != 0 || i == _root)
            {
                continue;
            }

            totalArea += MathFunctions.Perimeter(node.Aabb);
        }

        return totalArea / rootArea;
    }

    /// <summary>Get the bounding box that contains the entire tree (b2DynamicTree_GetRootBounds).</summary>
    public Aabb GetRootBounds()
    {
        if (_root != Constants.NullIndex)
        {
            return _nodes[_root].Aabb;
        }

        return default;
    }

    /// <summary>Get the user data of a proxy (b2DynamicTree_GetUserData).</summary>
    public ulong GetUserData(int proxyId) => _nodes[proxyId].UserData;

    /// <summary>Get the AABB of a proxy (b2DynamicTree_GetAABB).</summary>
    public Aabb GetAabb(int proxyId) => _nodes[proxyId].Aabb;

    // Compute the height of a sub-tree.
    private int ComputeHeight(int nodeId)
    {
        ref readonly TreeNode node = ref _nodes[nodeId];

        if ((node.Flags & LeafNode) != 0)
        {
            return 0;
        }

        int height1 = ComputeHeight(node.Child1);
        int height2 = ComputeHeight(node.Child2);
        return 1 + MathFunctions.MaxInt(height1, height2);
    }

    private static void Check(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException("DynamicTree validation failed: " + message);
        }
    }

    private void ValidateStructure(int index)
    {
        if (index == Constants.NullIndex)
        {
            return;
        }

        if (index == _root)
        {
            Check(_nodes[index].Parent == Constants.NullIndex, "root has a parent");
        }

        ref readonly TreeNode node = ref _nodes[index];

        Check(node.Flags == 0 || (node.Flags & AllocatedNode) != 0, "node flags");

        if ((node.Flags & LeafNode) != 0)
        {
            Check(node.Height == 0, "leaf height");
            return;
        }

        int child1 = node.Child1;
        int child2 = node.Child2;

        Check(0 <= child1 && child1 < _nodeCapacity, "child1 range");
        Check(0 <= child2 && child2 < _nodeCapacity, "child2 range");

        Check(_nodes[child1].Parent == index, "child1 parent");
        Check(_nodes[child2].Parent == index, "child2 parent");

        if (((_nodes[child1].Flags | _nodes[child2].Flags) & EnlargedNode) != 0)
        {
            Check((node.Flags & EnlargedNode) != 0, "enlarged flag not propagated");
        }

        ValidateStructure(child1);
        ValidateStructure(child2);
    }

    private void ValidateMetrics(int index)
    {
        if (index == Constants.NullIndex)
        {
            return;
        }

        ref readonly TreeNode node = ref _nodes[index];

        if ((node.Flags & LeafNode) != 0)
        {
            Check(node.Height == 0, "leaf height");
            return;
        }

        int child1 = node.Child1;
        int child2 = node.Child2;

        Check(0 <= child1 && child1 < _nodeCapacity, "child1 range");
        Check(0 <= child2 && child2 < _nodeCapacity, "child2 range");

        int height1 = _nodes[child1].Height;
        int height2 = _nodes[child2].Height;
        int height = 1 + MathFunctions.MaxInt(height1, height2);
        Check(node.Height == height, "height");

        Check(MathFunctions.AabbContains(node.Aabb, _nodes[child1].Aabb), "aabb contains child1");
        Check(MathFunctions.AabbContains(node.Aabb, _nodes[child2].Aabb), "aabb contains child2");

        ulong categoryBits = _nodes[child1].CategoryBits | _nodes[child2].CategoryBits;
        Check(node.CategoryBits == categoryBits, "category bits");

        ValidateMetrics(child1);
        ValidateMetrics(child2);
    }

    /// <summary>
    /// Validate this tree and throw <see cref="InvalidOperationException"/> if an invariant is broken. Box2D only does this in debug builds
    /// (b2DynamicTree_Validate with B2_VALIDATE), so the port runs it only when asked.
    /// </summary>
    public void Validate()
    {
        if (_root == Constants.NullIndex)
        {
            return;
        }

        ValidateStructure(_root);
        ValidateMetrics(_root);

        int freeCount = 0;
        int freeIndex = _freeList;
        while (freeIndex != Constants.NullIndex)
        {
            Check(0 <= freeIndex && freeIndex < _nodeCapacity, "free list range");
            freeIndex = _nodes[freeIndex].Parent;
            ++freeCount;
        }

        int height = GetHeight();
        int computedHeight = ComputeHeight(_root);
        Check(height == computedHeight, "computed height");

        Check(_nodeCount + freeCount == _nodeCapacity, "node count");
    }

    /// <summary>Validate that no allocated node carries the enlarged flag (b2DynamicTree_ValidateNoEnlarged).</summary>
    public void ValidateNoEnlarged()
    {
        for (int i = 0; i < _nodeCapacity; ++i)
        {
            ref readonly TreeNode node = ref _nodes[i];
            if ((node.Flags & AllocatedNode) != 0)
            {
                Check((node.Flags & EnlargedNode) == 0, "enlarged flag set");
            }
        }
    }

    /// <summary>Query an AABB for overlapping proxies (b2DynamicTree_Query). The callback is called for each overlapping proxy.</summary>
    public TreeStats Query<TCallback>(Aabb aabb, ulong maskBits, ref TCallback callback)
        where TCallback : struct, ITreeQueryCallback
    {
        var result = default(TreeStats);

        if (_nodeCount == 0)
        {
            return result;
        }

        Span<int> stack = stackalloc int[StackSize];
        int stackCount = 0;
        stack[stackCount++] = _root;

        TreeNode[] nodes = _nodes;

        while (stackCount > 0)
        {
            int nodeId = stack[--stackCount];
            if (nodeId == Constants.NullIndex)
            {
                continue;
            }

            ref readonly TreeNode node = ref nodes[nodeId];
            result.NodeVisits += 1;

            if (MathFunctions.AabbOverlaps(node.Aabb, aabb) && (node.CategoryBits & maskBits) != 0)
            {
                if ((node.Flags & LeafNode) != 0)
                {
                    // callback to user code with proxy id
                    bool proceed = callback.Callback(nodeId, node.UserData);
                    result.LeafVisits += 1;

                    if (proceed == false)
                    {
                        return result;
                    }
                }
                else
                {
                    if (stackCount < StackSize - 1)
                    {
                        stack[stackCount++] = node.Child1;
                        stack[stackCount++] = node.Child2;
                    }
                }
            }
        }

        return result;
    }

    /// <summary>
    /// Ray cast against the proxies in the tree (b2DynamicTree_RayCast). The callback performs the exact ray cast against the shape in the proxy
    /// and returns the new ray fraction.
    /// </summary>
    public TreeStats RayCast<TCallback>(in RayCastInput input, ulong maskBits, ref TCallback callback)
        where TCallback : struct, ITreeRayCastCallback
    {
        var result = default(TreeStats);

        if (_nodeCount == 0)
        {
            return result;
        }

        Vec2 p1 = input.Origin;
        Vec2 d = input.Translation;

        Vec2 r = MathFunctions.Normalize(d);

        // v is perpendicular to the segment.
        Vec2 v = MathFunctions.CrossSV(1.0f, r);
        Vec2 absV = MathFunctions.Abs(v);

        // Separating axis for segment (Gino, p80).
        // |dot(v, p1 - c)| > dot(|v|, h)

        float maxFraction = input.MaxFraction;

        Vec2 p2 = MathFunctions.MulAdd(p1, maxFraction, d);

        // Build a bounding box for the segment.
        var segmentAabb = new Aabb { LowerBound = MathFunctions.Min(p1, p2), UpperBound = MathFunctions.Max(p1, p2) };

        Span<int> stack = stackalloc int[StackSize];
        int stackCount = 0;
        stack[stackCount++] = _root;

        TreeNode[] nodes = _nodes;

        RayCastInput subInput = input;

        while (stackCount > 0)
        {
            int nodeId = stack[--stackCount];
            if (nodeId == Constants.NullIndex)
            {
                continue;
            }

            ref readonly TreeNode node = ref nodes[nodeId];
            result.NodeVisits += 1;

            Aabb nodeAabb = node.Aabb;

            if ((node.CategoryBits & maskBits) == 0 || MathFunctions.AabbOverlaps(nodeAabb, segmentAabb) == false)
            {
                continue;
            }

            // Separating axis for segment (Gino, p80).
            // |dot(v, p1 - c)| > dot(|v|, h)
            // radius extension is added to the node in this case
            Vec2 c = MathFunctions.AabbCenter(nodeAabb);
            Vec2 h = MathFunctions.AabbExtents(nodeAabb);
            float term1 = MathFunctions.AbsFloat(MathFunctions.Dot(v, MathFunctions.Sub(p1, c)));
            float term2 = MathFunctions.Dot(absV, h);
            if (term2 < term1)
            {
                continue;
            }

            if ((node.Flags & LeafNode) != 0)
            {
                subInput.MaxFraction = maxFraction;

                float value = callback.Callback(in subInput, nodeId, node.UserData);
                result.LeafVisits += 1;

                // The user may return -1 to indicate this shape should be skipped

                if (value == 0.0f)
                {
                    // The client has terminated the ray cast.
                    return result;
                }

                if (0.0f < value && value <= maxFraction)
                {
                    // Update segment bounding box.
                    maxFraction = value;
                    p2 = MathFunctions.MulAdd(p1, maxFraction, d);
                    segmentAabb.LowerBound = MathFunctions.Min(p1, p2);
                    segmentAabb.UpperBound = MathFunctions.Max(p1, p2);
                }
            }
            else
            {
                if (stackCount < StackSize - 1)
                {
                    Vec2 c1 = MathFunctions.AabbCenter(nodes[node.Child1].Aabb);
                    Vec2 c2 = MathFunctions.AabbCenter(nodes[node.Child2].Aabb);
                    if (MathFunctions.DistanceSquared(c1, p1) < MathFunctions.DistanceSquared(c2, p1))
                    {
                        stack[stackCount++] = node.Child2;
                        stack[stackCount++] = node.Child1;
                    }
                    else
                    {
                        stack[stackCount++] = node.Child1;
                        stack[stackCount++] = node.Child2;
                    }
                }
            }
        }

        return result;
    }

    /// <summary>
    /// Shape cast against the proxies in the tree (b2DynamicTree_ShapeCast). The callback performs the exact shape cast against the shape in
    /// the proxy and returns the new fraction.
    /// </summary>
    public TreeStats ShapeCast<TCallback>(in ShapeCastInput input, ulong maskBits, ref TCallback callback)
        where TCallback : struct, ITreeShapeCastCallback
    {
        var stats = default(TreeStats);

        if (_nodeCount == 0 || input.Proxy.Count == 0)
        {
            return stats;
        }

        var originAabb = new Aabb { LowerBound = input.Proxy.Points[0], UpperBound = input.Proxy.Points[0] };
        for (int i = 1; i < input.Proxy.Count; ++i)
        {
            originAabb.LowerBound = MathFunctions.Min(originAabb.LowerBound, input.Proxy.Points[i]);
            originAabb.UpperBound = MathFunctions.Max(originAabb.UpperBound, input.Proxy.Points[i]);
        }

        var radius = new Vec2(input.Proxy.Radius, input.Proxy.Radius);

        originAabb.LowerBound = MathFunctions.Sub(originAabb.LowerBound, radius);
        originAabb.UpperBound = MathFunctions.Add(originAabb.UpperBound, radius);

        Vec2 p1 = MathFunctions.AabbCenter(originAabb);
        Vec2 extension = MathFunctions.AabbExtents(originAabb);

        // v is perpendicular to the segment.
        Vec2 r = input.Translation;
        Vec2 v = MathFunctions.CrossSV(1.0f, r);
        Vec2 absV = MathFunctions.Abs(v);

        // Separating axis for segment (Gino, p80).
        // |dot(v, p1 - c)| > dot(|v|, h)

        float maxFraction = input.MaxFraction;

        // Build total box for the shape cast
        Vec2 t = MathFunctions.MulSV(maxFraction, input.Translation);
        var totalAabb = new Aabb
        {
            LowerBound = MathFunctions.Min(originAabb.LowerBound, MathFunctions.Add(originAabb.LowerBound, t)),
            UpperBound = MathFunctions.Max(originAabb.UpperBound, MathFunctions.Add(originAabb.UpperBound, t)),
        };

        ShapeCastInput subInput = input;
        TreeNode[] nodes = _nodes;

        Span<int> stack = stackalloc int[StackSize];
        int stackCount = 0;
        stack[stackCount++] = _root;

        while (stackCount > 0)
        {
            int nodeId = stack[--stackCount];
            if (nodeId == Constants.NullIndex)
            {
                continue;
            }

            ref readonly TreeNode node = ref nodes[nodeId];
            stats.NodeVisits += 1;

            if ((node.CategoryBits & maskBits) == 0 || MathFunctions.AabbOverlaps(node.Aabb, totalAabb) == false)
            {
                continue;
            }

            // Separating axis for segment (Gino, p80).
            // |dot(v, p1 - c)| > dot(|v|, h)
            // radius extension is added to the node in this case
            Vec2 c = MathFunctions.AabbCenter(node.Aabb);
            Vec2 h = MathFunctions.Add(MathFunctions.AabbExtents(node.Aabb), extension);
            float term1 = MathFunctions.AbsFloat(MathFunctions.Dot(v, MathFunctions.Sub(p1, c)));
            float term2 = MathFunctions.Dot(absV, h);
            if (term2 < term1)
            {
                continue;
            }

            if ((node.Flags & LeafNode) != 0)
            {
                subInput.MaxFraction = maxFraction;

                float value = callback.Callback(in subInput, nodeId, node.UserData);
                stats.LeafVisits += 1;

                if (value == 0.0f)
                {
                    // The client has terminated the ray cast.
                    return stats;
                }

                if (0.0f < value && value < maxFraction)
                {
                    // Update segment bounding box.
                    maxFraction = value;
                    t = MathFunctions.MulSV(maxFraction, input.Translation);
                    totalAabb.LowerBound = MathFunctions.Min(originAabb.LowerBound, MathFunctions.Add(originAabb.LowerBound, t));
                    totalAabb.UpperBound = MathFunctions.Max(originAabb.UpperBound, MathFunctions.Add(originAabb.UpperBound, t));
                }
            }
            else
            {
                if (stackCount < StackSize - 1)
                {
                    Vec2 c1 = MathFunctions.AabbCenter(nodes[node.Child1].Aabb);
                    Vec2 c2 = MathFunctions.AabbCenter(nodes[node.Child2].Aabb);
                    if (MathFunctions.DistanceSquared(c1, p1) < MathFunctions.DistanceSquared(c2, p1))
                    {
                        stack[stackCount++] = node.Child2;
                        stack[stackCount++] = node.Child1;
                    }
                    else
                    {
                        stack[stackCount++] = node.Child1;
                        stack[stackCount++] = node.Child2;
                    }
                }
            }
        }

        return stats;
    }

    // Median split heuristic (B2_TREE_HEURISTIC == 0, the one Box2D ships; the SAH binning variant is compiled out there too).
    private static int PartitionMid(Span<int> indices, Span<Vec2> centers, int count)
    {
        // Handle trivial case
        if (count <= 2)
        {
            return count / 2;
        }

        Vec2 lowerBound = centers[0];
        Vec2 upperBound = centers[0];

        for (int i = 1; i < count; ++i)
        {
            lowerBound = MathFunctions.Min(lowerBound, centers[i]);
            upperBound = MathFunctions.Max(upperBound, centers[i]);
        }

        Vec2 d = MathFunctions.Sub(upperBound, lowerBound);
        var c = new Vec2(0.5f * (lowerBound.X + upperBound.X), 0.5f * (lowerBound.Y + upperBound.Y));

        // Partition longest axis using the Hoare partition scheme
        // https://en.wikipedia.org/wiki/Quicksort
        // https://nicholasvadivelu.com/2021/01/11/array-partition/
        int i1 = 0, i2 = count;
        if (d.X > d.Y)
        {
            float pivot = c.X;

            while (i1 < i2)
            {
                while (i1 < i2 && centers[i1].X < pivot)
                {
                    i1 += 1;
                }

                while (i1 < i2 && centers[i2 - 1].X >= pivot)
                {
                    i2 -= 1;
                }

                if (i1 < i2)
                {
                    // Swap indices
                    (indices[i1], indices[i2 - 1]) = (indices[i2 - 1], indices[i1]);

                    // Swap centers
                    (centers[i1], centers[i2 - 1]) = (centers[i2 - 1], centers[i1]);

                    i1 += 1;
                    i2 -= 1;
                }
            }
        }
        else
        {
            float pivot = c.Y;

            while (i1 < i2)
            {
                while (i1 < i2 && centers[i1].Y < pivot)
                {
                    i1 += 1;
                }

                while (i1 < i2 && centers[i2 - 1].Y >= pivot)
                {
                    i2 -= 1;
                }

                if (i1 < i2)
                {
                    // Swap indices
                    (indices[i1], indices[i2 - 1]) = (indices[i2 - 1], indices[i1]);

                    // Swap centers
                    (centers[i1], centers[i2 - 1]) = (centers[i2 - 1], centers[i1]);

                    i1 += 1;
                    i2 -= 1;
                }
            }
        }

        if (i1 > 0 && i1 < count)
        {
            return i1;
        }

        return count / 2;
    }

    // Temporary data used to track the rebuild of a tree node
    private struct RebuildItem
    {
        public int NodeIndex;
        public int ChildCount;

        // Leaf indices
        public int StartIndex;
        public int SplitIndex;
        public int EndIndex;
    }

    // Returns root node index
    private int BuildTree(int leafCount)
    {
        int[] leafIndices = _leafIndices;

        if (leafCount == 1)
        {
            _nodes[leafIndices[0]].Parent = Constants.NullIndex;
            return leafIndices[0];
        }

        Vec2[] leafCenters = _leafCenters;

        Span<RebuildItem> stack = stackalloc RebuildItem[StackSize];
        int top = 0;

        stack[0].NodeIndex = AllocateNode();
        stack[0].ChildCount = -1;
        stack[0].StartIndex = 0;
        stack[0].EndIndex = leafCount;
        stack[0].SplitIndex = PartitionMid(leafIndices, leafCenters, leafCount);

        while (true)
        {
            ref RebuildItem item = ref stack[top];

            item.ChildCount += 1;

            if (item.ChildCount == 2)
            {
                // This internal node has both children established

                if (top == 0)
                {
                    // all done
                    break;
                }

                ref RebuildItem parentItem = ref stack[top - 1];
                TreeNode[] nodes = _nodes;
                ref TreeNode parentNode = ref nodes[parentItem.NodeIndex];

                if (parentItem.ChildCount == 0)
                {
                    parentNode.Child1 = item.NodeIndex;
                }
                else
                {
                    parentNode.Child2 = item.NodeIndex;
                }

                ref TreeNode node = ref nodes[item.NodeIndex];

                node.Parent = parentItem.NodeIndex;

                ref TreeNode child1 = ref nodes[node.Child1];
                ref TreeNode child2 = ref nodes[node.Child2];

                node.Aabb = MathFunctions.AabbUnion(child1.Aabb, child2.Aabb);
                node.Height = (ushort)(1 + MaxUInt16(child1.Height, child2.Height));
                node.CategoryBits = child1.CategoryBits | child2.CategoryBits;

                // Pop stack
                top -= 1;
            }
            else
            {
                int startIndex, endIndex;
                if (item.ChildCount == 0)
                {
                    startIndex = item.StartIndex;
                    endIndex = item.SplitIndex;
                }
                else
                {
                    startIndex = item.SplitIndex;
                    endIndex = item.EndIndex;
                }

                int count = endIndex - startIndex;

                if (count == 1)
                {
                    int childIndex = leafIndices[startIndex];
                    ref TreeNode node = ref _nodes[item.NodeIndex];

                    if (item.ChildCount == 0)
                    {
                        node.Child1 = childIndex;
                    }
                    else
                    {
                        node.Child2 = childIndex;
                    }

                    _nodes[childIndex].Parent = item.NodeIndex;
                }
                else
                {
                    top += 1;
                    ref RebuildItem newItem = ref stack[top];
                    newItem.NodeIndex = AllocateNode();
                    newItem.ChildCount = -1;
                    newItem.StartIndex = startIndex;
                    newItem.EndIndex = endIndex;
                    newItem.SplitIndex = PartitionMid(leafIndices.AsSpan(startIndex, count), leafCenters.AsSpan(startIndex, count), count);
                    newItem.SplitIndex += startIndex;
                }
            }
        }

        TreeNode[] allNodes = _nodes;
        ref TreeNode rootNode = ref allNodes[stack[0].NodeIndex];

        ref TreeNode rootChild1 = ref allNodes[rootNode.Child1];
        ref TreeNode rootChild2 = ref allNodes[rootNode.Child2];

        rootNode.Aabb = MathFunctions.AabbUnion(rootChild1.Aabb, rootChild2.Aabb);
        rootNode.Height = (ushort)(1 + MaxUInt16(rootChild1.Height, rootChild2.Height));
        rootNode.CategoryBits = rootChild1.CategoryBits | rootChild2.CategoryBits;

        return stack[0].NodeIndex;
    }

    /// <summary>
    /// Rebuild the tree while retaining subtrees that haven't changed (b2DynamicTree_Rebuild). Returns the number of proxies and retained
    /// subtrees that were used as leaves of the rebuild. With <paramref name="fullBuild"/> the whole tree is rebuilt.
    /// </summary>
    public int Rebuild(bool fullBuild)
    {
        int proxyCount = _proxyCount;
        if (proxyCount == 0)
        {
            return 0;
        }

        // Ensure capacity for rebuild space
        if (proxyCount > _rebuildCapacity)
        {
            int newCapacity = proxyCount + proxyCount / 2;

            _leafIndices = new int[newCapacity];
            _leafCenters = new Vec2[newCapacity];
            _rebuildCapacity = newCapacity;
        }

        int leafCount = 0;
        Span<int> stack = stackalloc int[StackSize];
        int stackCount = 0;

        int nodeIndex = _root;
        TreeNode[] nodes = _nodes;

        // These are the nodes that get sorted to rebuild the tree.
        // I'm using indices because the node pool may grow during the build.
        int[] leafIndices = _leafIndices;
        Vec2[] leafCenters = _leafCenters;

        // Gather all proxy nodes that have grown and all internal nodes that haven't grown. Both are
        // considered leaves in the tree rebuild.
        // Free all internal nodes that have grown.
        while (true)
        {
            ref TreeNode node = ref nodes[nodeIndex];
            if (node.Height == 0 || ((node.Flags & EnlargedNode) == 0 && fullBuild == false))
            {
                leafIndices[leafCount] = nodeIndex;
                leafCenters[leafCount] = MathFunctions.AabbCenter(node.Aabb);
                leafCount += 1;

                // Detach
                node.Parent = Constants.NullIndex;
            }
            else
            {
                int doomedNodeIndex = nodeIndex;

                // Handle children
                nodeIndex = node.Child1;

                if (stackCount < StackSize)
                {
                    stack[stackCount++] = node.Child2;
                }

                // Remove doomed node
                FreeNode(doomedNodeIndex);

                continue;
            }

            if (stackCount == 0)
            {
                break;
            }

            nodeIndex = stack[--stackCount];
        }

        _root = BuildTree(leafCount);

        return leafCount;
    }
}
