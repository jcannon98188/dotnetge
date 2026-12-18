using System;
using System.Collections.Generic;
using System.Numerics;
using DotNetGE.Graphics;
using DotNetGE.Transforms;

namespace DotNetGE.Renderer3D;

/// <summary>
/// One mesh instance as the batcher sees it: where it is drawn (already blended between Fixed Updates for an Interpolated Entity), the loaded mesh, the material that replaces the mesh's own
/// if there is one, and the Component's settings. The Render System makes one per Entity that has a <see cref="MeshInstance"/> whose mesh is loaded.
/// </summary>
/// <param name="Entity">The Entity's value, the last thing draws that are otherwise level are ordered by.</param>
/// <param name="World">The model matrix.</param>
/// <param name="Mesh">The loaded mesh.</param>
/// <param name="MaterialOverride">The loaded material to draw every submesh with, or <c>null</c> to use the mesh's own.</param>
/// <param name="RenderLayer">The render layer, 0 to 31.</param>
/// <param name="Flags">Whether it casts and receives shadows.</param>
/// <param name="Deformation">What deforms the mesh (its skin, the joint matrices and the morph weights of the frame), or <c>null</c> for a mesh drawn as it is.</param>
[UnstableApi]
public readonly record struct MeshCandidate(ulong Entity, Matrix4x4 World, MeshAsset Mesh, MaterialAsset? MaterialOverride, byte RenderLayer, MeshInstanceFlags Flags, MeshDeformation? Deformation = null);

/// <summary>
/// What deforms one mesh instance this frame (ADR 0028): the skin that holds the per-vertex joint influences and the morph target deltas, the skin matrices of the skeleton's Skin Palette, and the weights of the
/// morph targets. The renderer draws a mesh with it by the skinned pipelines when it was made with the skinned shaders, and in its bind pose otherwise.
/// </summary>
/// <param name="Skin">The loaded skin.</param>
/// <param name="Joints">One skin matrix per joint of the skeleton (see <see cref="SkinPalette"/>), or <c>null</c> when the skeleton has no palette this frame, in which case the mesh keeps its bind pose and only the morph weights act. A palette with
/// fewer joints than the skin names is treated as <c>null</c>.</param>
/// <param name="Morph">The weights of the morph targets; those past the skin's target count are ignored.</param>
[UnstableApi]
public readonly record struct MeshDeformation(SkinAsset Skin, Matrix4x4[]? Joints, MorphWeights Morph);

/// <summary>A camera for the 3D Renderer: its Component, its world Transform, and its Entity, which orders cameras of the same <see cref="Camera.Order"/>.</summary>
/// <param name="Camera">The Camera Component.</param>
/// <param name="World">The world Transform of its Entity.</param>
/// <param name="Entity">The Entity's value.</param>
[UnstableApi]
public readonly record struct MeshCameraInput(Camera Camera, WorldTransform World, ulong Entity) : ICameraInput;

/// <summary>What the batcher needs to know about a camera.</summary>
/// <param name="View">The view matrix, whose Z gives the depth blended draws are sorted by.</param>
/// <param name="Cull">The matrix from world to clip space over the camera's whole view, which a draw is culled against.</param>
/// <param name="Clip">The matrix from world to clip space that draws use: <paramref name="Cull"/> followed by the map that squeezes clip space into the camera's viewport of the target.</param>
/// <param name="LayerMask">Bit n set shows render layer n.</param>
/// <param name="Position">Where the camera is.</param>
[UnstableApi]
public readonly record struct MeshCameraView(Matrix4x4 View, Matrix4x4 Cull, Matrix4x4 Clip, uint LayerMask, Vector3 Position)
{
    /// <summary>The view of <paramref name="camera"/> at <paramref name="world"/> drawing into a target of the given size, with the camera's own viewport mapped into clip space.</summary>
    public static MeshCameraView Create(in Camera camera, in WorldTransform world, uint targetWidth, uint targetHeight)
    {
        var cull = CameraMath.ViewProjection(camera, world, targetWidth, targetHeight);
        var scaleX = camera.ViewportWidth;
        var scaleY = camera.ViewportHeight;
        var shiftX = (2 * camera.ViewportX) + camera.ViewportWidth - 1;
        var shiftY = 1 - (2 * camera.ViewportY) - camera.ViewportHeight;
        var remap = new Matrix4x4(
            scaleX, 0, 0, 0,
            0, scaleY, 0, 0,
            0, 0, 1, 0,
            shiftX, shiftY, 0, 1);
        return new MeshCameraView(CameraMath.View(world), cull, cull * remap, camera.LayerMask, world.Matrix.Translation);
    }
}

