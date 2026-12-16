using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;
using DotNetGE.Assets;
using DotNetGE.Rhi;

namespace DotNetGE.Graphics;

/// <summary>One range of a mesh's indices drawn with one material.</summary>
/// <param name="FirstIndex">The first index of the range.</param>
/// <param name="IndexCount">How many indices the range has, a multiple of three.</param>
/// <param name="Material">The material, or <see cref="MaterialAsset.Default"/> where the model names none.</param>
[UnstableApi]
public readonly record struct MeshSubmesh(int FirstIndex, int IndexCount, MaterialAsset Material);

/// <summary>
/// A mesh as an Asset (ADR 0023): its vertices and indices uploaded to the Device as one vertex buffer and one index buffer, and the submeshes that give each range of indices its material. A
/// vertex is 48 bytes, interleaved: the position (<c>float32x3</c> at 0), the unit normal (<c>float32x3</c> at 12), the first texture coordinates (<c>float32x2</c> at 24, V growing downward like an
/// image's rows) and the tangent (<c>float32x4</c> at 32, whose W is the bitangent's sign). Skins are not part of a mesh: without Animation a mesh draws in its bind pose (ADR 0028).
/// </summary>
[UnstableApi]
public sealed class MeshAsset
{
    /// <summary>The bytes of one vertex.</summary>
    public const int VertexStride = MeshVertexLayout.Stride;

    /// <summary>Where the position sits in a vertex.</summary>
    public const int PositionOffset = MeshVertexLayout.PositionOffset;

    /// <summary>Where the normal sits in a vertex.</summary>
    public const int NormalOffset = MeshVertexLayout.NormalOffset;

    /// <summary>Where the texture coordinates sit in a vertex.</summary>
    public const int UvOffset = MeshVertexLayout.UvOffset;

    /// <summary>Where the tangent sits in a vertex.</summary>
    public const int TangentOffset = MeshVertexLayout.TangentOffset;

    private readonly Device _device;
    private MeshData? _data;
    private BufferHandle _vertexBuffer;
    private BufferHandle _indexBuffer;

    internal MeshAsset(Device device, MeshData data, MaterialAsset[] materials)
    {
        _device = device;
        _data = data;
        VertexCount = data.VertexCount;
        IndexCount = data.IndexCount;
        IndexFormat = data.WideIndices ? IndexFormat.Uint32 : IndexFormat.Uint16;
        BoundsMin = new Vector3(data.Bounds[0], data.Bounds[1], data.Bounds[2]);
        BoundsMax = new Vector3(data.Bounds[3], data.Bounds[4], data.Bounds[5]);
        var submeshes = new MeshSubmesh[data.Submeshes.Count];
        for (var i = 0; i < submeshes.Length; i++)
        {
            submeshes[i] = new MeshSubmesh(data.Submeshes[i].FirstIndex, data.Submeshes[i].IndexCount, materials[i]);
        }

        Submeshes = submeshes;
    }

    /// <summary>How many vertices the mesh has.</summary>
    public int VertexCount { get; }

    /// <summary>How many indices the mesh has: three to a triangle.</summary>
    public int IndexCount { get; }

    /// <summary>Whether an index is 16 or 32 bits.</summary>
    public IndexFormat IndexFormat { get; }

    /// <summary>The corner of the mesh's box with the smallest coordinates, in the mesh's own space.</summary>
    public Vector3 BoundsMin { get; }

    /// <summary>The corner of the mesh's box with the largest coordinates, in the mesh's own space.</summary>
    public Vector3 BoundsMax { get; }

    /// <summary>The ranges of indices and their materials, in the order the model gave its primitives.</summary>
    public IReadOnlyList<MeshSubmesh> Submeshes { get; }

    /// <summary>The vertex buffer. It exists once the Asset is loaded.</summary>
    public BufferHandle VertexBuffer => _vertexBuffer;

    /// <summary>The index buffer. It exists once the Asset is loaded.</summary>
    public BufferHandle IndexBuffer => _indexBuffer;

    internal void Upload()
    {
        if (_data is not { } data)
        {
            return;
        }

        var vertexBytes = Padded(data.Vertices);
        var indexBytes = Padded(data.Indices);
        var vertex = _device.CreateBuffer(new BufferDescriptor((ulong)vertexBytes.Length, BufferUsage.Vertex | BufferUsage.CopyDst, "mesh vertices"));
        BufferHandle index = default;
        try
        {
            index = _device.CreateBuffer(new BufferDescriptor((ulong)indexBytes.Length, BufferUsage.Index | BufferUsage.CopyDst, "mesh indices"));
            _device.Queue.WriteBuffer(vertex, 0, vertexBytes);
            _device.Queue.WriteBuffer(index, 0, indexBytes);
        }
        catch
        {
            _device.Destroy(vertex);
            if (index.Value != 0)
            {
                _device.Destroy(index);
            }

            throw;
        }

        _vertexBuffer = vertex;
        _indexBuffer = index;
        _data = null;
    }

