using System;
using DotNetGE.Assets;
using DotNetGE.Ecs;

namespace DotNetGE.Graphics;

/// <summary>Switches on a <see cref="MeshInstance"/>.</summary>
[Flags]
[UnstableApi]
public enum MeshInstanceFlags : byte
{
    /// <summary>None: the mesh casts shadows and receives them.</summary>
    None = 0,

    /// <summary>The mesh casts no shadow.</summary>
    NoCastShadows = 1,

    /// <summary>Shadows do not darken the mesh.</summary>
    NoReceiveShadows = 2,
}

/// <summary>
/// A MeshInstance is a Component on an Entity that also has a <see cref="DotNetGE.Transforms.WorldTransform"/>: it draws a mesh at the Entity's position, rotation and scale (ADR 0010; the
/// foundation owns it so physics and animation code share one definition). A mesh that has not finished loading is not drawn. A mesh's own transform lives in its model: a Game puts one
/// MeshInstance on an Entity for each <see cref="ModelInstance"/> of a <see cref="ModelAsset"/>.
/// </summary>
[Component]
[UnstableApi]
public partial struct MeshInstance
{
    /// <summary>The mesh to draw: a Sub-asset of a model, such as <c>AssetId.FromPath("models/helmet.glb", "meshes/Helmet")</c>.</summary>
    public AssetRef<MeshAsset> Mesh;

    /// <summary>A material that replaces the material of every submesh, or null to draw each submesh with its own.</summary>
    public AssetRef<MaterialAsset> MaterialOverride;

    /// <summary>The render layer, 0 to 31, that a <see cref="Camera"/>'s <see cref="Camera.LayerMask"/> selects on.</summary>
    public byte RenderLayer;

    /// <summary>Shadow switches.</summary>
    public MeshInstanceFlags Flags;

    /// <summary>A mesh on layer 0 that casts and receives shadows and uses its own materials.</summary>
    public static MeshInstance Create(AssetRef<MeshAsset> mesh) => new() { Mesh = mesh };
}