/// <summary>The kinds of light the 3D Renderer lights a frame with.</summary>
[UnstableApi]
public enum MeshLightKind : byte
{
    /// <summary>Light from everywhere, which lights every surface by its colour alone.</summary>
    Ambient = 0,

    /// <summary>A light infinitely far away, shining along its direction.</summary>
    Directional = 1,

    /// <summary>A light at a point that shines in every direction and fades to nothing at its range.</summary>
    Point = 2,
}

/// <summary>
/// One light of a frame. The renderer lights with every ambient light added together, the first directional light and the first eight point lights, in the order given; the rest are ignored.
/// </summary>
/// <param name="Kind">The kind.</param>
/// <param name="Position">Where a point light is.</param>
/// <param name="Direction">The way a directional light shines (unit length).</param>
/// <param name="Color">The colour times the intensity, linear red, green and blue.</param>
/// <param name="Range">Where a point light's reach ends, in metres.</param>
/// <param name="CastsShadows">Whether a directional light casts shadows.</param>
[UnstableApi]
public readonly record struct MeshLight(MeshLightKind Kind, Vector3 Position, Vector3 Direction, Vector3 Color, float Range, bool CastsShadows);

/// <summary>One draw call the batcher decided on: a submesh of a candidate with the material it uses.</summary>
/// <param name="Candidate">The index of the candidate in the list the batcher was given.</param>
/// <param name="Submesh">The index of the submesh in the candidate's mesh.</param>
/// <param name="Material">The material to draw with: the candidate's override, or the submesh's own.</param>
/// <param name="Blended">Whether the material blends, so the draw belongs to the sorted far-to-near tail.</param>
[UnstableApi]
public readonly record struct MeshDraw(int Candidate, int Submesh, MaterialAsset Material, bool Blended);

/// <summary>
/// The pure half of the 3D Renderer: from the mesh instances in a World and one camera it decides which draws are made and in what order. An instance on a render layer the camera does not show, or
/// whose bounds are wholly outside the camera's view, is left out. The opaque and alpha-masked draws come first, grouped by material (the groups in the order their first draw appears) so a
/// material is bound once, and in input order within a group. The blended draws follow, the farther along the camera's view direction first, and level draws in input order. The result depends
/// only on the input, so a Case holds it by value.
/// </summary>
[UnstableApi]
public sealed class MeshBatcher
{
    private readonly Dictionary<MaterialAsset, int> _materialOrder = new(ReferenceEqualityComparer.Instance);
    private ulong[] _keys = new ulong[64];
    private MeshDraw[] _draws = new MeshDraw[64];
    private int _count;
    private int _opaqueCount;

    /// <summary>The draws of the last <see cref="Build"/> in drawing order: <see cref="OpaqueCount"/> opaque ones, then the blended ones.</summary>
    public ReadOnlySpan<MeshDraw> Draws => _draws.AsSpan(0, _count);

    /// <summary>How many of the <see cref="Draws"/> do not blend.</summary>
    public int OpaqueCount => _opaqueCount;

