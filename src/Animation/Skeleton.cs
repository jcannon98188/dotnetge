using System;
using System.Collections.Generic;
using System.Numerics;
using System.Text;

namespace DotNetGE.Animation;

/// <summary>The stable id of a name (ADR 0028): clips address joints and morph targets, and constraints address IK Chains, by the 64-bit FNV-1a hash of the name's UTF-8 bytes.</summary>
[UnstableApi]
public static class NameHash
{
    /// <summary>The hash of <paramref name="name"/>.</summary>
    public static ulong Of(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        var hash = 14695981039346656037UL;
        foreach (var b in Encoding.UTF8.GetBytes(name))
        {
            hash = (hash ^ b) * 1099511628211UL;
        }

        return hash;
    }
}

/// <summary>One Joint of a <see cref="Skeleton"/>: its name, its parent, its rest pose and its inverse bind matrix. A Joint is never an Entity.</summary>
/// <param name="Name">The joint's name, which clips address it by (through <see cref="NameHash"/>).</param>
/// <param name="Parent">The index of the parent joint, which comes before this one in the skeleton, or -1 for a root.</param>
/// <param name="Position">The rest translation, relative to the parent.</param>
/// <param name="Rotation">The rest rotation, relative to the parent (a unit quaternion).</param>
/// <param name="Scale">The rest scale, relative to the parent.</param>
/// <param name="InverseBind">The inverse of the joint's bind pose in the skeleton's model space (row-vector convention, as everywhere in the engine).</param>
[UnstableApi]
public readonly record struct JointDefinition(string Name, int Parent, Vector3 Position, Quaternion Rotation, Vector3 Scale, Matrix4x4 InverseBind);

/// <summary>The solvers an <see cref="IkChain"/> can name (ADR 0028).</summary>
[UnstableApi]
public enum IkSolverKind : byte
{
    /// <summary>The analytic solver for a chain of three joints (a limb), with an optional pole target.</summary>
    TwoBone = 0,

    /// <summary>Cyclic coordinate descent for longer chains, with a limit on each joint's turn from its rest rotation.</summary>
    Ccd = 1,

    /// <summary>Turns one joint's aim axis toward the target.</summary>
    LookAt = 2,
}

/// <summary>
/// Named rig data of a <see cref="Skeleton"/>: the joints, solver, angle limits and axes of one inverse-kinematics setup (ADR 0028). An <see cref="IkConstraint"/> engages it by <see cref="Id"/>.
/// </summary>
[UnstableApi]
public sealed class IkChain
{
    /// <summary>Creates a chain.</summary>
    /// <param name="name">The chain's name; <see cref="Id"/> is its <see cref="NameHash"/>.</param>
    /// <param name="solver">The solver.</param>
    /// <param name="joints">Joint indices from the chain's root to its tip: three for <see cref="IkSolverKind.TwoBone"/>, two or more for <see cref="IkSolverKind.Ccd"/>, one for <see cref="IkSolverKind.LookAt"/>.</param>
    /// <param name="limits">For CCD, the most each joint may turn from its rest rotation, in radians, one per joint but the tip; empty means no limit. Ignored by the other solvers.</param>
    /// <param name="aimAxis">For look-at, the joint's own axis that is turned toward the target.</param>
    public IkChain(string name, IkSolverKind solver, IEnumerable<int> joints, IEnumerable<float>? limits = null, Vector3 aimAxis = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(name);
        ArgumentNullException.ThrowIfNull(joints);
        Name = name;
        Id = NameHash.Of(name);
        Solver = solver;
        Joints = [.. joints];
        Limits = limits is null ? [] : [.. limits];
        AimAxis = aimAxis == default ? Vector3.UnitZ : Vector3.Normalize(aimAxis);
        var needed = solver switch
        {
            IkSolverKind.TwoBone => 3,
            IkSolverKind.LookAt => 1,
            IkSolverKind.Ccd => 2,
            _ => throw new ArgumentOutOfRangeException(nameof(solver)),
        };
        if (solver == IkSolverKind.Ccd ? Joints.Length < needed : Joints.Length != needed)
        {
            throw new ArgumentException($"The {solver} solver needs {(solver == IkSolverKind.Ccd ? "at least " : "exactly ")}{needed} joints and the chain '{name}' has {Joints.Length}.", nameof(joints));
        }

        if (Limits.Length != 0 && Limits.Length != Joints.Length - 1)
        {
            throw new ArgumentException($"The chain '{name}' has {Joints.Length} joints, so it has {Joints.Length - 1} limits or none, not {Limits.Length}.", nameof(limits));
        }
    }

