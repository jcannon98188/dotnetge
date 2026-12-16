using System;
using System.Collections.Generic;
using System.Numerics;
using System.Runtime.CompilerServices;
using DotNetGE.Assets;
using DotNetGE.Ecs;

namespace DotNetGE.Graphics;

/// <summary>
/// The Skinned Mesh Component (ADR 0028, ADR 0010): marks a mesh Entity (one with a <see cref="MeshInstance"/>) as deformed by a skeleton and by morph targets, and names the per-vertex data and the
/// skeleton. It is plain data owned by the rendering foundation, so the Animation package never depends on a Renderer and a Renderer never depends on Animation: a Renderer reads the Skin Palette the Animation
/// package publishes (see <see cref="SkinPalettes"/>) and, with no palette for <see cref="Skeleton"/> (the Animation package absent, or the skeleton not loaded yet), draws the mesh in its bind pose.
/// </summary>
[Component]
[UnstableApi]
public partial struct SkinnedMesh
{
    /// <summary>The per-vertex joint indices and weights and the morph target deltas of the mesh.</summary>
    public AssetRef<SkinAsset> Skin;

    /// <summary>The root Entity of the skeleton whose Skin Palette deforms the mesh. A mesh with morph targets and no skeleton leaves it null.</summary>
    public Entity Skeleton;
}

/// <summary>
/// The per-instance weights of a mesh's morph targets (ADR 0028), up to <see cref="Capacity"/>. A weight of 1 applies a target's deltas in full. A mesh Entity that has this Component uses these weights; one
/// that does not takes the weights its skeleton's <see cref="SkinPalette"/> carries (the glTF <c>weights</c> channel the Animation package plays), and without either every weight is 0.
/// </summary>
[Component]
[UnstableApi]
public partial struct MorphWeights
{
    /// <summary>How many morph targets a mesh instance can blend.</summary>
    public const int Capacity = 8;

    /// <summary>The weight of the first target.</summary>
    public float W0;

    /// <summary>The weight of the second target.</summary>
    public float W1;

    /// <summary>The weight of the third target.</summary>
    public float W2;

    /// <summary>The weight of the fourth target.</summary>
    public float W3;

    /// <summary>The weight of the fifth target.</summary>
    public float W4;

    /// <summary>The weight of the sixth target.</summary>
    public float W5;

    /// <summary>The weight of the seventh target.</summary>
    public float W6;

    /// <summary>The weight of the eighth target.</summary>
    public float W7;

    /// <summary>The weight of the target at <paramref name="index"/>, 0 to <see cref="Capacity"/> - 1.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The index is not a target.</exception>
    public float this[int index]
    {
        readonly get => index switch
        {
            0 => W0,
            1 => W1,
            2 => W2,
            3 => W3,
            4 => W4,
            5 => W5,
            6 => W6,
            7 => W7,
            _ => throw new ArgumentOutOfRangeException(nameof(index), index, "A mesh instance blends at most eight morph targets."),
        };
        set
        {
            switch (index)
            {
                case 0:
                    W0 = value;
                    break;
                case 1:
                    W1 = value;
                    break;
                case 2:
                    W2 = value;
                    break;
                case 3:
                    W3 = value;
                    break;
                case 4:
                    W4 = value;
                    break;
                case 5:
                    W5 = value;
                    break;
                case 6:
                    W6 = value;
                    break;
                case 7:
                    W7 = value;
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(index), index, "A mesh instance blends at most eight morph targets.");
            }
        }
    }
}

/// <summary>The Skin Palette of one skeleton for one Frame (ADR 0028): a skin matrix per joint, and the weights of the skeleton's morph targets.</summary>
/// <param name="Joints">One matrix per joint of the skeleton, each its inverse bind matrix times its joint matrix in the skeleton's model space, in row-vector convention. A vertex becomes the weighted sum of <c>position * Joints[j]</c> over its influences, and the mesh Entity's own world Transform then places the result in the World, so a skinned mesh is
/// usually a child of the skeleton's root Entity with an identity local Transform.</param>
/// <param name="Morph">The weights of the skeleton's morph targets, in the order of the skeleton's morph target list.</param>
[UnstableApi]
public readonly record struct SkinPalette(Matrix4x4[] Joints, float[] Morph);

/// <summary>
/// The Skin Palette contract (ADR 0028, ADR 0010): a derived per-World table, from the root Entity of a skeleton to the palette the Animation package built for it this Frame. It is never stored in a Snapshot
/// (like the Physics Scene it is rebuilt every Frame). The Animation package publishes into it, a Renderer copies the palettes of the skinned meshes it draws into its GPU buffer, and neither knows the other.
/// </summary>
[UnstableApi]
public sealed class SkinPalettes
{
    private static readonly ConditionalWeakTable<World, SkinPalettes> Tables = new();

    private readonly Dictionary<Entity, SkinPalette> _palettes = [];

    /// <summary>The table of <paramref name="world"/>.</summary>
    public static SkinPalettes Of(World world)
    {
        ArgumentNullException.ThrowIfNull(world);
        return Tables.GetValue(world, static _ => new SkinPalettes());
    }

    /// <summary>How many skeletons have a palette.</summary>
    public int Count => _palettes.Count;

    /// <summary>Sets the palette of the skeleton whose root Entity is <paramref name="skeleton"/>. The table keeps the arrays, which the publisher may keep rewriting.</summary>
    public void Publish(Entity skeleton, Matrix4x4[] joints, float[] morph)
    {
        ArgumentNullException.ThrowIfNull(joints);
        ArgumentNullException.ThrowIfNull(morph);
        _palettes[skeleton] = new SkinPalette(joints, morph);
    }

    /// <summary>Drops the palette of <paramref name="skeleton"/>, so its meshes draw in the bind pose.</summary>
    public void Remove(Entity skeleton) => _palettes.Remove(skeleton);

    /// <summary>The skeletons that have a palette.</summary>
    public IEnumerable<Entity> Skeletons => _palettes.Keys;

    /// <summary>Gets the palette of <paramref name="skeleton"/>, if one was published.</summary>
    public bool TryGet(Entity skeleton, out SkinPalette palette) => _palettes.TryGetValue(skeleton, out palette);
}