    /// <summary>Decides the draws of <paramref name="view"/> for <paramref name="candidates"/> and returns how many there are.</summary>
    public int Build(in MeshCameraView view, ReadOnlySpan<MeshCandidate> candidates)
    {
        _count = 0;
        _opaqueCount = 0;
        _materialOrder.Clear();
        MaterialAsset? lastMaterial = null;
        var lastOrder = 0;
        for (var i = 0; i < candidates.Length; i++)
        {
            ref readonly var candidate = ref candidates[i];
            if (candidate.RenderLayer >= 32 || ((view.LayerMask >> candidate.RenderLayer) & 1) == 0 || !Visible(view.Cull, candidate))
            {
                continue;
            }

            var submeshes = candidate.Mesh.Submeshes;
            float depth = 0;
            var depthKnown = false;
            for (var s = 0; s < submeshes.Count; s++)
            {
                if (submeshes[s].IndexCount <= 0)
                {
                    continue;
                }

                var material = candidate.MaterialOverride ?? submeshes[s].Material;
                var blended = material.AlphaMode == MaterialAlphaMode.Blend;
                float key;
                if (blended)
                {
                    if (!depthKnown)
                    {
                        // View space looks down -Z, so the farther a point, the smaller its Z; sorting by Z ascending draws the farthest first.
                        LocalBounds(candidate, out var boundsMin, out var boundsMax);
                        var center = Vector3.Transform((boundsMin + boundsMax) * 0.5f, candidate.World);
                        depth = Vector3.Transform(center, view.View).Z;
                        depthKnown = true;
                    }

                    key = depth;
                }
                else
                {
                    // Draws of one material come one after another more often than not, so the last one's group is remembered.
                    int order;
                    if (ReferenceEquals(material, lastMaterial))
                    {
                        order = lastOrder;
                    }
                    else
                    {
                        if (!_materialOrder.TryGetValue(material, out order))
                        {
                            order = _materialOrder.Count;
                            _materialOrder.Add(material, order);
                        }

                        lastMaterial = material;
                        lastOrder = order;
                    }

                    key = order;
                }

                if (_count == _draws.Length)
                {
                    Array.Resize(ref _draws, _count * 2);
                    Array.Resize(ref _keys, _count * 2);
                }

                // The draws are made in the order of (candidate, submesh), so where a draw was made is the last thing level draws are ordered by.
                _keys[_count] = SortKey(blended, key, _count);
                _draws[_count++] = new MeshDraw(i, s, material, blended);
                if (!blended)
                {
                    _opaqueCount++;
                }
            }
        }

        Array.Sort(_keys, _draws, 0, _count);
        return _count;
    }

    /// <summary>
    /// The order of a draw as one number, so the sort compares plain integers: the blended flag (opaque draws first), then <paramref name="key"/> (the material's group, or the depth) as a float's bits made to sort like the
    /// float, then <paramref name="made"/>, how many draws were made before this one. A depth of zero is the same either way round (they compare equal), and a depth that is not a number comes before every other.
    /// </summary>
    private static ulong SortKey(bool blended, float key, int made)
    {
        uint ordered;
        if (float.IsNaN(key))
        {
            ordered = 0;
        }
        else
        {
            var bits = BitConverter.SingleToUInt32Bits(key == 0f ? 0f : key);
            ordered = (bits & 0x8000_0000u) != 0 ? ~bits : bits | 0x8000_0000u;
        }

        return ((blended ? 1UL : 0UL) << 63) | ((ulong)ordered << 31) | (uint)made;
    }

