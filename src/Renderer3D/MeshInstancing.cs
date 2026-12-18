using System;
using System.Collections.Generic;
using DotNetGE.Graphics;

namespace DotNetGE.Renderer3D;

/// <summary>
/// Where each mesh instance of a frame sits in the object buffer (ADR 0037). The shader reads an object by <c>instance_index</c>, and an instanced draw gives its instances consecutive indices, so identical instances (the
/// same mesh and the same material override) have to sit in consecutive slots. This hands out the slots: grouped, the candidates are ordered by the mesh (in the order each first appears), then by the override material
/// (likewise), then by their own index, so a group is one run of slots and a candidate keeps its order within it; ungrouped, a candidate's slot is its own index, which is what the renderer did before instancing.
/// </summary>
internal sealed class InstanceSlots
{
    // 21 bits each for the mesh's order, the override's order and the candidate's index, so one long sorts them all.
    private const int Bits = 21;
    private const int Limit = 1 << Bits;

    private readonly Dictionary<MeshAsset, int> _meshOrder = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<MaterialAsset, int> _overrideOrder = new(ReferenceEqualityComparer.Instance);
    private int[] _slotOf = new int[64];
    private int[] _order = new int[64];
    private long[] _groupOf = new long[64];
    private long[] _keys = new long[64];

    /// <summary>Whether the last <see cref="Assign"/> grouped identical instances (it does not when asked not to, or when the frame has more candidates or distinct materials than the sort key holds).</summary>
    public bool Grouped { get; private set; }

    /// <summary>The slot of candidate <paramref name="candidate"/>.</summary>
    public int SlotOf(int candidate) => _slotOf[candidate];

    /// <summary>The candidate that sits in slot <paramref name="slot"/>.</summary>
    public int CandidateAt(int slot) => _order[slot];

    /// <summary>The group of candidate <paramref name="candidate"/>: equal for the candidates that share a mesh and an override material, and in the order of the group's first slot.</summary>
    public long GroupOf(int candidate) => _groupOf[candidate];

    /// <summary>Assigns the slots of <paramref name="candidates"/>, grouped when <paramref name="group"/> is set.</summary>
    public void Assign(ReadOnlySpan<MeshCandidate> candidates, bool group)
    {
        var count = candidates.Length;
        if (_slotOf.Length < count)
        {
            var size = Math.Max(count, _slotOf.Length * 2);
            Array.Resize(ref _slotOf, size);
            Array.Resize(ref _order, size);
            Array.Resize(ref _groupOf, size);
            Array.Resize(ref _keys, size);
        }

        Grouped = group && count < Limit && Order(candidates);
        if (!Grouped)
        {
            for (var i = 0; i < count; i++)
            {
                _slotOf[i] = i;
                _order[i] = i;
                _groupOf[i] = 0;
            }

            return;
        }

        Array.Sort(_keys, _order, 0, count);
        for (var slot = 0; slot < count; slot++)
        {
            var candidate = _order[slot];
            _slotOf[candidate] = slot;
            _groupOf[candidate] = _keys[slot] >> Bits;
        }
    }

    /// <summary>Fills the sort keys and the identity order; false when a frame has more distinct meshes or override materials than a key holds.</summary>
    private bool Order(ReadOnlySpan<MeshCandidate> candidates)
    {
        _meshOrder.Clear();
        _overrideOrder.Clear();
        for (var i = 0; i < candidates.Length; i++)
        {
            ref readonly var candidate = ref candidates[i];
            if (!_meshOrder.TryGetValue(candidate.Mesh, out var mesh))
            {
                mesh = _meshOrder.Count;
                _meshOrder.Add(candidate.Mesh, mesh);
            }

            var material = 0;
            if (candidate.MaterialOverride is { } over && !_overrideOrder.TryGetValue(over, out material))
            {
                material = _overrideOrder.Count + 1;
                _overrideOrder.Add(over, material);
            }

            if (mesh >= Limit || material >= Limit)
            {
                return false;
            }

            _keys[i] = (((long)mesh << Bits | (uint)material) << Bits) | (uint)i;
            _order[i] = i;
        }

        return true;
    }
}

/// <summary>
/// The order the opaque draws of one material take so that instances can be batched: by group, then by submesh, then by slot, so identical instances of a submesh are next to each other and in consecutive slots wherever
/// culling left no gap. The slots are unique, so the order is total and the same on every run.
/// </summary>
internal readonly struct InstanceOrder(InstanceSlots slots) : IComparer<MeshDraw>
{
    public int Compare(MeshDraw a, MeshDraw b)
    {
        var group = slots.GroupOf(a.Candidate).CompareTo(slots.GroupOf(b.Candidate));
        if (group != 0)
        {
            return group;
        }

        var submesh = a.Submesh.CompareTo(b.Submesh);
        return submesh != 0 ? submesh : slots.SlotOf(a.Candidate).CompareTo(slots.SlotOf(b.Candidate));
    }
}