    /// <summary>The chain's name.</summary>
    public string Name { get; }

    /// <summary>The chain's id, the <see cref="NameHash"/> of its name.</summary>
    public ulong Id { get; }

    /// <summary>The solver.</summary>
    public IkSolverKind Solver { get; }

    /// <summary>The joint indices, root first.</summary>
    public int[] Joints { get; }

    /// <summary>The CCD angle limits in radians, or none.</summary>
    public float[] Limits { get; }

    /// <summary>The joint axis the look-at solver aims at the target.</summary>
    public Vector3 AimAxis { get; }
}

/// <summary>
/// A Skeleton as an Asset (ADR 0028, ADR 0023): a glTF skin's named joints (a parent before its children), their rest pose and inverse bind matrices, the names of the morph targets its clips
/// animate and its named IK Chains. It is immutable and shared by every Entity that plays it.
/// </summary>
[UnstableApi]
public sealed class Skeleton
{
    /// <summary>The most joints a skeleton has.</summary>
    public const int MaxJoints = 1024;

    private readonly JointDefinition[] _joints;
    private readonly Dictionary<ulong, int> _byName = [];
    private readonly ulong[] _morphHashes;

    /// <summary>Creates a skeleton.</summary>
    /// <exception cref="ArgumentException">There is no joint or too many, a parent does not come before its child, a name repeats, or a chain names a joint that is not there.</exception>
    public Skeleton(IEnumerable<JointDefinition> joints, IEnumerable<string>? morphTargets = null, IEnumerable<IkChain>? chains = null)
    {
        ArgumentNullException.ThrowIfNull(joints);
        _joints = [.. joints];
        if (_joints.Length == 0 || _joints.Length > MaxJoints)
        {
            throw new ArgumentException($"A skeleton has 1 to {MaxJoints} joints, not {_joints.Length}.", nameof(joints));
        }

        for (var i = 0; i < _joints.Length; i++)
        {
            ref var joint = ref _joints[i];
            if (joint.Parent < -1 || joint.Parent >= i)
            {
                throw new ArgumentException($"Joint {i} ('{joint.Name}') has the parent {joint.Parent}; a parent comes before its children, or is -1.", nameof(joints));
            }

            if (!_byName.TryAdd(NameHash.Of(joint.Name), i))
            {
                throw new ArgumentException($"Two joints are called '{joint.Name}'.", nameof(joints));
            }

            joint = joint with { Rotation = joint.Rotation == default ? Quaternion.Identity : Quaternion.Normalize(joint.Rotation) };
        }

        MorphTargets = morphTargets is null ? [] : [.. morphTargets];
        _morphHashes = new ulong[MorphTargets.Length];
        for (var i = 0; i < _morphHashes.Length; i++)
        {
            _morphHashes[i] = NameHash.Of(MorphTargets[i]);
        }

        IkChains = chains is null ? [] : [.. chains];
        foreach (var chain in IkChains)
        {
            foreach (var joint in chain.Joints)
            {
                if (joint < 0 || joint >= _joints.Length)
                {
                    throw new ArgumentException($"The chain '{chain.Name}' names the joint {joint}, and the skeleton has {_joints.Length}.", nameof(chains));
                }
            }
        }
    }

    /// <summary>How many joints the skeleton has.</summary>
    public int JointCount => _joints.Length;

    /// <summary>The joints, parents first.</summary>
    public ReadOnlySpan<JointDefinition> Joints => _joints;

    /// <summary>The names of the morph targets its clips animate; a clip's morph track lands in the slot of its name.</summary>
    public string[] MorphTargets { get; }

    /// <summary>The IK Chains the skeleton's rig data declares.</summary>
    public IkChain[] IkChains { get; }

    /// <summary>The index of the joint called <paramref name="nameHash"/> (a <see cref="NameHash"/>), or -1.</summary>
    public int IndexOf(ulong nameHash) => _byName.TryGetValue(nameHash, out var index) ? index : -1;

    /// <summary>The index of the joint called <paramref name="name"/>, or -1.</summary>
    public int IndexOf(string name) => IndexOf(NameHash.Of(name));

    /// <summary>The slot of the morph target whose name hashes to <paramref name="nameHash"/>, or -1.</summary>
    public int MorphIndexOf(ulong nameHash) => Array.IndexOf(_morphHashes, nameHash);

    /// <summary>The chain whose id is <paramref name="id"/>, or null.</summary>
    public IkChain? FindChain(ulong id)
    {
        foreach (var chain in IkChains)
        {
            if (chain.Id == id)
            {
                return chain;
            }
        }

        return null;
    }
}