    /// <summary>
    /// The box, in the mesh's own space, that holds the mesh as it is drawn: its bounds for a mesh drawn as it is, and for a deformed one a box that is sure to hold it whatever the weights blend. The morph targets
    /// act first, so the mesh's bounds widen by each target's reach (see <see cref="SkinAsset.MorphReach"/>) times the size of its weight along each axis, and the skin then puts every vertex somewhere on or between the places
    /// the joints it hangs on would put it, so the box is that of the widened bounds carried by each of the joints (<see cref="SkinAsset.UsedJoints"/>) taken together. A palette that does not reach a joint the skin
    /// uses is not drawn with (the mesh keeps its bind pose), so it does not move the box. It is conservative: it may hold more than the mesh covers, never less.
    /// </summary>
    public static void LocalBounds(in MeshCandidate candidate, out Vector3 min, out Vector3 max)
    {
        min = candidate.Mesh.BoundsMin;
        max = candidate.Mesh.BoundsMax;
        if (candidate.Deformation is not { } deformation)
        {
            return;
        }

        var skin = deformation.Skin;
        var targets = Math.Min(skin.MorphTargetCount, MorphWeights.Capacity);
        var reach = Vector3.Zero;
        for (var t = 0; t < targets; t++)
        {
            reach += skin.MorphReach(t) * Math.Abs(deformation.Morph[t]);
        }

        min -= reach;
        max += reach;
        var used = skin.UsedJoints;
        if (!skin.HasJoints || used.Length == 0 || deformation.Joints is not { } palette || palette.Length <= used[^1])
        {
            return;
        }

        var lo = new Vector3(float.MaxValue);
        var hi = new Vector3(float.MinValue);
        foreach (var joint in used)
        {
            for (var i = 0; i < 8; i++)
            {
                var corner = new Vector3((i & 1) == 0 ? min.X : max.X, (i & 2) == 0 ? min.Y : max.Y, (i & 4) == 0 ? min.Z : max.Z);
                var carried = Vector3.Transform(corner, palette[joint]);
                lo = Vector3.Min(lo, carried);
                hi = Vector3.Max(hi, carried);
            }
        }

        min = lo;
        max = hi;
    }

    /// <summary>The eight corners of the mesh's bounds in world space, those of <see cref="LocalBounds"/> for a deformed mesh.</summary>
    public static void WorldCorners(in MeshCandidate candidate, Span<Vector3> corners)
    {
        LocalBounds(candidate, out var min, out var max);
        for (var i = 0; i < 8; i++)
        {
            var local = new Vector3((i & 1) == 0 ? min.X : max.X, (i & 2) == 0 ? min.Y : max.Y, (i & 4) == 0 ? min.Z : max.Z);
            corners[i] = Vector3.Transform(local, candidate.World);
        }
    }

    private static bool Visible(in Matrix4x4 cull, in MeshCandidate candidate)
    {
        // The box's corners go from the mesh's space to clip space by the one matrix (the world matrix then the camera's), each as the origin plus a choice of the box's extent along each axis: the six products
        // of an extreme and an axis are made once, and a corner is then three additions.
        LocalBounds(candidate, out var min, out var max);
        var toClip = candidate.World * cull;
        var xRow = new Vector4(toClip.M11, toClip.M12, toClip.M13, toClip.M14);
        var yRow = new Vector4(toClip.M21, toClip.M22, toClip.M23, toClip.M24);
        var zRow = new Vector4(toClip.M31, toClip.M32, toClip.M33, toClip.M34);
        var origin = new Vector4(toClip.M41, toClip.M42, toClip.M43, toClip.M44);
        var x0 = xRow * min.X;
        var x1 = xRow * max.X;
        var y0 = (yRow * min.Y) + origin;
        var y1 = (yRow * max.Y) + origin;
        var z0 = zRow * min.Z;
        var z1 = zRow * max.Z;
        var outsideLeft = 0;
        var outsideRight = 0;
        var outsideBottom = 0;
        var outsideTop = 0;
        var outsideNear = 0;
        var outsideFar = 0;
        for (var corner = 0; corner < 8; corner++)
        {
            var clip = ((corner & 1) == 0 ? x0 : x1) + ((corner & 2) == 0 ? y0 : y1) + ((corner & 4) == 0 ? z0 : z1);
            outsideLeft += clip.X < -clip.W ? 1 : 0;
            outsideRight += clip.X > clip.W ? 1 : 0;
            outsideBottom += clip.Y < -clip.W ? 1 : 0;
            outsideTop += clip.Y > clip.W ? 1 : 0;
            outsideNear += clip.Z < 0 ? 1 : 0;
            outsideFar += clip.Z > clip.W ? 1 : 0;
        }

        return outsideLeft < 8 && outsideRight < 8 && outsideBottom < 8 && outsideTop < 8 && outsideNear < 8 && outsideFar < 8;
    }

}