    internal void Release()
    {
        if (_vertexBuffer.Value != 0)
        {
            _device.Destroy(_vertexBuffer);
            _device.Destroy(_indexBuffer);
            _vertexBuffer = default;
            _indexBuffer = default;
        }

        _data = null;
    }

    private static byte[] Padded(byte[] bytes)
    {
        if (bytes.Length % 4 == 0)
        {
            return bytes;
        }

        var padded = new byte[(bytes.Length + 3) & ~3];
        Array.Copy(bytes, padded, bytes.Length);
        return padded;
    }
}

/// <summary>Loads the <c>mesh</c> Asset kind (ADR 0023): the vertices and indices, and the materials of its submeshes as dependencies.</summary>
[UnstableApi]
public sealed class MeshLoader(Device device) : AssetLoader<MeshAsset>
{
    /// <inheritdoc />
    public override string Kind => "mesh";

    /// <inheritdoc />
    public override MeshAsset Decode(AssetDecodeContext context)
    {
        var data = MeshFormat.Read(context.Data.ToArray());
        var materials = new MaterialAsset[data.Submeshes.Count];
        for (var i = 0; i < materials.Length; i++)
        {
            var id = data.Submeshes[i].Material;
            materials[i] = id == 0 ? MaterialAsset.Default : GetMaterial(context, new AssetId(id));
        }

        ValidateIndices(data);
        return new MeshAsset(device, data, materials);
    }

    /// <inheritdoc />
    public override void Upload(MeshAsset asset) => asset.Upload();

    /// <inheritdoc />
    public override void Release(MeshAsset asset) => asset.Release();

    private static MaterialAsset GetMaterial(AssetDecodeContext context, AssetId material)
    {
        foreach (var dependency in context.Dependencies)
        {
            if (dependency == material)
            {
                return context.GetDependency<MaterialAsset>(material);
            }
        }

        throw new InvalidDataException($"The mesh uses the material {material}, which it does not list as a dependency.");
    }

    private static void ValidateIndices(MeshData data)
    {
        for (var i = 0; i < data.IndexCount; i++)
        {
            var index = data.WideIndices ? BitConverter.ToUInt32(data.Indices, i * 4) : BitConverter.ToUInt16(data.Indices, i * 2);
            if (index >= data.VertexCount)
            {
                throw new InvalidDataException($"The mesh's index {i} is {index}, and it has {data.VertexCount} vertices.");
            }
        }
    }
}

/// <summary>One mesh a <see cref="ModelAsset"/> places.</summary>
/// <param name="Mesh">The loaded mesh.</param>
/// <param name="MeshRef">A reference to it, for a <see cref="MeshInstance"/>.</param>
/// <param name="World">Where the model's scene puts it, in the engine's conventions (right-handed, Y up).</param>
[UnstableApi]
public readonly record struct ModelInstance(MeshAsset Mesh, AssetRef<MeshAsset> MeshRef, Matrix4x4 World);

/// <summary>
/// A glTF model as an Asset (ADR 0023): the meshes its scene places and where, with their materials and textures loaded along with them. A Game turns each <see cref="ModelInstance"/> into an
/// Entity with a <see cref="MeshInstance"/> and a Transform.
/// </summary>
[UnstableApi]
public sealed class ModelAsset
{
    internal ModelAsset(IReadOnlyList<ModelInstance> instances)
    {
        Instances = instances;
    }

    /// <summary>The meshes the model's scene places.</summary>
    public IReadOnlyList<ModelInstance> Instances { get; }
}

/// <summary>Loads the <c>model</c> Asset kind (ADR 0023): the placements, with the meshes as dependencies.</summary>
[UnstableApi]
public sealed class ModelLoader : AssetLoader<ModelAsset>
{
    /// <inheritdoc />
    public override string Kind => "model";

    /// <inheritdoc />
    public override ModelAsset Decode(AssetDecodeContext context)
    {
        var data = ModelFormat.Read(context.Data.ToArray());
        var instances = new List<ModelInstance>(data.Instances.Count);
        foreach (var instance in data.Instances)
        {
            var id = new AssetId(instance.Mesh);
            var found = false;
            foreach (var dependency in context.Dependencies)
            {
                found |= dependency == id;
            }

            if (!found)
            {
                throw new InvalidDataException($"The model places the mesh {id}, which it does not list as a dependency.");
            }

            var w = instance.World;
            instances.Add(new ModelInstance(
                context.GetDependency<MeshAsset>(id),
                new AssetRef<MeshAsset>(id),
                new Matrix4x4(w[0], w[1], w[2], w[3], w[4], w[5], w[6], w[7], w[8], w[9], w[10], w[11], w[12], w[13], w[14], w[15])));
        }

        return new ModelAsset(instances);
    }
}
